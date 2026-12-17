using System.Numerics;
using Avalonia;
using Avalonia.Input;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.DocumentView;
using MeshTopologyToolkit.PolyEditor.Viewport;
using MeshTopologyToolkit.Viewer.Camera;
using MeshTopologyToolkit.Viewer.Controls;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>
/// Owns the left mouse button of the viewport: selecting by click and marquee, and dragging the move, rotate and scale gizmos.
/// A drag is one undo step (its edits share a key); Esc during a drag undoes it.
/// </summary>
internal sealed partial class ViewportTools
{
    private const float AngleStepDegrees = 5f;
    private const float PercentStep = 10f;
    private const float GizmoPixels = 100f;
    private const double ClickSlop = 4.0;

    private sealed class TransformDrag
    {
        public required Handle Handle { get; init; }
        public required ToolMode Tool { get; init; }
        public required Vector3 Origin { get; init; }
        public required Vector3[] Axes { get; init; }
        public required List<(int Id, ObjectTransform Start)> Starts { get; init; }
        public Dictionary<int, SceneObject> StartObjects { get; init; } = new();
        public SubDrag? Sub { get; init; }
        public required string Key { get; init; }
        public required Point StartPoint { get; init; }
        public float? StartAxis { get; set; }
        public Vector3? StartHit { get; set; }
        public float? StartAngle { get; set; }
        public Vector3 PlaneNormal { get; set; }
        public bool Changed { get; set; }
    }

    /// <summary>The vertices a sub-object drag moves, at their world positions when the drag began.</summary>
    private sealed record SubDrag(int ObjectId, Dictionary<int, Vector3> StartWorld, Matrix4x4 WorldToLocal);

    private sealed record DragDelta(Vector3? Move, Vector3 Axis, float Angle, Vector3? Factors);

    private sealed record SelectDrag(Point Start, KeyModifiers Modifiers)
    {
        public Point Current { get; set; } = Start;
    }

    private readonly PolyDocument _document;
    private readonly EditorState _state;
    private readonly SceneViewerControl _viewer;
    private readonly ViewportPanel _panel;
    private readonly DocumentViewBridge _bridge;
    private TransformDrag? _transform;
    private SelectDrag? _select;
    private Handle _hover = Handle.None;
    private int _dragCounter;

    public ViewportTools(PolyDocument document, EditorState state, SceneViewerControl viewer, ViewportPanel panel, DocumentViewBridge bridge)
    {
        _document = document;
        _state = state;
        _viewer = viewer;
        _panel = panel;
        _bridge = bridge;
        viewer.HostDragStarting = OnDragStarting;
        viewer.HostDragMoved += OnDragMoved;
        viewer.HostDragEnded += OnDragEnded;
        viewer.HostHover += OnHover;
        viewer.CameraMoved += Refresh;
        document.Changed += Refresh;
        document.SelectionChanged += Refresh;
        document.SubObjectChanged += Refresh;
        state.Changed += Refresh;
        Refresh();
    }

    public bool IsDragging => _transform != null || _select != null || _creation != null || _boneDrag != null || _boneClick != null || _painting || _sliceDrag != null;

    /// <summary>While set, the next click on a vertex (at the vertex level) is handed to this instead of changing the selection.</summary>
    /// <summary>The operation caddy, for operations that draw a widget in the viewport (the slice plane).</summary>
    public OperationCaddy? Caddy { get; set; }

    /// <summary>Rebuilds the gizmo and overlays (the caddy changed).</summary>
    public void Invalidate() => Refresh();

    public Action<int>? PickVertexOnce { get; set; }

    public bool IsPicking => PickVertexOnce != null || PickObjectOnce != null;

    /// <summary>While set, the next click on an object (at the object level) is handed to this instead of changing the selection.</summary>
    public Action<int>? PickObjectOnce { get; set; }

    /// <summary>Aborts the current drag. A transform drag is undone. Returns whether there was one.</summary>
    public bool CancelDrag()
    {
        if (CancelCreation())
            return true;
        if (_boneDrag != null)
        {
            _document.SetRig(_boneDrag.StartRig, "Cancel", _boneDrag.Key);
            _boneDrag = null;
            Refresh();
            return true;
        }
        if (_select != null)
        {
            _select = null;
            _panel.SetRubberBand(null);
            return true;
        }
        if (_transform == null)
            return false;
        bool changed = _transform.Changed;
        _transform = null;
        if (changed)
            _document.Undo();
        Refresh();
        return true;
    }

