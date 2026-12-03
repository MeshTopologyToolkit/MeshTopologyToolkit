using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>A room of a Doom 3 map. The world is cut into areas that are connected by <see cref="Doom3Portal"/>s; the game draws only the areas it can see through them.</summary>
public sealed class Doom3Area
{
    internal Doom3Area(int index, Node? node, Vector3 boundsMin, Vector3 boundsMax, IReadOnlyList<Doom3AreaCell> cells)
    {
        Index = index;
        Name = "_area" + index;
        Node = node;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Cells = cells;
        if (cells.Count > 0)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var cell in cells)
            {
                min = Vector3.Min(min, cell.BoundsMin);
                max = Vector3.Max(max, cell.BoundsMax);
            }
            VolumeMin = min;
            VolumeMax = max;
        }
    }

    public int Index { get; }

    /// <summary>Name of the area model, "_area" followed by the index.</summary>
    public string Name { get; }

    /// <summary>The scene node with the geometry of the area; null when the area has no visible surfaces.</summary>
    public Node? Node { get; }

    /// <summary>Bounds of the visible geometry in map units (zero when the area has no geometry). See <see cref="VolumeMin"/> for the bounds of the room itself.</summary>
    public Vector3 BoundsMin { get; }

    public Vector3 BoundsMax { get; }

    /// <summary>
    /// The space of the room: the convex cells of the node tree that belong to this area. Doom 3 stores no room mesh; the walls of a room are
    /// the planes that separate its cells from solid space and from other areas. Empty when the map has no node tree.
    /// </summary>
    public IReadOnlyList<Doom3AreaCell> Cells { get; }

    /// <summary>The box around all the cells of the area (zero when there are none), tighter than <see cref="BoundsMin"/> for rooms with sparse geometry.</summary>
    public Vector3 VolumeMin { get; }

    public Vector3 VolumeMax { get; }

    /// <summary>True when the point (map units) is in the space of this area.</summary>
    public bool Contains(Vector3 point)
    {
        foreach (var cell in Cells)
        {
            if (cell.Contains(point)) return true;
        }
        return false;
    }
}

/// <summary>A Doom 3 map: the scene with the areas and the entity models, plus the entities, the areas and the portals between them.</summary>
public sealed class Doom3Map
{
    private readonly List<Doom3Portal> _portals;
    private readonly List<Doom3AreaNode> _nodes;
    private readonly IReadOnlyDictionary<string, Doom3CollisionModel> _collisionModels;
    private readonly IReadOnlyDictionary<string, Doom3CollisionModel> _modelCollision;

    internal Doom3Map(string name, Scene scene, FileContainer content, SpaceTransform transform, IReadOnlyList<Doom3Entity> entities,
        IReadOnlyList<Doom3Area> areas, List<Doom3Portal> portals, List<Doom3AreaNode> nodes,
        IReadOnlyDictionary<string, Doom3CollisionModel> collisionModels, IReadOnlyDictionary<string, Doom3CollisionModel> modelCollision)
    {
        Name = name;
        Scene = scene;
        Content = content;
        Transform = transform;
        Entities = entities;
        Areas = areas;
        _portals = portals;
        _nodes = nodes;
        _collisionModels = collisionModels;
        _modelCollision = modelCollision;
    }

    public string Name { get; }

    public Scene Scene { get; }

    public FileContainer Content { get; }

    /// <summary>Converts map units (Z-up inches) to glTF space.</summary>
    public SpaceTransform Transform { get; }

    /// <summary>The entities of the ".map" file; empty when the map file was not found.</summary>
    public IReadOnlyList<Doom3Entity> Entities { get; }

    public IReadOnlyList<Doom3Area> Areas { get; }

    /// <summary>The openings between areas. Doors close them at run time; here they are all listed.</summary>
    public IReadOnlyList<Doom3Portal> Portals => _portals;

    /// <summary>The tree that tells the area of a point, see <see cref="FindArea"/>.</summary>
    public IReadOnlyList<Doom3AreaNode> AreaNodes => _nodes;

