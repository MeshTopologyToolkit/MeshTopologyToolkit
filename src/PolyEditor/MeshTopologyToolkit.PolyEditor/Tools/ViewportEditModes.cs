using System.Numerics;
using Avalonia;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>The viewport modes of the Edit Poly tools that need clicks on the mesh.</summary>
internal enum EditMode { None, Cut, QuickSlice, TargetWeld }

internal sealed partial class ViewportTools
{
    private static readonly Vector4 ModeColor = new(1f, 0.85f, 0.2f, 1f);

    private SurfacePoint? _first;
    private Vector3 _firstWorld;
    private Point? _slicePixel;
    private SurfacePoint? _snapped;
    private Vector3 _snappedWorld;
    private Point? _pressed;
    private int? _weldSource;
    private EdgeKey? _weldSourceEdge;
    private Vector3 _weldSourceWorld;

    public EditMode Mode { get; private set; }

    /// <summary>Raised when <see cref="Mode"/> changes.</summary>
    public event Action? ModeChanged;

    /// <summary>Applies an operation to the edited mesh as one undo step (set by the window).</summary>
    public Action<string, Func<PolyMesh, SubLevel, SubSelection, OpResult>>? CommitOperation { get; set; }

    /// <summary>Tells the user what to do next.</summary>
    public Action<string>? Prompt { get; set; }

    /// <summary>Turns a mode on, or off when it is already on (<see cref="EditMode.None"/> ends any mode).</summary>
    public void SetMode(EditMode mode)
    {
        if (mode == Mode)
            mode = EditMode.None;
        if (mode != EditMode.None)
            PickVertexOnce = null;
        Mode = mode;
        _first = null;
        _slicePixel = null;
        _snapped = null;
        _pressed = null;
        _weldSource = null;
        _weldSourceEdge = null;
        Prompt?.Invoke(mode switch
        {
            EditMode.Cut => "Cut: click a vertex or edge to start, then the next point. Esc or the Cut button ends.",
            EditMode.QuickSlice => "QuickSlice: click the first point, then the second point of the cut line (Esc ends).",
            EditMode.TargetWeld => _document.Level == SubLevel.Edge ? "Target Weld: drag an open edge onto another open edge (Esc ends)." : "Target Weld: drag a vertex onto another vertex (Esc ends).",
            _ => "Mode ended.",
        });
        Refresh();
        ModeChanged?.Invoke();
    }

    /// <summary>
    /// A right click without a drag: ends the running cut line, or the mode when nothing is running, or a pending vertex pick.
    /// Returns true when it did something.
    /// </summary>
    public bool RightClick()
    {
        if (_state.NavTool != NavTool.None)
        {
            _state.NavTool = NavTool.None;
            Prompt?.Invoke("Navigation ended.");
            return true;
        }
        if (CancelCreation())
            return true;
        if (_state.PaintWeights)
        {
            _state.PaintWeights = false;
            Prompt?.Invoke("Weight painting ended.");
            return true;
        }
        if (_state.EditBones)
        {
            _state.EditBones = false;
            Prompt?.Invoke("Bone editing ended.");
            return true;
        }
        if (_state.CreateKind != null && Mode == EditMode.None)
        {
            _state.CreateKind = null;
            Prompt?.Invoke("Creation ended.");
            return true;
        }
        if (Mode != EditMode.None)
        {
            if ((Mode == EditMode.Cut && _first != null) || (Mode == EditMode.QuickSlice && _slicePixel != null))
            {
                _first = null;
                _slicePixel = null;
                Prompt?.Invoke(Mode == EditMode.Cut ? "Cut: click a vertex or edge to start a new line (right click ends)." : "QuickSlice: click the first point (right click ends).");
                Refresh();
            }
            else
                SetMode(EditMode.None);
            return true;
        }
        if (PickVertexOnce != null || PickObjectOnce != null)
        {
            PickVertexOnce = null;
            PickObjectOnce = null;
            Prompt?.Invoke("Pick ended.");
            Refresh();
            return true;
        }
        return false;
    }

    // ---- snapping ----