    // ---- gizmo state ----

    private sealed record Gizmo(Vector3 Origin, Vector3[] Axes, float Size);

    private Gizmo? CurrentGizmo()
    {
        if (SliceActive)
            return SliceGizmo();
        if (BoneMode)
            return BoneGizmo();
        if (_state.CreateKind != null || _state.Tool == ToolMode.Select)
            return null;
        Vector3 origin;
        Quaternion localRotation;
        Vector3[]? normalFrame = null;
        var convention = _state.Convention;
        var worldAxes = new[] { convention.AxisDirection(0), convention.AxisDirection(1), convention.AxisDirection(2) };
        if (_document.Level != SubLevel.Object)
        {
            if (SubObjectTarget.Of(_document) is not { } target)
                return null;
            origin = _state.Pivot == PivotMode.TransformCenter && _state.RefCoordSystem == RefCoordSystem.World ? Vector3.Zero : target.WorldCenter;
            localRotation = target.Object.Rotation;
            if (_state.RefCoordSystem == RefCoordSystem.Local
                && TransformOps.NormalFrame(target.Object.Mesh, _document.SubSelection, target.Object.LocalToWorld) is { } frame)
            {
                // The normal goes on the up axis of the convention, the tangents on the other two.
                normalFrame = new Vector3[3];
                int up = convention.UpAxis;
                normalFrame[up] = frame[2];
                normalFrame[(up + 1) % 3] = frame[0];
                normalFrame[(up + 2) % 3] = frame[1];
            }
        }
        else
        {
            var selected = _document.SelectedObjects;
            if (selected.Count == 0)
                return null;
            origin = ObjectOrigin(selected);
            localRotation = selected[0].Rotation;
        }
        var camera = _viewer.Camera;
        var axes = normalFrame ?? TransformOps.FrameAxes(_state.RefCoordSystem, worldAxes, localRotation, camera.Right, camera.Up, camera.Forward,
            camera.Projection == ProjectionMode.Orthographic);
        return new Gizmo(origin, axes, _viewer.WorldSizeOfPixels(origin, GizmoPixels));
    }

    private void Refresh()
    {
        if (_creation != null && _state.CreateKind != _creation.Kind)
            _creation = null;
        if (Mode != EditMode.None && (_document.Level == SubLevel.Object || (Mode == EditMode.TargetWeld && _document.Level is not (SubLevel.Vertex or SubLevel.Edge))))
            SetMode(EditMode.None);
        var gizmo = CurrentGizmo();
        var layers = new List<Viewer.Rendering.OverlayLayer>();
        if (gizmo != null && Mode == EditMode.None)
            layers.Add(GizmoOverlay.Build(_state.Tool, gizmo.Origin, gizmo.Axes, gizmo.Size, _hover));
        AddModeLayers(layers);
        AddCreationLayer(layers);
        AddRigLayers(layers);
        AddSliceLayer(layers);
        _bridge.ToolLayers = layers;
        _viewer.Camera.OrbitCenter = OrbitCenter();
    }

    /// <summary>The point the camera orbits around in the Orbit Selected and Orbit Sub-Object modes; null orbits around the view center.</summary>
    private Vector3? OrbitCenter()
    {
        if (_state.OrbitMode == OrbitMode.Viewport)
            return null;
        if (_state.OrbitMode == OrbitMode.SubObject && _document.Level != SubLevel.Object
            && SubObjectTarget.Of(_document) is { } target && _document.SubSelection.Count(_document.Level) > 0)
            return target.WorldCenter;
        var selected = _document.SelectedObjects;
        if (selected.Count == 0)
            return null;
        var box = selected[0].WorldBounds;
        foreach (var o in selected.Skip(1))
            box = box.Merge(o.WorldBounds);
        return box.IsEmpty ? selected[0].Position : (box.Min + box.Max) * 0.5f;
    }

    private Handle HandleAt(Point point, Gizmo gizmo) => GizmoOverlay.HitTest(_state.Tool, gizmo.Origin, gizmo.Axes, gizmo.Size, point, _viewer);

    // ---- pointer ----

    private void OnHover(Point point)
    {
        if (_creation != null)
        {
            CreationHover(point);
            return;
        }
        if (Mode != EditMode.None)
        {
            ModeHover(point);
            return;
        }
        if (_transform != null || _select != null)
            return;
        var gizmo = CurrentGizmo();
        var handle = gizmo == null ? Handle.None : HandleAt(point, gizmo);
        if (handle != _hover)
        {
            _hover = handle;
            Refresh();
        }
    }

