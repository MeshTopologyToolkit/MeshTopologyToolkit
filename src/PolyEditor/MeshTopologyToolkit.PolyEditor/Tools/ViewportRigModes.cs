using System.Numerics;
using Avalonia;
using Avalonia.Input;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.DocumentView;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>Bone editing in the viewport: clicking selects a bone, the Move gizmo moves its joint, Rotate in pose mode turns it.</summary>
internal sealed partial class ViewportTools
{
    private const float BonePickRadius = 10f;

    private sealed class BoneDrag
    {
        public required Handle Handle { get; init; }
        public required int Bone { get; init; }
        public required Rig StartRig { get; init; }
        public required Vector3 Origin { get; init; }
        public required Vector3[] Axes { get; init; }
        public required string Key { get; init; }
        public float? StartAxis { get; set; }
        public Vector3? StartHit { get; set; }
        public float? StartAngle { get; set; }
        public Vector3 PlaneNormal { get; set; }
    }

    private BoneDrag? _boneDrag;
    private Point? _boneClick;

    private bool BoneMode => _state.EditBones && _document.Rig != null;

    private bool PaintMode => _state.PaintWeights && _document.Rig != null && _state.SelectedBone >= 0;

    private bool _painting;
    private string _paintKey = "paint";

    /// <summary>One brush event at a pixel: every vertex of the selected skinned objects under the brush changes the weight of the active bone.</summary>
    private void PaintAt(Point point)
    {
        var rig = _document.Rig;
        if (rig == null || rig.Find(_state.SelectedBone) == null)
            return;
        var view = CurrentPickView();
        var p = new Vector2((float)point.X, (float)point.Y);
        float radius = _state.BrushRadius;
        var changes = new Dictionary<int, ObjectSkin?>();
        foreach (var o in _document.SelectedObjects)
        {
            if (_document.ValidSkin(o.Id) is not { } skin)
                continue;
            var amounts = new Dictionary<int, float>();
            var matrix = o.LocalToWorld;
            for (int v = 0; v < o.Mesh.Positions.Count; ++v)
            {
                if (!Project(Vector3.Transform(o.Mesh.Positions[v], matrix), view.ViewProjection, view.Width, view.Height, out var pixel))
                    continue;
                float d = Vector2.Distance(pixel, p);
                if (d <= radius)
                    amounts[v] = _state.BrushStrength * (1f - d / radius * 0.8f);
            }
            if (amounts.Count > 0)
                changes[o.Id] = SkinOps.Paint(skin, o.Mesh, amounts, _state.SelectedBone, _state.BrushMode);
        }
        if (changes.Count > 0)
            _document.SetSkins(changes, name: "Paint Weights", coalesceKey: _paintKey);
    }

    private Rig? DisplayRig => _document.Rig;

    private bool PosedView => _state.PoseMode;

    /// <summary>The gizmo of the selected bone (Move, or Rotate in pose mode).</summary>
    private Gizmo? BoneGizmo()
    {
        var rig = _document.Rig;
        if (rig == null || rig.Find(_state.SelectedBone) == null)
            return null;
        if (_state.Tool == ToolMode.Move && PosedView || _state.Tool == ToolMode.Scale || _state.Tool == ToolMode.Select)
            return null;
        if (_state.Tool == ToolMode.Rotate && !PosedView)
            return null;
        var joints = RigOverlay.Joints(rig, PosedView);
        var origin = joints[_state.SelectedBone].Translation;
        var convention = _state.Convention;
        var axes = new[] { convention.AxisDirection(0), convention.AxisDirection(1), convention.AxisDirection(2) };
        return new Gizmo(origin, axes, _viewer.WorldSizeOfPixels(origin, GizmoPixels));
    }

    private static bool Project(Vector3 world, in Matrix4x4 viewProjection, float width, float height, out Vector2 pixel)
    {
        var c = Vector4.Transform(new Vector4(world, 1f), viewProjection);
        if (c.W <= 1e-6f)
        {
            pixel = default;
            return false;
        }
        pixel = new Vector2((c.X / c.W * 0.5f + 0.5f) * width, (0.5f - c.Y / c.W * 0.5f) * height);
        return true;
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float lengthSquared = ab.LengthSquared();
        float t = lengthSquared < 1e-6f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / lengthSquared, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>The bone closest to a pixel (within a few pixels), or -1.</summary>
    private int PickBone(Point point)
    {
        var rig = _document.Rig;
        if (rig == null)
            return -1;
        var view = CurrentPickView();
        var p = new Vector2((float)point.X, (float)point.Y);
        int best = -1;
        float bestDistance = BonePickRadius;
        foreach (var s in RigOverlay.Segments(rig, PosedView))
        {
            if (!Project(s.Start, view.ViewProjection, view.Width, view.Height, out var a) || !Project(s.End, view.ViewProjection, view.Width, view.Height, out var b))
                continue;
            float d = DistanceToSegment(p, a, b);
            // Joints win ties so a bone can be picked at its start.
            if (Vector2.Distance(p, a) < BonePickRadius)
                d = Math.Min(d, Vector2.Distance(p, a) * 0.5f);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = s.Bone;
            }
        }
        return best;
    }

