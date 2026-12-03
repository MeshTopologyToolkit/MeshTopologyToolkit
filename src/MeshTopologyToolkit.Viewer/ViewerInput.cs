using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Viewer;

/// <summary>Reads models from disk paths, including paths that point inside a game archive (<c>pak0.pak\maps\e1m1.bsp</c>).</summary>
public static class ViewerInput
{
    static ViewerInput()
    {
        // The format collection registers the archive formats it adds (WAD files); that has to happen before a path is resolved.
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(ViewerFileFormats).TypeHandle);
    }

    /// <summary>True when the path is an archive file itself (no entry inside it was selected).</summary>
    public static bool IsBareArchive(string path)
    {
        return ArchivePath.IsArchiveFile(path);
    }

    /// <summary>
    /// Reads the file. With <paramref name="raw"/> the content stays in the space of its file so an
    /// <see cref="AxisConvention"/> can be applied; otherwise it is converted to glTF space.
    /// </summary>
    public static bool TryRead(string path, bool raw, out FileContainer content)
    {
        var entry = ArchivePath.Resolve(path, out var archive);
        try
        {
            return (raw ? ViewerFileFormats.RawCollection : ViewerFileFormats.Collection).TryRead(entry, out content);
        }
        finally
        {
            archive?.Dispose();
        }
    }
}