    private (SurfacePoint Point, Vector3 World)? Snap(Point pixel, bool allowEdge)
    {
        if (_document.EditObject is not { } o)
            return null;
        var view = CurrentPickView();
        var ltw = o.LocalToWorld;
        var p = new Vector2((float)pixel.X, (float)pixel.Y);
        if (SubPicking.PickVertex(o.Mesh, ltw, view, p, _state.IgnoreBackfacing) is { } v)
            return (SurfacePoint.AtVertex(v), Vector3.Transform(o.Mesh.Positions[v], ltw));
        if (!allowEdge || SubPicking.PickEdge(o.Mesh, ltw, view, p, _state.IgnoreBackfacing) is not { } e)
            return null;
        var a = Vector3.Transform(o.Mesh.Positions[e.A], ltw);
        var b = Vector3.Transform(o.Mesh.Positions[e.B], ltw);
        if (!_viewer.ProjectToScreen(a, out var sa) || !_viewer.ProjectToScreen(b, out var sb))
            return null;
        double dx = sb.X - sa.X, dy = sb.Y - sa.Y;
        double len2 = dx * dx + dy * dy;
        float t = len2 < 1e-9 ? 0.5f : (float)Math.Clamp(((pixel.X - sa.X) * dx + (pixel.Y - sa.Y) * dy) / len2, 0.02, 0.98);
        return (SurfacePoint.OnEdge(e, t), Vector3.Lerp(a, b, t));
    }

    // ---- pointer ----

    private void ModeHover(Point point)
    {
        if (Mode is EditMode.Cut or EditMode.QuickSlice or EditMode.TargetWeld)
        {
            var snap = Mode == EditMode.QuickSlice ? null : Snap(point, Mode == EditMode.Cut);
            _snapped = snap?.Point;
            _snappedWorld = snap?.World ?? default;
            _cursor = point;
            Refresh();
        }
    }

    private Point _cursor;

    private bool ModeDragStarting(Point point)
    {
        _pressed = point;
        if (Mode == EditMode.TargetWeld && _document.EditObject is { } o)
        {
            var view = CurrentPickView();
            var p = new Vector2((float)point.X, (float)point.Y);
            _weldSource = null;
            _weldSourceEdge = null;
            if (_document.Level == SubLevel.Vertex && SubPicking.PickVertex(o.Mesh, o.LocalToWorld, view, p, _state.IgnoreBackfacing) is { } v)
            {
                _weldSource = v;
                _weldSourceWorld = Vector3.Transform(o.Mesh.Positions[v], o.LocalToWorld);
            }
            else if (_document.Level == SubLevel.Edge && SubPicking.PickEdge(o.Mesh, o.LocalToWorld, view, p, _state.IgnoreBackfacing, boundaryOnly: true) is { } e)
            {
                _weldSourceEdge = e;
                _weldSourceWorld = Vector3.Transform((o.Mesh.Positions[e.A] + o.Mesh.Positions[e.B]) * 0.5f, o.LocalToWorld);
            }
        }
        return true;
    }

    private void ModeDragMoved(Point point)
    {
        _cursor = point;
        if (Mode == EditMode.TargetWeld && (_weldSource != null || _weldSourceEdge != null))
        {
            var snap = Snap(point, false);
            _snapped = snap?.Point;
            _snappedWorld = snap?.World ?? default;
            Refresh();
        }
    }

    private void ModeDragEnded(Point point)
    {
        var start = _pressed;
        _pressed = null;
        if (start == null || _document.EditObject is not { } o)
            return;
        bool click = Distance(start.Value, point) <= ClickSlop;
        switch (Mode)
        {
            case EditMode.Cut when click:
                CutClick(point);
                break;
            case EditMode.QuickSlice when click:
                QuickSliceClick(point);
                break;
            case EditMode.TargetWeld:
                TargetWeldEnd(point, o);
                break;
        }
    }