    private bool BoneDragStarting(Point point)
    {
        if (PaintMode)
        {
            _painting = true;
            _paintKey = "paint" + ++_dragCounter;
            PaintAt(point);
            return true;
        }
        var gizmo = BoneGizmo();
        if (gizmo != null)
        {
            var handle = HandleAt(point, gizmo);
            if (handle.Kind != HandleKind.None && _viewer.TryGetPickRay(point, out var origin, out var direction))
            {
                var drag = new BoneDrag
                {
                    Handle = handle, Bone = _state.SelectedBone, StartRig = _document.Rig!, Origin = gizmo.Origin, Axes = gizmo.Axes, Key = "bone" + ++_dragCounter,
                };
                switch (handle.Kind)
                {
                    case HandleKind.Axis:
                        drag.StartAxis = TransformOps.AxisDrag(origin, direction, gizmo.Origin, gizmo.Axes[handle.A]);
                        if (drag.StartAxis == null)
                            return false;
                        break;
                    case HandleKind.Plane:
                        drag.PlaneNormal = gizmo.Axes[OtherAxis(handle.A, handle.B)];
                        drag.StartHit = TransformOps.PlaneDrag(origin, direction, gizmo.Origin, drag.PlaneNormal);
                        if (drag.StartHit == null)
                            return false;
                        break;
                    case HandleKind.Center:
                        drag.PlaneNormal = -_viewer.Camera.Forward;
                        drag.StartHit = TransformOps.PlaneDrag(origin, direction, gizmo.Origin, drag.PlaneNormal);
                        if (drag.StartHit == null)
                            return false;
                        break;
                    case HandleKind.Ring:
                        drag.StartAngle = TransformOps.AngleOnRing(origin, direction, gizmo.Origin, gizmo.Axes[handle.A], gizmo.Axes[(handle.A + 1) % 3]);
                        if (drag.StartAngle == null)
                            return false;
                        break;
                }
                _boneDrag = drag;
                return true;
            }
        }
        _boneClick = point;
        return true;
    }

    private void BoneDragMoved(Point point)
    {
        if (_painting)
        {
            PaintAt(point);
            return;
        }
        var drag = _boneDrag;
        if (drag == null || !_viewer.TryGetPickRay(point, out var rayOrigin, out var rayDirection))
            return;
        float spacing = _state.Snap3D ? _viewer.GridSpacing : 0f;
        if (_state.Tool == ToolMode.Rotate)
        {
            var axis = drag.Axes[drag.Handle.A];
            var angle = TransformOps.AngleOnRing(rayOrigin, rayDirection, drag.Origin, axis, drag.Axes[(drag.Handle.A + 1) % 3]);
            if (angle == null)
                return;
            float turn = angle.Value - drag.StartAngle!.Value;
            turn = MathF.Atan2(MathF.Sin(turn), MathF.Cos(turn));
            if (_state.SnapAngle)
                turn = TransformOps.SnapAngle(turn, AngleStepDegrees);
            // The pose rotation is local to the parent: express the world turn in the parent's posed frame.
            var rig = drag.StartRig;
            var bone = rig.Find(drag.Bone)!;
            var worldPose = rig.WorldPose();
            var parentRotation = bone.Parent >= 0 ? Quaternion.CreateFromRotationMatrix(StripScale(worldPose[rig.IndexOf(bone.Parent)])) : Quaternion.Identity;
            var worldTurn = Quaternion.CreateFromAxisAngle(axis, turn);
            var startPose = rig.Pose.TryGetValue(drag.Bone, out var q) ? q : Quaternion.Identity;
            // newLocal = parent^-1 * worldTurn * parent * startLocal  (a world rotation applied on top of the current pose)
            var rotated = Quaternion.Normalize(Quaternion.Inverse(parentRotation) * worldTurn * parentRotation * startPose);
            _document.SetRig(rig.WithBonePose(drag.Bone, rotated), "Pose", drag.Key);
            return;
        }
        Vector3? move = null;
        if (drag.Handle.Kind == HandleKind.Axis)
        {
            var t = TransformOps.AxisDrag(rayOrigin, rayDirection, drag.Origin, drag.Axes[drag.Handle.A]);
            if (t != null)
                move = drag.Axes[drag.Handle.A] * TransformOps.Snap(t.Value - drag.StartAxis!.Value, spacing);
        }
        else if (TransformOps.PlaneDrag(rayOrigin, rayDirection, drag.Origin, drag.PlaneNormal) is { } hit)
        {
            var d = hit - drag.StartHit!.Value;
            if (drag.Handle.Kind == HandleKind.Plane)
            {
                var a = drag.Axes[drag.Handle.A];
                var b = drag.Axes[drag.Handle.B];
                d = a * TransformOps.Snap(Vector3.Dot(d, a), spacing) + b * TransformOps.Snap(Vector3.Dot(d, b), spacing);
            }
            else if (spacing > 0f)
                d = TransformOps.SnapPosition(drag.Origin + d, spacing) - drag.Origin;
            move = d;
        }
        if (move != null)
            _document.SetRig(drag.StartRig.MoveJoint(drag.Bone, drag.Origin + move.Value), "Move Bone", drag.Key);
    }

    private static Matrix4x4 StripScale(Matrix4x4 m)
    {
        Matrix4x4.Decompose(m, out _, out var rotation, out _);
        return Matrix4x4.CreateFromQuaternion(rotation);
    }

    private void BoneDragEnded(Point point)
    {
        if (_painting)
        {
            _painting = false;
            return;
        }
        if (_boneDrag != null)
        {
            _boneDrag = null;
            _hover = Handle.None;
            Refresh();
            return;
        }
        if (_boneClick is { } start)
        {
            _boneClick = null;
            if (Distance(start, point) <= ClickSlop)
                _state.SelectedBone = PickBone(point);
        }
    }

    private void AddRigLayers(List<OverlayLayer> layers)
    {
        if (_document.Rig is { } rig && _state.ShowBones)
            layers.Add(RigOverlay.Build(rig, _state.SelectedBone, PosedView));
    }
}
