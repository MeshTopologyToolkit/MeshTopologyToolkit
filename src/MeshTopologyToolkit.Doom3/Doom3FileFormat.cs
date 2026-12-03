using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Reader for Doom 3 and Doom 3 BFG Edition maps and models. A map is read from its proc file (".proc", or ".bproc" in the BFG Edition) or from the ".map" file next to it:
/// the world becomes one node per area, the models of the entities are placed, and the areas and the portals between them are returned in the <see cref="Doom3Map"/>.
/// Single models (".lwo", ".ase", ".md5mesh" and the BFG Edition's ".blwo", ".base", ".bmd5mesh") are read too; a skinned mesh is read in its bind pose.
/// A ".lwo" or ".ase" file is only taken when it lies in a Doom 3 game (an archive or a folder with game files); elsewhere the generic readers of the
/// Lwo and Ase libraries are the ones to use.
/// Geometry is in map units (Z-up, one unit is an inch); <see cref="FileContainer.FileToGltfTransform"/> converts it to Y-up metres.
/// Materials, textures and shared models are found in the game folder ("base": ".pk4" archives or ".resources" containers) around the file, see <see cref="Doom3ReadOptions.SearchPath"/>.
/// </summary>
public class Doom3FileFormat : IFileFormat
{
    private static readonly SupportedExtension[] _extensions =
    {
        new SupportedExtension("Doom 3 map", ".proc"),
        new SupportedExtension("Doom 3 BFG map", ".bproc"),
        new SupportedExtension("Doom 3 map source", ".map"),
        new SupportedExtension("LightWave object", ".lwo"),
        new SupportedExtension("Doom 3 BFG LightWave object", ".blwo"),
        new SupportedExtension("3ds Max ASCII scene", ".ase"),
        new SupportedExtension("Doom 3 BFG ASE model", ".base"),
        new SupportedExtension("Doom 3 MD5 mesh", ".md5mesh"),
        new SupportedExtension("Doom 3 BFG MD5 mesh", ".bmd5mesh"),
    };

    public Doom3FileFormat() : this(new Doom3ReadOptions())
    {
    }

    public Doom3FileFormat(Doom3ReadOptions options)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public Doom3ReadOptions Options { get; }

    /// <summary>Doom 3 is right handed and Z-up like Quake, so the rotation (x, y, z) -> (x, z, -y) is used together with the unit scale.</summary>
    public SpaceTransform FormatToGltfTransform => new SpaceTransform(SpaceTransform.X_ZY, Options.Scale);

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    public bool TryRead(IFileSystemEntry entry, out FileContainer content)
    {
        content = new FileContainer();
        var extension = System.IO.Path.GetExtension(entry.Name).ToLowerInvariant();
        if (extension == ".proc" || extension == ".bproc" || extension == ".map")
        {
            if (!TryReadMap(entry, out var map)) return false;
            content = map.Content;
            return true;
        }
        return TryReadModel(entry, out content);
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content) => false;

    /// <summary>
    /// Reads a map from a ".proc", ".bproc" or ".map" file; the other file of the pair is looked for next to it or in the game archives.
    /// False when the file is not a readable Doom 3 map.
    /// </summary>
    public bool TryReadMap(IFileSystemEntry entry, out Doom3Map map)
    {
        map = null!;
        var ownedSearch = Options.SearchPath == null ? Doom3GameFileSystem.Build(entry, Options) : null;
        var search = Options.SearchPath ?? ownedSearch!;
        try
        {
            var extension = System.IO.Path.GetExtension(entry.Name).ToLowerInvariant();
            var mapName = System.IO.Path.GetFileNameWithoutExtension(entry.Name);

            IFileSystemEntry? procEntry = null;
            IFileSystemEntry? mapEntry = null;
            if (extension == ".proc" || extension == ".bproc")
            {
                procEntry = entry;
            }
            else if (extension == ".map")
            {
                mapEntry = entry;
                procEntry = FindProc(entry, search);
            }
            if (procEntry == null) return false;

            var bytes = ReadAll(procEntry);
            if (bytes == null) return false;
            var proc = Doom3ProcData.HasBinaryMagic(bytes) ? Doom3ProcData.ParseBinary(bytes) : Doom3ProcData.ParseText(System.Text.Encoding.GetEncoding(28591).GetString(bytes));

            if (mapEntry == null)
            {
                var mapPath = proc.MapName;
                if (mapPath != null) mapEntry = search.Find(mapPath);
                mapEntry ??= FindSibling(procEntry, mapName + ".map", search);
            }
            var entities = new List<Doom3Entity>();
            if (mapEntry != null)
            {
                var text = ReadAll(mapEntry);
                if (text != null)
                {
                    try
                    {
                        entities = Doom3Entity.ParseMap(System.Text.Encoding.GetEncoding(28591).GetString(text));
                    }
                    catch (InvalidDataException e)
                    {
                        System.Diagnostics.Debug.WriteLine($"Doom3: {mapEntry.Name}: {e.Message}");
                    }
                }
            }

            var resolver = new Doom3MaterialResolver(search);
            var models = new Doom3ModelLoader(search);
            var content = new FileContainer { FileToGltfTransform = FormatToGltfTransform };

            var collision = new Dictionary<string, Doom3CollisionModel>(StringComparer.OrdinalIgnoreCase);
            var modelCollision = new Dictionary<string, Doom3CollisionModel>(StringComparer.OrdinalIgnoreCase);
            if (Options.ReadCollision)
            {
                var loader = new Doom3CollisionLoader(search, material => resolver.Find(material)?.Contents ?? (Doom3ContentFlags.Solid | Doom3ContentFlags.Opaque));
                foreach (var pair in loader.LoadMap(mapName))
                    collision[pair.Key] = pair.Value;
                foreach (var entity in entities)
                {
                    var key = entity.GetString("model").Replace('\\', '/').TrimStart('/');
                    if (key.Length == 0 || modelCollision.ContainsKey(key) || !Doom3ModelLoader.IsModelFile(key)) continue;
                    var model = loader.LoadModel(key);
                    if (model != null) modelCollision[key] = model;
                }
            }

            var builder = new Doom3SceneBuilder(mapName, proc, entities, resolver, models, Options, content, collision, modelCollision);
            map = builder.Build(FormatToGltfTransform);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException || e is IOException || e is EndOfStreamException)
        {
            System.Diagnostics.Debug.WriteLine($"Doom3: {entry.Name}: {e.Message}");
            return false;
        }
        finally
        {
            ownedSearch?.Dispose();
        }
    }

