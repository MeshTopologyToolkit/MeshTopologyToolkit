using System.Numerics;
using Avalonia;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>The slice plane widget: a quad drawn at the plane of the open Slice Plane operation, with the Move and Rotate gizmos to drag it.</summary>
internal sealed partial class ViewportTools
{
    private sealed class SliceDrag
    {
        public required Handle Handle { get; init; }
        public required Vector3 Origin { get; init; }
        public required Vector3 Normal { get; init; }
        public required Vector3[] Axes { get; init; }
        public float? StartAxis { get; set; }
        public Vector3? StartHit { get; set; }
        public float? StartAngle { get; set; }
        public Vector3 PlaneNormal { get; set; }
    }

    private SliceDrag? _sliceDrag;

    private static void Trace(string text)
    {
        try
        {
            var log = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeshTopologyToolkit", "PolyEditor", "trace.log");
            System.IO.File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} slice: {text}\n");
        }
        catch
        {
        }
    }

    private bool SliceActive => Caddy is { IsOpen: true, Operation.Id: "slice" };

    /// <summary>The plane of the open operation in world space: a point and a unit normal.</summary>
    private (Vector3 Point, Vector3 Normal)? SlicePlane()
    {
        if (!SliceActive || Caddy!.Source is not { } source)
            return null;
        var v = Caddy.Values;
        var point = new Vector3(v.GetValueOrDefault("px"), v.GetValueOrDefault("py"), v.GetValueOrDefault("pz"));
        var normal = new Vector3(v.GetValueOrDefault("nx"), v.GetValueOrDefault("ny", 1f), v.GetValueOrDefault("nz"));
        if (v.GetValueOrDefault("space") >= 0.5f)
        {
            point = Vector3.Transform(point, source.ObjectToWorld);
            if (Matrix4x4.Invert(source.ObjectToWorld, out var inverse))
                normal = Vector3.TransformNormal(normal, Matrix4x4.Transpose(inverse));
        }
        if (!(normal.Length() > 1e-6f))
            return null;
        return (point, Vector3.Normalize(normal));
    }

    /// <summary>Writes a world space plane back into the operation values, in the space the operation uses.</summary>
    public void SetSlicePlane(Vector3 worldPoint, Vector3 worldNormal)
    {
        if (!SliceActive || Caddy!.Source is not { } source)
            return;
        var point = worldPoint;
        var normal = Vector3.Normalize(worldNormal);
        if (Caddy.Values.GetValueOrDefault("space") >= 0.5f)
        {
            if (!Matrix4x4.Invert(source.ObjectToWorld, out var inverse))
                return;
            point = Vector3.Transform(worldPoint, inverse);
            normal = Vector3.TransformNormal(normal, Matrix4x4.Transpose(source.ObjectToWorld));
            if (normal.Length() < 1e-6f)
                return;
            normal = Vector3.Normalize(normal);
        }
        Caddy.SetValues(new Dictionary<string, float>
        {
            ["px"] = point.X, ["py"] = point.Y, ["pz"] = point.Z, ["nx"] = normal.X, ["ny"] = normal.Y, ["nz"] = normal.Z,
        });
    }

    private Gizmo? SliceGizmo()
    {
        if (SlicePlane() is not { } plane || _state.Tool is not (ToolMode.Move or ToolMode.Rotate))
            return null;
        var convention = _state.Convention;
        var axes = new[] { convention.AxisDirection(0), convention.AxisDirection(1), convention.AxisDirection(2) };
        return new Gizmo(plane.Point, axes, _viewer.WorldSizeOfPixels(plane.Point, GizmoPixels));
    }

    private void AddSliceLayer(List<OverlayLayer> layers)
    {
        if (SlicePlane() is not { } plane || Caddy!.Source is not { } source)
            return;
        var box = new BoundingBox3(source.Mesh.Positions.Select(p => Vector3.Transform(p, source.ObjectToWorld)));
        float half = box.IsEmpty ? 1f : Math.Max(0.1f, (box.Max - box.Min).Length() * 0.6f);
        var n = plane.Normal;
        var u = Vector3.Normalize(Vector3.Cross(n, Math.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var w = Vector3.Cross(n, u);
        var c = plane.Point;
        Vector3 Corner(float a, float b) => c + u * (a * half) + w * (b * half);
        var fill = new Vector4(0.2f, 0.7f, 1f, 0.22f);
        var edge = new Vector4(0.3f, 0.8f, 1f, 1f);
        var layer = new OverlayLayer { DepthTest = false };
        layer.Triangles.Add(new OverlayTriangle(Corner(-1, -1), Corner(1, -1), Corner(1, 1), fill));
        layer.Triangles.Add(new OverlayTriangle(Corner(-1, -1), Corner(1, 1), Corner(-1, 1), fill));
        var corners = new[] { Corner(-1, -1), Corner(1, -1), Corner(1, 1), Corner(-1, 1) };
        for (int i = 0; i < 4; ++i)
            layer.Lines.Add(new OverlayLine(corners[i], corners[(i + 1) % 4], edge));
        layer.Lines.Add(new OverlayLine(c, c + n * (half * 0.4f), new Vector4(1f, 1f, 0.3f, 1f)));
        layers.Add(layer);
    }

    private bool SliceDragStarting(Point point)
    {
        var gizmo = SliceGizmo();
        Trace($"press at {point} gizmo={(gizmo == null ? "none" : gizmo.Origin.ToString())} tool={_state.Tool}");
        if (gizmo == null || SlicePlane() is not { } plane)
            return false;
        var handle = HandleAt(point, gizmo);
        Trace($"handle {handle.Kind}");
        if (handle.Kind == HandleKind.None || !_viewer.TryGetPickRay(point, out var origin, out var direction))
            return false;
        var drag = new SliceDrag { Handle = handle, Origin = plane.Point, Normal = plane.Normal, Axes = gizmo.Axes };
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
        _sliceDrag = drag;
        Trace("drag started");
        return true;
    }

    private void SliceDragMoved(Point point)
    {
        var drag = _sliceDrag;
        if (drag == null || !_viewer.TryGetPickRay(point, out var rayOrigin, out var rayDirection))
            return;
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
            SetSlicePlane(drag.Origin, Vector3.Transform(drag.Normal, Quaternion.CreateFromAxisAngle(axis, turn)));
            return;
        }
        float spacing = _state.Snap3D ? _viewer.GridSpacing : 0f;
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
            SetSlicePlane(drag.Origin + move.Value, drag.Normal);
    }

    private void SliceDragEnded()
    {
        _sliceDrag = null;
        _hover = Handle.None;
        Refresh();
    }
}
