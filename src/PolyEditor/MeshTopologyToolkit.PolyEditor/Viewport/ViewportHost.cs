using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.DocumentView;
using MeshTopologyToolkit.PolyEditor.Tools;
using MeshTopologyToolkit.Viewer.Camera;

namespace MeshTopologyToolkit.PolyEditor.Viewport;

/// <summary>One viewport with its own camera, shading, document view and tools; all cells share the document and the tool settings.</summary>
internal sealed class ViewportCell
{
    public ViewportCell(PolyDocument document, EditorState state, ViewPreset view)
    {
        Panel = new ViewportPanel();
        Bridge = new DocumentViewBridge(document, Panel.Viewer);
        Tools = new ViewportTools(document, state, Panel.Viewer, Panel, Bridge);
        Frame = new Border { Child = Panel, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent };
        if (view != ViewPreset.Perspective)
            Panel.Viewer.SetView(view);
    }

    public ViewportPanel Panel { get; }

    public DocumentViewBridge Bridge { get; }

    public ViewportTools Tools { get; }

    /// <summary>The border around the viewport; lit when the cell is the active one.</summary>
    public Border Frame { get; }
}

/// <summary>The viewport area: one viewport, or four (Top, Front, Left, Perspective) with the last clicked one active.</summary>
internal sealed class ViewportHost : Grid
{
    private static readonly IBrush ActiveBrush = new SolidColorBrush(Color.FromRgb(230, 190, 70));
    private static readonly ViewPreset[] QuadViews = { ViewPreset.Top, ViewPreset.Front, ViewPreset.Left, ViewPreset.Perspective };

    private readonly List<ViewportCell> _cells = new();
    private ViewportCell _active;
    private bool _quad;

    /// <param name="configure">Called once for every cell to hook up the editor's handlers.</param>
    public ViewportHost(PolyDocument document, EditorState state, Action<ViewportCell> configure, bool quad)
    {
        RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
        ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));

        // Order in the grid: Top, Front / Left, Perspective. The perspective cell is the active one first.
        foreach (var view in QuadViews)
        {
            var cell = new ViewportCell(document, state, view);
            _cells.Add(cell);
            Children.Add(cell.Frame);
            configure(cell);
            var captured = cell;
            cell.Frame.AddHandler(PointerPressedEvent, (_, _) => Activate(captured), RoutingStrategies.Tunnel, true);
            cell.Panel.Viewer.GotFocus += (_, _) => Activate(captured);
        }
        _active = _cells[3];
        _quad = quad;
        Layout();
    }

    public IReadOnlyList<ViewportCell> Cells => _cells;

    public ViewportCell Active => _active;

    public bool IsQuad => _quad;

    /// <summary>Raised after another cell became active (the previous one is given first).</summary>
    public event Action<ViewportCell, ViewportCell>? ActiveChanged;

    public event Action? LayoutChanged;

    public void ForEach(Action<ViewportCell> action)
    {
        foreach (var cell in _cells)
            action(cell);
    }

    /// <summary>Shows a floating panel (the operation caddy) over the lower left of the whole area.</summary>
    public void AddOverlay(Control overlay)
    {
        SetRowSpan(overlay, 2);
        SetColumnSpan(overlay, 2);
        Children.Add(overlay);
    }

    public void Activate(ViewportCell cell)
    {
        if (ReferenceEquals(cell, _active))
            return;
        var previous = _active;
        _active = cell;
        Layout();
        ActiveChanged?.Invoke(previous, cell);
    }

    /// <summary>Switches between four viewports and the active one maximized.</summary>
    public void SetQuad(bool quad)
    {
        if (_quad == quad)
            return;
        _quad = quad;
        Layout();
        LayoutChanged?.Invoke();
    }

    public void ToggleMaximize() => SetQuad(!_quad);

    private void Layout()
    {
        for (int i = 0; i < _cells.Count; ++i)
        {
            var cell = _cells[i];
            bool isActive = ReferenceEquals(cell, _active);
            if (_quad)
            {
                SetRow(cell.Frame, i / 2);
                SetColumn(cell.Frame, i % 2);
                SetRowSpan(cell.Frame, 1);
                SetColumnSpan(cell.Frame, 1);
                cell.Frame.IsVisible = true;
                cell.Frame.BorderBrush = isActive ? ActiveBrush : Brushes.Transparent;
            }
            else
            {
                SetRow(cell.Frame, 0);
                SetColumn(cell.Frame, 0);
                SetRowSpan(cell.Frame, 2);
                SetColumnSpan(cell.Frame, 2);
                cell.Frame.IsVisible = isActive;
                cell.Frame.BorderBrush = Brushes.Transparent;
            }
        }
        foreach (var cell in _cells)
            cell.Panel.Viewer.RequestNextFrameRendering();
    }
}
