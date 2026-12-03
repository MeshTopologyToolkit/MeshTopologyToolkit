using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>Finds and reads the collision files of a game: the models of a map (".bcm" of the BFG Edition, ".cm" of Doom 3) and the models of single files (".bcmodel", ".cm").</summary>
internal sealed class Doom3CollisionLoader
{
    private readonly SearchPathFileSystem _search;
    private readonly Func<string, Doom3ContentFlags> _contentsOfMaterial;
    private readonly Dictionary<string, Doom3CollisionModel?> _models = new Dictionary<string, Doom3CollisionModel?>(StringComparer.OrdinalIgnoreCase);

    public Doom3CollisionLoader(SearchPathFileSystem search, Func<string, Doom3ContentFlags> contentsOfMaterial)
    {
        _search = search;
        _contentsOfMaterial = contentsOfMaterial;
    }

    /// <summary>Reads the models of a map by the name of the map ("alphalabs1"). Empty when the map has no collision file or it is damaged.</summary>
    public Dictionary<string, Doom3CollisionModel> LoadMap(string mapName)
    {
        var result = new Dictionary<string, Doom3CollisionModel>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var binary = _search.Find($"generated/maps/game/{mapName}.bcm") ?? _search.Find($"generated/maps/{mapName}.bcm");
            var bytes = binary == null ? null : ReadAll(binary);
            if (bytes != null)
            {
                foreach (var model in CollisionModelBinaryReader.ReadFile(bytes))
                    result[model.Name] = model;
                return result;
            }

            var text = _search.Find($"maps/game/{mapName}.cm") ?? _search.Find($"maps/{mapName}.cm");
            var textBytes = text == null ? null : ReadAll(text);
            if (textBytes != null)
            {
                foreach (var model in CollisionModelTextReader.ReadFile(System.Text.Encoding.GetEncoding(28591).GetString(textBytes), _contentsOfMaterial))
                    result[model.Name] = model;
            }
        }
        catch (Exception e) when (e is InvalidDataException || e is IOException)
        {
            System.Diagnostics.Debug.WriteLine($"Doom3: collision of {mapName}: {e.Message}");
            result.Clear();
        }
        return result;
    }

    /// <summary>Reads the collision model of a model file such as "models/mapobjects/boxes/metalbox1.lwo". Null when there is none.</summary>
    public Doom3CollisionModel? LoadModel(string modelPath)
    {
        modelPath = modelPath.Replace('\\', '/').TrimStart('/');
        if (_models.TryGetValue(modelPath, out var cached)) return cached;

        Doom3CollisionModel? model = null;
        try
        {
            var stem = modelPath.Substring(0, modelPath.Length - System.IO.Path.GetExtension(modelPath).Length);
            var binary = _search.Find($"generated/collision/{stem}.bcmodel");
            var bytes = binary == null ? null : ReadAll(binary);
            if (bytes != null)
            {
                model = CollisionModelBinaryReader.ReadModel(new BigReader(bytes));
            }
            else
            {
                var text = _search.Find(stem + ".cm");
                var textBytes = text == null ? null : ReadAll(text);
                if (textBytes != null)
                    model = CollisionModelTextReader.ReadFile(System.Text.Encoding.GetEncoding(28591).GetString(textBytes), _contentsOfMaterial).FirstOrDefault();
            }
        }
        catch (Exception e) when (e is InvalidDataException || e is IOException)
        {
            System.Diagnostics.Debug.WriteLine($"Doom3: collision of {modelPath}: {e.Message}");
        }
        _models[modelPath] = model;
        return model;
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
