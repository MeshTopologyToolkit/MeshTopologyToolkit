using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class EditingTests
{
    private static PolyDocument TwoBoxes(out SceneObject a, out SceneObject b)
    {
        var doc = new PolyDocument();
        a = doc.AddPrimitive(new BoxParams(), new Vector3(0, 0, 0));
        b = doc.AddPrimitive(new BoxParams(), new Vector3(0, 0, -5));
        return doc;
    }

    // ---- picking ----

    [Fact]
    public void RayPicksTheNearestObject()
    {
        var doc = TwoBoxes(out var a, out var b);
        var id = Picking.PickObject(doc.Objects, new Vector3(0, 0.5f, 10), -Vector3.UnitZ);
        Assert.Equal(a.Id, id);
        id = Picking.PickObject(doc.Objects, new Vector3(0, 0.5f, -10), Vector3.UnitZ);
        Assert.Equal(b.Id, id);
    }

    [Fact]
    public void RayMissesAndBackFacesCount()
    {
        var doc = TwoBoxes(out var a, out _);
        Assert.Null(Picking.PickObject(doc.Objects, new Vector3(5, 0.5f, 10), -Vector3.UnitZ));
        // Starting inside the box: the ray leaves through a back face and still hits.
        Assert.NotNull(Picking.Intersect(new Vector3(0, 0.5f, 0), Vector3.UnitZ, a.Mesh, a.LocalToWorld));
    }

    [Fact]
    public void PickingFollowsTheTransform()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.SetTransform(o.Id, new Vector3(10, 0, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4), new Vector3(1, 4, 1));
        var moved = doc.Find(o.Id)!;
        var t = Picking.Intersect(new Vector3(10, 3.5f, 10), -Vector3.UnitZ, moved.Mesh, moved.LocalToWorld);
        Assert.NotNull(t);
        // The rotated box is 4 units tall: a ray at height 3.5 hits it, at 4.5 it does not.
        Assert.Null(Picking.Intersect(new Vector3(10, 4.5f, 10), -Vector3.UnitZ, moved.Mesh, moved.LocalToWorld));
        Assert.Null(Picking.Intersect(new Vector3(0, 0.5f, 10), -Vector3.UnitZ, moved.Mesh, moved.LocalToWorld));
    }

    [Fact]
    public void RayDistanceIsInWorldUnits()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.SetTransform(o.Id, scale: new Vector3(2, 2, 2));
        var s = doc.Find(o.Id)!;
        var t = Picking.Intersect(new Vector3(0, 1, 10), -Vector3.UnitZ, s.Mesh, s.LocalToWorld);
        Assert.Equal(9f, t!.Value, 4);
    }

    private static Matrix4x4 TopDown() =>
        Matrix4x4.CreateLookAt(new Vector3(0, 100, 0), Vector3.Zero, -Vector3.UnitZ) * Matrix4x4.CreateOrthographic(20, 20, 0.1f, 200);

    [Fact]
    public void WindowNeedsEverythingInsideCrossingNeedsATouch()
    {
        var doc = TwoBoxes(out var a, out var b);
        var vp = TopDown();
        // The view is 20 wide; box A spans x -0.5..0.5, z -0.5..0.5 => ndc +-0.05. Box B is at z = -5 => ndc y about +0.5.
        var around = PickWith(doc, vp, new Vector2(-0.2f, -0.2f), new Vector2(0.2f, 0.2f), crossing: false);
        Assert.Equal(new[] { a.Id }, around);
        var touching = PickWith(doc, vp, new Vector2(0.02f, -0.2f), new Vector2(0.2f, 0.2f), crossing: true);
        Assert.Equal(new[] { a.Id }, touching);
        var window = PickWith(doc, vp, new Vector2(0.02f, -0.2f), new Vector2(0.2f, 0.2f), crossing: false);
        Assert.Empty(window);
        var both = PickWith(doc, vp, new Vector2(-1, -1), new Vector2(1, 1), crossing: false);
        Assert.Equal(2, both.Count);
        Assert.Equal(b.Id, both[1]);
    }

    private static IReadOnlyList<int> PickWith(PolyDocument doc, Matrix4x4 vp, Vector2 min, Vector2 max, bool crossing) =>
        Picking.PickRect(doc.Objects, vp, min, max, crossing);

    // ---- selection ----

    [Fact]
    public void SelectionModes()
    {
        var current = new[] { 1, 2 };
        Assert.Equal(new[] { 3 }, SelectionOps.Combine(current, new[] { 3 }, SelectMode.Replace));
        Assert.Equal(new[] { 1, 2, 3 }, SelectionOps.Combine(current, new[] { 2, 3 }, SelectMode.Add));
        Assert.Equal(new[] { 1, 3 }, SelectionOps.Combine(current, new[] { 2, 3 }, SelectMode.Toggle));
        Assert.Equal(new[] { 1 }, SelectionOps.Combine(current, new[] { 2, 9 }, SelectMode.Remove));
        Assert.Empty(SelectionOps.Combine(current, Array.Empty<int>(), SelectMode.Replace));
    }

    // ---- transform maths ----

    private static readonly ObjectTransform Identity = new(Vector3.Zero, Quaternion.Identity, Vector3.One);

    [Fact]
    public void FramesFollowTheSystem()
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var world = TransformOps.FrameAxes(RefCoordSystem.World, q, Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, false);
        Assert.Equal(Vector3.UnitX, world[0]);
        var local = TransformOps.FrameAxes(RefCoordSystem.Local, q, Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, false);
        Assert.True(Vector3.Distance(local[0], -Vector3.UnitZ) < 1e-5f);
        var screen = TransformOps.FrameAxes(RefCoordSystem.Screen, q, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, true);
        Assert.Equal(Vector3.UnitZ, screen[0]);
        Assert.Equal(Vector3.UnitX, screen[2]);
        // View is Screen in orthographic views and World in perspective.
        Assert.Equal(screen[0], TransformOps.FrameAxes(RefCoordSystem.View, q, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, true)[0]);
        Assert.Equal(Vector3.UnitX, TransformOps.FrameAxes(RefCoordSystem.View, q, Vector3.UnitZ, Vector3.UnitY, -Vector3.UnitX, false)[0]);
    }

    [Fact]
    public void WorldFrameFollowsTheDisplayAxesOfTheConvention()
    {
        var c = CoordinateConvention.Max3ds;
        var display = new[] { c.AxisDirection(0), c.AxisDirection(1), c.AxisDirection(2) };
        var world = TransformOps.FrameAxes(RefCoordSystem.World, display, Quaternion.Identity, Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, false);
        // Max: the display Z axis is the canonical up (+Y), so the blue gizmo axis points up.
        Assert.True(Vector3.Distance(world[2], Vector3.UnitY) < 1e-5f);
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var local = TransformOps.FrameAxes(RefCoordSystem.Local, display, q, Vector3.UnitX, Vector3.UnitY, -Vector3.UnitZ, false);
        Assert.True(Vector3.Distance(local[2], Vector3.UnitY) < 1e-5f);
        Assert.True(Vector3.Distance(local[0], Vector3.Transform(display[0], q)) < 1e-5f);
    }

    [Fact]
    public void RotateAboutAPivotKeepsTheDistanceAndTurnsTheObject()
    {
        var t = Identity with { Position = new Vector3(2, 0, 0) };
        var r = TransformOps.RotateAbout(t, Vector3.Zero, Vector3.UnitY, MathF.PI / 2);
        Assert.Equal(2f, r.Position.Length(), 4);
        Assert.True(Vector3.Distance(r.Position, new Vector3(0, 0, -2)) < 1e-4f);
        // A point on the object follows: local +X ends where the object's offset went.
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitX, r.Rotation), -Vector3.UnitZ) < 1e-4f);
    }

    [Fact]
    public void RotationComposesInWorldAxes()
    {
        var around = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f);
        var t = Identity with { Rotation = around };
        var r = TransformOps.RotateAbout(t, Vector3.Zero, Vector3.UnitY, 0.7f);
        // World rotation applied after: the object's local Y axis, rotated by X first then by world Y.
        var expected = Vector3.Transform(Vector3.Transform(Vector3.UnitY, around), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f));
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, r.Rotation), expected) < 1e-4f);
    }

    [Fact]
    public void ScaleAboutAPivotScalesDistanceAndSize()
    {
        var world = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var t = Identity with { Position = new Vector3(2, 1, 0) };
        var r = TransformOps.ScaleAbout(t, new Vector3(1, 1, 0), new Vector3(3, 1, 1), world);
        Assert.Equal(new Vector3(4, 1, 0), r.Position);
        Assert.Equal(new Vector3(3, 1, 1), r.Scale);
    }

    [Fact]
    public void ScaleOnARotatedObjectStaysInItsOwnAxes()
    {
        var world = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var t = Identity with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) };
        // The object's local X points along world -Z: scaling world Z by 2 doubles its local X scale.
        var r = TransformOps.ScaleAbout(t, Vector3.Zero, new Vector3(1, 1, 2), world);
        Assert.Equal(2f, r.Scale.X, 4);
        Assert.Equal(1f, r.Scale.Y, 4);
        Assert.Equal(1f, r.Scale.Z, 4);
    }

    [Fact]
    public void UniformScaleIsExactWhateverTheRotation()
    {
        var world = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var t = Identity with { Rotation = Quaternion.CreateFromYawPitchRoll(0.4f, 0.9f, 0.2f) };
        var r = TransformOps.ScaleAbout(t, Vector3.Zero, new Vector3(2.5f), world);
        Assert.True(Vector3.Distance(r.Scale, new Vector3(2.5f)) < 1e-4f);
    }

    [Fact]
    public void SnapHelpers()
    {
        Assert.Equal(new Vector3(0.5f, 1f, -0.5f), TransformOps.SnapPosition(new Vector3(0.62f, 0.9f, -0.4f), 0.5f));
        Assert.Equal(5f * MathF.PI / 180f, TransformOps.SnapAngle(0.1f, 5f), 5);
        Assert.Equal(1.1f, TransformOps.SnapPercent(1.07f, 10f), 5);
        Assert.Equal(3.3f, TransformOps.Snap(3.3f, 0f));
    }

    [Fact]
    public void AxisDragFindsTheNearestPointOnTheAxis()
    {
        // A ray from above looking down at x = 3 meets the X axis at 3.
        var t = TransformOps.AxisDrag(new Vector3(3, 5, 1), -Vector3.UnitY, Vector3.Zero, Vector3.UnitX);
        Assert.Equal(3f, t!.Value, 4);
        Assert.Null(TransformOps.AxisDrag(new Vector3(0, 5, 0), Vector3.UnitX, Vector3.Zero, Vector3.UnitX));
    }

    [Fact]
    public void PlaneDragAndRingAngle()
    {
        var hit = TransformOps.PlaneDrag(new Vector3(2, 5, 3), -Vector3.UnitY, Vector3.Zero, Vector3.UnitY);
        Assert.Equal(new Vector3(2, 0, 3), hit);
        Assert.Null(TransformOps.PlaneDrag(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitY));

        // Looking down the Y axis: from +X toward -Z is counter-clockwise about +Y.
        var angle = TransformOps.AngleOnRing(new Vector3(0, 5, -2), -Vector3.UnitY, Vector3.Zero, Vector3.UnitY, Vector3.UnitX);
        Assert.Equal(MathF.PI / 2, angle!.Value, 4);
        var back = TransformOps.AngleOnRing(new Vector3(-2, 5, 0), -Vector3.UnitY, Vector3.Zero, Vector3.UnitY, Vector3.UnitX);
        Assert.Equal(MathF.PI, MathF.Abs(back!.Value), 4);
    }

    // ---- display ----

    public static IEnumerable<object[]> Presets => CoordinateConvention.Presets.Select(p => new object[] { p });

    [Theory]
    [MemberData(nameof(Presets))]
    public void DisplayRoundTripsForEveryConvention(CoordinateConvention c)
    {
        var t = new ObjectTransform(new Vector3(1.5f, -2f, 3.25f), Quaternion.CreateFromYawPitchRoll(0.4f, -0.3f, 0.8f), new Vector3(1f, 2f, 3f));
        var back = TransformDisplay.FromDisplay(TransformDisplay.ToDisplay(t, c), c);
        Assert.True(Vector3.Distance(t.Position, back.Position) < 1e-3f);
        Assert.True(Vector3.Distance(t.Scale, back.Scale) < 1e-4f);
        Assert.True(MathF.Abs(Quaternion.Dot(t.Rotation, back.Rotation)) > 0.99999f);
    }

    [Fact]
    public void UnityNegatesZAndMaxSwapsUp()
    {
        var t = new ObjectTransform(new Vector3(1, 2, 3), Quaternion.Identity, new Vector3(1, 2, 3));
        var unity = TransformDisplay.ToDisplay(t, CoordinateConvention.Unity);
        Assert.Equal(new Vector3(1, 2, -3), unity.Position);
        Assert.Equal(new Vector3(1, 2, 3), unity.Scale);
        var max = TransformDisplay.ToDisplay(t, CoordinateConvention.Max3ds);
        Assert.Equal(new Vector3(1, -3, 2), max.Position);
        // Scale is per display axis: canonical Y (2) is display Z; canonical Z (3) is display Y.
        Assert.Equal(new Vector3(1, 3, 2), max.Scale);
    }

    // ---- document ----

    [Fact]
    public void SetTransformsOfManyObjectsIsOneStepAndDragsCoalesce()
    {
        var doc = TwoBoxes(out var a, out var b);
        int before = doc.UndoNames.Count;
        for (int i = 1; i <= 5; ++i)
            doc.SetTransforms(new[] { (a.Id, Identity with { Position = new Vector3(i, 0, 0) }), (b.Id, Identity with { Position = new Vector3(i, 0, -5) }) }, "Move", "drag");
        Assert.Equal(before + 1, doc.UndoNames.Count);
        Assert.Equal(new Vector3(5, 0, 0), doc.Find(a.Id)!.Position);
        doc.Undo();
        Assert.Equal(Vector3.Zero, doc.Find(a.Id)!.Position);
        Assert.Equal(new Vector3(0, 0, -5), doc.Find(b.Id)!.Position);
    }

    [Fact]
    public void CloneCopiesWithUniqueNamesAndSelectsTheCopies()
    {
        var doc = TwoBoxes(out var a, out _);
        var copies = doc.Clone(new[] { a.Id }, new Vector3(1, 0, 0));
        Assert.Single(copies);
        Assert.Equal("Box003", copies[0].Name);
        Assert.Equal(new Vector3(1, 0, 0), copies[0].Position);
        Assert.Same(a.Mesh, copies[0].Mesh);
        Assert.NotEqual(a.Id, copies[0].Id);
        Assert.Equal(new[] { copies[0].Id }, doc.Selection);
        doc.Undo();
        Assert.Equal(2, doc.ObjectCount);
    }

    [Fact]
    public void ResetTransformClearsOnlyTheChosenParts()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), new Vector3(3, 0, 0));
        doc.SetTransform(o.Id, rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f), scale: new Vector3(2, 2, 2));
        doc.ResetTransform(new[] { o.Id }, position: true, rotation: false, scale: false);
        var r = doc.Find(o.Id)!;
        Assert.Equal(Vector3.Zero, r.Position);
        Assert.NotEqual(Quaternion.Identity, r.Rotation);
        Assert.Equal(new Vector3(2, 2, 2), r.Scale);
    }

    [Fact]
    public void NewDefaultKeysHaveNoConflicts()
    {
        Assert.Empty(MeshTopologyToolkit.EditablePoly.Input.KeyBindings.CreateDefault().FindConflicts());
    }
}
