using System.Numerics;
using MeshTopologyToolkit.Rigging.Fitting;
using MeshTopologyToolkit.Rigging.Skinning;

namespace MeshTopologyToolkit.Tests.Rigging.Fitting;

public class MeshSlicerTests
{
    private static MeshSlicer Slicer(params IMesh[] meshes)
    {
        var positions = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var mesh in meshes)
        {
            var geometry = SkinGeometry.FromMesh(mesh, Matrix4x4.Identity);
            int offset = positions.Count;
            positions.AddRange(geometry.Positions);
            triangles.AddRange(geometry.TriangleIndices.Select(_ => _ + offset));
        }
        return new MeshSlicer(positions.ToArray(), triangles.ToArray());
    }

    private static IMesh Box(Vector3 center, Vector3 size)
        => Shapes.BuildBox(new ShapeGenerationOptions(Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(center), MeshAttributeMask.All, false));

    [Fact]
    public void BoxCutIsOneRegionWithItsOutline()
    {
        var regions = Slicer(Box(Vector3.Zero, new Vector3(2f, 1f, 4f))).SliceHorizontal(0.1f);

        var region = Assert.Single(regions);
        Assert.Equal(12f, region.Perimeter, 3);
        Assert.Equal(-1f, region.Min.X, 3);
        Assert.Equal(1f, region.Max.X, 3);
        Assert.Equal(-2f, region.Min.Z, 3);
        Assert.Equal(2f, region.Max.Z, 3);
        Assert.Equal(0f, region.Centroid.X, 3);
        Assert.Equal(0f, region.Centroid.Z, 3);
        Assert.Equal(0.1f, region.Centroid.Y, 3);
    }

    [Fact]
    public void PlaneOutsideTheMeshGivesNothing()
    {
        Assert.Empty(Slicer(Box(Vector3.Zero, Vector3.One)).SliceHorizontal(2f));
    }

    [Fact]
    public void SeparateBoxesAreSeparateRegions()
    {
        var regions = Slicer(Box(new Vector3(-2f, 0f, 0f), Vector3.One), Box(new Vector3(2f, 0f, 0f), Vector3.One)).SliceHorizontal(0f);

        Assert.Equal(2, regions.Count);
        Assert.Equal(new[] { -2f, 2f }, regions.Select(_ => _.Centroid.X).OrderBy(_ => _).ToArray());
    }

    [Fact]
    public void OverlappingShellsAreOneRegion()
    {
        // A hair shell over a head, an arm that starts inside the torso: pieces that overlap in the plane are one region.
        var regions = Slicer(Box(Vector3.Zero, new Vector3(2f, 1f, 2f)), Box(new Vector3(1.2f, 0f, 0f), new Vector3(2f, 1f, 0.5f))).SliceHorizontal(0f);

        Assert.Single(regions);
    }

    [Fact]
    public void BoxInsideABoxIsOneRegion()
    {
        var regions = Slicer(Box(Vector3.Zero, new Vector3(4f, 4f, 4f)), Box(Vector3.Zero, Vector3.One)).SliceHorizontal(0f);

        Assert.Single(regions);
    }

    [Fact]
    public void BoxesWithAGapStayApartAndBoxesThatShareVerticesAreJoined()
    {
        var apart = Slicer(Box(new Vector3(-0.51f, 0f, 0f), Vector3.One), Box(new Vector3(0.51f, 0f, 0f), Vector3.One)).SliceHorizontal(0.1f);
        // Their sides share corners, which are welded: one piece, like the parts of a mesh that are joined at their vertices.
        var joined = Slicer(Box(new Vector3(-0.5f, 0f, 0f), Vector3.One), Box(new Vector3(0.5f, 0f, 0f), Vector3.One)).SliceHorizontal(0.1f);

        Assert.Equal(2, apart.Count);
        Assert.Single(joined);
    }

    [Fact]
    public void TorusCutAlongItsAxisIsTwoRegionsAndAcrossItIsOne()
    {
        var torus = Shapes.BuildTorus(24, 12, 0.8f);
        var slicer = Slicer(torus);

        // The axis is Y. A plane through the axis cuts two tubes; the middle plane across the axis cuts a ring (two outlines, one inside the other).
        Assert.Equal(2, slicer.Slice(Vector3.Zero, Vector3.UnitZ).Count);
        var ring = Assert.Single(slicer.SliceHorizontal(0.01f));
        Assert.True(ring.Perimeter > 0f);
    }

    [Fact]
    public void ObliquePlaneCutsAThinTilt()
    {
        // A plane tilted 45 degrees through a unit box cuts a region whose outline is longer than the horizontal cut's.
        var slicer = Slicer(Box(Vector3.Zero, Vector3.One));
        var straight = Assert.Single(slicer.Slice(Vector3.Zero, Vector3.UnitY));
        var tilted = Assert.Single(slicer.Slice(Vector3.Zero, new Vector3(0f, 1f, 1f)));

        Assert.Equal(4f, straight.Perimeter, 3);
        Assert.True(tilted.Perimeter > straight.Perimeter);
    }

    [Fact]
    public void WeldsVerticesSplitAtSeams()
    {
        // Two triangles of a quad that do not share vertices (as when normals or UVs differ) still make one outline.
        var positions = new[]
        {
            new Vector3(0, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0),
            new Vector3(1, 1, 0), new Vector3(0, -1, 0), new Vector3(0, -1, 1),
            new Vector3(0, -1, 1), new Vector3(1, 1, 1), new Vector3(1, 1, 0),
        };
        var slicer = new MeshSlicer(positions, Enumerable.Range(0, positions.Length).ToArray());

        Assert.True(slicer.Positions.Count < positions.Length);
        Assert.Single(slicer.SliceHorizontal(0f));
    }
}
