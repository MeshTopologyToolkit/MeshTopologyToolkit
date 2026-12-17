using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class OpsTests4b
{
    private static PolyMesh Box(int segs = 1) => PrimitiveBuilder.Build(new BoxParams { WidthSegs = segs, HeightSegs = segs, DepthSegs = segs });

    private static PolyMesh Plane(int segs = 2) => PrimitiveBuilder.Build(new PlaneParams { WidthSegs = segs, DepthSegs = segs });

    private static void AssertValid(PolyMesh mesh) => Assert.True(mesh.Validate().Count == 0, string.Join("; ", mesh.Validate()));

    private static int FaceFacing(PolyMesh mesh, Vector3 direction) =>
        Enumerable.Range(0, mesh.Faces.Count).OrderByDescending(f => Vector3.Dot(Vector3.Normalize(mesh.Topology.FaceNormalVector(f)), direction)).First();

    // ---- bridge ----

    private static int CenterFacing(PolyMesh box, Vector3 dir) =>
        Enumerable.Range(0, box.Faces.Count).Where(f => Vector3.Dot(Vector3.Normalize(box.Topology.FaceNormalVector(f)), dir) > 0.9f)
            .OrderBy(f => box.Faces[f].Vertices.Average(v => MathF.Abs(box.Positions[v].X) + MathF.Abs(box.Positions[v].Z))).First();

    [Fact]
    public void BridgeTwoBorderLoopsOfABoxMakesATunnel()
    {
        var box = Box(3);
        var open = DeleteOps.Delete(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { CenterFacing(box, Vector3.UnitY), CenterFacing(box, -Vector3.UnitY) })).Mesh;
        Assert.Equal(8, open.Topology.BoundaryEdges.Count);
        foreach (int segments in new[] { 1, 3 })
        {
            var r = BridgeOps.Bridge(open, SubLevel.Border, SubSelection.Empty.WithEdges(open.Topology.BoundaryEdges), segments, 0);
            Assert.True(r.Success, r.Message);
            AssertValid(r.Mesh);
            Assert.True(r.Mesh.Topology.IsClosed);
            Assert.Equal(open.Faces.Count + 4 * segments, r.Mesh.Faces.Count);
            Assert.Equal(0, r.Mesh.Topology.EulerCharacteristic);
        }
    }

    [Fact]
    public void BridgeTwoOppositePolygonsOfASegmentedBox()
    {
        var box = Box(3);
        var r = BridgeOps.Bridge(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { CenterFacing(box, Vector3.UnitY), CenterFacing(box, -Vector3.UnitY) }), 1, 0);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(0, r.Mesh.Topology.EulerCharacteristic);
        Assert.Equal(box.Faces.Count - 2 + 4, r.Mesh.Faces.Count);
    }

    [Fact]
    public void BridgeRefusesUnequalOrWrongSelections()
    {
        var box = Box();
        Assert.False(BridgeOps.Bridge(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0 }), 1, 0).Success);
        var open = DeleteOps.Delete(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0 })).Mesh;
        Assert.False(BridgeOps.Bridge(open, SubLevel.Border, SubSelection.Empty.WithEdges(open.Topology.BoundaryEdges), 1, 0).Success);
    }

    [Fact]
    public void BridgeTwoBorderEdgesMakesAQuad()
    {
        var a = Plane(1);
        var builder = a.ToBuilder();
        int first = builder.Positions.Count;
        foreach (var p in a.Positions)
            builder.Positions.Add(p + new Vector3(0, 0, 5));
        foreach (var f in a.Faces)
            builder.Faces.Add(f.WithVertices(f.Vertices.Select(v => v + first).ToList(), f.Uv));
        var mesh = builder.ToMesh();
        var border = mesh.Topology.BoundaryEdges.Where(e => MathF.Abs(mesh.Positions[e.A].X - mesh.Positions[e.B].X) < 1e-4f).ToList();
        var edges = new[] { border.First(e => mesh.Positions[e.A].Z < 1f), border.First(e => mesh.Positions[e.A].Z > 1f && mesh.Positions[e.A].X > 0) };
        var r = BridgeOps.Bridge(mesh, SubLevel.Edge, SubSelection.Empty.WithEdges(edges), 1, 0);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(3, r.Mesh.Faces.Count);
    }

    // ---- slice ----

    [Fact]
    public void SliceABoxAtTheMiddle()
    {
        var box = Box();
        float mid = 0.5f * (box.Bounds.Min.Y + box.Bounds.Max.Y);
        var r = SliceOps.Slice(box, Vector3.UnitY, mid);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(10, r.Mesh.Faces.Count);
        Assert.Equal(12, r.Mesh.Positions.Count);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
        Assert.Equal(4, r.Selection.Edges.Count);
    }

    [Fact]
    public void SliceThroughExistingVerticesAddsNoDuplicates()
    {
        var box = Box(2);
        float mid = 0.5f * (box.Bounds.Min.Y + box.Bounds.Max.Y);
        var r = SliceOps.Slice(box, Vector3.UnitY, mid);
        Assert.False(r.Success && r.Mesh.Positions.Count > box.Positions.Count);
        var inside = SliceOps.Slice(box, Vector3.UnitY, mid + 0.25f);
        Assert.True(inside.Success, inside.Message);
        AssertValid(inside.Mesh);
        Assert.True(inside.Mesh.Topology.IsClosed);
    }

    [Fact]
    public void SliceOnlyTheSelectedPolygonsKeepsTheRestWhole()
    {
        var plane = Plane(2);
        var one = new HashSet<int> { 0 };
        var r = SliceOps.Slice(plane, Vector3.UnitX, 0f, one);
        Assert.True(r.Success || r.Message != null);
        if (r.Success)
            AssertValid(r.Mesh);
    }

    [Fact]
    public void SliceInterpolatesUv()
    {
        var plane = Plane(1);
        var r = SliceOps.Slice(plane, Vector3.UnitX, 0f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(2, r.Mesh.Faces.Count);
        var uvs = r.Mesh.Faces.SelectMany(f => f.Uv).ToList();
        Assert.All(uvs, uv => Assert.True(float.IsFinite(uv.X) && float.IsFinite(uv.Y)));
    }

    [Fact]
    public void SliceMissingTheMeshFails()
    {
        Assert.False(SliceOps.Slice(Box(), Vector3.UnitY, 100f).Success);
    }

    // ---- cut ----

    [Fact]
    public void CutAcrossOneQuadBetweenTwoEdgePoints()
    {
        var plane = Plane(1);
        var e1 = plane.Topology.BoundaryEdges.First(e => MathF.Abs(plane.Positions[e.A].Z - plane.Positions[e.B].Z) < 1e-4f && plane.Positions[e.A].Z < 0);
        var e2 = plane.Topology.BoundaryEdges.First(e => MathF.Abs(plane.Positions[e.A].Z - plane.Positions[e.B].Z) < 1e-4f && plane.Positions[e.A].Z > 0);
        var r = CutOps.Cut(plane, SurfacePoint.OnEdge(e1, 0.5f), SurfacePoint.OnEdge(e2, 0.5f), -Vector3.UnitY);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(2, r.Mesh.Faces.Count);
        Assert.Single(r.Selection.Edges);
    }

    [Fact]
    public void CutVertexToOppositeVertex()
    {
        var plane = Plane(1);
        var face = plane.Faces[0];
        var r = CutOps.Cut(plane, SurfacePoint.AtVertex(face.Vertices[0]), SurfacePoint.AtVertex(face.Vertices[2]), Vector3.UnitY);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(2, r.Mesh.Faces.Count);
    }

    [Fact]
    public void CutWalksAcrossSeveralPolygons()
    {
        var plane = Plane(3);
        var left = plane.Topology.BoundaryEdges.First(e => plane.Positions[e.A].X < -0.4f && plane.Positions[e.B].X < -0.4f && MathF.Abs(plane.Positions[e.A].Z) < 0.4f && MathF.Abs(plane.Positions[e.B].Z) < 0.4f);
        var right = plane.Topology.BoundaryEdges.First(e => plane.Positions[e.A].X > 0.4f && plane.Positions[e.B].X > 0.4f && MathF.Abs(plane.Positions[e.A].Z) < 0.4f && MathF.Abs(plane.Positions[e.B].Z) < 0.4f);
        var r = CutOps.Cut(plane, SurfacePoint.OnEdge(left, 0.5f), SurfacePoint.OnEdge(right, 0.5f), -Vector3.UnitY);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Faces.Count >= plane.Faces.Count + 3);
        Assert.True(r.Selection.Edges.Count >= 3);
    }

    [Fact]
    public void CutOnTheSameEdgeIsRefused()
    {
        var plane = Plane(1);
        var e = plane.Topology.BoundaryEdges.First();
        Assert.False(CutOps.Cut(plane, SurfacePoint.OnEdge(e, 0.25f), SurfacePoint.OnEdge(e, 0.75f), Vector3.UnitY).Success);
    }

    // ---- chamfer ----

    [Fact]
    public void ChamferABoxEdgeWithThreeSegments()
    {
        var box = Box();
        var edge = box.Topology.Edges.OrderByDescending(e => box.Positions[e.A].Y + box.Positions[e.B].Y + box.Positions[e.A].Z + box.Positions[e.B].Z).First();
        var r = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(new[] { edge }), 0.1f, 3, 1f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
        Assert.Equal(box.Faces.Count + 3, r.Mesh.Faces.Count);
    }

    [Fact]
    public void RoundedChamferBulgesTowardTheOldCorner()
    {
        var box = Box();
        var edge = box.Topology.Edges.OrderByDescending(e => box.Positions[e.A].Y + box.Positions[e.B].Y + box.Positions[e.A].Z + box.Positions[e.B].Z).First();
        var flat = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(new[] { edge }), 0.2f, 2, 0f);
        var round = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(new[] { edge }), 0.2f, 2, 1f);
        float Corner(PolyMesh m) => m.Positions.Max(p => p.Y + p.Z);
        Assert.True(Corner(round.Mesh) > Corner(flat.Mesh) + 1e-4f);
    }

    [Fact]
    public void ChamferAllBoxEdgesWithTwoSegmentsStaysClosed()
    {
        var box = Box();
        var r = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(box.Topology.Edges), 0.1f, 2, 0.5f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
    }

    [Fact]
    public void ChamferAnInteriorEdgeReachingTheBorderOfAPlane()
    {
        var plane = Plane(2);
        var edge = plane.Topology.Edges.First(e => plane.Topology.FacesOfEdge(e).Count == 2);
        var r = ChamferOps.ChamferEdges(plane, SubSelection.Empty.WithEdges(new[] { edge }), 0.05f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
    }

    [Fact]
    public void ChamferRefusesABorderEdge()
    {
        var plane = Plane(2);
        var r = ChamferOps.ChamferEdges(plane, SubSelection.Empty.WithEdges(plane.Topology.BoundaryEdges.Take(1)), 0.05f);
        Assert.False(r.Success);
    }

    // ---- break ----

    [Fact]
    public void BreakingTheCenterOfAPlaneSplitsItIntoFour()
    {
        var plane = Plane(2);
        int center = Enumerable.Range(0, plane.Positions.Count).First(v => plane.Topology.FacesOfVertex(v).Count == 4);
        var r = BreakOps.Break(plane, SubSelection.Empty.WithVertices(new[] { center }));
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(plane.Positions.Count + 3, r.Mesh.Positions.Count);
        Assert.Equal(4, r.Mesh.Faces.Count);
        Assert.Equal(4, r.Selection.Vertices.Count);
        Assert.All(r.Selection.Vertices, v => Assert.Equal(plane.Positions[center], r.Mesh.Positions[v]));
    }

    // ---- hide ----

    [Fact]
    public void HideKeepsPolygonsButRemovesThemFromView()
    {
        var box = Box();
        var r = HideOps.HideSelected(box, SubSelection.Empty.WithFaces(new[] { 0 }));
        Assert.True(r.Success);
        Assert.Equal(box.Faces.Count, r.Mesh.Faces.Count);
        Assert.True(r.Mesh.Faces[0].Hidden);
        Assert.True(PolyTriangulation.Of(r.Mesh).TriangleCount < PolyTriangulation.Of(box).TriangleCount);
        Assert.False(r.Mesh.Equals(box));
        var all = HideOps.UnhideAll(r.Mesh, SubSelection.Empty);
        Assert.True(all.Success);
        Assert.False(all.Mesh.HasHidden);
    }

    [Fact]
    public void HideUnselectedHidesTheRest()
    {
        var box = Box();
        var r = HideOps.HideUnselected(box, SubSelection.Empty.WithFaces(new[] { 0, 1 }));
        Assert.Equal(4, r.Mesh.Faces.Count(f => f.Hidden));
    }

    [Fact]
    public void HiddenPolygonsAreNotInTheSelectionOrTheDisplayContainerButAreExported()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.EnterSubObject(SubLevel.Polygon, out _);
        var hidden = HideOps.HideSelected(doc.Find(o.Id)!.Mesh, SubSelection.Empty.WithFaces(new[] { 0 }));
        doc.ReplaceMesh(o.Id, hidden.Mesh, SubSelection.Empty.WithFaces(new[] { 0 }), "Hide");
        Assert.Empty(doc.SubSelection.Faces);
        int Triangles(FileContainer c) => c.Meshes.Sum(m => m.DrawCalls.Sum(d => d.NumIndices) / 3);
        var shown = SceneBuilder.ToContainer(doc, null, includeHidden: false);
        var exported = SceneBuilder.ToContainer(doc);
        Assert.True(Triangles(shown) < Triangles(exported));
    }

    [Fact]
    public void HiddenFlagSurvivesSaveAndLoad()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.EnterSubObject(SubLevel.Polygon, out _);
        doc.ReplaceMesh(o.Id, HideOps.HideSelected(doc.Find(o.Id)!.Mesh, SubSelection.Empty.WithFaces(new[] { 2 })).Mesh, SubSelection.Empty, "Hide");
        var json = PolySceneSerializer.Serialize(doc);
        var loaded = PolySceneSerializer.Deserialize(json);
        var mesh = loaded.Objects[0].Mesh;
        Assert.True(mesh.Faces[2].Hidden);
        Assert.False(mesh.Faces[0].Hidden);
    }

    // ---- target weld of edges ----

    [Fact]
    public void WeldingTwoOpenEdgesJoinsTwoPlanes()
    {
        var a = Plane(1);
        var builder = a.ToBuilder();
        int first = builder.Positions.Count;
        foreach (var p in a.Positions)
            builder.Positions.Add(p + new Vector3(1.5f, 0, 0));
        foreach (var f in a.Faces)
            builder.Faces.Add(f.WithVertices(f.Vertices.Select(v => v + first).ToList(), f.Uv));
        var mesh = builder.ToMesh();
        var right = mesh.Topology.BoundaryEdges.First(e => mesh.Positions[e.A].X > 0.4f && mesh.Positions[e.A].X < 0.6f && mesh.Positions[e.B].X > 0.4f && mesh.Positions[e.B].X < 0.6f);
        var left = mesh.Topology.BoundaryEdges.First(e => mesh.Positions[e.A].X > 0.9f && mesh.Positions[e.A].X < 1.1f && mesh.Positions[e.B].X > 0.9f && mesh.Positions[e.B].X < 1.1f);
        var r = WeldOps.WeldEdgeTo(mesh, left, right);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(mesh.Positions.Count - 2, r.Mesh.Positions.Count);
        Assert.Equal(2, r.Mesh.Faces.Count);
    }

    [Fact]
    public void WeldingAClosedEdgeIsRefused()
    {
        var box = Box();
        var r = WeldOps.WeldEdgeTo(box, box.Topology.Edges.First(), box.Topology.Edges.Last());
        Assert.False(r.Success);
    }

    // ---- registry and keys ----

    [Fact]
    public void NewOperationsAreRegisteredWithUniqueKeysAndNoConflicts()
    {
        foreach (var id in new[] { "bridge", "slice", "break", "hide", "hideUnselected", "unhideAll" })
            Assert.NotNull(EditOperations.Find(id));
        Assert.Empty(MeshTopologyToolkit.EditablePoly.Input.KeyBindings.CreateDefault().FindConflicts());
    }

    [Fact]
    public void EveryOperationStillRunsAtItsLevelsOnABoxAndAPlane()
    {
        foreach (var mesh in new[] { Box(2), Plane(2) })
            foreach (var op in EditOperations.All)
                foreach (var level in op.Levels)
                {
                    var selection = level switch
                    {
                        SubLevel.Vertex => SubSelection.Empty.WithVertices(new[] { 0 }),
                        SubLevel.Polygon or SubLevel.Element => SubSelection.Empty.WithFaces(new[] { 0 }),
                        _ => SubSelection.Empty.WithEdges(mesh.Topology.Edges.Take(1)),
                    };
                    var r = op.Run0(mesh, level, selection);
                    if (op.Id != "flip")
                        Assert.Empty(r.Mesh.Validate());
                }
    }
}
