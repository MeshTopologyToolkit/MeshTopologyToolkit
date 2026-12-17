using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class OpsTests
{
    private static PolyMesh Box(int segs = 1) => PrimitiveBuilder.Build(new BoxParams { WidthSegs = segs, HeightSegs = segs, DepthSegs = segs });

    private static PolyMesh Plane(int segs = 2) => PrimitiveBuilder.Build(new PlaneParams { WidthSegs = segs, DepthSegs = segs });

    private static void AssertValid(PolyMesh mesh) => Assert.Empty(mesh.Validate());

    private static int TopFace(PolyMesh mesh) =>
        Enumerable.Range(0, mesh.Faces.Count).OrderByDescending(f => mesh.Topology.FaceNormalVector(f).Y).First();

    private static EdgeKey TopFrontEdge(PolyMesh mesh) =>
        mesh.Topology.Edges.OrderByDescending(e => mesh.Positions[e.A].Y + mesh.Positions[e.B].Y + mesh.Positions[e.A].Z + mesh.Positions[e.B].Z).First();

    [Fact]
    public void BoxIsTheClosedCubeTheTestsAssume()
    {
        var box = Box();
        Assert.Equal(8, box.Positions.Count);
        Assert.Equal(6, box.Faces.Count);
        Assert.True(box.Topology.IsClosed);
        Assert.Equal(2, box.Topology.EulerCharacteristic);
    }

    // ---- delete ----

    [Fact]
    public void DeletingAPolygonLeavesFiveAndFourBorderCorners()
    {
        var box = Box();
        var r = DeleteOps.Delete(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0 }));
        Assert.True(r.Success);
        AssertValid(r.Mesh);
        Assert.Equal(5, r.Mesh.Faces.Count);
        Assert.Equal(8, r.Mesh.Positions.Count);
        Assert.Equal(4, r.Mesh.Topology.BoundaryEdges.Count);
    }

    [Fact]
    public void DeletingAVertexRemovesItsThreePolygons()
    {
        var box = Box();
        var r = DeleteOps.Delete(box, SubLevel.Vertex, SubSelection.Empty.WithVertices(new[] { 0 }));
        AssertValid(r.Mesh);
        Assert.Equal(3, r.Mesh.Faces.Count);
        Assert.Equal(7, r.Mesh.Positions.Count);
    }

    [Fact]
    public void DeleteWithNothingSelectedFails()
    {
        Assert.False(DeleteOps.Delete(Box(), SubLevel.Polygon, SubSelection.Empty).Success);
    }

    // ---- remove ----

    [Fact]
    public void RemovingAnInnerEdgeMergesTwoQuadsIntoAHexagon()
    {
        var plane = Plane(3);
        var interior = Enumerable.Range(0, plane.Positions.Count).Where(v => plane.Topology.FacesOfVertex(v).Count == 4).ToHashSet();
        var inner = plane.Topology.Edges.First(e => interior.Contains(e.A) && interior.Contains(e.B));
        var r = RemoveOps.RemoveEdges(plane, SubSelection.Empty.WithEdges(new[] { inner }));
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(8, r.Mesh.Faces.Count);
        Assert.Contains(r.Mesh.Faces, f => f.Count == 6);
    }

    [Fact]
    public void RemovingABorderEdgeIsRefused()
    {
        var plane = Plane(2);
        var border = plane.Topology.BoundaryEdges.First();
        Assert.False(RemoveOps.RemoveEdges(plane, SubSelection.Empty.WithEdges(new[] { border })).Success);
    }

    [Fact]
    public void RemovingAnInteriorVertexMergesItsPolygons()
    {
        var plane = Plane(2);
        int center = Enumerable.Range(0, plane.Positions.Count).First(v => plane.Topology.FacesOfVertex(v).Count == 4);
        var r = RemoveOps.RemoveVertices(plane, SubSelection.Empty.WithVertices(new[] { center }));
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Single(r.Mesh.Faces);
        Assert.Equal(8, r.Mesh.Faces[0].Count);
    }

    // ---- weld and collapse ----

    [Fact]
    public void WeldsCloseVerticesOnly()
    {
        var plane = Plane(2);
        var all = SubSelection.Empty.WithVertices(Enumerable.Range(0, plane.Positions.Count));
        Assert.False(WeldOps.Weld(plane, all, 0.0001f).Success);
        var r = WeldOps.Weld(plane, all, 100f);
        Assert.True(r.Success);
        Assert.Empty(r.Mesh.Faces); // everything collapsed into one point
    }

    [Fact]
    public void WeldToMovesTheGroupOntoTheTarget()
    {
        var plane = Plane(2);
        int a = plane.Faces[0].Vertices[0], b = plane.Faces[0].Vertices[1];
        var r = WeldOps.WeldTo(plane, SubSelection.Empty.WithVertices(new[] { a }), b);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(plane.Positions.Count - 1, r.Mesh.Positions.Count);
    }

    [Fact]
    public void CollapsingAnEdgeOfAPlaneRemovesIt()
    {
        var plane = Plane(2);
        var inner = plane.Topology.Edges.First(e => plane.Topology.FacesOfEdge(e).Count == 2);
        var r = WeldOps.Collapse(plane, SubLevel.Edge, SubSelection.Empty.WithEdges(new[] { inner }));
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(plane.Positions.Count - 1, r.Mesh.Positions.Count);
    }

    // ---- extrude, inset, bevel ----

    [Fact]
    public void ExtrudingABoxFaceAddsASideWall()
    {
        var box = Box();
        int top = TopFace(box);
        var r = ExtrudeOps.ExtrudeFaces(box, SubSelection.Empty.WithFaces(new[] { top }), 1f, 0f, ExtrudeMode.Group);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(10, r.Mesh.Faces.Count);
        Assert.Equal(12, r.Mesh.Positions.Count);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
        int newTop = Assert.Single(r.Selection.Faces);
        Assert.Equal(box.Bounds.Max.Y + 1f, r.Mesh.Bounds.Max.Y, 3);
        Assert.True(r.Mesh.Topology.FaceNormalVector(newTop).Y > 0);
    }

    [Fact]
    public void NegativeExtrudeGoesInward()
    {
        var box = Box();
        var r = ExtrudeOps.ExtrudeFaces(box, SubSelection.Empty.WithFaces(new[] { TopFace(box) }), -0.25f, 0f, ExtrudeMode.Group);
        AssertValid(r.Mesh);
        Assert.Equal(box.Bounds.Max.Y - 0.25f, r.Mesh.Selection(r.Selection).Max(p => p.Y), 3);
        Assert.True(r.Mesh.Topology.IsClosed);
    }

    [Fact]
    public void GroupAndByPolygonExtrudeOfTwoNeighboursDiffer()
    {
        var plane = Plane(2);
        var two = plane.Topology.FacesOfEdge(plane.Topology.Edges.First(e => plane.Topology.FacesOfEdge(e).Count == 2)).ToArray();
        var sel = SubSelection.Empty.WithFaces(two);
        var group = ExtrudeOps.ExtrudeFaces(plane, sel, 1f, 0f, ExtrudeMode.Group);
        var each = ExtrudeOps.ExtrudeFaces(plane, sel, 1f, 0f, ExtrudeMode.ByPolygon);
        AssertValid(group.Mesh);
        AssertValid(each.Mesh);
        Assert.Equal(plane.Faces.Count + 6, group.Mesh.Faces.Count);
        Assert.Equal(plane.Faces.Count + 8, each.Mesh.Faces.Count);
    }

    [Fact]
    public void InsetKeepsTheOuterPolygonsAndAddsARing()
    {
        var box = Box();
        int top = TopFace(box);
        var r = ExtrudeOps.Inset(box, SubSelection.Empty.WithFaces(new[] { top }), 0.1f, false);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(10, r.Mesh.Faces.Count);
        Assert.True(r.Mesh.Topology.IsClosed);
        var inner = r.Mesh.Selection(r.Selection).ToList();
        Assert.All(inner, p => Assert.InRange(MathF.Abs(p.X), 0f, 0.5f - 0.05f));
    }

    [Fact]
    public void BevelIsExtrudeWithOutline()
    {
        var box = Box();
        var r = ExtrudeOps.ExtrudeFaces(box, SubSelection.Empty.WithFaces(new[] { TopFace(box) }), 0.2f, 0.1f, ExtrudeMode.Group);
        AssertValid(r.Mesh);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
        Assert.Equal(box.Bounds.Max.Y + 0.2f, r.Mesh.Bounds.Max.Y, 3);
    }

    [Fact]
    public void ExtrudeBorderAddsOneQuadPerEdge()
    {
        var plane = Plane(2);
        var sel = SubSelection.Empty.WithEdges(plane.Topology.BoundaryEdges);
        var r = ExtrudeOps.ExtrudeBorder(plane, sel, 0.5f, 0.2f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(plane.Faces.Count + 8, r.Mesh.Faces.Count);
        Assert.Equal(8, r.Selection.Edges.Count);
    }

    [Fact]
    public void ExtrudeBorderIgnoresInnerEdges()
    {
        var plane = Plane(2);
        var inner = plane.Topology.Edges.First(e => plane.Topology.FacesOfEdge(e).Count == 2);
        Assert.False(ExtrudeOps.ExtrudeBorder(plane, SubSelection.Empty.WithEdges(new[] { inner }), 1f, 0f).Success);
    }

    // ---- chamfer ----

    [Fact]
    public void ChamferOneBoxEdge()
    {
        var box = Box();
        var r = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(new[] { TopFrontEdge(box) }), 0.1f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
        Assert.Equal(7, r.Mesh.Faces.Count);
        Assert.Equal(10, r.Mesh.Positions.Count);
    }

    [Fact]
    public void ChamferEveryBoxEdge()
    {
        var box = Box();
        var r = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(box.Topology.Edges), 0.1f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(26, r.Mesh.Faces.Count);
        Assert.Equal(24, r.Mesh.Positions.Count);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
    }

    [Fact]
    public void ChamferTheEquatorLoop()
    {
        var box = Box(2);
        var equator = box.Topology.Edges.Where(e => MathF.Abs(box.Positions[e.A].Y - 0.5f * (box.Bounds.Min.Y + box.Bounds.Max.Y)) < 1e-4f && MathF.Abs(box.Positions[e.B].Y - 0.5f * (box.Bounds.Min.Y + box.Bounds.Max.Y)) < 1e-4f).ToList();
        Assert.Equal(8, equator.Count);
        var r = ChamferOps.ChamferEdges(box, SubSelection.Empty.WithEdges(equator), 0.05f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
    }

    [Fact]
    public void ChamferABoxCornerVertex()
    {
        var box = Box();
        var r = ChamferOps.ChamferVertices(box, SubSelection.Empty.WithVertices(new[] { 0 }), 0.1f);
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(7, r.Mesh.Faces.Count);
        Assert.Equal(10, r.Mesh.Positions.Count);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
    }

    [Fact]
    public void ChamferRefusesAnOpenBorder()
    {
        var plane = Plane(2);
        var r = ChamferOps.ChamferEdges(plane, SubSelection.Empty.WithEdges(plane.Topology.BoundaryEdges.Take(1)), 0.1f);
        Assert.False(r.Success);
        Assert.Same(plane, r.Mesh);
    }

    // ---- connect ----

    [Fact]
    public void ConnectTheEquatorRingOfABox()
    {
        var box = Box(2);
        float mid = 0.5f * (box.Bounds.Min.Y + box.Bounds.Max.Y);
        // The vertical edges of one side polygon row: connect the ring that goes around at one quarter height.
        var vertical = box.Topology.Edges.Where(e => MathF.Abs(box.Positions[e.A].X - box.Positions[e.B].X) < 1e-5f && MathF.Abs(box.Positions[e.A].Z - box.Positions[e.B].Z) < 1e-5f && MathF.Abs(box.Positions[e.A].Y - box.Positions[e.B].Y) > 1e-4f && box.Positions[e.A].Y < mid + 1e-4f && box.Positions[e.B].Y < mid + 1e-4f).ToList();
        Assert.Equal(8, vertical.Count);
        foreach (int segments in new[] { 1, 2 })
        {
            var r = ConnectOps.ConnectEdges(box, SubSelection.Empty.WithEdges(vertical), segments);
            Assert.True(r.Success, r.Message);
            AssertValid(r.Mesh);
            Assert.True(r.Mesh.Topology.IsClosed);
            Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
            Assert.Equal(box.Faces.Count + 8 * segments, r.Mesh.Faces.Count);
            Assert.Equal(8 * segments, r.Selection.Edges.Count);
        }
    }

    [Fact]
    public void ConnectWithOneEdgeOnlyInsertsAVertex()
    {
        var plane = Plane(1);
        var edge = plane.Topology.BoundaryEdges.First();
        var r = ConnectOps.ConnectEdges(plane, SubSelection.Empty.WithEdges(new[] { edge }), 1);
        AssertValid(r.Mesh);
        Assert.Equal(1, r.Mesh.Faces.Count);
        Assert.Equal(5, r.Mesh.Faces[0].Count);
    }

    [Fact]
    public void ConnectOppositeVerticesSplitsAQuadInTwo()
    {
        var plane = Plane(1);
        var face = plane.Faces[0];
        var r = ConnectOps.ConnectVertices(plane, SubSelection.Empty.WithVertices(new[] { face.Vertices[0], face.Vertices[2] }));
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.Equal(2, r.Mesh.Faces.Count);
        Assert.All(r.Mesh.Faces, f => Assert.Equal(3, f.Count));
    }

    [Fact]
    public void ConnectNeighbouringVerticesIsRefused()
    {
        var plane = Plane(1);
        var face = plane.Faces[0];
        Assert.False(ConnectOps.ConnectVertices(plane, SubSelection.Empty.WithVertices(new[] { face.Vertices[0], face.Vertices[1] })).Success);
    }

    // ---- cap and flip ----

    [Fact]
    public void CapClosesABoxWithAMissingFace()
    {
        var box = Box();
        var open = DeleteOps.Delete(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0 })).Mesh;
        var r = CapOps.CapBorders(open, SubSelection.Empty.WithEdges(open.Topology.BoundaryEdges.Take(1)));
        Assert.True(r.Success, r.Message);
        AssertValid(r.Mesh);
        Assert.True(r.Mesh.Topology.IsClosed);
        Assert.Equal(2, r.Mesh.Topology.EulerCharacteristic);
        Assert.Equal(6, r.Mesh.Faces.Count);
    }

    [Fact]
    public void CapNeedsABorder()
    {
        var box = Box();
        Assert.False(CapOps.CapBorders(box, SubSelection.Empty.WithEdges(box.Topology.Edges.Take(1))).Success);
    }

    [Fact]
    public void FlipReversesTheNormal()
    {
        var box = Box();
        var r = FlipOps.Flip(box, SubSelection.Empty.WithFaces(new[] { 0 }));
        Assert.Equal(box.Faces.Count, r.Mesh.Faces.Count);
        Assert.True(Vector3.Dot(box.Topology.FaceNormalVector(0), r.Mesh.Topology.FaceNormalVector(0)) < 0);
        Assert.True(Vector3.Dot(box.Topology.FaceNormalVector(1), r.Mesh.Topology.FaceNormalVector(1)) > 0);
    }

    // ---- merge and extract ----

    [Fact]
    public void ExtractSplitsPolygonsAndAttachJoinsThemAgain()
    {
        var box = Box();
        var (extracted, remainder) = MeshMerge.Extract(box, new[] { 0, 1 });
        AssertValid(extracted);
        AssertValid(remainder);
        Assert.Equal(2, extracted.Faces.Count);
        Assert.Equal(4, remainder.Faces.Count);
        var joined = MeshMerge.Attach(remainder, extracted, Matrix4x4.CreateTranslation(5, 0, 0));
        AssertValid(joined);
        Assert.Equal(6, joined.Faces.Count);
    }

    // ---- UV ----

    [Fact]
    public void AffineUvContinuesThePolygonMapping()
    {
        var box = Box();
        var face = box.Faces[0];
        var affine = FaceUv.Affine(box.Positions, face);
        for (int i = 0; i < face.Count; ++i)
        {
            var uv = affine(box.Positions[face.Vertices[i]]);
            Assert.Equal(face.Uv[i].X, uv.X, 4);
            Assert.Equal(face.Uv[i].Y, uv.Y, 4);
        }
    }

    [Fact]
    public void PlanarUvsAreFinite()
    {
        var uv = FaceUv.Planar(new[] { Vector3.Zero, Vector3.UnitX, new Vector3(1, 0, 1), Vector3.UnitZ });
        Assert.All(uv, u => Assert.True(float.IsFinite(u.X) && float.IsFinite(u.Y)));
    }

    // ---- registry ----

    [Fact]
    public void EveryOperationRunsAtItsLevelsOnABox()
    {
        var box = Box(2);
        foreach (var op in EditOperations.All)
            foreach (var level in op.Levels)
            {
                var selection = level switch
                {
                    SubLevel.Vertex => SubSelection.Empty.WithVertices(new[] { 0 }),
                    SubLevel.Polygon or SubLevel.Element => SubSelection.Empty.WithFaces(new[] { 0 }),
                    SubLevel.Border => SubSelection.Empty.WithEdges(box.Topology.Edges.Take(1)),
                    _ => SubSelection.Empty.WithEdges(box.Topology.Edges.Take(1)),
                };
                var r = op.Run0(box, level, selection);
                // Flipping one polygon of a closed mesh makes the winding inconsistent on purpose.
                if (op.Id != "flip")
                    Assert.Empty(r.Mesh.Validate());
            }
    }

    [Fact]
    public void OperationIdsAreUniqueAndHaveCommandIds()
    {
        Assert.Equal(EditOperations.All.Count, EditOperations.All.Select(o => o.Id).Distinct().Count());
        Assert.Equal("sub.op.extrude", EditOperations.CommandId("extrude"));
    }

    // ---- document ----

    [Fact]
    public void ReplaceMeshWithOneKeyIsOneUndoStep()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.EnterSubObject(SubLevel.Polygon, out _);
        var original = doc.Find(o.Id)!.Mesh;
        var sel = SubSelection.Empty.WithFaces(new[] { TopFace(original) });
        doc.SetSubSelection(sel);
        doc.BreakCoalescing();
        foreach (float h in new[] { 0.1f, 0.2f, 0.3f })
        {
            var r = ExtrudeOps.ExtrudeFaces(original, sel, h, 0f, ExtrudeMode.Group);
            doc.ReplaceMesh(o.Id, r.Mesh, r.Selection, "Extrude", "caddy");
        }
        Assert.Equal(10, doc.Find(o.Id)!.Mesh.Faces.Count);
        Assert.True(doc.Undo());
        Assert.Equal(original.Faces.Count, doc.Find(o.Id)!.Mesh.Faces.Count);
        Assert.True(doc.SubSelection.Equals(sel));
    }

    [Fact]
    public void ReplaceMeshClampsTheSelection()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.EnterSubObject(SubLevel.Polygon, out _);
        var small = Plane(1);
        doc.ReplaceMesh(o.Id, small, SubSelection.Empty.WithFaces(new[] { 0, 5 }), "Replace");
        Assert.Equal(new[] { 0 }, doc.SubSelection.Faces.ToArray());
    }

    [Fact]
    public void DetachMakesANewObjectInOneUndoStep()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), new Vector3(1, 2, 3));
        var created = doc.Detach(o.Id, new[] { 0, 1 }, "Part");
        Assert.NotNull(created);
        Assert.Equal(2, doc.ObjectCount);
        Assert.Equal(4, doc.Find(o.Id)!.Mesh.Faces.Count);
        Assert.Equal(2, created!.Mesh.Faces.Count);
        Assert.Equal(o.Position, created.Position);
        Assert.True(doc.Undo());
        Assert.Equal(1, doc.ObjectCount);
        Assert.Equal(6, doc.Find(o.Id)!.Mesh.Faces.Count);
    }

    [Fact]
    public void DetachRefusesEverythingOrNothing()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        Assert.Null(doc.Detach(o.Id, Enumerable.Range(0, 6)));
        Assert.Null(doc.Detach(o.Id, Array.Empty<int>()));
    }

    [Fact]
    public void AttachMergesObjectsIntoTheFirstOne()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new BoxParams(), new Vector3(3, 0, 0));
        var merged = doc.Attach(new[] { a.Id, b.Id });
        Assert.NotNull(merged);
        Assert.Equal(1, doc.ObjectCount);
        Assert.Equal(12, merged!.Mesh.Faces.Count);
        Assert.Equal(3.5f, merged.Mesh.Bounds.Max.X, 3);
        Assert.True(doc.Undo());
        Assert.Equal(2, doc.ObjectCount);
    }
}

internal static class OpsTestExtensions
{
    /// <summary>The positions of the vertices of the selected polygons.</summary>
    public static IEnumerable<Vector3> Selection(this PolyMesh mesh, SubSelection selection) =>
        selection.Faces.SelectMany(f => mesh.Faces[f].Vertices).Distinct().Select(v => mesh.Positions[v]);
}