    private bool _navDragging;
    private Point _navLast;

    private bool OnDragStarting(Point point, KeyModifiers modifiers)
    {
        if (_state.NavTool != NavTool.None)
        {
            _navDragging = true;
            _navLast = point;
            return true;
        }
        if (_state.CreateKind != null)
            return CreationDragStarting(point);
        if (SliceActive && SliceDragStarting(point))
            return true;
        if (BoneMode || PaintMode)
            return BoneDragStarting(point);
        if (Mode != EditMode.None)
            return ModeDragStarting(point);
        var gizmo = CurrentGizmo();
        if (gizmo != null)
        {
            var handle = HandleAt(point, gizmo);
            if (handle.Kind != HandleKind.None)
            {
                BeginTransform(handle, point, modifiers);
                return _transform != null;
            }
        }
        _select = new SelectDrag(point, modifiers);
        return true;
    }

    private void OnDragMoved(Point point, KeyModifiers modifiers)
    {
        if (_navDragging)
        {
            float dx = (float)(point.X - _navLast.X), dy = (float)(point.Y - _navLast.Y);
            _navLast = point;
            var camera = _viewer.Camera;
            switch (_state.NavTool)
            {
                case NavTool.Orbit: camera.OrbitBy(dx, dy); break;
                case NavTool.Pan: camera.PanBy(dx, dy, (float)_viewer.Bounds.Height); break;
                case NavTool.Zoom: camera.ZoomBy(dy); break;
                case NavTool.FieldOfView: camera.FieldOfViewBy(dy); break;
            }
            _viewer.Redraw();
            return;
        }
        if (_creation != null)
        {
            CreationBaseMoved(point);
            return;
        }
        if (_sliceDrag != null)
        {
            SliceDragMoved(point);
            return;
        }
        if (_boneDrag != null || _boneClick != null || _painting)
        {
            BoneDragMoved(point);
            return;
        }
        if (Mode != EditMode.None)
        {
            ModeDragMoved(point);
            return;
        }
        if (_select != null)
        {
            _select.Current = point;
            if (Distance(_select.Start, point) > ClickSlop)
                _panel.SetRubberBand(new Rect(Math.Min(_select.Start.X, point.X), Math.Min(_select.Start.Y, point.Y), Math.Abs(point.X - _select.Start.X), Math.Abs(point.Y - _select.Start.Y)));
        }
        else if (_transform != null)
        {
            UpdateTransform(point);
        }
    }

    private void OnDragEnded(Point point, KeyModifiers modifiers)
    {
        if (_navDragging)
        {
            _navDragging = false;
            return;
        }
        if (_creation != null)
        {
            CreationDragEnded(point);
            return;
        }
        if (_sliceDrag != null)
        {
            SliceDragEnded();
            return;
        }
        if (_boneDrag != null || _boneClick != null || _painting)
        {
            BoneDragEnded(point);
            return;
        }
        if (Mode != EditMode.None)
        {
            ModeDragEnded(point);
            return;
        }
        if (_transform != null)
        {
            _transform = null;
            _hover = Handle.None;
            Refresh();
        }
        else if (_select != null)
        {
            var drag = _select;
            _select = null;
            _panel.SetRubberBand(null);
            FinishSelect(drag, point);
        }
    }

    // ---- selecting ----

    private PickView CurrentPickView()
    {
        double w = Math.Max(1, _viewer.Bounds.Width), h = Math.Max(1, _viewer.Bounds.Height);
        var camera = _viewer.Camera;
        return new PickView(camera.GetView() * camera.GetProjection((float)(w / h)), camera.Position, camera.Forward,
            camera.Projection == ProjectionMode.Orthographic, (float)w, (float)h);
    }

