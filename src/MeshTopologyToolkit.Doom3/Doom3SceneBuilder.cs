using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Builds the scene of a map: one node per area ("_area0", "_area1", ...) with the world geometry of that area, then the models of the entities
/// under a node called "entities".
/// </summary>
internal sealed class Doom3SceneBuilder
{
    private readonly string _mapName;
    private readonly Doom3ProcData _proc;
    private readonly IReadOnlyList<Doom3Entity> _entities;
    private readonly Doom3MaterialResolver _materials;
    private readonly Doom3ModelLoader _models;
    private readonly Doom3ReadOptions _options;
    private readonly FileContainer _content;
    private readonly IReadOnlyDictionary<string, Doom3CollisionModel> _collision;
    private readonly IReadOnlyDictionary<string, Doom3CollisionModel> _modelCollision;
    private readonly Dictionary<string, (UnifiedIndexedMesh mesh, List<Material> materials)?> _meshCache = new Dictionary<string, (UnifiedIndexedMesh, List<Material>)?>(StringComparer.OrdinalIgnoreCase);

    public Doom3SceneBuilder(string mapName, Doom3ProcData proc, IReadOnlyList<Doom3Entity> entities, Doom3MaterialResolver materials,
        Doom3ModelLoader models, Doom3ReadOptions options, FileContainer content,
        IReadOnlyDictionary<string, Doom3CollisionModel> collision, IReadOnlyDictionary<string, Doom3CollisionModel> modelCollision)
    {
        _mapName = mapName;
        _proc = proc;
        _entities = entities;
        _materials = materials;
        _models = models;
        _options = options;
        _content = content;
        _collision = collision;
        _modelCollision = modelCollision;
    }

    public Doom3Map Build(SpaceTransform transform)
    {
        var scene = new Scene(_mapName);

        var areaCount = Math.Max(_proc.NumAreas, _proc.Models.Where(m => Doom3ProcData.IsAreaModel(m.Name)).Select(m => Doom3ProcData.AreaIndex(m.Name) + 1).DefaultIfEmpty(0).Max());
        var areaModels = new Dictionary<int, Doom3Model>();
        var brushModels = new Dictionary<string, Doom3Model>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in _proc.Models)
        {
            if (Doom3ProcData.IsAreaModel(model.Name)) areaModels[Doom3ProcData.AreaIndex(model.Name)] = model;
            else brushModels[model.Name] = model;
        }

        var worldMin = new Vector3(float.MaxValue);
        var worldMax = new Vector3(float.MinValue);
        var areaNodes = new Node?[areaCount];
        var areaMin = new Vector3[areaCount];
        var areaMax = new Vector3[areaCount];
        for (int i = 0; i < areaCount; ++i)
        {
            if (!areaModels.TryGetValue(i, out var model)) continue;
            var built = BuildMesh(_mapName + "_area" + i, model);
            if (built == null) continue;
            var node = new Node("_area" + i) { Mesh = new MeshReference(built.Value.mesh, built.Value.materials.ToArray()) };
            scene.AddChild(node);
            areaNodes[i] = node;
            areaMin[i] = built.Value.min;
            areaMax[i] = built.Value.max;
            worldMin = Vector3.Min(worldMin, built.Value.min);
            worldMax = Vector3.Max(worldMax, built.Value.max);
        }
        foreach (var portal in _proc.Portals)
        {
            worldMin = Vector3.Min(worldMin, portal.BoundsMin);
            worldMax = Vector3.Max(worldMax, portal.BoundsMax);
        }

        // The rooms are the cells of the node tree; the map extent (a little larger than the geometry) closes the cells that are open to the outside.
        var cells = worldMin.X <= worldMax.X
            ? Doom3AreaVolumes.Build(_proc.Nodes, areaCount, worldMin - new Vector3(16), worldMax + new Vector3(16))
            : Doom3AreaVolumes.Build(Array.Empty<Doom3AreaNode>(), areaCount, Vector3.Zero, Vector3.Zero);
        var areas = new List<Doom3Area>();
        for (int i = 0; i < areaCount; ++i)
            areas.Add(new Doom3Area(i, areaNodes[i], areaMin[i], areaMax[i], cells[i]));

        if (_options.IncludeEntityModels) AddEntityModels(scene, brushModels);
        if (_options.IncludeCollisionGeometry && _collision.Count + _modelCollision.Count > 0) AddCollisionGeometry(scene);