    /// <summary>
    /// The collision models of the map by name: "worldMap" for the world and the name of the entity for each entity that has brushes (doors, triggers, clip volumes).
    /// Empty when the map has no collision file or <see cref="Doom3ReadOptions.ReadCollision"/> is off. Coordinates are in map units; brush entities are relative to their origin.
    /// </summary>
    public IReadOnlyDictionary<string, Doom3CollisionModel> CollisionModels => _collisionModels;

    /// <summary>The collision of the static world (brushes, clip volumes and the collision of placed models that were merged into it), null when there is none.</summary>
    public Doom3CollisionModel? WorldCollision => _collisionModels.TryGetValue("worldMap", out var world) ? world : null;

    /// <summary>The collision models of the model files that entities place ("models/mapobjects/boxes/metalbox1.lwo"), by the name of the model file.</summary>
    public IReadOnlyDictionary<string, Doom3CollisionModel> ModelCollisionModels => _modelCollision;

    /// <summary>
    /// The collision model of an entity: the model of its brushes (named by its "model" key or else its name), otherwise the collision of the model file it places.
    /// Null when the entity has none.
    /// </summary>
    public Doom3CollisionModel? GetCollisionModel(Doom3Entity entity)
    {
        var model = entity.GetString("model");
        if (model.Length > 0)
        {
            if (_collisionModels.TryGetValue(model, out var byModel)) return byModel;
            if (_modelCollision.TryGetValue(model.Replace('\\', '/').TrimStart('/'), out var byFile)) return byFile;
        }
        return entity.Name.Length > 0 && _collisionModels.TryGetValue(entity.Name, out var byName) ? byName : null;
    }

    /// <summary>
    /// The portal that a door or other moving part closes: the one whose bounds overlap the given box the most (map units); -1 when none touches it.
    /// Returns an index into <see cref="Portals"/>.
    /// </summary>
    public int FindPortal(Vector3 boundsMin, Vector3 boundsMax)
    {
        var best = -1;
        var bestVolume = -1f;
        for (int i = 0; i < _portals.Count; ++i)
        {
            var portal = _portals[i];
            var min = Vector3.Max(portal.BoundsMin, boundsMin);
            var max = Vector3.Min(portal.BoundsMax, boundsMax);
            if (min.X > max.X || min.Y > max.Y || min.Z > max.Z) continue;
            // A portal is flat, so one extent is zero: measure with a thickness of one unit.
            var size = max - min + Vector3.One;
            var volume = size.X * size.Y * size.Z;
            if (volume > bestVolume)
            {
                bestVolume = volume;
                best = i;
            }
        }
        return best;
    }

    /// <summary>The portals that lead out of or into an area.</summary>
    public IEnumerable<Doom3Portal> GetPortals(int area)
        => _portals.Where(p => p.PositiveArea == area || p.NegativeArea == area);

    /// <summary>The areas that can be reached from <paramref name="area"/> through one portal.</summary>
    public IEnumerable<int> GetNeighbours(int area)
        => _portals.Where(p => p.PositiveArea == area || p.NegativeArea == area)
                   .Select(p => p.PositiveArea == area ? p.NegativeArea : p.PositiveArea)
                   .Distinct();

    /// <summary>The index of the area that holds a point (map units), or -1 when the point is in solid space or the map has no area tree.</summary>
    public int FindArea(Vector3 point)
    {
        if (_nodes.Count == 0) return -1;
        var node = 0;
        for (int steps = 0; steps <= _nodes.Count; ++steps)
        {
            var n = _nodes[node];
            var distance = n.Plane.X * point.X + n.Plane.Y * point.Y + n.Plane.Z * point.Z + n.Plane.W;
            var child = distance > 0 ? n.PositiveChild : n.NegativeChild;
            if (child > 0 && child < _nodes.Count) node = child;
            else if (child < 0) return -1 - child;
            else return -1;
        }
        return -1;
    }
}
