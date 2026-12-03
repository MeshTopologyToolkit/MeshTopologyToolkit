using MeshTopologyToolkit.Archives;
using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Scene plumbing shared by all BSP generations: world and brush-entity nodes, lightmap atlas pages
/// and PNG texture creation. Subclasses build the meshes and materials of a model.
/// </summary>
internal abstract class BspSceneBuilderBase
{
    protected readonly BspReadOptions _options;
    protected readonly SearchPathFileSystem _search;
    protected readonly string _mapName;
    protected readonly IFileSystemEntry _entry;
    protected readonly FileContainer _content = new FileContainer();
    protected readonly LightmapAtlas _atlas;
    private readonly Dictionary<string, byte[]> _atlasFiles = new Dictionary<string, byte[]>();
    private readonly List<Texture> _pageTextures = new List<Texture>();
    private readonly Dictionary<string, BspSurfaceFlags> _materialFlags = new Dictionary<string, BspSurfaceFlags>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, (IMesh mesh, List<Material> materials)?> _modelMeshes = new Dictionary<int, (IMesh, List<Material>)?>();
    private Texture? _missingTexture;

    protected BspSceneBuilderBase(BspReadOptions options, SearchPathFileSystem search, string mapName, IFileSystemEntry entry)
    {
        _options = options;
        _search = search;
        _mapName = mapName;
        _entry = entry;
        _atlas = new LightmapAtlas(Math.Max(64, options.LightmapPageSize));
    }

    /// <summary>The entity lump text.</summary>
    protected abstract string EntityText { get; }

    /// <summary>Number of models (model 0 is the world, "*N" entities refer to the others).</summary>
    protected abstract int ModelCount { get; }

    /// <summary>All materials created so far (they are added to the container when the build finishes).</summary>
    protected abstract IEnumerable<Material> Materials { get; }

    /// <summary>Called once before any model is built.</summary>
    protected virtual void Prepare()
    {
    }

    protected abstract (IMesh mesh, List<Material> materials)? BuildModelMesh(int modelIndex);

    /// <summary>The brush models for <see cref="BspMap.Models"/>. Generations that do not describe their models return none.</summary>
    protected virtual IReadOnlyList<BspModelInfo> GetModelInfos() => Array.Empty<BspModelInfo>();

    /// <summary>Lets a generation add nodes besides the world and the brush entities (Source: static props and model entities).</summary>
    protected virtual void AddExtraNodes(Scene scene, IReadOnlyList<BspEntity> entities)
    {
    }

    /// <summary>The static props for <see cref="BspMap.StaticProps"/>.</summary>
    protected virtual IReadOnlyList<BspStaticProp> GetStaticProps() => Array.Empty<BspStaticProp>();

    /// <summary>Records what a material is used for (flags of the same name are merged: one texture can have several materials).</summary>
    protected void AddMaterialFlags(string? materialName, BspSurfaceFlags flags)
    {
        if (string.IsNullOrEmpty(materialName) || flags == BspSurfaceFlags.None) return;
        _materialFlags.TryGetValue(materialName!, out var existing);
        _materialFlags[materialName!] = existing | flags;
    }

    protected string MeshName(int modelIndex) => modelIndex == 0 ? _mapName : $"{_mapName}_model{modelIndex}";

    public FileContainer Build()
    {
        Prepare();

        var scene = new Scene(_mapName);
        AddModelNode(scene, 0, "world", Vector3.Zero);

        var entities = BspEntity.Parse(EntityText);
        if (_options.IncludeBrushEntities)
        {
            foreach (var ent in entities)
            {
                if (ent.ModelIndex is not { } index || index <= 0 || index >= ModelCount) continue;
                var className = ent.ClassName;
                if (className.StartsWith("trigger", StringComparison.OrdinalIgnoreCase) && !_options.IncludeTriggers) continue;

                AddModelNode(scene, index, className + "_" + index, ent.Origin);
            }
        }

        AddExtraNodes(scene, entities);

        _content.Add(scene);
        FinishLightmapPages();

        var textureAnimations = FindTextureAnimations();
        var worldspawn = entities.FirstOrDefault(e => e.ClassName.Equals("worldspawn", StringComparison.OrdinalIgnoreCase));
        var sky = worldspawn?.GetString("sky") ?? worldspawn?.GetString("skyname");
        Map = new BspMap(_content, entities, GetModelInfos(), new Dictionary<string, BspSurfaceFlags>(_materialFlags), textureAnimations,
            string.IsNullOrWhiteSpace(sky) ? null : sky!.Trim(), Transform, GetStaticProps());
        return _content;
    }

