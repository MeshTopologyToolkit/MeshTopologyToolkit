using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class SliceMergeTests
{
    private static PolyMesh Box() => PrimitiveBuilder.Build(new BoxParams { Width = 2, Height = 2, Depth = 2 });

    private static PolyMesh Grid(int n) => PrimitiveBuilder.Build(new PlaneParams { Width = n, Depth = n, WidthSegs = n, DepthSegs = n });

    private static IReadOnlyDictionary<string, float> Plane(float space, Vector3 p, Vector3 n) => new Dictionary<string, float>
    {
        ["space"] = space, ["px"] = p.X, ["py"] = p.Y, ["pz"] = p.Z, ["nx"] = n.X, ["ny"] = n.Y, ["nz"] = n.Z,
    };

    private static EditOperation Slice => EditOperations.Find("slice")!;

    [Fact]
    public void WorldPlaneCutsABoxAtTheTypedHeight()
    {
        var box = Box();
        var r = Slice.RunFor(box, SubLevel.Vertex, SubSelection.Empty, Plane(0, new Vector3(0, 0.25f, 0), Vector3.UnitY), Matrix4x4.Identity);
        Assert.True(r.Success);
        // Four side faces are split: 8 new vertices on the cut.
        Assert.Equal(box.Positions.Count + 4, r.Mesh.Positions.Count);
        Assert.Equal(4, r.Mesh.Positions.Skip(box.Positions.Count).Count(p => Math.Abs(p.Y - 0.25f) < 1e-4f));
    }

    [Fact]
    public void WorldAndLocalPlanesGiveTheSameCutOnATransformedObject()
    {
        var box = Box();
        var toWorld = Matrix4x4.CreateRotationZ(0.5f) * Matrix4x4.CreateTranslation(3, 1, -2);
        var worldPoint = new Vector3(3, 1.4f, -2);
        var worldNormal = Vector3.TransformNormal(Vector3.UnitY, toWorld);
        var viaWorld = Slice.RunFor(box, SubLevel.Vertex, SubSelection.Empty, Plane(0, worldPoint, worldNormal), toWorld);
        Matrix4x4.Invert(toWorld, out var inverse);
        var localPoint = Vector3.Transform(worldPoint, inverse);
        var localNormal = Vector3.TransformNormal(worldNormal, Matrix4x4.Transpose(toWorld));
        var viaLocal = Slice.RunFor(box, SubLevel.Vertex, SubSelection.Empty, Plane(1, localPoint, localNormal), toWorld);
        Assert.True(viaWorld.Success && viaLocal.Success);
        Assert.Equal(viaLocal.Mesh.Positions.Count, viaWorld.Mesh.Positions.Count);
        for (int i = 0; i < viaLocal.Mesh.Positions.Count; ++i)
            Assert.True(Vector3.Distance(viaLocal.Mesh.Positions[i], viaWorld.Mesh.Positions[i]) < 1e-3f);
    }

    [Fact]
    public void TiltedPlaneCutsAndZeroNormalFails()
    {
        var tilted = Slice.RunFor(Box(), SubLevel.Vertex, SubSelection.Empty, Plane(0, Vector3.Zero, new Vector3(1, 1, 0)), Matrix4x4.Identity);
        Assert.True(tilted.Success);
        Assert.True(tilted.Mesh.Faces.Count > 6);
        var bad = Slice.RunFor(Box(), SubLevel.Vertex, SubSelection.Empty, Plane(0, Vector3.Zero, Vector3.Zero), Matrix4x4.Identity);
        Assert.False(bad.Success);
    }

    [Fact]
    public void SliceSeedPutsThePlaneAtTheWorldCenter()
    {
        var box = Box();
        var toWorld = Matrix4x4.CreateTranslation(5, 0, 0);
        var seed = Slice.Seed!(box, SubLevel.Vertex, SubSelection.Empty, toWorld);
        Assert.Equal(5f, seed["px"], 3);
        Assert.Equal(1f, seed["ny"], 3);
    }

    [Fact]
    public void MergeTwoAdjacentQuads()
    {
        var plane = Grid(2); // 2x2 quads
        var selection = SubSelection.Empty.WithFaces(new[] { 0, 1 });
        var r = MergePolygonsOps.Merge(plane, selection);
        Assert.True(r.Success);
        Assert.Equal(plane.Faces.Count - 1, r.Mesh.Faces.Count);
        Assert.Contains(r.Mesh.Faces, f => f.Count == 6);
        Assert.Equal(plane.Positions.Count, r.Mesh.Positions.Count); // boundary vertices stay
    }

    [Fact]
    public void MergeAWholeGridDropsTheInteriorVertex()
    {
        var plane = Grid(2);
        var r = MergePolygonsOps.Merge(plane, SubSelection.Empty.WithFaces(Enumerable.Range(0, plane.Faces.Count)));
        Assert.True(r.Success);
        Assert.Single(r.Mesh.Faces);
        Assert.Equal(8, r.Mesh.Faces[0].Count);
        Assert.Equal(8, r.Mesh.Positions.Count);
        Assert.Single(r.Selection.Faces);
    }

    [Fact]
    public void MergeNeedsAdjacentPolygonsAndSkipsRingsWithAHole()
    {
        var grid = Grid(3);
        // Two opposite corners do not touch along an edge.
        var apart = MergePolygonsOps.Merge(grid, SubSelection.Empty.WithFaces(new[] { 0, grid.Faces.Count - 1 }));
        Assert.False(apart.Success);
        // The ring around the middle polygon has a hole.
        int middle = Enumerable.Range(0, grid.Faces.Count).First(f => grid.Faces[f].Vertices.Select(v => grid.Positions[v]).Aggregate(Vector3.Zero, (a, p) => a + p) / 4 is var c && Math.Abs(c.X) < 1e-4f && Math.Abs(c.Z) < 1e-4f);
        var ring = MergePolygonsOps.Merge(grid, SubSelection.Empty.WithFaces(Enumerable.Range(0, grid.Faces.Count).Where(f => f != middle)));
        Assert.False(ring.Success);
        Assert.False(MergePolygonsOps.Merge(grid, SubSelection.Empty.WithFaces(new[] { 0 })).Success);
    }

    [Fact]
    public void MergeKeepsMaterialOfTheFirstPolygon()
    {
        var plane = Grid(2);
        var faces = plane.Faces.ToList();
        faces[0] = faces[0].WithMaterial(3);
        var mesh = new PolyMesh(plane.Positions, faces);
        var r = MergePolygonsOps.Merge(mesh, SubSelection.Empty.WithFaces(new[] { 0, 1 }));
        Assert.True(r.Success);
        Assert.Equal(3, r.Mesh.Faces.First(f => f.Count == 6).MaterialId);
    }
}
