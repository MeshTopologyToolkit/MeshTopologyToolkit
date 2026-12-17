using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.UvEditor;

internal enum UvTool { Select, Move, Rotate, Scale }

internal enum UvPickMode { Corner, Edge, Polygon }

/// <summary>Draws the UVs of the edited object and edits them with the mouse. Every change goes through the document (one undo step per drag).</summary>
internal sealed class UvCanvas : Control
{
    private readonly PolyDocument _document;
    private PolyMesh? _mesh;
    private int _objectId = -1;
    private List<int> _faces = new();
    private HashSet<(int Face, int Corner)> _selection = new();

    private double _zoom = 300;
    private Point _origin = new(40, 40);
    private bool _fitted;

    private enum Drag { None, Pan, Marquee, Edit }
    private Drag _drag;
    private Point _dragStart;
    private Point _dragNow;
    private PolyMesh? _dragMesh;
    private Vector2 _dragPivot;
    private Vector2 _dragStartUv;
    private KeyModifiers _dragModifiers;

    public UvCanvas(PolyDocument document)
    {
        _document = document;
        ClipToBounds = true;
        Focusable = true;
        document.Changed += Reload;
        document.SelectionChanged += Reload;
        document.SubObjectChanged += Reload;
        Reload();
    }

    public UvTool Tool { get; set; } = UvTool.Select;

    public UvPickMode PickMode { get; set; } = UvPickMode.Corner;

    public IReadOnlySet<(int Face, int Corner)> Selection => _selection;

    public PolyMesh? Mesh => _mesh;

    public int ObjectId => _objectId;

    /// <summary>Raised when the shown object, its UVs or the UV selection changed.</summary>
    public event Action? StateChanged;

    public string? Title { get; private set; }

    private void Reload()
    {
        var target = _document.EditObject ?? (_document.Selection.Count == 1 ? _document.SelectedObjects[0] : null);
        if (target == null)
        {
            _mesh = null;
            _objectId = -1;
            _faces = new();
            _selection = new();
            Title = null;
        }
        else
        {
            if (_objectId != target.Id)
            {
                _selection = new();
                _fitted = false;
            }
            _objectId = target.Id;
            _mesh = target.Mesh;
            Title = target.Name;
            var sub = _document.EditObject != null && _document.Level is SubLevel.Polygon or SubLevel.Element ? _document.SubSelection.Faces : null;
            _faces = (sub != null && sub.Count > 0 ? sub.Where(f => f < _mesh.Faces.Count) : Enumerable.Range(0, _mesh.Faces.Count)).Where(f => !_mesh.Faces[f].Hidden).ToList();
            _selection.RemoveWhere(s => s.Face >= _mesh.Faces.Count || s.Corner >= _mesh.Faces[s.Face].Count);
        }
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    public void SetSelection(HashSet<(int Face, int Corner)> selection)
    {
        _selection = selection;
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    /// <summary>Selects the corners at the given mesh vertices (used when the viewport selects vertices).</summary>
    public void SelectVertices(IReadOnlySet<int> vertices)
    {
        if (_mesh == null)
            return;
        var corners = new HashSet<(int Face, int Corner)>();
        foreach (var f in _faces)
            for (int c = 0; c < _mesh.Faces[f].Count; ++c)
                if (vertices.Contains(_mesh.Faces[f].Vertices[c]))
                    corners.Add((f, c));
        SetSelection(corners);
    }

    public void SelectAll() => SetSelection(_mesh == null ? new() : UvEdit.CornersOf(_mesh, _faces));

    public void Frame()
    {
        Fit();
        InvalidateVisual();
    }

    /// <summary>Computes the zoom and origin that show the selection (or the whole texture square). Safe to call while rendering.</summary>
    private void Fit()
    {
        if (_mesh == null || Bounds.Width < 10)
            return;
        var corners = _selection.Count > 0 ? _selection : UvEdit.CornersOf(_mesh, _faces);
        var b = UvEdit.Bounds(_mesh, corners) ?? (Vector2.Zero, Vector2.One);
        var min = Vector2.Min(b.Item1, _selection.Count > 0 ? b.Item1 : Vector2.Zero);
        var max = Vector2.Max(b.Item2, _selection.Count > 0 ? b.Item2 : Vector2.One);
        var size = Vector2.Max(max - min, new Vector2(0.05f));
        _zoom = Math.Min((Bounds.Width - 60) / size.X, (Bounds.Height - 60) / size.Y);
        var center = (min + max) * 0.5f;
        _origin = new Point(Bounds.Width / 2 - center.X * _zoom, Bounds.Height / 2 + center.Y * _zoom);
        _fitted = true;
    }

    private Point ToScreen(Vector2 uv) => new(_origin.X + uv.X * _zoom, _origin.Y - uv.Y * _zoom);

    private Vector2 ToUv(Point p) => new((float)((p.X - _origin.X) / _zoom), (float)((_origin.Y - p.Y) / _zoom));

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(38, 38, 42)), bounds);
        if (!_fitted && Bounds.Width > 10)
            Fit();

