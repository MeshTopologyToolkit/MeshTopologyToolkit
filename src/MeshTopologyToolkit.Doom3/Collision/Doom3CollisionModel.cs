using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>A flat face of a collision model: a convex loop of points with its plane. Traces are tested against polygons.</summary>
public sealed class Doom3CollisionPolygon
{
    public Doom3CollisionPolygon(IReadOnlyList<Vector3> points, Vector4 plane, Vector3 boundsMin, Vector3 boundsMax, Doom3ContentFlags contents, string material)
    {
        Points = points;
        Plane = plane;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Contents = contents;
        Material = material;
    }

    /// <summary>The corners of the face in map units, in the order the edges are walked.</summary>
    public IReadOnlyList<Vector3> Points { get; }

    /// <summary>Normal (x, y, z) and distance (w): dot(normal, p) + w is zero on the plane and positive in front of it.</summary>
    public Vector4 Plane { get; }

    public Vector3 BoundsMin { get; }

    public Vector3 BoundsMax { get; }

    /// <summary>What is behind the face.</summary>
    public Doom3ContentFlags Contents { get; }

    /// <summary>Name of the material of the face, which also says its surface type (see <see cref="Doom3MaterialDecl.SurfaceFlags"/>). Empty when there is none.</summary>
    public string Material { get; }
}

/// <summary>A convex solid of a collision model, described by its bounding planes. Points are tested against brushes.</summary>
public sealed class Doom3CollisionBrush
{
    public Doom3CollisionBrush(IReadOnlyList<Vector4> planes, Vector3 boundsMin, Vector3 boundsMax, Doom3ContentFlags contents, string material, int primitiveNumber)
    {
        Planes = planes;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Contents = contents;
        Material = material;
        PrimitiveNumber = primitiveNumber;
    }

    /// <summary>The planes of the sides; the inside of the brush is behind all of them (dot(normal, p) + w is not positive).</summary>
    public IReadOnlyList<Vector4> Planes { get; }

    public Vector3 BoundsMin { get; }

    public Vector3 BoundsMax { get; }

    public Doom3ContentFlags Contents { get; }

    public string Material { get; }

    /// <summary>Index of the brush or patch in the map file entity it was made from.</summary>
    public int PrimitiveNumber { get; }

    /// <summary>True when the point is inside every plane.</summary>
    public bool Contains(Vector3 point)
    {
        foreach (var p in Planes)
        {
            if (p.X * point.X + p.Y * point.Y + p.Z * point.Z + p.W > 0) return false;
        }
        return true;
    }
}

/// <summary>
/// A node of the axial BSP tree that speeds up tests against a collision model. A node splits space with the plane (axis = distance) and lists the
/// polygons and brushes attached to it; a query tests the ones of every node it passes. A primitive that crosses a plane can be listed on several
/// nodes. A leaf has <see cref="Axis"/> = -1.
/// </summary>
public sealed class Doom3CollisionNode
{
    public Doom3CollisionNode(int axis, float distance, IReadOnlyList<int> polygons, IReadOnlyList<int> brushes, int frontChild, int backChild)
    {
        Axis = axis;
        Distance = distance;
        Polygons = polygons;
        Brushes = brushes;
        FrontChild = frontChild;
        BackChild = backChild;
    }

    /// <summary>0, 1 or 2 for the x, y or z axis; -1 for a leaf.</summary>
    public int Axis { get; }

    public float Distance { get; }

    /// <summary>Indices into <see cref="Doom3CollisionModel.Polygons"/>.</summary>
    public IReadOnlyList<int> Polygons { get; }

    /// <summary>Indices into <see cref="Doom3CollisionModel.Brushes"/>.</summary>
    public IReadOnlyList<int> Brushes { get; }

    /// <summary>Index of the node on the side where the coordinate is greater than the distance, -1 for a leaf.</summary>
    public int FrontChild { get; }

    /// <summary>Index of the node on the other side, -1 for a leaf.</summary>
    public int BackChild { get; }
}

/// <summary>
/// The shape of the physics of a map, or of an entity or model in it, in map units: the polygons that traces are tested against, the
/// convex brushes that points are tested against, and the axial BSP that organises them.
/// </summary>
public sealed class Doom3CollisionModel
{
    public Doom3CollisionModel(string name, Vector3 boundsMin, Vector3 boundsMax, Doom3ContentFlags contents, bool isConvex,
        IReadOnlyList<Doom3CollisionPolygon> polygons, IReadOnlyList<Doom3CollisionBrush> brushes, IReadOnlyList<Doom3CollisionNode> nodes)
    {
        Name = name;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
        Contents = contents;
        IsConvex = isConvex;
        Polygons = polygons;
        Brushes = brushes;
        Nodes = nodes;
    }

    /// <summary>"worldMap" for the world; the name of the entity for an entity model; the model file for a model.</summary>
    public string Name { get; }

    public Vector3 BoundsMin { get; }

    public Vector3 BoundsMax { get; }

    /// <summary>The contents of all the parts together.</summary>
    public Doom3ContentFlags Contents { get; }

    public bool IsConvex { get; }

    public IReadOnlyList<Doom3CollisionPolygon> Polygons { get; }

    public IReadOnlyList<Doom3CollisionBrush> Brushes { get; }

    /// <summary>The axial BSP tree; node 0 is the root. Empty when the model has none.</summary>
    public IReadOnlyList<Doom3CollisionNode> Nodes { get; }
}
