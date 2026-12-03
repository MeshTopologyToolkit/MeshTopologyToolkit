using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Builds the search path of a Doom 3 game. The game folder ("base") holds ".pk4" archives (Doom 3) or ".resources" containers (BFG Edition):
/// the archives are mounted in alphabetical order, so later ones override earlier ones, then the shared containers, then the loose files.
/// </summary>
internal static class Doom3GameFileSystem
{
    private static readonly string[] SharedContainers = { "_common.resources", "_ordered.resources" };

    public static SearchPathFileSystem Build(IFileSystemEntry entry, Doom3ReadOptions options) => Build(entry, options, out _);

    /// <summary>
    /// Builds the search path. <paramref name="foundGame"/> tells whether the file belongs to a Doom 3 game: it lies in an archive, has a game folder
    /// around it or the options name game folders. Game folders found through the MTT_DOOM3_DIRS environment variable alone do not count.
    /// </summary>
    public static SearchPathFileSystem Build(IFileSystemEntry entry, Doom3ReadOptions options, out bool foundGame)
    {
        var search = new SearchPathFileSystem();
        var mounted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foundGame = false;

        foreach (var dir in options.GameDirectories)
            foundGame |= AddGameDirectory(search, dir, mounted);

        var env = Environment.GetEnvironmentVariable("MTT_DOOM3_DIRS");
        if (!string.IsNullOrEmpty(env))
        {
            foreach (var dir in env.Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                AddGameDirectory(search, dir, mounted);
        }

        string? start = null;
        if (entry is FileSystemEntry file) start = System.IO.Path.GetDirectoryName(file.FullName);
        else if (entry is ArchiveFileSystemEntry inArchive) start = System.IO.Path.GetDirectoryName(inArchive.Archive.Name);

        // The farthest folder first, so the nearest one wins.
        var dirs = new List<string>();
        for (int i = 0; i < 5 && !string.IsNullOrEmpty(start); ++i)
        {
            dirs.Insert(0, start!);
            start = System.IO.Path.GetDirectoryName(start);
        }
        foreach (var dir in dirs)
            foundGame |= AddGameDirectory(search, dir, mounted);

        if (entry is ArchiveFileSystemEntry archiveEntry)
        {
            search.MountArchive(archiveEntry.Archive);
            foundGame = true;
        }
        return search;
    }

    /// <summary>Mounts the game folder at <paramref name="directory"/>: either the folder that holds "base", or "base" itself.</summary>
    private static bool AddGameDirectory(SearchPathFileSystem search, string directory, HashSet<string> mounted)
    {
        try
        {
            if (!Directory.Exists(directory)) return false;
            var baseDir = System.IO.Path.Combine(directory, "base");
            if (IsGameFolder(baseDir)) MountFolder(search, baseDir, mounted);
            else if (IsGameFolder(directory)) MountFolder(search, directory, mounted);
            else return false;
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            System.Diagnostics.Debug.WriteLine($"Doom3: {directory}: {e.Message}");
            return false;
        }
    }

    private static bool IsGameFolder(string directory)
    {
        if (!Directory.Exists(directory)) return false;
        if (Directory.EnumerateFiles(directory, "*.pk4").Any()) return true;
        if (SharedContainers.Any(c => File.Exists(System.IO.Path.Combine(directory, c)))) return true;
        // A folder of loose files (a mod under development, or an extracted game).
        return Directory.Exists(System.IO.Path.Combine(directory, "materials")) || Directory.Exists(System.IO.Path.Combine(directory, "generated"));
    }

    private static void MountFolder(SearchPathFileSystem search, string directory, HashSet<string> mounted)
    {
        if (!mounted.Add(System.IO.Path.GetFullPath(directory))) return;

        foreach (var pk4 in Directory.EnumerateFiles(directory, "*.pk4").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try { search.MountArchive(ZipArchiveAdapter.Open(pk4), true); } catch (InvalidDataException) { }
        }
        foreach (var container in SharedContainers)
        {
            var path = System.IO.Path.Combine(directory, container);
            if (!File.Exists(path)) continue;
            var archive = ResourcesArchive.TryOpenFile(path);
            if (archive != null) search.MountArchive(archive, true);
        }

        // The BFG Edition keeps the converted images of the textures a map uses in the "maps/<map>.resources" of that map, so a map of a mod
        // finds the textures of the base game there.
        var maps = System.IO.Path.Combine(directory, "maps");
        if (Directory.Exists(maps))
        {
            foreach (var resources in Directory.EnumerateFiles(maps, "*.resources").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var archive = ResourcesArchive.TryOpenFile(resources);
                if (archive != null) search.MountArchive(archive, true);
            }
        }
        search.MountDirectory(directory);
    }
}