    /// <summary>Selecting vertices, edges or polygons of the edited object; clicking elsewhere never selects another object.</summary>
    private void FinishSubSelect(SelectDrag drag, Point end)
    {
        if (_document.EditObject is not { } o)
            return;
        var level = _document.Level;
        bool ctrl = (drag.Modifiers & KeyModifiers.Control) != 0;
        bool alt = (drag.Modifiers & KeyModifiers.Alt) != 0;
        bool ignore = _state.IgnoreBackfacing;
        var view = CurrentPickView();
        if (PickVertexOnce is { } pick)
        {
            if (Distance(drag.Start, end) <= ClickSlop && SubPicking.PickVertex(o.Mesh, o.LocalToWorld, view, new Vector2((float)end.X, (float)end.Y), ignore) is { } target)
            {
                PickVertexOnce = null;
                pick(target);
            }
            return;
        }
        var ltw = o.LocalToWorld;
        SubSelection picked;
        SelectMode mode;
        if (Distance(drag.Start, end) <= ClickSlop)
        {
            mode = alt ? SelectMode.Remove : ctrl ? SelectMode.Toggle : SelectMode.Replace;
            var pixel = new Vector2((float)end.X, (float)end.Y);
            switch (level)
            {
                case SubLevel.Vertex:
                    picked = SubSelection.Empty.WithVertices(SubPicking.PickVertex(o.Mesh, ltw, view, pixel, ignore) is { } v ? new[] { v } : Array.Empty<int>());
                    break;
                case SubLevel.Edge:
                    picked = SubSelection.Empty.WithEdges(SubPicking.PickEdge(o.Mesh, ltw, view, pixel, ignore) is { } e ? new[] { e } : Array.Empty<EdgeKey>());
                    break;
                case SubLevel.Border:
                    picked = SubSelection.Empty.WithEdges(SubPicking.PickEdge(o.Mesh, ltw, view, pixel, ignore, boundaryOnly: true) is { } b
                        ? SubSelectionOps.BorderOf(b, o.Mesh) : Array.Empty<EdgeKey>());
                    break;
                default:
                {
                    int? face = _viewer.TryGetPickRay(end, out var origin, out var direction) ? SubPicking.PickFace(o.Mesh, ltw, origin, direction, ignore) : null;
                    var faces = face is { } f ? (level == SubLevel.Element ? SubSelectionOps.ElementOf(f, o.Mesh) : new HashSet<int> { f }) : new HashSet<int>();
                    picked = SubSelection.Empty.WithFaces(faces);
                    break;
                }
            }
        }
        else
        {
            mode = alt ? SelectMode.Remove : ctrl ? SelectMode.Add : SelectMode.Replace;
            var a = new Vector2((float)drag.Start.X, (float)drag.Start.Y);
            var b = new Vector2((float)end.X, (float)end.Y);
            picked = SubPicking.PickRect(level, o.Mesh, ltw, view, Vector2.Min(a, b), Vector2.Max(a, b), crossing: end.X < drag.Start.X, ignore);
        }
        _document.SetSubSelection(SubSelectionOps.Combine(level, _document.SubSelection, picked, mode));
    }

    private void FinishSelect(SelectDrag drag, Point end)
    {
        if (_document.Level != SubLevel.Object)
        {
            FinishSubSelect(drag, end);
            return;
        }
        if (PickObjectOnce is { } pickObject)
        {
            if (Distance(drag.Start, end) <= ClickSlop && _viewer.TryGetPickRay(end, out var pickOrigin, out var pickDirection)
                && Picking.PickObject(_document.Objects, pickOrigin, pickDirection) is { } pickedId)
            {
                PickObjectOnce = null;
                pickObject(pickedId);
            }
            return;
        }
        bool ctrl = (drag.Modifiers & KeyModifiers.Control) != 0;
        bool alt = (drag.Modifiers & KeyModifiers.Alt) != 0;
        IReadOnlyList<int> picked;
        SelectMode mode;
        if (Distance(drag.Start, end) <= ClickSlop)
        {
            mode = alt ? SelectMode.Remove : ctrl ? SelectMode.Toggle : SelectMode.Replace;
            picked = _viewer.TryGetPickRay(end, out var origin, out var direction)
                && Picking.PickObject(_document.Objects, origin, direction) is { } id
                ? new[] { id }
                : Array.Empty<int>();
        }
        else
        {
            mode = alt ? SelectMode.Remove : ctrl ? SelectMode.Add : SelectMode.Replace;
            double w = Math.Max(1, _viewer.Bounds.Width), h = Math.Max(1, _viewer.Bounds.Height);
            var a = new Vector2((float)(drag.Start.X / w * 2 - 1), (float)(1 - drag.Start.Y / h * 2));
            var b = new Vector2((float)(end.X / w * 2 - 1), (float)(1 - end.Y / h * 2));
            var viewProjection = _viewer.Camera.GetView() * _viewer.Camera.GetProjection((float)(w / h));
            // Dragging to the right selects what is fully inside (window), to the left what is touched (crossing), as in Max.
            picked = Picking.PickRect(_document.Objects, viewProjection, Vector2.Min(a, b), Vector2.Max(a, b), crossing: end.X < drag.Start.X);
        }
        _document.SetSelection(SelectionOps.Combine(_document.Selection, picked, mode));
    }