    private void CutClick(Point point)
    {
        if (Snap(point, true) is not { } snap)
        {
            Prompt?.Invoke("Click on a vertex or an edge.");
            return;
        }
        if (_first is not { } first)
        {
            _first = snap.Point;
            _firstWorld = snap.World;
            Refresh();
            return;
        }
        var o = _document.EditObject!;
        if (!Matrix4x4.Invert(o.LocalToWorld, out var worldToLocal))
            return;
        var view = Vector3.Normalize(Vector3.TransformNormal(_viewer.Camera.Forward, worldToLocal));
        var endLocal = Vector3.Transform(snap.World, worldToLocal);
        CommitOperation?.Invoke("Cut", (mesh, level, selection) => CutOps.Cut(mesh, first, snap.Point, view));
        // The mesh changed: continue from the vertex that is now at the end point.
        var edited = _document.EditObject;
        if (edited != null)
        {
            int nearest = Enumerable.Range(0, edited.Mesh.Positions.Count).OrderBy(v => Vector3.DistanceSquared(edited.Mesh.Positions[v], endLocal)).First();
            _first = SurfacePoint.AtVertex(nearest);
            _firstWorld = Vector3.Transform(edited.Mesh.Positions[nearest], edited.LocalToWorld);
        }
        Refresh();
    }

    private void QuickSliceClick(Point point)
    {
        if (_slicePixel is not { } first)
        {
            _slicePixel = point;
            Prompt?.Invoke("QuickSlice: click the second point.");
            return;
        }
        _slicePixel = null;
        var o = _document.EditObject!;
        if (!_viewer.TryGetPickRay(first, out var o1, out var d1) || !_viewer.TryGetPickRay(point, out var o2, out var d2) || !Matrix4x4.Invert(o.LocalToWorld, out var worldToLocal))
            return;
        var p0 = Vector3.Transform(o1, worldToLocal);
        var p1 = Vector3.Transform(o1 + d1 * 10f, worldToLocal);
        var p2 = Vector3.Transform(o2 + d2 * 10f, worldToLocal);
        var normal = Vector3.Cross(p1 - p0, p2 - p0);
        float distance = Vector3.Dot(normal, p0);
        CommitOperation?.Invoke("QuickSlice", (mesh, level, selection) =>
            SliceOps.Slice(mesh, normal, distance, level is SubLevel.Polygon or SubLevel.Element && selection.Faces.Count > 0 ? selection.Faces : null));
    }

    private void TargetWeldEnd(Point point, SceneObject o)
    {
        var view = CurrentPickView();
        var p = new Vector2((float)point.X, (float)point.Y);
        if (_weldSource is { } source)
        {
            if (SubPicking.PickVertex(o.Mesh, o.LocalToWorld, view, p, _state.IgnoreBackfacing) is { } target && target != source)
                CommitOperation?.Invoke("Target Weld", (mesh, level, selection) => WeldOps.WeldTo(mesh, SubSelection.Empty.WithVertices(new[] { source }), target));
        }
        else if (_weldSourceEdge is { } edge)
        {
            if (SubPicking.PickEdge(o.Mesh, o.LocalToWorld, view, p, _state.IgnoreBackfacing, boundaryOnly: true) is { } target && !target.Equals(edge))
                CommitOperation?.Invoke("Target Weld", (mesh, level, selection) => WeldOps.WeldEdgeTo(mesh, edge, target));
        }
        _weldSource = null;
        _weldSourceEdge = null;
        _snapped = null;
        Refresh();
    }

    // ---- overlay ----

    private void AddModeLayers(List<OverlayLayer> layers)
    {
        if (Mode == EditMode.None)
            return;
        var layer = new OverlayLayer { DepthTest = false };
        if (Mode == EditMode.Cut || Mode == EditMode.TargetWeld)
        {
            bool dragging = Mode == EditMode.TargetWeld && (_weldSource != null || _weldSourceEdge != null);
            if (Mode == EditMode.Cut && _first != null)
            {
                layer.Points.Add(new OverlayPoint(_firstWorld, ModeColor, 8f));
                if (_snapped != null)
                    layer.Lines.Add(new OverlayLine(_firstWorld, _snappedWorld, ModeColor));
            }
            if (dragging)
            {
                layer.Points.Add(new OverlayPoint(_weldSourceWorld, ModeColor, 8f));
                if (_snapped != null)
                    layer.Lines.Add(new OverlayLine(_weldSourceWorld, _snappedWorld, ModeColor));
            }
            if (_snapped != null)
                layer.Points.Add(new OverlayPoint(_snappedWorld, ModeColor, 7f));
        }
        if (!layer.IsEmpty)
            layers.Add(layer);
    }
}
