using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class Phase8Tests
{
    private static PolyMesh Box(float w = 1, float h = 1, float d = 1) => PrimitiveBuilder.Build(new BoxParams { Width = w, Height = h, Depth = d });

    private static float Volume(PolyMesh m)
    {
        float v = 0;
        foreach (var f in m.Faces)
            for (int i = 1; i + 1 < f.Count; ++i)
                v += Vector3.Dot(m.Positions[f.Vertices[0]], Vector3.Cross(m.Positions[f.Vertices[i]], m.Positions[f.Vertices[i + 1]])) / 6f;
        return v;
    }

    private static readonly Matrix4x4 Identity = Matrix4x4.Identity;

    // ---- booleans ----

    [Fact]
    public void BooleanVolumes()
    {
        var a = Box();
        var b = Box();
        var shift = Matrix4x4.CreateTranslation(0.5f, 0, 0); // overlap 0.5
        var union = BooleanOps.Combine(a, Identity, b, shift, BooleanKind.Union);
        var sub = BooleanOps.Combine(a, Identity, b, shift, BooleanKind.Subtract);
        var inter = BooleanOps.Combine(a, Identity, b, shift, BooleanKind.Intersect);
        Assert.True(union.Success && sub.Success && inter.Success);
        Assert.Equal(1.5f, Volume(union.Mesh), 1e-3f);
        Assert.Equal(0.5f, Volume(sub.Mesh), 1e-3f);
        Assert.Equal(0.5f, Volume(inter.Mesh), 1e-3f);
        foreach (var r in new[] { union, sub, inter })
        {
            Assert.True(r.Mesh.Topology.IsClosed);
            Assert.Empty(r.Mesh.Validate());
        }
    }

    [Fact]
    public void BooleanUsesTheObjectTransforms()
    {
        var a = Box();
        var b = Box();
        var bWorld = Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(0.5f, 0, 0);
        var aWorld = Matrix4x4.CreateTranslation(10, 0, 0);
        var moved = BooleanOps.Combine(a, aWorld, b, bWorld * Matrix4x4.CreateTranslation(10, 0, 0), BooleanKind.Intersect);
        Assert.Equal(0.5f, Volume(moved.Mesh), 1e-3f);
    }

    [Fact]
    public void SubtractingACornerNotchKeepsFewPolygons()
    {
        var big = Box(2, 2, 2); // x -1..1, y 0..2, z -1..1
        var small = Box(1, 1, 1);
        var r = BooleanOps.Combine(big, Identity, small, Matrix4x4.CreateTranslation(1, 1.5f, 1), BooleanKind.Subtract);
        Assert.True(r.Success);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Empty(r.Mesh.Validate());
        Assert.Equal(8f - 0.125f, Volume(r.Mesh), 1e-3f);
        Assert.True(r.Mesh.Faces.Count <= 20, $"{r.Mesh.Faces.Count} polygons");
    }

    [Fact]
    public void BooleanRefusesOpenMeshes()
    {
        var plane = PrimitiveBuilder.Build(new PlaneParams());
        var r = BooleanOps.Combine(plane, Identity, Box(), Identity, BooleanKind.Union);
        Assert.False(r.Success);
    }

    [Fact]
    public void NonOverlappingIntersectReportsEmpty()
    {
        var r = BooleanOps.Combine(Box(), Identity, Box(), Matrix4x4.CreateTranslation(5, 0, 0), BooleanKind.Intersect);
        Assert.False(r.Success);
    }

    [Fact]
    public void MergeCoplanarRestoresQuadsAndKeepsMaterials()
    {
        // A plane built from triangles.
        var positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 0, 1), new Vector3(0, 0, 1) };
        var tris = new PolyMesh(positions, new[] { new PolyFace(new[] { 0, 1, 2 }), new PolyFace(new[] { 0, 2, 3 }) });
        var merged = MergeCoplanarOps.Merge(tris);
        Assert.Single(merged.Faces);
        Assert.Equal(4, merged.Faces[0].Count);
        var different = new PolyMesh(positions, new[] { new PolyFace(new[] { 0, 1, 2 }, null, 1), new PolyFace(new[] { 0, 2, 3 }, null, 2) });
        Assert.Equal(2, MergeCoplanarOps.Merge(different).Faces.Count);
    }

    [Fact]
    public void MergeCoplanarKeepsNonConvexSplit()
    {
        // An L shape made of three triangles cannot become one convex polygon.
        var p = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 0, 2), new Vector3(0, 0, 2) };
        var mesh = new PolyMesh(p, new[] { new PolyFace(new[] { 0, 1, 2 }), new PolyFace(new[] { 0, 2, 3 }), new PolyFace(new[] { 0, 3, 5 }), new PolyFace(new[] { 3, 4, 5 }) });
        var merged = MergeCoplanarOps.Merge(mesh);
        Assert.True(merged.Faces.Count >= 2);
    }

    // ---- mirror ----

    [Fact]
    public void MirrorOfAHalfBoxMakesAClosedBox()
    {
        var half = BooleanOps.Combine(Box(2, 2, 2), Identity, Box(2, 2, 2), Matrix4x4.CreateTranslation(1, 0, 0), BooleanKind.Subtract).Mesh; // box x from -1 to 0
        var r = MirrorOps.Mirror(half, 0, 0f, MirrorKeep.Both, 1e-4f);
        Assert.True(r.Success);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Empty(r.Mesh.Validate());
        Assert.Equal(8f, Volume(r.Mesh), 1e-3f);
        // No duplicate vertices on the plane.
        var onPlane = r.Mesh.Positions.Where(v => MathF.Abs(v.X) < 1e-5f).ToList();
        Assert.Equal(onPlane.Count, onPlane.Distinct().Count());
    }

    [Fact]
    public void MirrorKeepPositiveCutsTheOtherSideFirst()
    {
        var box = Box(2, 2, 2); // spans x -1..1
        var r = MirrorOps.Mirror(box, 0, 0.5f, MirrorKeep.Negative, 1e-4f);
        Assert.True(r.Success);
        Assert.True(r.Mesh.Topology.IsClosed);
        // Kept x -1..0.5 plus its mirror about x = 0.5 (0.5..2): total width 3.
        Assert.Equal(3f * 2 * 2, Volume(r.Mesh), 1e-3f);
    }

    [Fact]
    public void MirrorFlipsWindingSoNormalsStayOutward()
    {
        var half = MirrorOps.Mirror(Box(2, 2, 2), 1, -1f, MirrorKeep.Positive, 1e-4f).Mesh;
        Assert.True(Volume(half) > 0);
    }

    // ---- array ----

    [Fact]
    public void ArrayCopiesAreOffsetByTheStep()
    {
        var box = Box();
        var r = ArrayOps.Array(box, 4, new Vector3(2, 0, 0), Vector3.Zero, Vector3.One, Vector3.Zero);
        Assert.True(r.Success);
        Assert.Equal(box.Faces.Count * 4, r.Mesh.Faces.Count);
        Assert.Equal(box.Bounds.Max.X + 6f, r.Mesh.Bounds.Max.X, 1e-4f);
        Assert.Equal(4f, Volume(r.Mesh), 1e-3f);
    }

    [Fact]
    public void ArrayRotatesAboutThePivotAndGuardsTheSize()
    {
        var box = Box();
        var r = ArrayOps.Array(box, 4, Vector3.Zero, new Vector3(0, 90, 0), Vector3.One, new Vector3(3, 0, 0));
        Assert.True(r.Success);
        Assert.Equal(4, r.Mesh.Faces.Count / box.Faces.Count);
        var huge = PrimitiveBuilder.Build(new SphereParams { Segments = 100 });
        Assert.False(ArrayOps.Array(huge, 200, Vector3.One, Vector3.Zero, Vector3.One, Vector3.Zero).Success);
    }

    // ---- export ----

    private static PolyDocument TwoObjects()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), new Vector3(0, 0, 0));
        var b = doc.AddPrimitive(new BoxParams(), new Vector3(3, 0, 0));
        doc.SetSelection(new[] { b.Id });
        return doc;
    }

    [Fact]
    public void ExportScaleScopeAndMerge()
    {
        var doc = TwoObjects();
        var all = SceneBuilder.ExportItems(doc, new ExportOptions { Scale = 0.01f });
        Assert.Equal(2, all.Count);
        Assert.Equal(0.03f, all[1].Transform.Translation.X, 1e-6f);
        Assert.Equal(0.01f, all[0].Mesh.Bounds.Size().X, 1e-6f);
        Assert.Single(SceneBuilder.ExportItems(doc, new ExportOptions { SelectedOnly = true }));
        var merged = SceneBuilder.ExportItems(doc, new ExportOptions { MergeObjects = true });
        Assert.Single(merged);
        Assert.Equal(12, merged[0].Mesh.Faces.Count);
        Assert.Equal(3.5f, merged[0].Mesh.Bounds.Max.X, 1e-4f);
    }

    [Fact]
    public void ExportCanDropHiddenPolygonsAndRoundTripsAsGlb()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var hidden = o.Mesh.Faces.Select((f, i) => i == 0 ? f.WithHidden(true) : f).ToList();
        doc.ReplaceMesh(o.Id, new PolyMesh(o.Mesh.Positions, hidden), SubSelection.Empty, "Hide");
        var without = SceneBuilder.ExportItems(doc, new ExportOptions());
        Assert.Equal(5, without[0].Mesh.Faces.Count);
        Assert.Equal(6, SceneBuilder.ExportItems(doc, new ExportOptions { IncludeHidden = true })[0].Mesh.Faces.Count);

        var path = Path.Combine(Path.GetTempPath(), "p8-" + Guid.NewGuid().ToString("N") + ".glb");
        try
        {
            Assert.True(ModelFiles.TryWrite(SceneBuilder.ToExportContainer(doc, new ExportOptions { IncludeHidden = true, Scale = 2f }), path, CoordinateConvention.GlTF));
            Assert.True(ModelFiles.TryRead(path, out var back));
            Assert.NotEmpty(back.Meshes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---- convention ----

    [Fact]
    public void UnityPresetMathIsPinned()
    {
        var u = CoordinateConvention.Unity;
        Assert.Equal(new Vector3(1, 0, 0), u.AxisDirection(0));
        Assert.Equal(new Vector3(0, 1, 0), u.AxisDirection(1));
        Assert.Equal(new Vector3(0, 0, -1), u.AxisDirection(2));
        Assert.True(u.IsLeftHanded);
        var t = u.ToExportTransform();
        var exported = Vector3.Transform(new Vector3(1, 2, 3), t.Rotation) * t.Scale;
        Assert.Equal(new Vector3(1, 2, -3), exported);
    }

    [Fact]
    public void AxisTestObjectHasOneBarPerAxisAndAMarker()
    {
        foreach (var convention in CoordinateConvention.Presets)
        {
            var scene = AxisTestObject.Build(convention);
            var mesh = scene.Objects[0].Mesh;
            Assert.Equal(4, scene.Materials.Count);
            Assert.Equal(new[] { 1, 2, 3, 4 }, mesh.Faces.Select(f => f.MaterialId).Distinct().OrderBy(i => i));
            for (int axis = 0; axis < 3; ++axis)
            {
                var bar = mesh.Faces.Where(f => f.MaterialId == axis + 1).SelectMany(f => f.Vertices).Select(v => mesh.Positions[v]).ToList();
                var far = bar.OrderByDescending(p => Vector3.Dot(p, convention.AxisDirection(axis))).First();
                Assert.True(Vector3.Dot(far, convention.AxisDirection(axis)) > 0.9f);
            }
            Assert.True(Volume(mesh) > 0);
        }
    }
}
