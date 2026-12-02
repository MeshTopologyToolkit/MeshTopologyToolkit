using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reader for Quake 1 (version 29, BSP2, 2PSB), Half-Life (version 30) and Quake II (IBSP/QBSP 38) and Quake III (IBSP 46/47) BSP maps.
/// Geometry is returned in map space; <see cref="FileContainer.FileToGltfTransform"/> converts Z-up map units to Y-up metres.
/// </summary>
public class BspFileFormat : IFileFormat
{
    static readonly SupportedExtension[] _extensions = new[] {
        new SupportedExtension("Quake / Half-Life / Quake II / Quake III BSP", ".bsp"),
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
        if (Q3BspData.IsQuake3(raw))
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
        try
        {
            var search = Options.SearchPath ?? ownedSearch!;
            var mapName = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
            BspSceneBuilderBase builder = q3 != null
                ? new Quake3SceneBuilder(q3, Options, search, mapName, entry)
                : new BspSceneBuilder(bsp!, Options, search, mapName, entry);
            builder.Transform = FormatToGltfTransform;
            var content = builder.Build();
            content.FileToGltfTransform = FormatToGltfTransform;
            map = builder.Map;
            return true;
        }
        finally
        {
            ownedSearch?.Dispose();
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
            search.AddGameDirectory(dir);

        if (entry is ArchiveFileSystemEntry archiveEntry)
            search.MountArchive(archiveEntry.Archive);

        return search;
    }
}
