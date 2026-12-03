using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom;

/// <summary>
/// Reader for Doom, Doom II, Final Doom, Heretic and Hexen WAD files. A WAD with several maps becomes one <see cref="FileContainer"/> with one
/// <see cref="Scene"/> per map; all maps share their materials and textures. Geometry is in map units; <see cref="FileContainer.FileToGltfTransform"/>
/// converts the Z-up map units to Y-up metres.
/// A PWAD (a patch with maps) has no textures of its own: they are taken from the IWAD that is found next to it, see <see cref="DoomReadOptions.IwadPaths"/>.
/// </summary>
public class DoomFileFormat : IFileFormat
{
    private static readonly SupportedExtension[] _extensions = { new SupportedExtension("Doom / Hexen WAD", ".wad") };

    private static readonly string[] DoomIwads = { "DOOM2.WAD", "PLUTONIA.WAD", "TNT.WAD", "FREEDOOM2.WAD", "DOOM.WAD", "DOOMU.WAD", "DOOM1.WAD", "FREEDOOM1.WAD", "HERETIC.WAD" };
    private static readonly string[] EpisodeIwads = { "DOOM.WAD", "DOOMU.WAD", "DOOM1.WAD", "FREEDOOM1.WAD", "HERETIC.WAD", "DOOM2.WAD", "PLUTONIA.WAD", "TNT.WAD", "FREEDOOM2.WAD" };
    private static readonly string[] HexenIwads = { "HEXEN.WAD", "HEXDD.WAD" };

    public DoomFileFormat() : this(new DoomReadOptions())
    {
    }

    public DoomFileFormat(DoomReadOptions options)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public DoomReadOptions Options { get; }

    /// <summary>Doom is right handed and Z-up like Quake, so the rotation (x, y, z) -> (x, z, -y) is used together with the unit scale.</summary>
    public SpaceTransform FormatToGltfTransform => new SpaceTransform(SpaceTransform.X_ZY, Options.Scale);

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    /// <summary>Reads every map of the WAD into one container, one scene per map. False when the file is not a Doom WAD or has no readable map.</summary>
    public bool TryRead(IFileSystemEntry entry, out FileContainer content)
    {
        if (TryReadMaps(entry, out var maps))
        {
            content = maps[0].Content;
            return true;
        }
        content = new FileContainer();
        return false;
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content) => false;

    /// <summary>Reads every map of the WAD, with what a game needs besides the geometry (things, sectors, lines). All maps share <see cref="DoomMap.Content"/>.</summary>
    public bool TryReadMaps(IFileSystemEntry entry, out IReadOnlyList<DoomMap> maps)
        => Load(entry, null, out maps);

    /// <summary>Reads one map of the WAD. The container of the map holds just that map.</summary>
    public bool TryReadMap(IFileSystemEntry entry, string mapName, out DoomMap map)
    {
        map = null!;
        if (!Load(entry, mapName, out var maps)) return false;
        map = maps[0];
        return true;
    }

    private bool Load(IFileSystemEntry entry, string? onlyMap, out IReadOnlyList<DoomMap> maps)
    {
        maps = Array.Empty<DoomMap>();

        DoomWad wad;
        string? location;
        IReadOnlyList<string> names;
        if (entry is ArchiveFileSystemEntry { Archive: DoomWadArchive archive })
        {
            // "DOOM2.WAD\maps\MAP01.wad": the map of an opened WAD.
            if (archive.GetEntry(((ArchiveFileSystemEntry)entry).FullName) == null) return false;
            wad = archive.Wad;
            location = archive.Name;
            names = new[] { System.IO.Path.GetFileNameWithoutExtension(entry.Name).ToUpperInvariant() };
        }
        else
        {
            if (!DoomWad.TryOpen(entry, out wad)) return false;
            location = entry is FileSystemEntry file ? file.FullName : entry is ArchiveFileSystemEntry inArchive ? inArchive.Archive.Name : null;
            names = wad.MapNames;
        }
        if (onlyMap != null) names = new[] { onlyMap.ToUpperInvariant() };
        if (names.Count == 0) return false;

        var resources = BuildResources(wad, location, names);
        var cache = new DoomTextureCache(resources);
        var content = new FileContainer { FileToGltfTransform = FormatToGltfTransform };
        var result = new List<DoomMap>();
        foreach (var name in names)
        {
            if (!DoomMapData.TryParse(wad, name, out var data, out var error))
            {
                System.Diagnostics.Debug.WriteLine($"Doom: {error}");
                if (onlyMap != null || entry is ArchiveFileSystemEntry) return false;
                continue;
            }
            var builder = new DoomSceneBuilder(data, name, resources, cache, Options, content);
            result.Add(builder.Build(FormatToGltfTransform));
        }
        if (result.Count == 0) return false;

        foreach (var material in cache.Materials)
        {
            content.Add(material);
            foreach (var texture in material.TextureParams.Values)
                content.Add(texture);
        }
        maps = result;
        return true;
    }

    /// <summary>An IWAD is complete. A PWAD borrows the data of the IWAD it patches, which is looked for in the configured and the surrounding folders.</summary>
    private DoomResources BuildResources(DoomWad wad, string? location, IReadOnlyList<string> mapNames)
    {
        if (wad.IsIwad) return new DoomResources(new[] { wad });

        var wads = new List<DoomWad>();
        foreach (var path in Options.IwadPaths)
        {
            if (TryLoadFile(path, out var iwad)) wads.Add(iwad);
        }
        if (wads.Count == 0)
        {
            var isHexen = mapNames.Count > 0 && wad.GetMapLumps(mapNames[0])?.IsHexen == true;
            var isEpisode = mapNames.Count > 0 && mapNames[0].Length > 0 && mapNames[0][0] == 'E';
            var preferred = isHexen ? HexenIwads : isEpisode ? EpisodeIwads : DoomIwads;
            var directories = SearchDirectories(location);
            foreach (var iwadName in preferred)
            {
                var found = directories.Select(d => System.IO.Path.Combine(d, iwadName)).FirstOrDefault(System.IO.File.Exists);
                if (found != null && TryLoadFile(found, out var iwad))
                {
                    wads.Add(iwad);
                    break;
                }
            }
        }
        wads.Add(wad);
        return new DoomResources(wads);
    }

    private static bool TryLoadFile(string path, out DoomWad wad)
    {
        wad = null!;
        try
        {
            return System.IO.File.Exists(path) && DoomWad.TryLoad(System.IO.File.ReadAllBytes(path), System.IO.Path.GetFileName(path), out wad) && wad.IsIwad;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private List<string> SearchDirectories(string? location)
    {
        var directories = new List<string>(Options.GameDirectories);
        var env = Environment.GetEnvironmentVariable("MTT_DOOM_IWAD_DIRS");
        if (!string.IsNullOrEmpty(env))
            directories.AddRange(env.Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));

        var dir = string.IsNullOrEmpty(location) ? null : System.IO.Path.GetDirectoryName(location);
        for (int i = 0; i < 3 && !string.IsNullOrEmpty(dir); ++i)
        {
            directories.Add(dir!);
            dir = System.IO.Path.GetDirectoryName(dir);
        }
        return directories;
    }
}
