using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class UvTests
{
    private static PolyMesh Box() => PrimitiveBuilder.Build(new BoxParams());
    private static PolyMesh Cylinder() => PrimitiveBuilder.Build(new CylinderParams());
    private static PolyMesh Sphere() => PrimitiveBuilder.Build(new SphereParams());

    private static bool Finite(PolyMesh m) => m.Faces.All(f => f.Uv.All(u => float.IsFinite(u.X) && float.IsFinite(u.Y)));
    private static bool SameGeometry(PolyMesh a, PolyMesh b) =>
        a.Positions.SequenceEqual(b.Positions) && a.Faces.Select(f => f.Vertices.ToArray()).Zip(b.Faces.Select(f => f.Vertices.ToArray())).All(p => p.First.SequenceEqual(p.Second));

    private static float UvArea(PolyFace f)
    {
        float a = 0;
        for (int i = 0; i < f.Count; ++i)
        {
            var p = f.Uv[i];
            var q = f.Uv[(i + 1) % f.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        return MathF.Abs(a) * 0.5f;
    }

    [Fact]
    public void PlanarMapsPlanePositions()
    {
        var plane = PrimitiveBuilder.Build(new PlaneParams());
        var gizmo = new UvGizmo(Matrix4x4.Identity, Vector2.One, Vector2.Zero, 0f, false, false);
        var mapped = UvMapping.Planar(plane, null, gizmo);
        for (int f = 0; f < mapped.Faces.Count; ++f)
            for (int c = 0; c < mapped.Faces[f].Count; ++c)
            {
                var p = mapped.Positions[mapped.Faces[f].Vertices[c]];
                Assert.Equal(p.X + 0.5f, mapped.Faces[f].Uv[c].X, 1e-4f);
            }
        Assert.True(SameGeometry(plane, mapped));
    }

    [Fact]
    public void GizmoTilingOffsetAndFlip()
    {
        var g = new UvGizmo(Matrix4x4.Identity, new Vector2(2, 3), new Vector2(0.5f, 0.25f), 0f, true, false);
        var r = g.Finish(new Vector2(1, 1));
        Assert.Equal(-2f + 0.5f, r.X, 1e-5f);
        Assert.Equal(3.25f, r.Y, 1e-5f);
        var rot = new UvGizmo(Matrix4x4.Identity, Vector2.One, Vector2.Zero, 90f, false, false).Finish(new Vector2(1, 0));
        Assert.Equal(0f, rot.X, 1e-5f);
        Assert.Equal(1f, rot.Y, 1e-5f);
    }

    [Fact]
    public void BoxMapFilledGizmoGivesEverySideTheFullSquare()
    {
        var box = Box();
        var gizmo = UvGizmo.Around(box, null, 2, true, Vector2.One, Vector2.Zero, 0f);
        var mapped = UvMapping.Box(box, null, gizmo);
        Assert.True(Finite(mapped));
        foreach (var f in mapped.Faces)
            Assert.Equal(1f, UvArea(f), 1e-3f);
        Assert.Empty(mapped.Validate());
        Assert.True(SameGeometry(box, mapped));
    }

    [Fact]
    public void MappingOnlyTouchesTheChosenPolygons()
    {
        var box = Box();
        var mapped = UvMapping.Planar(box, new[] { 0 }, UvGizmo.Identity);
        for (int f = 1; f < box.Faces.Count; ++f)
            Assert.Equal(box.Faces[f].Uv, mapped.Faces[f].Uv);
    }

    [Fact]
    public void CylindricalMapHasNoSmearedPolygons()
    {
        var cyl = Cylinder();
        var mapped = UvMapping.Cylindrical(cyl, null, UvGizmo.Around(cyl, null, 1, true, Vector2.One, Vector2.Zero, 0f));
        Assert.True(Finite(mapped));
        foreach (var f in mapped.Faces.Where(f => f.Count < 12)) // caps are polygons around the axis
            Assert.True(f.Uv.Max(u => u.X) - f.Uv.Min(u => u.X) <= 0.5f + 1e-4f);
        Assert.True(mapped.Faces.SelectMany(f => f.Uv).Max(u => u.X) - mapped.Faces.SelectMany(f => f.Uv).Min(u => u.X) >= 0.9f);
    }

    [Fact]
    public void SphericalMapHasNoSmearedPolygons()
    {
        var sphere = Sphere();
        var mapped = UvMapping.Spherical(sphere, null, UvGizmo.Around(sphere, null, 1, false, Vector2.One, Vector2.Zero, 0f));
        Assert.True(Finite(mapped));
        foreach (var f in mapped.Faces)
            Assert.True(f.Uv.Max(u => u.X) - f.Uv.Min(u => u.X) <= 0.5f + 1e-4f);
    }

    [Fact]
    public void FlattenBoxMakesSixChartsInsideTheSquare()
    {
        var box = Box();
        var (mesh, charts) = UvFlatten.Flatten(box, null, 45f, null, 0.01f);
        Assert.Equal(6, charts.Count);
        Assert.True(Finite(mesh));
        foreach (var uv in mesh.Faces.SelectMany(f => f.Uv))
        {
            Assert.InRange(uv.X, -1e-4f, 1.0001f);
            Assert.InRange(uv.Y, -1e-4f, 1.0001f);
        }
        Assert.Equal(6, UvPack.Islands(mesh).Count);
        Assert.True(SameGeometry(box, mesh));
    }

    [Fact]
    public void FlattenChartsDoNotOverlap()
    {
        var (mesh, charts) = UvFlatten.Flatten(Box(), null, 45f, null, 0.02f);
        var rects = charts.Select(c => (Min: new Vector2(c.Faces.SelectMany(f => mesh.Faces[f].Uv).Min(u => u.X), c.Faces.SelectMany(f => mesh.Faces[f].Uv).Min(u => u.Y)),
                                         Max: new Vector2(c.Faces.SelectMany(f => mesh.Faces[f].Uv).Max(u => u.X), c.Faces.SelectMany(f => mesh.Faces[f].Uv).Max(u => u.Y)))).ToList();
        for (int i = 0; i < rects.Count; ++i)
            for (int j = i + 1; j < rects.Count; ++j)
                Assert.False(rects[i].Min.X < rects[j].Max.X - 1e-5f && rects[j].Min.X < rects[i].Max.X - 1e-5f && rects[i].Min.Y < rects[j].Max.Y - 1e-5f && rects[j].Min.Y < rects[i].Max.Y - 1e-5f);
    }

    [Fact]
    public void FlattenSphereWithWideAngleIsOneChart()
    {
        var (mesh, charts) = UvFlatten.Flatten(Sphere(), null, 180f, null, 0.01f);
        Assert.Single(charts);
        Assert.True(Finite(mesh));
    }

    [Fact]
    public void FlattenKeepsDensityUniformPerChart()
    {
        var box = Box();
        var (mesh, charts) = UvFlatten.Flatten(box, null, 45f, null, 0f, false);
        var densities = charts.Select(c => UvPack.Density(mesh, c)).ToList();
        Assert.All(densities, d => Assert.Equal(densities[0], d, densities[0] * 1e-3f));
    }

    [Fact]
    public void NormalizeDensityEqualisesCharts()
    {
        var box = PrimitiveBuilder.Build(new BoxParams());
        var (mesh, charts) = UvFlatten.Flatten(box, null, 45f, null, 0.01f);
        // Distort: scale chart 0 up.
        var sel = UvEdit.CornersOf(mesh, charts[0].Faces);
        var distorted = UvEdit.Scale(mesh, sel, UvEdit.Center(mesh, sel), new Vector2(0.4f));
        var normalized = UvPack.NormalizeDensity(distorted, UvPack.Islands(distorted), 0.01f, true);
        var islands = UvPack.Islands(normalized);
        var d = islands.Select(c => UvPack.Density(normalized, c)).ToList();
        Assert.All(d, x => Assert.Equal(d[0], x, d[0] * 1e-3f));
    }

    [Fact]
    public void PackNeverOverlapsOrLeavesTheSquare()
    {
        var rng = new Random(7);
        for (int count = 1; count <= 30; count += 4)
        {
            // A strip of quads with random sizes, each its own island.
            var positions = new List<Vector3>();
            var faces = new List<PolyFace>();
            for (int i = 0; i < count; ++i)
            {
                int b = positions.Count;
                positions.AddRange(new[] { new Vector3(i * 3, 0, 0), new Vector3(i * 3 + 1, 0, 0), new Vector3(i * 3 + 1, 1, 0), new Vector3(i * 3, 1, 0) });
                float w = 0.1f + (float)rng.NextDouble() * 3, h = 0.1f + (float)rng.NextDouble() * 3;
                faces.Add(new PolyFace(new[] { b, b + 1, b + 2, b + 3 }, new[] { Vector2.Zero, new Vector2(w, 0), new Vector2(w, h), new Vector2(0, h) }));
            }
            var mesh = new PolyMesh(positions, faces);
            var packed = UvPack.Pack(mesh, UvPack.Islands(mesh), 0.01f, true);
            var rects = packed.Faces.Select(f => (Min: new Vector2(f.Uv.Min(u => u.X), f.Uv.Min(u => u.Y)), Max: new Vector2(f.Uv.Max(u => u.X), f.Uv.Max(u => u.Y)))).ToList();
            foreach (var r in rects)
            {
                Assert.InRange(r.Min.X, -1e-4f, 1.0001f);
                Assert.InRange(r.Min.Y, -1e-4f, 1.0001f);
                Assert.InRange(r.Max.X, -1e-4f, 1.0001f);
                Assert.InRange(r.Max.Y, -1e-4f, 1.0001f);
            }
            for (int i = 0; i < rects.Count; ++i)
                for (int j = i + 1; j < rects.Count; ++j)
                    Assert.False(rects[i].Min.X < rects[j].Max.X - 1e-5f && rects[j].Min.X < rects[i].Max.X - 1e-5f && rects[i].Min.Y < rects[j].Max.Y - 1e-5f && rects[j].Min.Y < rects[i].Max.Y - 1e-5f, $"overlap with {count} charts");
        }
    }

    [Fact]
    public void UvEditMath()
    {
        var box0 = Box();
        var plane = UvMapping.Box(box0, null, UvGizmo.Around(box0, null, 2, true, Vector2.One, Vector2.Zero, 0f));
        var all = UvEdit.CornersOf(plane, Enumerable.Range(0, plane.Faces.Count));
        var moved = UvEdit.Move(plane, all, new Vector2(1, 2));
        Assert.Equal(plane.Faces[0].Uv[0] + new Vector2(1, 2), moved.Faces[0].Uv[0]);
        var rot = UvEdit.Rotate(plane, all, Vector2.Zero, 180f);
        Assert.Equal(-plane.Faces[0].Uv[0].X, rot.Faces[0].Uv[0].X, 1e-5f);
        var flipped = UvEdit.Flip(plane, all, true);
        var b = UvEdit.Bounds(plane, all)!.Value;
        var fb = UvEdit.Bounds(flipped, all)!.Value;
        Assert.Equal(b.Min.X, fb.Min.X, 1e-5f);
        Assert.Equal(b.Max.X, fb.Max.X, 1e-5f);
        var fit = UvEdit.FitToSquare(plane, all, false);
        var ftb = UvEdit.Bounds(fit, all)!.Value;
        Assert.Equal(0f, ftb.Min.X, 1e-4f);
        Assert.Equal(1f, ftb.Max.Y, 1e-4f);
        Assert.Same(plane, UvEdit.Move(plane, new HashSet<(int, int)>(), Vector2.One));
    }

    [Fact]
    public void WeldAveragesCornersOfOneVertex()
    {
        var (mesh, _) = UvFlatten.Flatten(Box(), null, 45f, null, 0.01f);
        int v = mesh.Faces[0].Vertices[0];
        var corners = new HashSet<(int Face, int Corner)>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
            for (int c = 0; c < mesh.Faces[f].Count; ++c)
                if (mesh.Faces[f].Vertices[c] == v)
                    corners.Add((f, c));
        Assert.True(corners.Count >= 3);
        var welded = UvEdit.Weld(mesh, corners);
        var first = welded.Faces[corners.First().Face].Uv[corners.First().Corner];
        Assert.All(corners, k => Assert.True(Vector2.Distance(first, welded.Faces[k.Face].Uv[k.Corner]) < 1e-5f));
    }

    [Fact]
    public void PickingInUvSpace()
    {
        var box0 = Box();
        var plane = UvMapping.Box(box0, null, UvGizmo.Around(box0, null, 2, true, Vector2.One, Vector2.Zero, 0f));
        var faces = Enumerable.Range(0, plane.Faces.Count).ToList();
        var corner = plane.Faces[0].Uv[0];
        Assert.NotEmpty(MeshTopologyToolkit.EditablePoly.UvPicking.PickCorner(plane, faces, corner + new Vector2(0.001f), 0.01f));
        Assert.Empty(MeshTopologyToolkit.EditablePoly.UvPicking.PickCorner(plane, faces, new Vector2(50, 50), 0.01f));
        var edge = MeshTopologyToolkit.EditablePoly.UvPicking.PickEdge(plane, faces, (plane.Faces[0].Uv[0] + plane.Faces[0].Uv[1]) * 0.5f, 0.01f);
        Assert.True(edge.Count >= 2);
        var center = plane.Faces[0].Uv.Aggregate(Vector2.Zero, (a, b) => a + b) / plane.Faces[0].Count;
        Assert.Equal(plane.Faces[0].Count, MeshTopologyToolkit.EditablePoly.UvPicking.PickFace(plane, faces, center).Count);
        Assert.NotEmpty(MeshTopologyToolkit.EditablePoly.UvPicking.PickRect(plane, faces, new Vector2(-10), new Vector2(10), false));
        Assert.Empty(MeshTopologyToolkit.EditablePoly.UvPicking.PickRect(plane, faces, new Vector2(20), new Vector2(30), false));
    }

    [Fact]
    public void DocumentCornerUvDragIsOneUndoStep()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var before = doc.Objects.First(x => x.Id == o.Id).Mesh.Faces[0].Uv[0];
        for (int i = 1; i <= 5; ++i)
            doc.SetCornerUvs(o.Id, new Dictionary<(int, int), Vector2> { [(0, 0)] = before + new Vector2(i, 0) }, "Move UVs", "uvDrag");
        Assert.Equal(before + new Vector2(5, 0), doc.Objects.First(x => x.Id == o.Id).Mesh.Faces[0].Uv[0]);
        Assert.True(doc.Undo());
        Assert.Equal(before, doc.Objects.First(x => x.Id == o.Id).Mesh.Faces[0].Uv[0]);
    }

    [Fact]
    public void RegistryUvOperationsRunAndKeepGeometry()
    {
        foreach (var id in new[] { "uvPlanar", "uvBox", "uvCylindrical", "uvSpherical", "uvFlatten", "uvPack", "uvNormalize" })
        {
            var op = EditOperations.Find(id)!;
            Assert.NotNull(op);
            Assert.Contains(SubLevel.Polygon, op.Levels);
            var box = Box();
            var result = op.Run0(box, SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0, 1 }));
            Assert.True(result.Success, id);
            Assert.True(Finite(result.Mesh), id);
            Assert.True(SameGeometry(box, result.Mesh), id);
            Assert.Empty(result.Mesh.Validate());
        }
    }

    [Fact]
    public void CheckerKeyHasNoConflict()
    {
        Assert.Empty(MeshTopologyToolkit.EditablePoly.Input.KeyBindings.CreateDefault().FindConflicts());
    }
}
