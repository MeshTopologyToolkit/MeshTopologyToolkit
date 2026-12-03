using System.Numerics;

namespace MeshTopologyToolkit.Lwo;

/// <summary>A polygon of a LightWave object: the indices of its points in the order they are listed in the file, and the index of its surface tag.</summary>
public sealed class LwoPolygon
{
    public LwoPolygon(int[] points, int surfaceTag)
    {
        Points = points;
        SurfaceTag = surfaceTag;
    }

    /// <summary>Indices into <see cref="LwoObject.Points"/>.</summary>
    public int[] Points { get; }

    /// <summary>Index into <see cref="LwoObject.Tags"/> of the surface this polygon uses, or -1 when it has none.</summary>
    public int SurfaceTag { get; set; }
}

/// <summary>The properties of a named surface (material) of a LightWave object.</summary>
public sealed class LwoSurface
{
    public LwoSurface(string name)
    {
        Name = name;
    }

    public string Name { get; }

    /// <summary>Base color, red/green/blue in 0..1 (LightWave's default grey when the surface does not set one).</summary>
    public Vector3 Color { get; set; } = new Vector3(0.78431f);

    /// <summary>Smoothing angle in radians; 0 means flat shading.</summary>
    public float SmoothingAngle { get; set; }
}

/// <summary>
/// The content of a LightWave 2 object file (.lwo): points, polygons with surface tags, surfaces and UV maps.
/// Coordinates are those of the file: left-handed, Y up. A polygon faces the side from which its points run clockwise.
/// </summary>
public sealed class LwoObject
{
    private readonly Dictionary<int, Vector2> _uvByPoint = new Dictionary<int, Vector2>();
    private readonly Dictionary<(int polygon, int point), Vector2> _uvByCorner = new Dictionary<(int, int), Vector2>();

    /// <summary>Surface names, referenced by <see cref="LwoPolygon.SurfaceTag"/>.</summary>
    public List<string> Tags { get; } = new List<string>();

    public List<Vector3> Points { get; } = new List<Vector3>();

    public List<LwoPolygon> Polygons { get; } = new List<LwoPolygon>();

    /// <summary>Surface properties by name. A tag without an entry here has the default properties.</summary>
    public Dictionary<string, LwoSurface> Surfaces { get; } = new Dictionary<string, LwoSurface>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Sets the UV of a point shared by all polygons (a continuous UV map, VMAP).</summary>
    public void SetPointUv(int point, Vector2 uv) => _uvByPoint[point] = uv;

    /// <summary>Sets the UV of a point in one polygon (a discontinuous UV map, VMAD).</summary>
    public void SetCornerUv(int polygon, int point, Vector2 uv) => _uvByCorner[(polygon, point)] = uv;

    /// <summary>The UV of a corner as stored in the file (V points up). A discontinuous value wins over a continuous one.</summary>
    public bool TryGetUv(int polygon, int point, out Vector2 uv)
        => _uvByCorner.TryGetValue((polygon, point), out uv) || _uvByPoint.TryGetValue(point, out uv);

    /// <summary>The surface of a tag index, or null for -1 or a tag that is out of range.</summary>
    public LwoSurface? GetSurface(int tag)
    {
        if (tag < 0 || tag >= Tags.Count) return null;
        return Surfaces.TryGetValue(Tags[tag], out var surface) ? surface : null;
    }
}
