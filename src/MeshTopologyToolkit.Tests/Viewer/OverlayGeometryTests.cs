using System.Numerics;
using MeshTopologyToolkit.Viewer.Camera;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Tests.Viewer;

public class OverlayGeometryTests
{
    private static readonly Vector4 Red = new(1, 0, 0, 1);

    [Fact]
    public void AnEmptyLayerHasNoVertices()
    {
        var geometry = OverlayGeometry.Build(new OverlayLayer());
        Assert.Equal(0, geometry.TriangleVertexCount);
        Assert.Equal(0, geometry.LineVertexCount);
    }

    [Fact]
    public void ATriangleIsThreeVerticesAndALineIsTwo()
    {
        var layer = new OverlayLayer();
        layer.Triangles.Add(new OverlayTriangle(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Red));
        layer.Lines.Add(new OverlayLine(Vector3.Zero, Vector3.One, Red));
        var geometry = OverlayGeometry.Build(layer);
        Assert.Equal(3, geometry.TriangleVertexCount);
        Assert.Equal(2, geometry.LineVertexCount);
        Assert.Equal(3 * OverlayGeometry.FloatsPerVertex, geometry.TriangleVertices.Length);
    }

    [Fact]
    public void APointIsASquareOfTwoTrianglesWithPixelOffsets()
    {
        var layer = new OverlayLayer();
        layer.Points.Add(new OverlayPoint(new Vector3(1, 2, 3), Red, 8f));
        var geometry = OverlayGeometry.Build(layer);
        Assert.Equal(6, geometry.TriangleVertexCount);

        var offsets = new HashSet<(float, float)>();
        for (int v = 0; v < 6; ++v)
        {
            int o = v * OverlayGeometry.FloatsPerVertex;
            Assert.Equal(1f, geometry.TriangleVertices[o]);
            Assert.Equal(2f, geometry.TriangleVertices[o + 1]);
            Assert.Equal(3f, geometry.TriangleVertices[o + 2]);
            offsets.Add((geometry.TriangleVertices[o + 7], geometry.TriangleVertices[o + 8]));
        }
        Assert.Equal(new HashSet<(float, float)> { (-4f, -4f), (4f, -4f), (4f, 4f), (-4f, 4f) }, offsets);
    }

    [Fact]
    public void TheColorIsCarriedPerVertex()
    {
        var layer = new OverlayLayer();
        layer.Lines.Add(new OverlayLine(Vector3.Zero, Vector3.One, new Vector4(0.1f, 0.2f, 0.3f, 0.4f)));
        var v = OverlayGeometry.Build(layer).LineVertices;
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f, 0.4f }, v[3..7]);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f, 0.4f }, v[(OverlayGeometry.FloatsPerVertex + 3)..(OverlayGeometry.FloatsPerVertex + 7)]);
    }

    [Fact]
    public void GizmoWithCustomAxesDrawsTheirLettersAndColors()
    {
        var green = new Vector4(0, 1, 0, 1);
        var axes = new[]
        {
            new GizmoAxis(Vector3.UnitX, 'X', Red),
            new GizmoAxis(-Vector3.UnitZ, 'Y', green),
            new GizmoAxis(Vector3.UnitY, 'Z', new Vector4(0, 0, 1, 1)),
        };
        var segments = AxisGizmo.Build(Matrix4x4.Identity, axes);
        // The second axis starts at the origin and ends one unit toward -Z... which is away from the camera: x/y are unchanged.
        Assert.Contains(segments, s => s.Color == green);
        Assert.Equal(AxisGizmo.Build(Matrix4x4.Identity).Count, segments.Count);
    }

    [Fact]
    public void DefaultGizmoIsUnchanged()
    {
        Assert.Equal(AxisGizmo.Build(Matrix4x4.Identity), AxisGizmo.Build(Matrix4x4.Identity, AxisGizmo.DefaultAxes));
    }
}

public class GridBuilderTests
{
    private static readonly Vector4 U = new(1, 0, 0, 1);
    private static readonly Vector4 V = new(0, 0, 1, 1);