    // ---- transforming ----

    private void BeginTransform(Handle handle, Point point, KeyModifiers modifiers)
    {
        var target = SubObjectTarget.Of(_document);
        if (target == null && _state.AffectPivotOnly && _state.Tool == ToolMode.Scale)
        {
            Prompt?.Invoke("Affect Pivot Only works with Move and Rotate.");
            return;
        }
        if (target == null && !_state.AffectPivotOnly && _state.Tool == ToolMode.Move && (modifiers & KeyModifiers.Shift) != 0)
            _document.Clone(_document.Selection.ToList());
        var gizmo = CurrentGizmo();
        if (gizmo == null || !_viewer.TryGetPickRay(point, out var rayOrigin, out var rayDirection))
            return;
        SubDrag? sub = null;
        if (target != null)
        {
            if (!Matrix4x4.Invert(target.Object.LocalToWorld, out var worldToLocal))
                return;
            sub = new SubDrag(target.Object.Id, target.Vertices.ToDictionary(v => v, target.ToWorld), worldToLocal);
        }

        var drag = new TransformDrag
        {
            Handle = handle,
            Tool = _state.Tool,
            Origin = gizmo.Origin,
            Axes = gizmo.Axes,
            Starts = sub != null ? new List<(int, ObjectTransform)>() : _document.SelectedObjects.Select(o => (o.Id, ObjectTransform.Of(o))).ToList(),
            StartObjects = sub != null ? new() : _document.SelectedObjects.ToDictionary(o => o.Id),
            Sub = sub,
            Key = "drag" + ++_dragCounter,
            StartPoint = point,
        };

        switch (handle.Kind)
        {
            case HandleKind.Axis:
                drag.StartAxis = TransformOps.AxisDrag(rayOrigin, rayDirection, gizmo.Origin, gizmo.Axes[handle.A]);
                if (drag.StartAxis == null)
                    return;
                break;
            case HandleKind.Plane:
                drag.PlaneNormal = gizmo.Axes[OtherAxis(handle.A, handle.B)];
                drag.StartHit = TransformOps.PlaneDrag(rayOrigin, rayDirection, gizmo.Origin, drag.PlaneNormal);
                if (drag.StartHit == null)
                    return;
                break;
            case HandleKind.Center:
                drag.PlaneNormal = -_viewer.Camera.Forward;
                drag.StartHit = TransformOps.PlaneDrag(rayOrigin, rayDirection, gizmo.Origin, drag.PlaneNormal);
                if (drag.StartHit == null)
                    return;
                break;
            case HandleKind.Ring:
                drag.StartAngle = TransformOps.AngleOnRing(rayOrigin, rayDirection, gizmo.Origin, gizmo.Axes[handle.A], gizmo.Axes[(handle.A + 1) % 3]);
                if (drag.StartAngle == null)
                    return;
                break;
        }
        _transform = drag;
    }

    private static int OtherAxis(int a, int b) => 3 - a - b;

    private void UpdateTransform(Point point)
    {
        var drag = _transform!;
        if (!_viewer.TryGetPickRay(point, out var rayOrigin, out var rayDirection))
            return;
        float spacing = _state.Snap3D ? _viewer.GridSpacing : 0f;
        DragDelta? delta = null;

        switch (drag.Tool)
        {
            case ToolMode.Move:
            {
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
                    {
                        d = TransformOps.SnapPosition(drag.Origin + d, spacing) - drag.Origin;
                    }
                    move = d;
                }
                if (move != null)
                    delta = new DragDelta(move, default, 0f, null);
                break;
            }
            case ToolMode.Rotate:
            {
                var axis = drag.Axes[drag.Handle.A];
                var angle = TransformOps.AngleOnRing(rayOrigin, rayDirection, drag.Origin, axis, drag.Axes[(drag.Handle.A + 1) % 3]);
                if (angle != null)
                {
                    float turn = angle.Value - drag.StartAngle!.Value;
                    turn = MathF.Atan2(MathF.Sin(turn), MathF.Cos(turn));
                    if (_state.SnapAngle)
                        turn = TransformOps.SnapAngle(turn, AngleStepDegrees);
                    delta = new DragDelta(null, axis, turn, null);
                }
                break;
            }
            default:
            {
                float factor = 1f;
                bool valid = true;
                if (drag.Handle.Kind == HandleKind.Axis)
                {
                    var t = TransformOps.AxisDrag(rayOrigin, rayDirection, drag.Origin, drag.Axes[drag.Handle.A]);
                    float start = drag.StartAxis!.Value;
                    valid = t != null && MathF.Abs(start) > 1e-4f;
                    if (valid)
                        factor = t!.Value / start;
                }
                else
                {
                    // Uniform scale from the mouse: right and up grow, left and down shrink.
                    factor = 1f + (float)((point.X - drag.StartPoint.X) - (point.Y - drag.StartPoint.Y)) / 150f;
                }
                if (valid)
                {
                    factor = Math.Clamp(factor, 0.01f, 100f);
                    if (_state.SnapPercent)
                        factor = Math.Max(0.01f, TransformOps.SnapPercent(factor, PercentStep));
                    var factors = drag.Handle.Kind == HandleKind.Axis
                        ? new Vector3(drag.Handle.A == 0 ? factor : 1f, drag.Handle.A == 1 ? factor : 1f, drag.Handle.A == 2 ? factor : 1f)
                        : new Vector3(factor);
                    delta = new DragDelta(null, default, 0f, factors);
                }
                break;
            }
        }

