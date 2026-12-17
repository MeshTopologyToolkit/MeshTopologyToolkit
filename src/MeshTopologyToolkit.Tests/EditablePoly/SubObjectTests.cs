using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class SubObjectTests
{
    private static PolyMesh Build(PrimitiveParams p) => PrimitiveBuilder.Build(p);

    /// <summary>The polygon whose center is nearest to the middle of the mesh (an interior polygon of a big plane).</summary>
    private static int CenterFace(PolyMesh mesh)
    {
        var center = mesh.Bounds.Center();
        return Enumerable.Range(0, mesh.Faces.Count)
            .OrderBy(f => Vector3.Distance(mesh.Faces[f].Vertices.Aggregate(Vector3.Zero, (s, v) => s + mesh.Positions[v]) / mesh.Faces[f].Count, center))
            .First();
    }

    private static PolyMesh Merge(PolyMesh a, PolyMesh b, Vector3 offset)
    {
        var builder = a.ToBuilder();
        int first = builder.Positions.Count;
        builder.Positions.AddRange(b.Positions.Select(p => p + offset));
        foreach (var f in b.Faces)
            builder.Faces.Add(f.WithVertices(f.Vertices.Select(v => v + first).ToList(), f.Uv));
        return builder.ToMesh();
    }

    // ---- grow and shrink ----

    [Fact]
    public void GrowAndShrinkFacesOnAPlane()
    {
        var mesh = Build(new PlaneParams { WidthSegs = 5, DepthSegs = 5 });
        var one = SubSelection.Empty.WithFaces(new[] { CenterFace(mesh) });
        var grown = SubSelectionOps.Grow(SubLevel.Polygon, one, mesh);
        Assert.Equal(9, grown.Faces.Count);
        Assert.True(SubSelectionOps.Shrink(SubLevel.Polygon, grown, mesh).Equals(one));
    }

    [Fact]
    public void GrowAndShrinkVerticesOnAPlane()
    {
        var mesh = Build(new PlaneParams { WidthSegs = 5, DepthSegs = 5 });
        int v = mesh.Faces[CenterFace(mesh)].Vertices[0];
        var one = SubSelection.Empty.WithVertices(new[] { v });
        var grown = SubSelectionOps.Grow(SubLevel.Vertex, one, mesh);
        Assert.Equal(5, grown.Vertices.Count); // the vertex and its four neighbours
        Assert.True(SubSelectionOps.Shrink(SubLevel.Vertex, grown, mesh).Equals(one));
    }

    [Fact]
    public void GrowAndShrinkEdgesOnAPlane()
    {
        var mesh = Build(new PlaneParams { WidthSegs = 5, DepthSegs = 5 });
        var face = mesh.Faces[CenterFace(mesh)];
        var edge = new EdgeKey(face.Vertices[0], face.Vertices[1]);
        var one = SubSelection.Empty.WithEdges(new[] { edge });
        var grown = SubSelectionOps.Grow(SubLevel.Edge, one, mesh);
        Assert.Equal(7, grown.Edges.Count);
        Assert.True(SubSelectionOps.Shrink(SubLevel.Edge, grown, mesh).Equals(one));
    }

    // ---- loop and ring ----

    [Fact]
    public void LoopAroundTheEquatorOfASegmentedBox()
    {
        var mesh = Build(new BoxParams { WidthSegs = 2, DepthSegs = 2, HeightSegs = 2 });
        float y = mesh.Bounds.Center().Y;
        var equator = mesh.Topology.Edges.Where(e => MathF.Abs(mesh.Positions[e.A].Y - y) < 1e-4f && MathF.Abs(mesh.Positions[e.B].Y - y) < 1e-4f).ToList();
        Assert.Equal(8, equator.Count);
        var loop = SubSelectionOps.Loop(SubSelection.Empty.WithEdges(new[] { equator[0] }), mesh);
        Assert.Equal(8, loop.Edges.Count);
        Assert.True(loop.Edges.SetEquals(equator));
    }

    [Fact]
    public void LoopStopsAtTheCornersOfAPlainBox()
    {
        var mesh = Build(new BoxParams());
        var loop = SubSelectionOps.Loop(SubSelection.Empty.WithEdges(new[] { mesh.Topology.Edges[0] }), mesh);
        Assert.Single(loop.Edges);
    }

    [Fact]
    public void RingCrossesAStripOfQuads()
    {
        var mesh = Build(new PlaneParams { WidthSegs = 4, DepthSegs = 2 });
        var b = mesh.Bounds;
        float zMin = b.Min.Z, xMin = b.Min.X;
        // An edge along X on the first row, in the first column.
        var start = mesh.Topology.Edges.First(e =>
            MathF.Abs(mesh.Positions[e.A].Z - zMin) < 1e-4f && MathF.Abs(mesh.Positions[e.B].Z - zMin) < 1e-4f &&
            MathF.Min(mesh.Positions[e.A].X, mesh.Positions[e.B].X) < xMin + 1e-4f);
        var ring = SubSelectionOps.Ring(SubSelection.Empty.WithEdges(new[] { start }), mesh);
        Assert.Equal(3, ring.Edges.Count); // three rows of vertices, one edge in each
        var xs = ring.Edges.Select(e => MathF.Min(mesh.Positions[e.A].X, mesh.Positions[e.B].X)).Distinct().ToList();
        Assert.Single(xs);
    }

    // ---- border and element ----

    [Fact]
    public void BorderOfAnOpenSurfaceIsItsWholeOutline()
    {
        var mesh = Build(new PlaneParams { WidthSegs = 3, DepthSegs = 2 });
        Assert.Equal(10, mesh.Topology.BoundaryEdges.Count);
        Assert.Equal(10, SubSelectionOps.BorderOf(mesh.Topology.BoundaryEdges[0], mesh).Count);
    }

    [Fact]
    public void ClosedSurfacesHaveNoBorderAndInteriorEdgesAreNotOne()
    {
        var box = Build(new BoxParams());
        Assert.Empty(SubSelectionOps.BorderOf(box.Topology.Edges[0], box));
        var plane = Build(new PlaneParams { WidthSegs = 3, DepthSegs = 3 });
        var interior = plane.Topology.Edges.First(e => plane.Topology.FacesOfEdge(e).Count == 2);
        Assert.Empty(SubSelectionOps.BorderOf(interior, plane));
    }

    [Fact]
    public void ElementIsEverythingConnected()
    {
        var mesh = Merge(Build(new BoxParams()), Build(new BoxParams()), new Vector3(10, 0, 0));
        Assert.Equal(12, mesh.Faces.Count);
        var element = SubSelectionOps.ElementOf(0, mesh);
        Assert.Equal(6, element.Count);
        Assert.All(element, f => Assert.True(f < 6));
        Assert.Equal(6, SubSelectionOps.ExpandToElements(new[] { 8 }, mesh).Count);
    }

    // ---- conversion, invert, all ----

    [Fact]
    public void ConvertGoingDownSelectsEverythingTouched()
    {
        var mesh = Build(new BoxParams());
        var face = SubSelection.Empty.WithFaces(new[] { 0 });
        Assert.Equal(4, SubSelectionOps.Convert(SubLevel.Polygon, SubLevel.Vertex, face, mesh).Vertices.Count);
        Assert.Equal(4, SubSelectionOps.Convert(SubLevel.Polygon, SubLevel.Edge, face, mesh).Edges.Count);
        Assert.Equal(6, SubSelectionOps.Convert(SubLevel.Polygon, SubLevel.Element, face, mesh).Faces.Count);
    }

    [Fact]
    public void ConvertGoingUpNeedsAllCornersSelected()
    {
        var mesh = Build(new BoxParams());
        var vertices = SubSelection.Empty.WithVertices(mesh.Faces[0].Vertices);
        Assert.Equal(4, SubSelectionOps.Convert(SubLevel.Vertex, SubLevel.Edge, vertices, mesh).Edges.Count);
        var faces = SubSelectionOps.Convert(SubLevel.Vertex, SubLevel.Polygon, vertices, mesh).Faces;
        Assert.Single(faces);
        Assert.Contains(0, faces);

        var oneVertex = SubSelection.Empty.WithVertices(new[] { mesh.Faces[0].Vertices[0] });
        Assert.Empty(SubSelectionOps.Convert(SubLevel.Vertex, SubLevel.Edge, oneVertex, mesh).Edges);
        Assert.Empty(SubSelectionOps.Convert(SubLevel.Vertex, SubLevel.Polygon, oneVertex, mesh).Faces);

        var edges = SubSelectionOps.Convert(SubLevel.Vertex, SubLevel.Edge, vertices, mesh);
        Assert.Single(SubSelectionOps.Convert(SubLevel.Edge, SubLevel.Polygon, edges, mesh).Faces);
    }

    [Fact]
    public void ConvertToBorderKeepsBoundaryEdgesOnly()
    {
        var plane = Build(new PlaneParams { WidthSegs = 3, DepthSegs = 2 });
        var all = SubSelectionOps.SelectAll(SubLevel.Polygon, SubSelection.Empty, plane);
        Assert.Equal(10, SubSelectionOps.Convert(SubLevel.Polygon, SubLevel.Border, all, plane).Edges.Count);
        Assert.Equal(plane.Topology.Edges.Count, SubSelectionOps.Convert(SubLevel.Polygon, SubLevel.Edge, all, plane).Edges.Count);
    }

    [Fact]
    public void SelectAllInvertAndClear()
    {
        var mesh = Build(new BoxParams());
        var all = SubSelectionOps.SelectAll(SubLevel.Vertex, SubSelection.Empty, mesh);
        Assert.Equal(mesh.Topology.UsedVertexCount, all.Vertices.Count);
        Assert.Empty(SubSelectionOps.Invert(SubLevel.Vertex, all, mesh).Vertices);
        Assert.Equal(mesh.Topology.UsedVertexCount, SubSelectionOps.Invert(SubLevel.Vertex, SubSelection.Empty, mesh).Vertices.Count);
        Assert.Empty(SubSelectionOps.SelectAll(SubLevel.Border, SubSelection.Empty, mesh).Edges);
        Assert.Empty(SubSelectionOps.Clear(SubLevel.Vertex, all).Vertices);
        // Other kinds stay.
        var mixed = SubSelection.Empty.WithFaces(new[] { 1 }).WithVertices(new[] { 2 });
        Assert.Single(SubSelectionOps.Clear(SubLevel.Vertex, mixed).Faces);
    }

    [Fact]
    public void CombineModes()
    {
        var current = SubSelection.Empty.WithVertices(new[] { 1, 2 });
        SubSelection Pick(params int[] v) => SubSelection.Empty.WithVertices(v);
        Assert.True(SubSelectionOps.Combine(SubLevel.Vertex, current, Pick(2, 3), SelectMode.Replace).Vertices.SetEquals(new[] { 2, 3 }));
        Assert.True(SubSelectionOps.Combine(SubLevel.Vertex, current, Pick(2, 3), SelectMode.Add).Vertices.SetEquals(new[] { 1, 2, 3 }));
        Assert.True(SubSelectionOps.Combine(SubLevel.Vertex, current, Pick(2, 3), SelectMode.Toggle).Vertices.SetEquals(new[] { 1, 3 }));
        Assert.True(SubSelectionOps.Combine(SubLevel.Vertex, current, Pick(2, 3), SelectMode.Remove).Vertices.SetEquals(new[] { 1 }));
    }

    [Fact]
    public void VerticesOfEachLevel()
    {
        var mesh = Build(new BoxParams());
        Assert.Equal(4, SubSelectionOps.VerticesOf(SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0 }), mesh).Count);
        var e = mesh.Topology.Edges[0];
        Assert.Equal(2, SubSelectionOps.VerticesOf(SubLevel.Edge, SubSelection.Empty.WithEdges(new[] { e }), mesh).Count);
        Assert.Single(SubSelectionOps.VerticesOf(SubLevel.Vertex, SubSelection.Empty.WithVertices(new[] { 3 }), mesh));
        Assert.Empty(SubSelectionOps.VerticesOf(SubLevel.Object, SubSelection.Empty, mesh));
    }

    [Fact]
    public void ClampDropsWhatNoLongerExists()
    {
        var mesh = Build(new BoxParams());
        var s = new SubSelection(new[] { 0, 999 }, new[] { new EdgeKey(0, 999), mesh.Topology.Edges[0] }, new[] { 0, 999 });
        var c = s.Clamp(mesh);
        Assert.True(c.Vertices.SetEquals(new[] { 0 }));
        Assert.Single(c.Edges);
        Assert.True(c.Faces.SetEquals(new[] { 0 }));
        Assert.Same(c, c.Clamp(mesh));
    }

    // ---- picking ----

    private const float W = 800, H = 600;

    private static (PolyMesh Mesh, Matrix4x4 Ltw, PickView View) Scene()
    {
        var mesh = Build(new BoxParams { Width = 2, Depth = 2, Height = 2 });
        var ltw = Matrix4x4.CreateTranslation(-mesh.Bounds.Center());
        var cam = new Vector3(0, 0, 10);
        var vp = Matrix4x4.CreateLookAt(cam, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3, W / H, 0.1f, 100f);
        return (mesh, ltw, new PickView(vp, cam, -Vector3.UnitZ, false, W, H));
    }

    private static Vector2 Pixel(Vector3 world, PickView view)
    {
        var c = Vector4.Transform(new Vector4(world, 1), view.ViewProjection);
        return new Vector2((c.X / c.W * 0.5f + 0.5f) * view.Width, (0.5f - c.Y / c.W * 0.5f) * view.Height);
    }

    private static Vector3 World(PolyMesh mesh, Matrix4x4 ltw, int v) => Vector3.Transform(mesh.Positions[v], ltw);

    private static int VertexAt(PolyMesh mesh, Matrix4x4 ltw, Vector3 where) =>
        Enumerable.Range(0, mesh.Positions.Count).First(v => Vector3.Distance(World(mesh, ltw, v), where) < 1e-3f);

    [Fact]
    public void PickVertexWithinTheRadius()
    {
        var (mesh, ltw, view) = Scene();
        int front = VertexAt(mesh, ltw, new Vector3(1, 1, 1));
        var pixel = Pixel(new Vector3(1, 1, 1), view);
        Assert.Equal(front, SubPicking.PickVertex(mesh, ltw, view, pixel + new Vector2(3, -2), true));
        Assert.Null(SubPicking.PickVertex(mesh, ltw, view, pixel + new Vector2(60, 0), true));
    }

    [Fact]
    public void IgnoreBackfacingSkipsTheFarCorners()
    {
        var (mesh, ltw, view) = Scene();
        int back = VertexAt(mesh, ltw, new Vector3(1, 1, -1));
        var pixel = Pixel(new Vector3(1, 1, -1), view);
        Assert.Null(SubPicking.PickVertex(mesh, ltw, view, pixel, true));
        Assert.Equal(back, SubPicking.PickVertex(mesh, ltw, view, pixel, false));
    }

    [Fact]
    public void PickEdgeNearItsMiddle()
    {
        var (mesh, ltw, view) = Scene();
        var edge = new EdgeKey(VertexAt(mesh, ltw, new Vector3(1, 1, 1)), VertexAt(mesh, ltw, new Vector3(-1, 1, 1)));
        var middle = Pixel(new Vector3(0, 1, 1), view);
        Assert.Equal(edge, SubPicking.PickEdge(mesh, ltw, view, middle + new Vector2(0, 3), true));
        Assert.Null(SubPicking.PickEdge(mesh, ltw, view, middle + new Vector2(0, 80), true));
    }

    [Fact]
    public void PickFaceByRayHonoursBackfacing()
    {
        var (mesh, ltw, view) = Scene();
        int front = Enumerable.Range(0, mesh.Faces.Count).First(f => Vector3.Dot(mesh.Topology.FaceNormal(f), Vector3.UnitZ) > 0.9f);
        Assert.Equal(front, SubPicking.PickFace(mesh, ltw, view.CameraPosition, -Vector3.UnitZ, true));
        // From inside the box the +Z face is seen from behind.
        Assert.Null(SubPicking.PickFace(mesh, ltw, Vector3.Zero, Vector3.UnitZ, true));
        Assert.Equal(front, SubPicking.PickFace(mesh, ltw, Vector3.Zero, Vector3.UnitZ, false));
    }

    [Fact]
    public void RectangleWindowAndCrossing()
    {
        var (mesh, ltw, view) = Scene();
        var c = new Vector2(W / 2, H / 2);
        var small = (min: c - new Vector2(30), max: c + new Vector2(30));
        var big = (min: c - new Vector2(70), max: c + new Vector2(70));

        // A small rectangle in the middle holds no vertex, but touches the front polygon.
        Assert.Empty(SubPicking.PickRect(SubLevel.Vertex, mesh, ltw, view, small.min, small.max, true, true).Vertices);
        Assert.Single(SubPicking.PickRect(SubLevel.Polygon, mesh, ltw, view, small.min, small.max, true, true).Faces);
        Assert.Empty(SubPicking.PickRect(SubLevel.Polygon, mesh, ltw, view, small.min, small.max, false, true).Faces);

        // A bigger one holds the four front corners; the back ones too unless backfacing is ignored.
        Assert.Equal(4, SubPicking.PickRect(SubLevel.Vertex, mesh, ltw, view, big.min, big.max, false, true).Vertices.Count);
        Assert.Equal(8, SubPicking.PickRect(SubLevel.Vertex, mesh, ltw, view, big.min, big.max, false, false).Vertices.Count);
        Assert.Single(SubPicking.PickRect(SubLevel.Polygon, mesh, ltw, view, big.min, big.max, false, true).Faces);
        Assert.Equal(6, SubPicking.PickRect(SubLevel.Element, mesh, ltw, view, big.min, big.max, false, true).Faces.Count);
    }

    [Fact]
    public void RectangleCrossingTakesEdgesItTouches()
    {
        var (mesh, ltw, view) = Scene();
        var right = Pixel(new Vector3(1, 0, 1), view);
        var min = new Vector2(right.X - 3, right.Y - 10);
        var max = new Vector2(right.X + 3, right.Y + 10);
        Assert.Single(SubPicking.PickRect(SubLevel.Edge, mesh, ltw, view, min, max, true, true).Edges);
        Assert.Empty(SubPicking.PickRect(SubLevel.Edge, mesh, ltw, view, min, max, false, true).Edges);
    }

    // ---- point maths ----

    [Fact]
    public void PointOpsMatchTheObjectOps()
    {
        var t = new ObjectTransform(new Vector3(3, 1, -2), Quaternion.Identity, Vector3.One);
        var pivot = new Vector3(1, 0, 1);
        var axis = Vector3.Normalize(new Vector3(0.3f, 1, 0.2f));
        var turned = TransformOps.RotateAbout(t, pivot, axis, 0.7f);
        Assert.True(Vector3.Distance(turned.Position, TransformOps.RotatePoint(t.Position, pivot, axis, 0.7f)) < 1e-5f);

        var world = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var scaled = TransformOps.ScaleAbout(t, pivot, new Vector3(2), world);
        Assert.True(Vector3.Distance(scaled.Position, TransformOps.ScalePoint(t.Position, pivot, new Vector3(2), world)) < 1e-5f);
        Assert.Equal(new Vector3(5, 0, 0), TransformOps.MovePoint(new Vector3(1, 0, 0), new Vector3(4, 0, 0)));
    }

    [Fact]
    public void ScalePointFollowsTheFrame()
    {
        var turned = new[] { -Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX }; // frame X points along -Z
        var p = TransformOps.ScalePoint(new Vector3(0, 0, -1), Vector3.Zero, new Vector3(2, 1, 1), turned);
        Assert.True(Vector3.Distance(p, new Vector3(0, 0, -2)) < 1e-5f);
    }

    // ---- document ----

    private static PolyDocument OneBox(out SceneObject o)
    {
        var doc = new PolyDocument();
        o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        return doc;
    }

    [Fact]
    public void EnteringConvertsAPrimitiveInOneUndoStep()
    {
        var doc = OneBox(out var o);
        int steps = doc.UndoNames.Count;
        Assert.True(doc.EnterSubObject(SubLevel.Vertex, out var message));
        Assert.NotNull(message);
        Assert.Equal(SubLevel.Vertex, doc.Level);
        Assert.Equal(o.Id, doc.EditObjectId);
        Assert.Null(doc.Find(o.Id)!.Primitive);
        Assert.Equal(steps + 1, doc.UndoNames.Count);

        Assert.True(doc.EnterSubObject(SubLevel.Edge, out message));
        Assert.Null(message);
        Assert.Equal(steps + 1, doc.UndoNames.Count);
        Assert.Equal(SubLevel.Edge, doc.Level);
    }

    [Fact]
    public void EnteringNeedsExactlyOneObject()
    {
        var doc = new PolyDocument();
        Assert.False(doc.EnterSubObject(SubLevel.Vertex, out var message));
        Assert.NotNull(message);
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.AddPrimitive(new BoxParams(), new Vector3(5, 0, 0));
        doc.SelectAll();
        Assert.False(doc.EnterSubObject(SubLevel.Polygon, out message));
        Assert.Equal(SubLevel.Object, doc.Level);
    }

    [Fact]
    public void SelectingAnotherObjectLeavesTheLevel()
    {
        var doc = OneBox(out var a);
        var b = doc.AddPrimitive(new BoxParams(), new Vector3(5, 0, 0));
        doc.SetSelection(new[] { a.Id });
        Assert.True(doc.EnterSubObject(SubLevel.Vertex, out _));
        int raised = 0;
        doc.SubObjectChanged += () => ++raised;
        doc.SetSelection(new[] { b.Id });
        Assert.Equal(SubLevel.Object, doc.Level);
        Assert.True(raised > 0);
    }

    [Fact]
    public void SubSelectionIsKeptPerKindAndClamped()
    {
        var doc = OneBox(out _);
        doc.EnterSubObject(SubLevel.Vertex, out _);
        doc.SetSubSelection(new SubSelection(new[] { 0, 1, 500 }, Array.Empty<EdgeKey>(), new[] { 2 }));
        Assert.True(doc.SubSelection.Vertices.SetEquals(new[] { 0, 1 }));
        doc.EnterSubObject(SubLevel.Polygon, out _);
        Assert.True(doc.SubSelection.Faces.SetEquals(new[] { 2 }));
        Assert.True(doc.SubSelection.Vertices.SetEquals(new[] { 0, 1 }));
        doc.EnterSubObject(SubLevel.Object, out _);
        Assert.Equal(SubSelection.Empty, doc.SubSelection);
    }

    [Fact]
    public void SetVertexPositionsMovesOnlyThoseVertices()
    {
        var doc = OneBox(out var o);
        doc.EnterSubObject(SubLevel.Vertex, out _);
        var before = doc.Find(o.Id)!.Mesh;
        doc.SetVertexPositions(o.Id, new Dictionary<int, Vector3> { [0] = new Vector3(9, 9, 9) });
        var after = doc.Find(o.Id)!.Mesh;
        Assert.Equal(new Vector3(9, 9, 9), after.Positions[0]);
        for (int i = 1; i < before.Positions.Count; ++i)
            Assert.Equal(before.Positions[i], after.Positions[i]);
        Assert.Equal(before.Faces.Count, after.Faces.Count);
        Assert.True(before.Faces.Zip(after.Faces).All(p => p.First.StructurallyEquals(p.Second)));
    }

    [Fact]
    public void ADragWithOneKeyIsOneUndoStepAndRestoresTheSelection()
    {
        var doc = OneBox(out var o);
        doc.EnterSubObject(SubLevel.Vertex, out _);
        var original = doc.Find(o.Id)!.Mesh.Positions[0];
        doc.SetSubSelection(SubSelection.Empty.WithVertices(new[] { 0 }));
        int steps = doc.UndoNames.Count;
        for (int i = 1; i <= 5; ++i)
            doc.SetVertexPositions(o.Id, new Dictionary<int, Vector3> { [0] = original + new Vector3(i, 0, 0) }, "Move", "drag1");
        Assert.Equal(steps + 1, doc.UndoNames.Count);

        doc.SetSubSelection(SubSelection.Empty.WithVertices(new[] { 1 }));
        Assert.True(doc.Undo());
        Assert.Equal(original, doc.Find(o.Id)!.Mesh.Positions[0]);
        Assert.True(doc.SubSelection.Vertices.SetEquals(new[] { 0 }));
        Assert.True(doc.Redo());
        Assert.Equal(original + new Vector3(5, 0, 0), doc.Find(o.Id)!.Mesh.Positions[0]);
    }

    [Fact]
    public void DeletingTheEditedObjectLeavesTheLevel()
    {
        var doc = OneBox(out var o);
        doc.EnterSubObject(SubLevel.Edge, out _);
        doc.Remove(new[] { o.Id });
        Assert.Equal(SubLevel.Object, doc.Level);
        Assert.Equal(-1, doc.EditObjectId);
    }

    [Fact]
    public void UndoThatRemovesTheObjectLeavesTheLevel()
    {
        var doc = OneBox(out _);
        doc.EnterSubObject(SubLevel.Vertex, out _); // convert is its own step
        Assert.True(doc.Undo());
        Assert.Equal(SubLevel.Vertex, doc.Level);
        Assert.True(doc.Undo()); // the creation
        Assert.Equal(0, doc.ObjectCount);
        Assert.Equal(SubLevel.Object, doc.Level);
        Assert.Equal(SubSelection.Empty, doc.SubSelection);
    }
}