        // Texture square 0..1 as a checker, with a faint grid of neighbouring tiles.
        var light = new SolidColorBrush(Color.FromRgb(86, 86, 92));
        var dark = new SolidColorBrush(Color.FromRgb(64, 64, 70));
        const int cells = 8;
        for (int y = 0; y < cells; ++y)
            for (int x = 0; x < cells; ++x)
            {
                var a = ToScreen(new Vector2(x / (float)cells, (y + 1) / (float)cells));
                var b = ToScreen(new Vector2((x + 1) / (float)cells, y / (float)cells));
                context.FillRectangle((x + y) % 2 == 0 ? dark : light, new Rect(a, b));
            }
        if (_document.TrimSheet is { } sheet && sheet.TrimHeights.Count > 0)
        {
            var args = sheet.ToArguments();
            var bandA = new SolidColorBrush(Color.FromArgb(150, 70, 110, 150));
            var bandB = new SolidColorBrush(Color.FromArgb(150, 110, 90, 150));
            for (int r = 0; r < args.TrimRecepies.Count; ++r)
            {
                var recipe = args.TrimRecepies[r];
                var a = ToScreen(new Vector2(0, recipe.TexCoord.Y + recipe.TexCoordSize.Y));
                var b = ToScreen(new Vector2(1, recipe.TexCoord.Y));
                context.FillRectangle(r % 2 == 0 ? bandA : bandB, new Rect(a, b));
                var label = new FormattedText($"{r + 1}: {recipe.HeightInPixels}px", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 10, Brushes.Gainsboro);
                if (b.Y - a.Y >= 0 && a.Y - b.Y >= 0 || Math.Abs(b.Y - a.Y) > 10)
                    context.DrawText(label, new Point(Math.Min(a.X, b.X) + 3, Math.Min(a.Y, b.Y)));
            }
        }
        var frame = new Pen(new SolidColorBrush(Color.FromRgb(150, 150, 160)), 1.5);
        context.DrawRectangle(null, frame, new Rect(ToScreen(new Vector2(0, 1)), ToScreen(new Vector2(1, 0))));
        var faint = new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 1);
        for (int t = -3; t <= 4; ++t)
        {
            context.DrawLine(faint, ToScreen(new Vector2(t, -3)), ToScreen(new Vector2(t, 4)));
            context.DrawLine(faint, ToScreen(new Vector2(-3, t)), ToScreen(new Vector2(4, t)));
        }

        if (_mesh == null)
        {
            var text = new FormattedText("Select one object to see its UVs.", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 14, Brushes.Gray);
            context.DrawText(text, new Point(20, 20));
            return;
        }

        var edgePen = new Pen(new SolidColorBrush(Color.FromRgb(235, 235, 235)), 1);
        var selectedEdgePen = new Pen(new SolidColorBrush(Color.FromRgb(255, 90, 70)), 2);
        var fullySelected = UvEdit.FullyCoveredFaces(_mesh, _selection);
        foreach (var f in _faces)
        {
            var face = _mesh.Faces[f];
            var color = _document.Materials[Math.Min(face.MaterialId - 1, _document.Materials.Count - 1) is var m && m >= 0 ? m : 0].Color;
            var fill = fullySelected.Contains(f)
                ? new SolidColorBrush(Color.FromArgb(120, 255, 120, 60))
                : new SolidColorBrush(Color.FromArgb(90, (byte)(color.X * 255), (byte)(color.Y * 255), (byte)(color.Z * 255)));
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(ToScreen(face.Uv[0]), true);
                for (int i = 1; i < face.Count; ++i)
                    g.LineTo(ToScreen(face.Uv[i]));
                g.EndFigure(true);
            }
            context.DrawGeometry(fill, null, geometry);
            for (int i = 0; i < face.Count; ++i)
            {
                int k = (i + 1) % face.Count;
                bool both = _selection.Contains((f, i)) && _selection.Contains((f, k));
                context.DrawLine(both ? selectedEdgePen : edgePen, ToScreen(face.Uv[i]), ToScreen(face.Uv[k]));
            }
        }
        var redBrush = new SolidColorBrush(Color.FromRgb(255, 60, 40));
        foreach (var (f, c) in _selection)
        {
            if (f >= _mesh.Faces.Count || c >= _mesh.Faces[f].Count)
                continue;
            var p = ToScreen(_mesh.Faces[f].Uv[c]);
            context.FillRectangle(redBrush, new Rect(p.X - 3, p.Y - 3, 6, 6));
        }
        if (_selection.Count > 0 && UvEdit.Bounds(_mesh, _selection) is { } sb)
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 200, 80)), 1, DashStyle.Dash), new Rect(ToScreen(new Vector2(sb.Min.X, sb.Max.Y)), ToScreen(new Vector2(sb.Max.X, sb.Min.Y))));
        if (_drag == Drag.Marquee)
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), new Pen(Brushes.White, 1), new Rect(_dragStart, _dragNow));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var before = ToUv(e.GetPosition(this));
        _zoom = Math.Clamp(_zoom * (e.Delta.Y > 0 ? 1.15 : 1 / 1.15), 8, 40000);
        var after = ToScreen(before);
        var cursor = e.GetPosition(this);
        _origin = new Point(_origin.X + cursor.X - after.X, _origin.Y + cursor.Y - after.Y);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        _dragStart = _dragNow = point.Position;
        _dragModifiers = e.KeyModifiers;
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsRightButtonPressed)
        {
            _drag = Drag.Pan;
            e.Pointer.Capture(this);
            return;
        }
        if (!point.Properties.IsLeftButtonPressed || _mesh == null)
            return;
        e.Pointer.Capture(this);
        if (Tool != UvTool.Select && _selection.Count > 0)
        {
            _drag = Drag.Edit;
            _dragMesh = _mesh;
            var center = UvEdit.Center(_mesh, _selection);
            _dragPivot = center;
            _dragStartUv = ToUv(_dragStart);
            _document.BreakCoalescing();
            return;
        }
        _drag = Drag.Marquee;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag == Drag.None)
            return;
        if (_drag == Drag.Pan)
        {
            _origin = new Point(_origin.X + p.X - _dragNow.X, _origin.Y + p.Y - _dragNow.Y);
        }
        else if (_drag == Drag.Edit && _dragMesh != null)
        {
            var now = ToUv(p);
            PolyMesh edited;
            switch (Tool)
            {
                case UvTool.Move:
                    var delta = now - _dragStartUv;
                    if ((_dragModifiers & KeyModifiers.Shift) != 0)
                        delta = MathF.Abs(delta.X) >= MathF.Abs(delta.Y) ? new Vector2(delta.X, 0) : new Vector2(0, delta.Y);
                    edited = UvEdit.Move(_dragMesh, _selection, delta);
                    break;
                case UvTool.Rotate:
                    float a0 = MathF.Atan2(_dragStartUv.Y - _dragPivot.Y, _dragStartUv.X - _dragPivot.X);
                    float a1 = MathF.Atan2(now.Y - _dragPivot.Y, now.X - _dragPivot.X);
                    edited = UvEdit.Rotate(_dragMesh, _selection, _dragPivot, (a1 - a0) * 180f / MathF.PI);
                    break;
                default:
                    float d0 = Vector2.Distance(_dragStartUv, _dragPivot), d1 = Vector2.Distance(now, _dragPivot);
                    float s = d0 > 1e-6f ? d1 / d0 : 1f;
                    edited = UvEdit.Scale(_dragMesh, _selection, _dragPivot, new Vector2(s));
                    break;
            }
            Push(edited);
        }
        _dragNow = p;
        InvalidateVisual();
    }

    private void Push(PolyMesh edited)
    {
        var changes = new Dictionary<(int Face, int Corner), Vector2>();
        foreach (var (f, c) in _selection)
            changes[(f, c)] = edited.Faces[f].Uv[c];
        _document.SetCornerUvs(_objectId, changes, "Edit UVs", "uvDrag");
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        var end = e.GetPosition(this);
        if (_drag == Drag.Marquee && _mesh != null)
        {
            bool click = Math.Abs(end.X - _dragStart.X) < 4 && Math.Abs(end.Y - _dragStart.Y) < 4;
            HashSet<(int, int)> picked;
            if (click)
            {
                var uv = ToUv(end);
                float radius = (float)(8 / _zoom);
                picked = PickMode switch
                {
                    UvPickMode.Corner => UvPicking.PickCorner(_mesh, _faces, uv, radius),
                    UvPickMode.Edge => UvPicking.PickEdge(_mesh, _faces, uv, radius),
                    _ => UvPicking.PickFace(_mesh, _faces, uv),
                };
            }
            else
            {
                var a = ToUv(_dragStart);
                var b = ToUv(end);
                picked = UvPicking.PickRect(_mesh, _faces, Vector2.Min(a, b), Vector2.Max(a, b), PickMode == UvPickMode.Polygon);
            }
            var next = new HashSet<(int Face, int Corner)>(_selection);
            if ((_dragModifiers & KeyModifiers.Alt) != 0)
                next.ExceptWith(picked);
            else if ((_dragModifiers & KeyModifiers.Control) != 0)
            {
                foreach (var k in picked)
                    if (!next.Remove(k))
                        next.Add(k);
            }
            else if ((_dragModifiers & KeyModifiers.Shift) != 0)
                next.UnionWith(picked);
            else
                next = new HashSet<(int Face, int Corner)>(picked);
            _selection = next;
        }
        else if (_drag == Drag.Edit)
        {
            _document.BreakCoalescing();
        }
        _drag = Drag.None;
        _dragMesh = null;
        InvalidateVisual();
        StateChanged?.Invoke();
    }
}
