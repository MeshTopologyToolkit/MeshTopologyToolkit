using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reader for Quake 1 (version 29, BSP2, 2PSB), Half-Life (version 30) and Quake II (IBSP/QBSP 38), Quake III (IBSP 46/47) and Source engine (VBSP 19/20, Counter-Strike: Source) BSP maps.
/// Geometry is returned in map space; <see cref="FileContainer.FileToGltfTransform"/> converts Z-up map units to Y-up metres.
/// </summary>
public class BspFileFormat : IFileFormat
{
    static readonly SupportedExtension[] _extensions = new[] {
        new SupportedExtension("Quake / Half-Life / Quake II / Quake III / Source BSP", ".bsp"),
    };

    public BspFileFormat() : this(new BspReadOptions())
    {
    }

    public BspFileFormat(BspReadOptions options)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public BspReadOptions Options { get; }

    /// <summary>
    /// Quake is right handed and Z-up (X forward, Y left). glTF is right handed and Y-up,
    /// so the rotation (x, y, z) -> (x, z, -y) is used together with the unit scale.
    /// </summary>
    public SpaceTransform FormatToGltfTransform => new SpaceTransform(SpaceTransform.X_ZY, Options.Scale);

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    public bool TryRead(IFileSystemEntry entry, out FileContainer content)
    {
        if (TryReadMap(entry, out var map))
        {
            content = map.Content;
            return true;
        }
        content = new FileContainer();
        return false;
    }

    /// <summary>
    /// Reads a map like <see cref="TryRead"/>, and also returns what a game needs besides the geometry: the entities (spawn points, doors, buttons, triggers, items, monsters),
    /// the brush models, what each material is (sky, liquid, trigger, ...), the animated textures and the sky box name.
    /// </summary>
    public bool TryReadMap(IFileSystemEntry entry, out BspMap map)
    {
        map = null!;

        byte[] raw;
        using (var stream = entry.OpenRead())
        {
            if (stream == null)
                return false;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            raw = ms.ToArray();
        }

        BspData? bsp = null;
        Q3BspData? q3 = null;
        VbspData? source = null;
        if (VbspData.IsSource(raw))
        {
            if (!VbspData.TryParse(raw, out var parsedSource, out var sourceError))
            {
                System.Diagnostics.Debug.WriteLine($"BSP: {sourceError}");
                return false;
            }
            source = parsedSource;
        }
        else if (Q3BspData.IsQuake3(raw))
        {
            if (!Q3BspData.TryParse(raw, out var parsedQ3, out var q3Error))
            {
                System.Diagnostics.Debug.WriteLine($"BSP: {q3Error}");
                return false;
            }
            q3 = parsedQ3;
        }
        else
        {
            if (!BspData.TryParse(raw, out var parsed, out var error))
            {
                System.Diagnostics.Debug.WriteLine($"BSP: {error}");
                return false;
            }
            bsp = parsed;
        }

        var ownedSearch = Options.SearchPath == null ? BuildSearchPath(entry) : null;
        SearchPathFileSystem? withPakfile = null;
        try
        {
            var search = Options.SearchPath ?? ownedSearch!;
            var mapName = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
            BspSceneBuilderBase builder;
            if (source != null)
            {
                // The map carries its own materials and textures in an embedded ZIP that overrides the game files.
                withPakfile = new SearchPathFileSystem();
                withPakfile.MountSearchPath(search);
                MountPakfile(withPakfile, source.Pakfile);
                builder = new SourceSceneBuilder(source, Options, withPakfile, mapName, entry);
            }
            else if (q3 != null)
            {
                builder = new Quake3SceneBuilder(q3, Options, search, mapName, entry);
            }
            else
            {
                builder = new BspSceneBuilder(bsp!, Options, search, mapName, entry);
            }
            builder.Transform = FormatToGltfTransform;
            var content = builder.Build();
            content.FileToGltfTransform = FormatToGltfTransform;
            map = builder.Map;
            return true;
        }
        finally
        {
            withPakfile?.Dispose();
            ownedSearch?.Dispose();
        }
    }

    private static void MountPakfile(SearchPathFileSystem search, byte[] pakfile)
    {
        if (pakfile.Length < 22) return;
        try
        {
            search.MountArchive(new ZipArchiveAdapter(new MemoryStream(pakfile, false), false, "pakfile"), true);
        }
        catch (InvalidDataException)
        {
            // A damaged pakfile only loses the custom materials.
        }
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content)
    {
        return false;
    }

    /// <summary>
    /// Builds a search path for palettes and WAD files: extra game directories, then the directories around the map
    /// (the map folder, its parent and grandparent), then the archive that holds the map.
    /// </summary>
    private SearchPathFileSystem BuildSearchPath(IFileSystemEntry entry)
    {
        var search = new SearchPathFileSystem();

        // Source: the game's gameinfo.txt says which VPK archives and folders to mount (cstrike and the shared hl2 content).
        string? sourceGameDirectory = null;
        if (entry is FileSystemEntry mapFile)
            sourceGameDirectory = SourceGameInfo.FindGameDirectory(System.IO.Path.GetDirectoryName(mapFile.FullName));
        if (sourceGameDirectory != null)
            SourceGameInfo.Mount(search, sourceGameDirectory);

        foreach (var dir in Options.GameDirectories)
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
        for (int i = 0; i < 3 && !string.IsNullOrEmpty(start); ++i)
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