        if (delta == null)
            return;
        if (drag.Sub is { } sub)
        {
            var positions = new Dictionary<int, Vector3>(sub.StartWorld.Count);
            foreach (var (vertex, start) in sub.StartWorld)
            {
                var world = delta.Move is { } m ? TransformOps.MovePoint(start, m)
                    : delta.Factors is { } f ? TransformOps.ScalePoint(start, drag.Origin, f, drag.Axes)
                    : TransformOps.RotatePoint(start, drag.Origin, delta.Axis, delta.Angle);
                positions[vertex] = Vector3.Transform(world, sub.WorldToLocal);
            }
            _document.SetVertexPositions(sub.ObjectId, positions, drag.Tool.ToString(), drag.Key);
        }
        else
        {
            Func<ObjectTransform, ObjectTransform> apply = delta.Move is { } m ? t => TransformOps.Move(t, m)
                : delta.Factors is { } f ? t => TransformOps.ScaleAbout(t, PivotOf(t, drag), f, drag.Axes)
                : t => TransformOps.RotateAbout(t, PivotOf(t, drag), delta.Axis, delta.Angle);
            if (_state.AffectPivotOnly && drag.Tool != ToolMode.Scale)
            {
                var changes = new List<(int, Vector3, Quaternion, Vector3, PolyMesh)>();
                foreach (var (id, start) in drag.Starts)
                {
                    var t = apply(start);
                    if (drag.StartObjects.TryGetValue(id, out var original) && PivotOps.Change(original, t.Position, t.Rotation) is { } r)
                        changes.Add((id, r.Position, r.Rotation, r.Scale, r.Mesh));
                }
                _document.SetPivots(changes, "Pivot", drag.Key);
            }
            else
                _document.SetTransforms(drag.Starts.Select(s => (s.Id, apply(s.Start))), drag.Tool.ToString(), drag.Key);
        }
        drag.Changed = true;
    }

    /// <summary>Where the gizmo of the selected objects stands, by the Pivot setting.</summary>
    private Vector3 ObjectOrigin(IReadOnlyList<SceneObject> selected)
    {
        Vector3 Average() => selected.Count == 1 ? selected[0].Position : selected.Aggregate(Vector3.Zero, (s, o) => s + o.Position) / selected.Count;
        Vector3 BoundsCenter()
        {
            var box = selected[0].WorldBounds;
            foreach (var o in selected.Skip(1))
                box = box.Merge(o.WorldBounds);
            return box.IsEmpty ? Average() : (box.Min + box.Max) * 0.5f;
        }
        return _state.Pivot switch
        {
            PivotMode.SelectionCenter => BoundsCenter(),
            PivotMode.TransformCenter => _state.RefCoordSystem switch
            {
                RefCoordSystem.World => Vector3.Zero,
                RefCoordSystem.Local => Average(),
                _ => BoundsCenter(),
            },
            _ => Average(),
        };
    }

    /// <summary>Each object turns and scales about its own pivot with the Pivot setting, with Local transform center, and when only the pivot is affected.</summary>
    private bool PerObjectPivot => _state.AffectPivotOnly || _state.Pivot == PivotMode.Pivot
        || (_state.Pivot == PivotMode.TransformCenter && _state.RefCoordSystem == RefCoordSystem.Local);

    private Vector3 PivotOf(ObjectTransform start, TransformDrag drag) => PerObjectPivot ? start.Position : drag.Origin;

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
