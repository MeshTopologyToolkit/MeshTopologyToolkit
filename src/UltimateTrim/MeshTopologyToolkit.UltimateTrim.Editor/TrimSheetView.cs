using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace MeshTopologyToolkit.UltimateTrim.Editor;

/// <summary>Shows the rows of the trim sheet with the UV islands of the charts. Click a chart to select it, drag it to move it inside the trim, use the wheel to change the texel density, click an empty trim row to move the selection to that trim.</summary>
internal sealed class TrimSheetView : Control
{
    private TrimGenerationArguments? _args;
    private IReadOnlyList<ChartMapping> _charts = Array.Empty<ChartMapping>();
    private Dictionary<int, List<Vector2[]>> _uvs = new();
    private HashSet<int> _selection = new();
    private bool _dragging;
    private bool _dragMoved;
    private Point _lastPoint;

    private static readonly IBrush RowA = new SolidColorBrush(Color.FromRgb(0x2b, 0x30, 0x3a));
    private static readonly IBrush RowB = new SolidColorBrush(Color.FromRgb(0x23, 0x27, 0x30));
    private static readonly IBrush Text = new SolidColorBrush(Color.FromRgb(0x9a, 0xa4, 0xb5));
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.FromRgb(0x50, 0x58, 0x66)), 1);
    private static readonly IPen Island = new Pen(new SolidColorBrush(Color.FromArgb(0xa0, 0x6f, 0xb7, 0xff)), 1);
    private static readonly IBrush IslandFill = new SolidColorBrush(Color.FromArgb(0x30, 0x6f, 0xb7, 0xff));
    private static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.FromRgb(0xff, 0xd8, 0x4a)), 1.5);
    private static readonly IBrush SelectedFill = new SolidColorBrush(Color.FromArgb(0x55, 0xff, 0xd8, 0x4a));

    /// <summary>A chart was clicked (null when empty space was clicked). The flag tells that Shift or Ctrl was down.</summary>
    public event Action<ChartMapping?, bool>? ChartClicked;

    /// <summary>An empty trim row was clicked.</summary>
    public event Action<int>? TrimClicked;

    /// <summary>A drag of the selected charts starts.</summary>
    public event Action? DragStarted;

    /// <summary>The selected charts are dragged by this much in fractions of the trim size.</summary>
    public event Action<float, float>? Dragged;

    /// <summary>The wheel turned over the sheet (positive away from the user).</summary>
    public event Action<float>? Wheel;

    public TrimSheetView()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public void SetData(TrimGenerationArguments? args, IReadOnlyList<ChartMapping> charts, Dictionary<int, List<Vector2[]>> uvs, HashSet<int> selection)
    {
        _args = args;
        _charts = charts;
        _uvs = uvs;
        _selection = selection;
        InvalidateVisual();
    }

    private (Point Origin, double Scale) Layout()
    {
        if (_args == null)
            return (default, 1);
        var scale = Math.Min(Bounds.Width / _args.WidthInPixels, Bounds.Height / _args.HeightInPixels);
        var origin = new Point((Bounds.Width - _args.WidthInPixels * scale) * 0.5, (Bounds.Height - _args.HeightInPixels * scale) * 0.5);
        return (origin, scale);
    }

    private Point ToScreen(Vector2 uv, Point origin, double scale)
        => new Point(origin.X + uv.X * _args!.WidthInPixels * scale, origin.Y + uv.Y * _args.HeightInPixels * scale);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x18, 0x1b, 0x20)), null, new Rect(Bounds.Size));
        if (_args == null)
            return;
        var (origin, scale) = Layout();
        var y = 0.0;
        for (int i = 0; i < _args.TrimHeights.Count; ++i)
        {
            var h = _args.TrimHeights[i];
            var rect = new Rect(origin.X, origin.Y + y * scale, _args.WidthInPixels * scale, h * scale);
            context.DrawRectangle(i % 2 == 0 ? RowA : RowB, Border, rect);
            if (h * scale >= 12)
            {
                var label = new FormattedText($"{i}: {h}px", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, Text);
                context.DrawText(label, new Point(rect.X + 4, rect.Y + 1));
            }
            y += h;
        }

        foreach (var chart in _charts)
        {
            if (!_uvs.TryGetValue(chart.Id, out var triangles) || _selection.Contains(chart.Id))
                continue;
            context.DrawGeometry(IslandFill, Island, BuildGeometry(triangles, origin, scale));
        }
        foreach (var chart in _charts)
        {
            if (!_selection.Contains(chart.Id) || !_uvs.TryGetValue(chart.Id, out var triangles))
                continue;
            context.DrawGeometry(SelectedFill, SelectedPen, BuildGeometry(triangles, origin, scale));
        }
    }

    private Geometry BuildGeometry(List<Vector2[]> triangles, Point origin, double scale)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            foreach (var t in triangles)
            {
                ctx.BeginFigure(ToScreen(t[0], origin, scale), true);
                ctx.LineTo(ToScreen(t[1], origin, scale));
                ctx.LineTo(ToScreen(t[2], origin, scale));
                ctx.EndFigure(true);
            }
        }
        return geometry;
    }

    private ChartMapping? HitChart(Point point)
    {
        if (_args == null)
            return null;
        var (origin, scale) = Layout();
        ChartMapping? Find(IEnumerable<ChartMapping> charts)
        {
            foreach (var chart in charts)
            {
                if (!_uvs.TryGetValue(chart.Id, out var triangles))
                    continue;
                foreach (var t in triangles)
                    if (Inside(point, ToScreen(t[0], origin, scale), ToScreen(t[1], origin, scale), ToScreen(t[2], origin, scale)))
                        return chart;
            }
            return null;
        }
        return Find(_charts.Where(c => _selection.Contains(c.Id))) ?? Find(_charts.Where(c => !_selection.Contains(c.Id)));
    }

    private static bool Inside(Point p, Point a, Point b, Point c)
    {
        double Sign(Point p1, Point p2, Point p3) => (p1.X - p3.X) * (p2.Y - p3.Y) - (p2.X - p3.X) * (p1.Y - p3.Y);
        var d1 = Sign(p, a, b);
        var d2 = Sign(p, b, c);
        var d3 = Sign(p, c, a);
        var negative = d1 < 0 || d2 < 0 || d3 < 0;
        var positive = d1 > 0 || d2 > 0 || d3 > 0;
        return !(negative && positive);
    }

    private int RowAt(Point point)
    {
        if (_args == null)
            return -1;
        var (origin, scale) = Layout();
        var y = (point.Y - origin.Y) / scale;
        var x = (point.X - origin.X) / scale;
        if (x < 0 || x > _args.WidthInPixels || y < 0)
            return -1;
        var top = 0.0;
        for (int i = 0; i < _args.TrimHeights.Count; ++i)
        {
            if (y < top + _args.TrimHeights[i])
                return i;
            top += _args.TrimHeights[i];
        }
        return -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var additive = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0;
        var hit = HitChart(point);
        if (hit != null)
        {
            if (!_selection.Contains(hit.Id) || additive)
                ChartClicked?.Invoke(hit, additive);
            _dragging = _selection.Contains(hit.Id);
            _dragMoved = false;
            _lastPoint = point;
            e.Pointer.Capture(this);
        }
        else
        {
            var row = RowAt(point);
            if (row >= 0 && _selection.Count > 0)
                TrimClicked?.Invoke(row);
            else
                ChartClicked?.Invoke(null, additive);
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging || _args == null)
            return;
        var point = e.GetPosition(this);
        if (!_dragMoved)
        {
            var d = point - _lastPoint;
            if (d.X * d.X + d.Y * d.Y < 9)
                return;
            _dragMoved = true;
            DragStarted?.Invoke();
        }
        var (_, scale) = Layout();
        var delta = point - _lastPoint;
        _lastPoint = point;
        // Trim texels per screen pixel; the caller turns them into fractions of the trim of each chart.
        Dragged?.Invoke((float)(delta.X / scale), (float)(delta.Y / scale));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_selection.Count == 0)
            return;
        Wheel?.Invoke((float)e.Delta.Y);
        e.Handled = true;
    }
}
