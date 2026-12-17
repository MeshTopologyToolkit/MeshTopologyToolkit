using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>A square marker of a fixed size on screen, e.g. a vertex tick.</summary>
public readonly record struct OverlayPoint(Vector3 Position, Vector4 Color, float SizePixels = 6f);

/// <summary>A filled world space triangle, e.g. a selected polygon.</summary>
public readonly record struct OverlayTriangle(Vector3 A, Vector3 B, Vector3 C, Vector4 Color);

/// <summary>
/// Lines, points and triangles drawn over the scene with alpha blending. Create one layer per look (for example selected faces,
/// vertex ticks, a grid) and assign them to the viewport; replace a layer to change it.
/// </summary>
public sealed class OverlayLayer
{
    public List<OverlayLine> Lines { get; } = new();

    public List<OverlayPoint> Points { get; } = new();

    public List<OverlayTriangle> Triangles { get; } = new();

    /// <summary>When true the layer is hidden by the scene; otherwise it is always visible.</summary>
    public bool DepthTest { get; set; }

    /// <summary>Pulls a depth tested layer toward the camera by this fraction of the depth range, so it wins over coplanar scene surfaces.</summary>
    public float DepthBias { get; set; }

    /// <summary>Raise after changing the contents of a layer that was already drawn, so the cached geometry is rebuilt (new layers need nothing).</summary>
    public int Version { get; set; }

    internal OverlayGeometry? CachedGeometry { get; set; }

    internal (int Version, int Lines, int Points, int Triangles) CachedKey { get; set; }

    public bool IsEmpty => Lines.Count == 0 && Points.Count == 0 && Triangles.Count == 0;
}

/// <summary>Vertex data of a layer, interleaved as position (3), color (4), pixel offset (2).</summary>
public sealed class OverlayGeometry
{
    public const int FloatsPerVertex = 9;

    /// <summary>Three vertices per triangle; every point is two triangles.</summary>
    public float[] TriangleVertices { get; private set; } = Array.Empty<float>();

    /// <summary>Two vertices per line.</summary>
    public float[] LineVertices { get; private set; } = Array.Empty<float>();

    public int TriangleVertexCount => TriangleVertices.Length / FloatsPerVertex;

    public int LineVertexCount => LineVertices.Length / FloatsPerVertex;

    /// <summary>The geometry of the layer, rebuilt only when the layer changed since the last call.</summary>
    public static OverlayGeometry BuildCached(OverlayLayer layer)
    {
        var key = (layer.Version, layer.Lines.Count, layer.Points.Count, layer.Triangles.Count);
        if (layer.CachedGeometry == null || layer.CachedKey != key)
        {
            layer.CachedGeometry = Build(layer);
            layer.CachedKey = key;
        }
        return layer.CachedGeometry;
    }

    public static OverlayGeometry Build(OverlayLayer layer)
    {
        var triangles = new List<float>((layer.Triangles.Count * 3 + layer.Points.Count * 6) * FloatsPerVertex);
        foreach (var t in layer.Triangles)
        {
            Add(triangles, t.A, t.Color, 0, 0);
            Add(triangles, t.B, t.Color, 0, 0);
            Add(triangles, t.C, t.Color, 0, 0);
        }
        foreach (var p in layer.Points)
        {
            float h = p.SizePixels * 0.5f;
            Add(triangles, p.Position, p.Color, -h, -h);
            Add(triangles, p.Position, p.Color, h, -h);
            Add(triangles, p.Position, p.Color, h, h);
            Add(triangles, p.Position, p.Color, -h, -h);
            Add(triangles, p.Position, p.Color, h, h);
            Add(triangles, p.Position, p.Color, -h, h);
        }

        var lines = new List<float>(layer.Lines.Count * 2 * FloatsPerVertex);
        foreach (var l in layer.Lines)
        {
            Add(lines, l.From, l.Color, 0, 0);
            Add(lines, l.To, l.Color, 0, 0);
        }
        return new OverlayGeometry { TriangleVertices = triangles.ToArray(), LineVertices = lines.ToArray() };
    }

    private static void Add(List<float> list, Vector3 position, Vector4 color, float offsetX, float offsetY)
    {
        list.Add(position.X); list.Add(position.Y); list.Add(position.Z);
        list.Add(color.X); list.Add(color.Y); list.Add(color.Z); list.Add(color.W);
        list.Add(offsetX); list.Add(offsetY);
    }
}