    /// <summary>The map units to glTF transform that <see cref="BspMap.Transform"/> reports; set by the caller before <see cref="Build"/>.</summary>
    public SpaceTransform Transform { get; set; } = new SpaceTransform(SpaceTransform.X_ZY, 1f);

    /// <summary>The map data of the last <see cref="Build"/>.</summary>
    public BspMap Map { get; private set; } = null!;

    /// <summary>
    /// Groups the animated textures of the materials: "+0name".."+9name" are the frames, "+aname".."+jname" the alternate frames.
    /// Also marks every frame with <see cref="BspSurfaceFlags.Animated"/>.
    /// </summary>
    private IReadOnlyList<BspTextureAnimation> FindTextureAnimations()
    {
        var groups = new SortedDictionary<string, (SortedDictionary<int, string> frames, SortedDictionary<int, string> alternate)>(StringComparer.OrdinalIgnoreCase);
        foreach (var material in Materials)
        {
            var name = material.Name;
            if (name == null || name.Length < 3 || name[0] != '+') continue;
            var c = char.ToLowerInvariant(name[1]);
            var baseName = name.Substring(2);
            if (!groups.TryGetValue(baseName, out var group))
                groups[baseName] = group = (new SortedDictionary<int, string>(), new SortedDictionary<int, string>());
            if (c >= '0' && c <= '9') group.frames[c - '0'] = name;
            else if (c >= 'a' && c <= 'j') group.alternate[c - 'a'] = name;
            else continue;
            AddMaterialFlags(name, BspSurfaceFlags.Animated);
        }
        return groups.Select(g => new BspTextureAnimation(g.Key, g.Value.frames.Values.ToList(), g.Value.alternate.Values.ToList())).ToList();
    }

    private void AddModelNode(Scene scene, int modelIndex, string name, Vector3 origin)
    {
        var built = GetModelMesh(modelIndex);
        if (built == null) return;
        var node = new Node(name)
        {
            Mesh = new MeshReference(built.Value.mesh, built.Value.materials),
        };
        if (origin != Vector3.Zero)
            node.Transform = new TRSTransform(origin);
        scene.AddChild(node);
    }

    private (IMesh mesh, List<Material> materials)? GetModelMesh(int modelIndex)
    {
        if (_modelMeshes.TryGetValue(modelIndex, out var cached))
            return cached;

        (IMesh, List<Material>)? result = null;
        if (modelIndex < ModelCount)
            result = BuildModelMesh(modelIndex);
        _modelMeshes[modelIndex] = result;
        return result;
    }

    protected static Texture CreateTexture(string name, int w, int h, Color32[] pixels, TextureFilter filter)
    {
        var safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        return new Texture(safe + ".png", MiptexDecoder.EncodePng(w, h, pixels))
        {
            Filter = filter,
        };
    }

    protected Texture GetMissingTexture(TextureFilter filter)
        => _missingTexture ??= CreateTexture("missing", 16, 16, MiptexDecoder.CreateMissingTexture(16), filter);

    protected Texture GetPageTexture(int page)
    {
        while (_pageTextures.Count <= page)
        {
            // The file dictionary is filled when all lightmaps are packed (see FinishLightmapPages).
            var name = $"{_mapName}_lightmap{_pageTextures.Count}.png";
            _pageTextures.Add(new Texture { FileSystemEntry = new InMemoryFileSystemEntry(name, _atlasFiles) });
        }
        return _pageTextures[page];
    }

    private void FinishLightmapPages()
    {
        for (int i = 0; i < _atlas.PageCount; ++i)
        {
            var page = _atlas.GetPage(i);
            var pixels = new Color32[_atlas.Size * _atlas.Size];
            for (int p = 0; p < pixels.Length; ++p)
                pixels[p] = new Color32(page[p * 4], page[p * 4 + 1], page[p * 4 + 2], 255);
            _atlasFiles[$"{_mapName}_lightmap{i}.png"] = MiptexDecoder.EncodePng(_atlas.Size, _atlas.Size, pixels);
        }
        foreach (var material in Materials)
        {
            _content.Add(material);
            foreach (var texture in material.TextureParams.Values)
                _content.Add(texture);
        }
    }
}
