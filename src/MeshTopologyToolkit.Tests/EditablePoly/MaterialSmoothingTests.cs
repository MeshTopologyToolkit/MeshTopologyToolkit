using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class MaterialSmoothingTests
{
    private static PolyMesh Box() => PrimitiveBuilder.Build(new BoxParams());

    private static bool IsFlat(PolyMesh mesh)
    {
        var normals = Shading.CornerNormals(mesh);
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var flat = mesh.Topology.FaceNormal(f);
            if (normals[f].Any(n => Vector3.Distance(n, flat) > 1e-4f))
                return false;
        }
        return true;
    }

    // ---- document materials ----

    [Fact]
    public void AddSetAndRemoveMaterialsAreUndoable()
    {
        var doc = new PolyDocument();
        int id = doc.AddMaterial("Red", new Vector4(1, 0, 0, 1));
        Assert.Equal(2, id);
        doc.SetMaterial(id, name: "Dark Red");
        Assert.Equal("Dark Red", doc.Materials[1].Name);
        Assert.True(doc.Undo());
        Assert.Equal("Red", doc.Materials[1].Name);
        Assert.True(doc.Undo());
        Assert.Single(doc.Materials);
    }

    [Fact]
    public void ColourDragIsOneUndoStep()
    {
        var doc = new PolyDocument();
        int id = doc.AddMaterial("A", Vector4.One);
        doc.BreakCoalescing();
        foreach (float g in new[] { 0.9f, 0.8f, 0.7f })
            doc.SetMaterial(id, color: new Vector4(g, g, g, 1), coalesceKey: "mat");
        Assert.True(doc.Undo());
        Assert.Equal(Vector4.One, doc.Materials[1].Color);
        Assert.Equal(2, doc.Materials.Count);
    }

    [Fact]
    public void RemovingAMaterialRemapsPolygonsInEveryObject()
    {
        var doc = new PolyDocument();
        doc.AddMaterial("B", Vector4.One);
        doc.AddMaterial("C", Vector4.One);
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new BoxParams(), new Vector3(3, 0, 0));
        doc.ReplaceMeshes(new[]
        {
            (a.Id, MaterialOps.SetMaterialId(a.Mesh, new[] { 0 }, 2, SubSelection.Empty).Mesh),
            (b.Id, MaterialOps.SetMaterialId(b.Mesh, new[] { 0, 1 }, 3, SubSelection.Empty).Mesh),
        }, "Assign");
        Assert.True(doc.RemoveMaterial(2));
        Assert.Equal(2, doc.Materials.Count);
        Assert.Equal(1, doc.Find(a.Id)!.Mesh.Faces[0].MaterialId);
        Assert.Equal(2, doc.Find(b.Id)!.Mesh.Faces[0].MaterialId);
        Assert.True(doc.Undo());
        Assert.Equal(3, doc.Materials.Count);
        Assert.Equal(2, doc.Find(a.Id)!.Mesh.Faces[0].MaterialId);
        Assert.Equal(3, doc.Find(b.Id)!.Mesh.Faces[0].MaterialId);
    }

    [Fact]
    public void TheLastMaterialCannotBeRemoved()
    {
        Assert.False(new PolyDocument().RemoveMaterial(1));
    }

    // ---- material ids ----

    [Fact]
    public void SetMaterialIdChangesOnlyTheSelectedPolygons()
    {
        var r = MaterialOps.SetMaterialId(Box(), new[] { 1, 2 }, 3, SubSelection.Empty);
        Assert.Empty(r.Mesh.Validate());
        Assert.Equal(new[] { 1, 3, 3, 4, 5, 6 }, r.Mesh.Faces.Select(f => f.MaterialId).ToArray());
        Assert.False(MaterialOps.SetMaterialId(Box(), new[] { 0 }, 0, SubSelection.Empty).Success);
    }

    [Fact]
    public void SelectByMaterialAndUsedIds()
    {
        var mesh = MaterialOps.SetMaterialId(Box(), new[] { 0, 4 }, 9, SubSelection.Empty).Mesh;
        var r = MaterialOps.SelectByMaterial(mesh, 9, SubSelection.Empty);
        Assert.Equal(new[] { 0, 4 }, r.Selection.Faces.OrderBy(f => f).ToArray());
        Assert.False(MaterialOps.SelectByMaterial(mesh, 99, SubSelection.Empty).Success);
        var used = MaterialOps.UsedMaterialIds(mesh);
        Assert.Equal(2, used[9]);
        Assert.Equal(6, used.Values.Sum());
    }

    [Fact]
    public void MaterialIdsSurviveExtrude()
    {
        var box = MaterialOps.SetMaterialId(Box(), null, 2, SubSelection.Empty).Mesh;
        var r = ExtrudeOps.ExtrudeFaces(box, SubSelection.Empty.WithFaces(new[] { 0 }), 0.3f, 0f, ExtrudeMode.Group);
        Assert.All(r.Mesh.Faces, f => Assert.Equal(2, f.MaterialId));
    }

    // ---- smoothing ----

    [Fact]
    public void SmoothingBitsToggleIndependently()
    {
        var mesh = Box();
        var on = SmoothingOps.SetGroup(mesh, new[] { 0, 1 }, 2, true, SubSelection.Empty).Mesh;
        on = SmoothingOps.SetGroup(on, new[] { 1 }, 0, true, SubSelection.Empty).Mesh;
        Assert.Equal(4u, on.Faces[0].SmoothingGroups);
        Assert.Equal(5u, on.Faces[1].SmoothingGroups);
        var off = SmoothingOps.SetGroup(on, new[] { 1 }, 2, false, SubSelection.Empty).Mesh;
        Assert.Equal(1u, off.Faces[1].SmoothingGroups);
        Assert.Equal(0u, SmoothingOps.Clear(off, null, SubSelection.Empty).Mesh.Faces[1].SmoothingGroups);
        Assert.Equal(new[] { 0, 1 }, SmoothingOps.SelectByGroup(on, 2, SubSelection.Empty).Selection.Faces.OrderBy(f => f).ToArray());
    }

    [Fact]
    public void AutoSmoothKeepsABoxHardAtFortyFiveDegrees()
    {
        var r = SmoothingOps.AutoSmooth(Box(), null, 45f, SubSelection.Empty);
        Assert.True(r.Success);
        Assert.True(IsFlat(r.Mesh));
    }

    [Fact]
    public void AutoSmoothMakesABoxOnePatchAtOneHundredDegrees()
    {
        var r = SmoothingOps.AutoSmooth(Box(), null, 100f, SubSelection.Empty);
        Assert.False(IsFlat(r.Mesh));
        Assert.Single(r.Mesh.Faces.Select(f => f.SmoothingGroups).Distinct());
        Assert.NotEqual(0u, r.Mesh.Faces[0].SmoothingGroups);
    }

    [Fact]
    public void AutoSmoothASphereIsOneSmoothPatch()
    {
        var sphere = PrimitiveBuilder.Build(new SphereParams());
        var r = SmoothingOps.AutoSmooth(sphere, null, 45f, SubSelection.Empty);
        Assert.Single(r.Mesh.Faces.Select(f => f.SmoothingGroups).Distinct());
        Assert.NotEqual(0u, r.Mesh.Faces[0].SmoothingGroups);
    }

    [Fact]
    public void AutoSmoothACylinderSeparatesSideAndCaps()
    {
        var cylinder = PrimitiveBuilder.Build(new CylinderParams { Sides = 16 });
        var r = SmoothingOps.AutoSmooth(cylinder, null, 45f, SubSelection.Empty);
        var topology = r.Mesh.Topology;
        var sides = Enumerable.Range(0, r.Mesh.Faces.Count).Where(f => MathF.Abs(topology.FaceNormal(f).Y) < 0.1f).Select(f => r.Mesh.Faces[f].SmoothingGroups).Distinct().ToList();
        Assert.Single(sides);
        Assert.NotEqual(0u, sides[0]);
        foreach (var f in Enumerable.Range(0, r.Mesh.Faces.Count).Where(f => MathF.Abs(topology.FaceNormal(f).Y) > 0.9f))
            Assert.Equal(0u, r.Mesh.Faces[f].SmoothingGroups & sides[0]);
    }

    [Fact]
    public void AutoSmoothTouchesOnlyTheSelectedPolygons()
    {
        var sphere = PrimitiveBuilder.Build(new SphereParams());
        var r = SmoothingOps.AutoSmooth(sphere, new[] { 0, 1, 2, 3 }, 90f, SubSelection.Empty);
        Assert.Equal(sphere.Faces[sphere.Faces.Count - 1].SmoothingGroups, r.Mesh.Faces[sphere.Faces.Count - 1].SmoothingGroups);
    }

    // ---- object level, files, registry ----

    [Fact]
    public void ObjectLevelAutoSmoothIsOneUndoStep()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new BoxParams(), new Vector3(3, 0, 0));
        doc.SetSelection(new[] { a.Id, b.Id });
        Assert.Null(ObjectOps.ApplyToSelected(doc, "Auto Smooth", m => SmoothingOps.AutoSmooth(m, null, 100f, SubSelection.Empty)));
        Assert.NotEqual(0u, doc.Find(a.Id)!.Mesh.Faces[0].SmoothingGroups);
        Assert.NotEqual(0u, doc.Find(b.Id)!.Mesh.Faces[0].SmoothingGroups);
        Assert.True(doc.Undo());
        Assert.Equal(0u, doc.Find(a.Id)!.Mesh.Faces[0].SmoothingGroups);
        Assert.Equal(0u, doc.Find(b.Id)!.Mesh.Faces[0].SmoothingGroups);
    }

    [Fact]
    public void IdsAndGroupsSurviveSave()
    {
        var doc = new PolyDocument();
        doc.AddMaterial("B", Vector4.One);
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var mesh = SmoothingOps.SetGroup(MaterialOps.SetMaterialId(o.Mesh, new[] { 0 }, 2, SubSelection.Empty).Mesh, new[] { 0 }, 5, true, SubSelection.Empty).Mesh;
        doc.ReplaceMeshes(new[] { (o.Id, mesh) }, "Edit");
        var loaded = PolySceneSerializer.Deserialize(PolySceneSerializer.Serialize(doc));
        Assert.Equal(2, loaded.Objects[0].Mesh.Faces[0].MaterialId);
        Assert.Equal(32u, loaded.Objects[0].Mesh.Faces[0].SmoothingGroups);

    }

    [Fact]
    public void RegistryRunsTheNewOperationsAndKeysStayConflictFree()
    {
        foreach (var id in new[] { "setMaterialId", "selectMaterialId", "smoothAuto", "smoothClear" })
        {
            var op = EditOperations.Find(id)!;
            var r = op.Run0(Box(), SubLevel.Polygon, SubSelection.Empty.WithFaces(new[] { 0 }));
            Assert.Empty(r.Mesh.Validate());
        }
        Assert.Empty(MeshTopologyToolkit.EditablePoly.Input.KeyBindings.CreateDefault().FindConflicts());
    }
}
