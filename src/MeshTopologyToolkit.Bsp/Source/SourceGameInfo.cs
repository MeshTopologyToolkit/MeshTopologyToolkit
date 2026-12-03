using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Mounts the search paths that a Source game lists in its gameinfo.txt (VPK archives and loose directories).</summary>
internal static class SourceGameInfo
{
    /// <summary>Looks for gameinfo.txt in <paramref name="startDirectory"/> and up to three parents. Returns the directory that holds it, or null.</summary>
    public static string? FindGameDirectory(string? startDirectory)
    {
        var dir = startDirectory;
        for (int i = 0; i < 4 && !string.IsNullOrEmpty(dir); ++i)
        {
            if (File.Exists(System.IO.Path.Combine(dir!, "gameinfo.txt")))
                return dir;
            dir = System.IO.Path.GetDirectoryName(dir);
        }
        return null;
    }

    /// <summary>
    /// Mounts what gameinfo.txt lists under FileSystem/SearchPaths. The engine searches the entries top to bottom, a search path mounts the other way round
    /// (later wins), so the entries are mounted in reverse. Sound archives are skipped.
    /// </summary>
    public static void Mount(SearchPathFileSystem search, string gameDirectory)
    {
        KeyValues root;
        try
        {
            using var stream = File.OpenRead(System.IO.Path.Combine(gameDirectory, "gameinfo.txt"));
            root = KeyValues.Parse(stream);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            return;
        }

        var searchPaths = root.Find("GameInfo")?.Find("FileSystem")?.Find("SearchPaths");
        if (searchPaths == null) return;

        // Paths are relative to the folder that holds the executable (the parent of the game directory).
        var baseDirectory = System.IO.Path.GetDirectoryName(gameDirectory.TrimEnd('\\', '/')) ?? gameDirectory;

        var entries = new List<string>();
        foreach (var child in searchPaths.Children)
        {
            if (child.IsSection || child.Value == null) continue;
            var kinds = child.Key.Split('+');
            if (!kinds.Contains("game", StringComparer.OrdinalIgnoreCase) && !kinds.Contains("mod", StringComparer.OrdinalIgnoreCase)) continue;

            var value = child.Value.Replace("|all_source_engine_paths|", baseDirectory + "/")
                                   .Replace("|gameinfo_path|", gameDirectory + "/");
            if (!System.IO.Path.IsPathRooted(value))
                value = System.IO.Path.Combine(baseDirectory, value);
            entries.Add(value.Replace('\\', '/'));
        }

        for (int i = entries.Count - 1; i >= 0; --i)
            MountEntry(search, entries[i]);
    }

    private static void MountEntry(SearchPathFileSystem search, string path)
    {
        if (path.EndsWith("/*", StringComparison.Ordinal))
        {
            // Every subfolder and VPK of the folder (custom content), alphabetical, the last one wins.
            var folder = path.Substring(0, path.Length - 2);
            if (!Directory.Exists(folder)) return;
            foreach (var vpk in Directory.EnumerateFiles(folder, "*_dir.vpk").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                search.MountVpk(vpk);
            foreach (var sub in Directory.EnumerateDirectories(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                search.MountDirectory(sub);
            return;
        }

        if (path.EndsWith(".vpk", StringComparison.OrdinalIgnoreCase))
        {
            if (System.IO.Path.GetFileName(path).IndexOf("sound", StringComparison.OrdinalIgnoreCase) >= 0) return;
            search.MountVpk(path.Substring(0, path.Length - 4) + "_dir.vpk");
            return;
        }

        var directory = System.IO.Path.GetFullPath(path);
        if (Directory.Exists(directory))
            search.MountDirectory(directory);
    }
}
