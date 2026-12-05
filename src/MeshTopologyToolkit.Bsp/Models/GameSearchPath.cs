using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Builds the search path for palettes, textures and companion files of a map or a model.</summary>
internal static class GameSearchPath
{
    /// <summary>
    /// Extra game directories, then the directories around the file (its folder and <paramref name="ancestorLevels"/> - 1 parents), then the archive that holds the file.
    /// The caller disposes the result.
    /// </summary>
    public static SearchPathFileSystem Build(IFileSystemEntry entry, IEnumerable<string> gameDirectories, int ancestorLevels = 3)
    {
        var search = new SearchPathFileSystem();

        // Source: the game's gameinfo.txt says which VPK archives and folders to mount (cstrike and the shared hl2 content).
        string? sourceGameDirectory = null;
        if (entry is FileSystemEntry mapFile)
            sourceGameDirectory = SourceGameInfo.FindGameDirectory(System.IO.Path.GetDirectoryName(mapFile.FullName));
        else if (entry is ArchiveFileSystemEntry inVpk)
            sourceGameDirectory = SourceGameInfo.FindGameDirectory(System.IO.Path.GetDirectoryName(inVpk.Archive.Name));
        if (sourceGameDirectory != null)
            SourceGameInfo.Mount(search, sourceGameDirectory);

        foreach (var dir in gameDirectories)
            search.AddGameDirectory(dir);

        var env = Environment.GetEnvironmentVariable("MTT_BSP_GAME_DIRS");
        if (!string.IsNullOrEmpty(env))
        {
            foreach (var dir in env.Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                search.AddGameDirectory(dir);
        }

        string? start = null;
        if (entry is FileSystemEntry file)
            start = System.IO.Path.GetDirectoryName(file.FullName);
        else if (entry is ArchiveFileSystemEntry inArchive)
            start = System.IO.Path.GetDirectoryName(inArchive.Archive.Name);

        // Farthest ancestor first so the nearest directory wins.
        var dirs = new List<string>();
        for (int i = 0; i < ancestorLevels && !string.IsNullOrEmpty(start); ++i)
        {
            dirs.Insert(0, start!);
            start = System.IO.Path.GetDirectoryName(start);
        }
        foreach (var dir in dirs)
        {
            // The game directory of a Source game was mounted through gameinfo.txt, in its own order.
            if (sourceGameDirectory != null && string.Equals(System.IO.Path.GetFullPath(dir), System.IO.Path.GetFullPath(sourceGameDirectory), StringComparison.OrdinalIgnoreCase))
                continue;
            search.AddGameDirectory(dir);
        }

        if (entry is ArchiveFileSystemEntry archiveEntry)
            search.MountArchive(archiveEntry.Archive);

        return search;
    }
}