    [Fact]
    public void LinesStayWithinTheCapEvenForAHugeArea()
    {
        var lines = GridBuilder.Build(GridPlane.XZ, Vector3.Zero, 100000f, 0.1f, 10, U, V);
        Assert.InRange(lines.Count, 1, 2 * (GridBuilder.MaxLinesPerDirection + 3));
    }

    [Fact]
    public void SpacingGrowsByPowersOfTen()
    {
        Assert.Equal(0.1f, GridBuilder.EffectiveSpacing(0.1f, 5f));
        Assert.Equal(1f, GridBuilder.EffectiveSpacing(0.1f, 50f), 5);
        Assert.Equal(10f, GridBuilder.EffectiveSpacing(0.1f, 500f), 4);
    }

    [Fact]
    public void TheOriginLinesGetTheAxisColors()
    {
        var lines = GridBuilder.Build(GridPlane.XZ, Vector3.Zero, 1f, 0.5f, 2, U, V);
        // The line along X (z = 0) uses the first axis color; the line along Z (x = 0) the second.
        Assert.Contains(lines, l => l.Color == U && l.From.Z == 0f && l.To.Z == 0f && l.From.X != l.To.X);
        Assert.Contains(lines, l => l.Color == V && l.From.X == 0f && l.To.X == 0f && l.From.Z != l.To.Z);
    }

    [Fact]
    public void EveryNthLineIsMajor()
    {
        var lines = GridBuilder.Build(GridPlane.XZ, Vector3.Zero, 2f, 1f, 2, U, V);
        var major = lines.Where(l => l.Color == GridBuilder.MajorColor && l.From.X == l.To.X).Select(l => l.From.X).OrderBy(x => x).ToList();
        Assert.Equal(new[] { -2f, 2f }, major);
        Assert.Contains(lines, l => l.Color == GridBuilder.MinorColor);
    }

    [Theory]
    [InlineData(GridPlane.XZ, 1)]
    [InlineData(GridPlane.XY, 2)]
    [InlineData(GridPlane.ZY, 0)]
    public void LinesLieInThePlane(GridPlane plane, int constantComponent)
    {
        foreach (var l in GridBuilder.Build(plane, new Vector3(0.3f, 0.3f, 0.3f), 3f, 0.5f, 10, U, V))
        {
            Assert.Equal(0f, constantComponent == 0 ? l.From.X : constantComponent == 1 ? l.From.Y : l.From.Z);
            Assert.Equal(0f, constantComponent == 0 ? l.To.X : constantComponent == 1 ? l.To.Y : l.To.Z);
        }
    }

    [Fact]
    public void TheGridCoversTheArea()
    {
        var lines = GridBuilder.Build(GridPlane.XZ, new Vector3(10, 0, 20), 3f, 1f, 10, U, V);
        float minX = lines.Min(l => Math.Min(l.From.X, l.To.X)), maxX = lines.Max(l => Math.Max(l.From.X, l.To.X));
        Assert.True(minX <= 7f && maxX >= 13f, $"{minX}..{maxX}");
    }

    [Fact]
    public void PlaneFacesTheCameraInNamedViews()
    {
        Assert.Equal(GridPlane.XZ, GridBuilder.PlaneForView(ViewPreset.Top));
        Assert.Equal(GridPlane.XZ, GridBuilder.PlaneForView(ViewPreset.Bottom));
        Assert.Equal(GridPlane.XY, GridBuilder.PlaneForView(ViewPreset.Front));
        Assert.Equal(GridPlane.XY, GridBuilder.PlaneForView(ViewPreset.Back));
        Assert.Equal(GridPlane.ZY, GridBuilder.PlaneForView(ViewPreset.Left));
        Assert.Equal(GridPlane.ZY, GridBuilder.PlaneForView(ViewPreset.Right));
        Assert.Equal(GridPlane.XZ, GridBuilder.PlaneForView(ViewPreset.Perspective));
        Assert.Equal(GridPlane.XZ, GridBuilder.PlaneForView(ViewPreset.User));
    }
}
