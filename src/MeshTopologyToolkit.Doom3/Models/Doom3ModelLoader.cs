using System.Text;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>Loads the models that entities refer to by file name: LWO, ASE and MD5 meshes, from the converted BFG files or from the original sources.</summary>
internal sealed class Doom3ModelLoader
{
    private readonly SearchPathFileSystem _search;
    private readonly Dictionary<string, Doom3Model?> _cache = new Dictionary<string, Doom3Model?>(StringComparer.OrdinalIgnoreCase);

    public Doom3ModelLoader(SearchPathFileSystem search)
    {
        _search = search;
    }

    public static bool IsModelFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".lwo" || ext == ".ase" || ext == ".md5mesh" || ext == ".blwo" || ext == ".base" || ext == ".bmd5mesh";
    }

    /// <summary>Loads the model of a game path such as "models/mapobjects/cpu/pullhandle.lwo". Null when the file is missing or damaged.</summary>
    public Doom3Model? Load(string path)
    {
        path = path.Replace('\\', '/').TrimStart('/');
        if (_cache.TryGetValue(path, out var cached)) return cached;
        Doom3Model? model = null;
        try
        {
            model = LoadUncached(path);
        }
        catch (Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException)
        {
            System.Diagnostics.Debug.WriteLine($"Doom3: model {path}: {e.Message}");
        }
        _cache[path] = model;
        return model;
    }

    private Doom3Model? LoadUncached(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var stem = path.Substring(0, path.Length - ext.Length);
        var sourceExt = ext == ".blwo" ? ".lwo" : ext == ".base" ? ".ase" : ext == ".bmd5mesh" ? ".md5mesh" : ext;
        var binaryExt = ".b" + sourceExt.Substring(1);
        var sourceName = stem + sourceExt;

        // The BFG Edition keeps a converted copy of every model.
        var binaryEntry = _search.Find(path) is { } direct && ext == binaryExt ? direct : _search.Find($"generated/rendermodels/{stem}{binaryExt}");
        var binary = binaryEntry == null ? null : ReadAll(binaryEntry);
        if (binary != null && BinaryModelReader.HasMagic(binary))
            return sourceExt == ".md5mesh" ? Md5Reader.ReadBinary(binary, sourceName) : BinaryModelReader.Read(new BigReader(binary), sourceName);

        var sourceEntry = _search.Find(sourceName);
        var source = sourceEntry == null ? null : ReadAll(sourceEntry);
        if (source == null) return null;
        switch (sourceExt)
        {
            case ".lwo": return Doom3LwoModel.Read(source, sourceName);
            case ".ase": return Doom3AseModel.Read(source, sourceName);
            case ".md5mesh": return Md5Reader.ReadText(Encoding.GetEncoding(28591).GetString(source), sourceName);
        }
        return null;
    }

    private static byte[]? ReadAll(IFileSystemEntry entry)
    {
        using var stream = entry.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
