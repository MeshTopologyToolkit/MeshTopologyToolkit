using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.EditablePoly.Input;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class Phase9Tests
{
    private static SceneObject Make(PrimitiveParams p, Vector3 pos, Quaternion? rot = null, Vector3? scale = null)
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(p, pos);
        doc.SetTransform(o.Id, rotation: rot, scale: scale);
        return doc.Find(o.Id)!;
    }

    private static List<Vector3> World(SceneObject o) => o.Mesh.Positions.Select(v => Vector3.Transform(v, o.LocalToWorld)).ToList();

    private static void AssertSameWorld(List<Vector3> before, SceneObject after)
    {
        var now = World(after);
        Assert.Equal(before.Count, now.Count);
        for (int i = 0; i < before.Count; ++i)
            Assert.True(Vector3.Distance(before[i], now[i]) < 1e-4f, $"vertex {i}: {before[i]} vs {now[i]}");
    }

    private static SceneObject Apply(SceneObject o, PivotResult? r) =>
        o with { Position = r!.Position, Rotation = r.Rotation, Scale = r.Scale, Mesh = r.Mesh, Primitive = null };

    // ---- pivot ----

    [Fact]
    public void PivotPresetsKeepTheWorldGeometry()
    {
        var o = Make(new BoxParams { Width = 2, Height = 1, Depth = 3 }, new Vector3(1, 2, 3), Quaternion.CreateFromYawPitchRoll(0.7f, 0.3f, -0.4f), new Vector3(1, 2, 0.5f));
        var before = World(o);
        AssertSameWorld(before, Apply(o, PivotOps.CenterToObject(o)));
        AssertSameWorld(before, Apply(o, PivotOps.BottomCenter(o, CoordinateConvention.Unity)));
        AssertSameWorld(before, Apply(o, PivotOps.AlignToWorld(o)));
        var reset = Apply(o, PivotOps.ResetXForm(o));
        AssertSameWorld(before, reset);
        Assert.Equal(Quaternion.Identity, reset.Rotation);
        Assert.Equal(Vector3.One, reset.Scale);
        Assert.Equal(o.Position, reset.Position);
    }

    [Fact]
    public void BottomCenterPutsThePivotOnTheLowestFace()
    {
        foreach (var c in new[] { CoordinateConvention.Unity, CoordinateConvention.Max3ds })
        {
            var o = Make(new BoxParams(), new Vector3(0, 5, 0));
            var moved = Apply(o, PivotOps.BottomCenter(o, c));
            var up = c.AxisDirection(c.UpAxis);
            float min = World(moved).Min(p => Vector3.Dot(p, up));
            Assert.Equal(min, Vector3.Dot(moved.Position, up), 1e-4f);
        }
    }

    [Fact]
    public void SetPivotsIsOneUndoStep()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), new Vector3(1, 0, 0));
        var before = World(doc.Find(o.Id)!);
        var r = PivotOps.CenterToObject(doc.Find(o.Id)!)!;
        doc.SetPivots(new[] { (o.Id, r.Position, r.Rotation, r.Scale, r.Mesh) });
        AssertSameWorld(before, doc.Find(o.Id)!);
        doc.Undo();
        Assert.Equal(o.Position, doc.Find(o.Id)!.Position);
    }

    // ---- align ----

    [Fact]
    public void AlignMaxToMinTouchesTheBoxes()
    {
        foreach (var c in new[] { CoordinateConvention.Unity, CoordinateConvention.Max3ds })
        {
            var a = Make(new BoxParams(), new Vector3(0, 0, 0));
            var b = Make(new BoxParams(), new Vector3(10, 4, -3));
            var t = AlignOps.Align(a, b, c, new[] { true, false, false }, AlignPoint.Maximum, AlignPoint.Minimum);
            var moved = a with { Position = t.Position };
            var dx = c.AxisDirection(0);
            Assert.Equal(AlignOps.Coordinate(b, dx, AlignPoint.Minimum), AlignOps.Coordinate(moved, dx, AlignPoint.Maximum), 1e-4f);
            // Other axes untouched.
            var dy = c.AxisDirection(1);
            Assert.Equal(Vector3.Dot(a.Position, dy), Vector3.Dot(moved.Position, dy), 1e-5f);
        }
    }

    [Fact]
    public void AlignCenterPivotOrientationAndScale()
    {
        var c = CoordinateConvention.Unity;
        var a = Make(new BoxParams(), Vector3.Zero);
        var b = Make(new BoxParams { Width = 3 }, new Vector3(2, 2, 2), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f), new Vector3(2, 2, 2));
        var centered = a with { Position = AlignOps.Align(a, b, c, new[] { true, true, true }, AlignPoint.Center, AlignPoint.Center).Position };
        for (int i = 0; i < 3; ++i)
        {
            var d = c.AxisDirection(i);
            Assert.Equal(AlignOps.Coordinate(b, d, AlignPoint.Center), AlignOps.Coordinate(centered, d, AlignPoint.Center), 1e-4f);
        }
        var pivot = AlignOps.Align(a, b, c, new[] { true, true, true }, AlignPoint.Pivot, AlignPoint.Pivot);
        Assert.True(Vector3.Distance(pivot.Position, b.Position) < 1e-5f);
        var both = AlignOps.Align(a, b, c, new[] { false, false, false }, AlignPoint.Pivot, AlignPoint.Pivot, new[] { true, true, true }, true);
        Assert.Equal(b.Scale, both.Scale);
        Assert.True(MathF.Abs(Quaternion.Dot(both.Rotation, b.Rotation)) > 0.9999f);
    }

    // ---- frames ----

    [Fact]
    public void NormalFrameOfTheTopFaceIsUpAndOrthonormal()
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams());
        int top = Enumerable.Range(0, mesh.Faces.Count).First(f => mesh.Topology.FaceNormal(f).Y > 0.99f);
        var frame = TransformOps.NormalFrame(mesh, new SubSelection(Array.Empty<int>(), Array.Empty<EdgeKey>(), new[] { top }), Matrix4x4.CreateTranslation(1, 2, 3))!;
        Assert.True(Vector3.Distance(frame[2], Vector3.UnitY) < 1e-5f);
        Assert.Equal(0f, Vector3.Dot(frame[0], frame[2]), 1e-5f);
        Assert.Equal(0f, Vector3.Dot(frame[0], frame[1]), 1e-5f);
        Assert.Equal(1f, frame[0].Length(), 1e-5f);
        Assert.Null(TransformOps.NormalFrame(mesh, SubSelection.Empty, Matrix4x4.Identity));
    }

    [Fact]
    public void NormalFrameFollowsARotatedObject()
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams());
        int top = Enumerable.Range(0, mesh.Faces.Count).First(f => mesh.Topology.FaceNormal(f).Y > 0.99f);
        var rot = Matrix4x4.CreateRotationZ(MathF.PI / 2);
        var frame = TransformOps.NormalFrame(mesh, new SubSelection(Array.Empty<int>(), Array.Empty<EdgeKey>(), new[] { top }), rot)!;
        Assert.True(Vector3.Distance(frame[2], new Vector3(-1, 0, 0)) < 1e-4f);
    }

    // ---- LSCM ----

    private static float UvArea(PolyFace f)
    {
        float a = 0;
        for (int i = 0; i < f.Count; ++i)
        {
            var p = f.Uv[i];
            var q = f.Uv[(i + 1) % f.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return a * 0.5f;
    }

    [Fact]
    public void UnfoldingAFlatGridKeepsShapesAndWinding()
    {
        var plane = PrimitiveBuilder.Build(new PlaneParams { Width = 2, Depth = 1, WidthSegs = 4, DepthSegs = 2 });
        var (mesh, charts) = UvUnfold.Unfold(plane, null, null, false, 0.01f);
        Assert.Single(charts);
        Assert.Empty(mesh.Validate());
        Assert.All(mesh.Faces, f => Assert.True(UvArea(f) > 0f));
        // Same aspect as the plane (2:1) and every face the same size.
        var uvs = mesh.Faces.SelectMany(f => f.Uv).ToList();
        float w = uvs.Max(p => p.X) - uvs.Min(p => p.X), h = uvs.Max(p => p.Y) - uvs.Min(p => p.Y);
        Assert.Equal(2f, MathF.Max(w, h) / MathF.Min(w, h), 0.06f);
        var areas = mesh.Faces.Select(UvArea).ToList();
        Assert.True(areas.Max() / areas.Min() < 1.05f);
        Assert.All(uvs, p => Assert.InRange(p.X, -1e-4f, 1f + 1e-4f));
        Assert.All(uvs, p => Assert.InRange(p.Y, -1e-4f, 1f + 1e-4f));
    }

    [Fact]
    public void UnfoldingACylinderSideUnrollsIt()
    {
        var cyl = PrimitiveBuilder.Build(new CylinderParams { Radius = 0.5f, Height = 2f, Sides = 16, HeightSegs = 2 });
        // Only the side polygons (the caps have more corners... sides are quads).
        var sides = Enumerable.Range(0, cyl.Faces.Count).Where(f => cyl.Faces[f].Count == 4).ToList();
        var (mesh, charts) = UvUnfold.Unfold(cyl, sides, null, false, 0.01f, false);
        Assert.Single(charts);
        Assert.All(sides, f => Assert.True(UvArea(mesh.Faces[f]) > 0f));
        var uvs = sides.SelectMany(f => mesh.Faces[f].Uv).ToList();
        float w = uvs.Max(p => p.X) - uvs.Min(p => p.X), h = uvs.Max(p => p.Y) - uvs.Min(p => p.Y);
        // Circumference 2 * pi * 0.5 = 3.14 against the height 2.
        Assert.Equal(MathF.PI / 2f, w / h, 0.12f);
    }

    [Fact]
    public void UnfoldingAClosedBoxFallsBackToSeveralCharts()
    {
        var box = PrimitiveBuilder.Build(new BoxParams());
        var (mesh, charts) = UvUnfold.Unfold(box, null, null, false, 0.01f);
        Assert.Equal(6, charts.Count);
        Assert.Empty(mesh.Validate());
        Assert.All(mesh.Faces, f => Assert.True(UvArea(f) > 0f));
        Assert.All(mesh.Faces.SelectMany(f => f.Uv), p => Assert.InRange(p.X, -1e-4f, 1f + 1e-4f));
    }

    [Fact]
    public void UnfoldRespectsExplicitSeams()
    {
        var plane = PrimitiveBuilder.Build(new PlaneParams { WidthSegs = 2, DepthSegs = 1 });
        // Cut the middle edge: two charts.
        var middle = plane.Topology.Edges.First(e => plane.Topology.FacesOfEdge(e).Count == 2);
        var (_, charts) = UvUnfold.Unfold(plane, null, new HashSet<EdgeKey> { middle }, false, 0.01f);
        Assert.Equal(2, charts.Count);
    }

    // ---- export ----

    [Fact]
    public void ExportPivotAtOriginBakesTransformsAndTangentsAreWritten()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), new Vector3(3, 0, 0));
        doc.SetTransform(o.Id, rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.6f), scale: new Vector3(2, 1, 1));
        var item = SceneBuilder.ExportItems(doc, new ExportOptions { PivotAtOrigin = true })[0];
        Assert.Equal(Vector3.Zero, item.Transform.Translation);
        var obj = doc.Find(o.Id)!;
        var expected = World(obj);
        for (int i = 0; i < expected.Count; ++i)
            Assert.True(Vector3.Distance(expected[i], item.Mesh.Positions[i]) < 1e-4f);

        var container = SceneBuilder.ToExportContainer(doc, new ExportOptions { Tangents = true });
        Assert.True(container.Meshes[0].HasAttribute(MeshAttributeKey.Tangent));
        var without = SceneBuilder.ToExportContainer(doc, new ExportOptions());
        Assert.False(without.Meshes[0].HasAttribute(MeshAttributeKey.Tangent));
    }

    [Fact]
    public void ImportedTrianglesCanBeMergedBackToPolygons()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var container = SceneBuilder.ToContainer(doc);
        var plain = SceneBuilder.FromContainer(container);
        var merged = SceneBuilder.FromContainer(container, true);
        Assert.Equal(12, plain.Objects[0].Mesh.Faces.Count);
        Assert.Equal(6, merged.Objects[0].Mesh.Faces.Count);
    }

    // ---- settings-level pieces ----

    [Fact]
    public void UndoDepthTrimsTheHistory()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        for (int i = 0; i < 30; ++i)
        {
            doc.SetTransform(o.Id, position: new Vector3(i + 1, 0, 0));
            doc.BreakCoalescing();
        }
        doc.UndoDepth = 10;
        Assert.Equal(10, doc.UndoNames.Count);
        Assert.Equal(1000, new Func<int>(() => { doc.UndoDepth = 5000; return doc.UndoDepth; })());
    }

    [Fact]
    public void UnitScaleCopyKeepsTheAxes()
    {
        var cm = CoordinateConvention.Unity.WithUnitScale(100f);
        Assert.Equal(100f, cm.UnitScale);
        for (int i = 0; i < 3; ++i)
            Assert.Equal(CoordinateConvention.Unity.AxisDirection(i), cm.AxisDirection(i));
        Assert.Equal(new Vector3(100, 0, 0), cm.ToDisplayPosition(new Vector3(1, 0, 0)));
    }

    [Fact]
    public void KeyBindingDifferencesRoundTrip()
    {
        var defaults = KeyBindings.CreateDefault();
        var custom = defaults.Merge(new KeyBindings());
        custom.Set(CommandIds.ViewMaximize, "Ctrl+Alt+W");
        custom.Set(CommandIds.EditUndo, Array.Empty<string>());
        var diff = custom.DiffFrom(defaults);
        Assert.Equal(2, diff.Commands.Count());
        var restored = defaults.Merge(KeyBindings.FromJson(diff.ToJson()));
        Assert.Equal(custom.Get(CommandIds.ViewMaximize), restored.Get(CommandIds.ViewMaximize));
        Assert.Empty(restored.Get(CommandIds.EditUndo));
        Assert.Empty(defaults.DiffFrom(defaults).Commands);
        custom.Set(CommandIds.ViewWireframe, "Ctrl+Alt+W");
        Assert.Contains(custom.FindConflicts(), c => c.Gesture == "Ctrl+Alt+W");
    }
}