    /// <summary>Reads a single model file (the container has one scene with the model).</summary>
    private bool TryReadModel(IFileSystemEntry entry, out FileContainer content)
    {
        content = new FileContainer();
        var foundGame = Options.SearchPath != null;
        var ownedSearch = Options.SearchPath == null ? Doom3GameFileSystem.Build(entry, Options, out foundGame) : null;
        var search = Options.SearchPath ?? ownedSearch!;
        try
        {
            var bytes = ReadAll(entry);
            if (bytes == null) return false;
            var extension = System.IO.Path.GetExtension(entry.Name).ToLowerInvariant();
            // LightWave and ASE files are common outside Doom 3; they belong to this reader only inside a game, where their materials resolve.
            if ((extension == ".lwo" || extension == ".ase") && !foundGame) return false;
            var name = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
            Doom3Model model;
            switch (extension)
            {
                case ".blwo":
                case ".base":
                    model = BinaryModelReader.Read(new BigReader(bytes), name);
                    break;
                case ".bmd5mesh":
                    model = Md5Reader.ReadBinary(bytes, name);
                    break;
                case ".lwo":
                    model = Doom3LwoModel.Read(bytes, name);
                    break;
                case ".ase":
                    model = Doom3AseModel.Read(bytes, name);
                    break;
                case ".md5mesh":
                    model = Md5Reader.ReadText(System.Text.Encoding.GetEncoding(28591).GetString(bytes), name);
                    break;
                default:
                    return false;
            }

            var resolver = new Doom3MaterialResolver(search);
            var result = new FileContainer { FileToGltfTransform = FormatToGltfTransform };
            var built = Doom3MeshBuilder.Build(name, model, resolver, Options.IncludeInvisibleSurfaces);
            if (built == null) return false;
            result.Add(built.Value.mesh);
            var scene = new Scene(name);
            scene.AddChild(new Node(name) { Mesh = new MeshReference(built.Value.mesh, built.Value.materials.ToArray()) });
            result.Add(scene);
            foreach (var material in resolver.Materials)
            {
                result.Add(material);
                foreach (var texture in material.TextureParams.Values)
                    result.Add(texture);
            }
            content = result;
            return true;
        }
        catch (Exception e) when (e is InvalidDataException || e is IOException || e is EndOfStreamException)
        {
            System.Diagnostics.Debug.WriteLine($"Doom3: {entry.Name}: {e.Message}");
            return false;
        }
        finally
        {
            ownedSearch?.Dispose();
        }
    }

    /// <summary>The proc file that belongs to a ".map" file: "maps/x.map" has "generated/maps/x.bproc" (BFG Edition) or "maps/x.proc" (Doom 3).</summary>
    private static IFileSystemEntry? FindProc(IFileSystemEntry mapEntry, SearchPathFileSystem search)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(mapEntry.Name);
        string? inner = mapEntry is ArchiveFileSystemEntry a ? a.FullName : null;
        var candidates = new List<string>();
        if (inner != null)
        {
            var stem = inner.Substring(0, inner.Length - System.IO.Path.GetExtension(inner).Length);
            candidates.Add("generated/" + stem + ".bproc");
            candidates.Add(stem + ".proc");
        }
        var sibling = mapEntry.GetNeigbourEntry(name + ".proc");
        if (sibling.Exists) return sibling;
        sibling = mapEntry.GetNeigbourEntry(name + ".bproc");
        if (sibling.Exists) return sibling;
        foreach (var candidate in candidates)
        {
            var found = search.Find(candidate);
            if (found != null) return found;
        }
        return search.Find("generated/maps/game/" + name + ".bproc") ?? search.Find("maps/game/" + name + ".proc") ?? search.Find("maps/" + name + ".proc");
    }

    private static IFileSystemEntry? FindSibling(IFileSystemEntry entry, string fileName, SearchPathFileSystem search)
    {
        var sibling = entry.GetNeigbourEntry(fileName);
        if (sibling.Exists) return sibling;
        return search.Find("maps/game/" + fileName) ?? search.Find("maps/" + fileName);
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
