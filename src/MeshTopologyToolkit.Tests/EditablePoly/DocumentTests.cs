using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class DocumentTests
{
    [Fact]
    public void AddingAPrimitiveSelectsItAndNamesItWithANumber()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new BoxParams(), Vector3.UnitX);
        Assert.Equal("Box001", a.Name);
        Assert.Equal("Box002", b.Name);
        Assert.Equal(new[] { b.Id }, doc.Selection);
        Assert.Equal(2, doc.ObjectCount);
    }

    [Fact]
    public void UndoAndRedoRestoreObjectsAndSelection()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new SphereParams(), Vector3.UnitX);
        Assert.Equal(new[] { "Create Sphere", "Create Box" }, doc.UndoNames);

        Assert.True(doc.Undo());
        Assert.Equal(1, doc.ObjectCount);
        Assert.Equal(new[] { a.Id }, doc.Selection);
        Assert.True(doc.Undo());
        Assert.Equal(0, doc.ObjectCount);
        Assert.Empty(doc.Selection);
        Assert.False(doc.Undo());

        Assert.True(doc.Redo());
        Assert.True(doc.Redo());
        Assert.Equal(2, doc.ObjectCount);
        Assert.Equal(new[] { b.Id }, doc.Selection);
        Assert.False(doc.Redo());
    }

    [Fact]
    public void RedoIsClearedByANewEdit()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.Undo();
        Assert.True(doc.CanRedo);
        doc.AddPrimitive(new PlaneParams(), Vector3.Zero);
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void IdsAreNotReusedAfterUndo()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.Undo();
        var b = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        Assert.Equal(a.Id, b.Id); // undo rewinds the counter with the rest of the state
        Assert.Equal("Box001", b.Name);
    }

    [Fact]
    public void ParameterEditsOfOneObjectMergeIntoOneStep()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new CylinderParams(), Vector3.Zero);
        var p = (CylinderParams)o.Primitive!;
        doc.SetPrimitive(o.Id, p with { Sides = 13 });
        doc.SetPrimitive(o.Id, p with { Sides = 14 });
        doc.SetPrimitive(o.Id, p with { Sides = 15 });
        Assert.Equal(2, doc.UndoNames.Count);
        Assert.Equal(15, ((CylinderParams)doc.Find(o.Id)!.Primitive!).Sides);
        Assert.Equal(15 + 2, doc.Find(o.Id)!.Mesh.Faces.Count);

        doc.Undo();
        Assert.Equal(12, ((CylinderParams)doc.Find(o.Id)!.Primitive!).Sides);
        Assert.Equal(14, doc.Find(o.Id)!.Mesh.Faces.Count);
    }

    [Fact]
    public void ChangingTheSelectionBreaksMerging()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new CylinderParams(), Vector3.Zero);
        var p = (CylinderParams)o.Primitive!;
        doc.SetPrimitive(o.Id, p with { Sides = 13 });
        doc.SelectNone();
        doc.SetPrimitive(o.Id, p with { Sides = 14 });
        Assert.Equal(3, doc.UndoNames.Count);
    }

    [Fact]
    public void ADifferentObjectOrKeyStartsANewStep()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.SetPrimitive(a.Id, new BoxParams { Width = 2 });
        doc.SetPrimitive(b.Id, new BoxParams { Width = 3 });
        Assert.Equal(4, doc.UndoNames.Count);
    }

    [Fact]
    public void ChangesThatDoNothingAreNotRecorded()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        int before = doc.UndoNames.Count;
        doc.SetPrimitive(o.Id, new BoxParams());
        doc.SetTransform(o.Id, position: Vector3.Zero);
        doc.Rename(o.Id, o.Name);
        Assert.Equal(before, doc.UndoNames.Count);
    }

    [Fact]
    public void SelectionChangesAreNotUndoSteps()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        int before = doc.UndoNames.Count;
        doc.SetSelection(new[] { a.Id });
        doc.SelectAll();
        doc.SelectNone();
        Assert.Equal(before, doc.UndoNames.Count);
    }

    [Fact]
    public void DeleteRemovesAndUndoBringsItBack()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var b = doc.AddPrimitive(new SphereParams(), Vector3.Zero);
        doc.Remove(new[] { a.Id });
        Assert.Equal(new[] { b.Id }, doc.Objects.Select(o => o.Id));
        Assert.Equal(new[] { b.Id }, doc.Selection);
        doc.Undo();
        Assert.Equal(new[] { a.Id, b.Id }, doc.Objects.Select(o => o.Id));
        Assert.Same(a, doc.Find(a.Id));
    }

    [Fact]
    public void DeletingTheSelectedObjectClearsTheSelection()
    {
        var doc = new PolyDocument();
        var a = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.Remove(new[] { a.Id });
        Assert.Empty(doc.Selection);
    }

    [Fact]
    public void ConvertToPolyKeepsTheMeshAndDropsTheParameters()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.ConvertToPoly(new[] { o.Id });
        var converted = doc.Find(o.Id)!;
        Assert.Null(converted.Primitive);
        Assert.Same(o.Mesh, converted.Mesh);
        doc.SetPrimitive(o.Id, new BoxParams { Width = 5 });
        Assert.Same(o.Mesh, doc.Find(o.Id)!.Mesh);
    }

    [Fact]
    public void TransformChangesMergeWhenGivenAKey()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.SetTransform(o.Id, position: new Vector3(1, 0, 0), coalesceKey: "move");
        doc.SetTransform(o.Id, position: new Vector3(2, 0, 0), coalesceKey: "move");
        Assert.Equal(2, doc.UndoNames.Count);
        doc.Undo();
        Assert.Equal(Vector3.Zero, doc.Find(o.Id)!.Position);
    }

    [Fact]
    public void LocalToWorldAppliesScaleThenRotationThenTranslation()
    {
        var o = new SceneObject(1, "x", new Vector3(10, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2), new Vector3(2, 1, 1),
            PolyMesh.Empty, null, Vector4.One);
        var p = Vector3.Transform(new Vector3(1, 0, 0), o.LocalToWorld);
        Assert.True(Vector3.Distance(p, new Vector3(10, 0, -2)) < 1e-4f);
    }

    [Fact]
    public void WorldBoundsFollowTheTransform()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), new Vector3(5, 0, 0));
        var bounds = o.WorldBounds;
        Assert.Equal(new Vector3(4.5f, 0, -0.5f), bounds.Min);
        Assert.Equal(new Vector3(5.5f, 1, 0.5f), bounds.Max);
    }

    [Fact]
    public void DirtyFollowsTheSavePoint()
    {
        var doc = new PolyDocument();
        Assert.False(doc.IsDirty);
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        Assert.True(doc.IsDirty);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        Assert.True(doc.IsDirty);
        doc.Undo();
        Assert.False(doc.IsDirty);
        doc.Undo();
        Assert.True(doc.IsDirty);
        doc.Redo();
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void ChangingTheConventionMakesTheDocumentDirtyButIsNotUndoable()
    {
        var doc = new PolyDocument();
        doc.Convention = CoordinateConvention.Max3ds;
        Assert.True(doc.IsDirty);
        Assert.False(doc.CanUndo);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void ImportAddsObjectsAndMaterialsInOneStep()
    {
        var doc = new PolyDocument();
        var box = PrimitiveBuilder.Build(new BoxParams());
        var imported = new ImportedScene(
            new[] { new ImportedObject("A", box, Vector3.Zero, Quaternion.Identity, Vector3.One), new ImportedObject("B", box, Vector3.UnitX, Quaternion.Identity, Vector3.One) },
            new[] { new DocMaterial("M1", Vector4.One), new DocMaterial("M2", Vector4.One), new DocMaterial("M3", Vector4.One), new DocMaterial("M4", Vector4.One), new DocMaterial("M5", Vector4.One), new DocMaterial("M6", Vector4.One) });
        var created = doc.Import(imported);
        Assert.Equal(2, created.Count);
        Assert.Equal(7, doc.Materials.Count);
        Assert.Equal(2, doc.Selection.Count);
        // IDs shift past the default material.
        Assert.Equal(2, created[0].Mesh.Faces.Min(f => f.MaterialId));
        Assert.Equal(1, doc.UndoNames.Count);
        doc.Undo();
        Assert.Equal(0, doc.ObjectCount);
        Assert.Single(doc.Materials);
    }

    [Fact]
    public void EventsFireForEditsUndoAndSelection()
    {
        var doc = new PolyDocument();
        int changed = 0, selection = 0, history = 0;
        doc.Changed += () => ++changed;
        doc.SelectionChanged += () => ++selection;
        doc.HistoryChanged += () => ++history;
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        Assert.Equal((1, 1, 1), (changed, selection, history));
        doc.SelectNone();
        Assert.Equal((1, 2), (changed, selection));
        doc.Undo();
        Assert.Equal(2, changed);
        doc.Redo();
        Assert.Equal(3, changed);
        doc.Rename(o.Id, "x");
        Assert.Equal(4, changed);
    }

    [Fact]
    public void LoadReplacesEverythingAndClearsHistory()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var other = new PolyDocument();
        var o = other.AddPrimitive(new SphereParams(), Vector3.UnitY);
        doc.Load(new[] { o }, other.Materials, CoordinateConvention.Max3ds, "a.polyscene.json");
        Assert.Equal(1, doc.ObjectCount);
        Assert.False(doc.CanUndo);
        Assert.False(doc.IsDirty);
        Assert.Equal("a.polyscene.json", doc.FilePath);
        Assert.Equal(CoordinateConvention.Max3ds, doc.Convention);
        Assert.Equal("Sphere002", doc.AddPrimitive(new SphereParams(), Vector3.Zero).Name);
    }

    [Fact]
    public void TheDepthLimitDropsTheOldestSteps()
    {
        var doc = new PolyDocument();
        for (int i = 0; i < 130; ++i)
            doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        Assert.Equal(100, doc.UndoNames.Count);
        doc.Undo(1000);
        Assert.Equal(30, doc.ObjectCount);
    }

    [Fact]
    public void UndoStepsCanBeUndoneTogether()
    {
        var doc = new PolyDocument();
        for (int i = 0; i < 5; ++i)
            doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.Undo(3);
        Assert.Equal(2, doc.ObjectCount);
    }

    [Fact]
    public void CancelledTransactionsRestoreTheState()
    {
        int value = 1;
        var stack = new UndoStack<object>(() => value, s => value = (int)s, (a, b) => (int)a == (int)b);
        var t = stack.Begin("x");
        value = 5;
        t.Cancel();
        Assert.Equal(1, value);
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void NestedTransactionsMakeOneEntry()
    {
        int value = 1;
        var stack = new UndoStack<object>(() => value, s => value = (int)s, (a, b) => (int)a == (int)b);
        var outer = stack.Begin("outer");
        var inner = stack.Begin("inner");
        Assert.True(inner.IsNested);
        value = 2;
        inner.Commit();
        value = 3;
        outer.Commit();
        Assert.Equal(new[] { "outer" }, stack.UndoNames);
        stack.Undo();
        Assert.Equal(1, value);
        stack.Redo();
        Assert.Equal(3, value);
    }
}