        _content.Add(scene);
        foreach (var material in _materials.Materials)
        {
            _content.Add(material);
            foreach (var texture in material.TextureParams.Values)
                _content.Add(texture);
        }
        return new Doom3Map(_mapName, scene, _content, transform, _entities, areas, _proc.Portals, _proc.Nodes, _collision, _modelCollision);
    }

    private (UnifiedIndexedMesh mesh, List<Material> materials, Vector3 min, Vector3 max)? BuildMesh(string name, Doom3Model model)
    {
        var built = Doom3MeshBuilder.Build(name, model, _materials, _options.IncludeInvisibleSurfaces);
        if (built != null) _content.Add(built.Value.mesh);
        return built;
    }

    private void AddEntityModels(Scene scene, Dictionary<string, Doom3Model> brushModels)
    {
        var root = new Node("entities");
        var index = 0;
        foreach (var entity in _entities)
        {
            var className = entity.ClassName;
            var modelKey = entity.GetString("model");
            if (modelKey.Length == 0 || string.Equals(className, "worldspawn", StringComparison.OrdinalIgnoreCase)) continue;

            Doom3Model? model;
            if (Doom3ModelLoader.IsModelFile(modelKey))
            {
                if (modelKey.EndsWith("md5mesh", StringComparison.OrdinalIgnoreCase) || modelKey.EndsWith("md5mesh", StringComparison.OrdinalIgnoreCase)) continue;
                model = _models.Load(modelKey);
            }
            else if (!brushModels.TryGetValue(modelKey, out model))
            {
                continue;
            }
            if (model == null) continue;

            if (!_meshCache.TryGetValue(model.Name, out var cached))
            {
                var built = BuildMesh(_mapName + "_" + model.Name.Replace('/', '_'), model);
                cached = built == null ? null : (built.Value.mesh, built.Value.materials);
                _meshCache[model.Name] = cached;
            }
            if (cached == null) continue;

            var matrix = PlacementOf(entity);
            var name = entity.Name.Length > 0 ? entity.Name : className + "_" + index;
            root.AddChild(new Node(name)
            {
                Transform = new MatrixTransform(matrix),
                Mesh = new MeshReference(cached.Value.mesh, cached.Value.materials.ToArray()),
            });
            ++index;
        }
        if (root.Children.Count > 0) scene.AddChild(root);
    }

    /// <summary>Where the entity puts its model: its rotation and origin (row vector convention).</summary>
    private static Matrix4x4 PlacementOf(Doom3Entity entity)
    {
        var matrix = entity.GetRotation();
        var origin = entity.Origin;
        matrix.M41 = origin.X;
        matrix.M42 = origin.Y;
        matrix.M43 = origin.Z;
        return matrix;
    }

    /// <summary>Adds the polygons of the collision models, colored by contents, under a node called "collision".</summary>
    private void AddCollisionGeometry(Scene scene)
    {
        var kindMaterials = Doom3CollisionMeshBuilder.CreateMaterials();
        var meshes = new Dictionary<Doom3CollisionModel, (UnifiedIndexedMesh mesh, List<Material> materials)?>();
        var usedMaterials = new HashSet<Material>();
        var root = new Node("collision");

        (UnifiedIndexedMesh mesh, List<Material> materials)? MeshOf(string name, Doom3CollisionModel model)
        {
            if (meshes.TryGetValue(model, out var cached)) return cached;
            var built = Doom3CollisionMeshBuilder.Build(_mapName + "_collision_" + name.Replace('/', '_'), model, kindMaterials);
            if (built != null)
            {
                _content.Add(built.Value.mesh);
                foreach (var material in built.Value.materials) usedMaterials.Add(material);
            }
            meshes[model] = built;
            return built;
        }

        _collision.TryGetValue("worldMap", out var world);
        if (world != null && MeshOf("worldMap", world) is { } worldMesh)
            root.AddChild(new Node("worldMap") { Mesh = new MeshReference(worldMesh.mesh, worldMesh.materials.ToArray()) });

        foreach (var entity in _entities)
        {
            var key = entity.GetString("model");
            Doom3CollisionModel? model = null;
            if (key.Length > 0 && !_collision.TryGetValue(key, out model))
                _modelCollision.TryGetValue(key.Replace('\\', '/').TrimStart('/'), out model);
            if (model == null && entity.Name.Length > 0) _collision.TryGetValue(entity.Name, out model);
            if (model == null || ReferenceEquals(model, world)) continue;

            if (MeshOf(model.Name, model) is not { } entityMesh) continue;
            root.AddChild(new Node(entity.Name.Length > 0 ? entity.Name : entity.ClassName)
            {
                Transform = new MatrixTransform(PlacementOf(entity)),
                Mesh = new MeshReference(entityMesh.mesh, entityMesh.materials.ToArray()),
            });
        }

        if (root.Children.Count == 0) return;
        scene.AddChild(root);
        foreach (var material in usedMaterials) _content.Add(material);
    }
}
