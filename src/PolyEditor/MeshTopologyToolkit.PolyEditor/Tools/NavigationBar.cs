using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>
/// The viewport navigation buttons at the bottom right, like 3ds Max: Zoom, Zoom Extents, Field of View, Pan, Orbit (right click for
/// Orbit, Orbit Selected and Orbit Sub-Object) and Maximize Viewport. A toggle stays active until right click or Esc.
/// </summary>
internal sealed class NavigationBar : StackPanel
{
    private readonly EditorState _state;
    private readonly List<(ToggleButton Button, NavTool Tool)> _toggles = new();
    private readonly ToggleButton _orbit;

    public NavigationBar(EditorState state, Action zoomExtents, Action maximize, Control orbitMenu)
    {
        _state = state;
        Orientation = Orientation.Horizontal;
        Spacing = 2;

        AddToggle("\u2315", "Zoom: drag up or down in a viewport (right click or Esc ends)", NavTool.Zoom);
        Children.Add(Action("\u2922", "Zoom Extents: show the selection, or the whole scene", zoomExtents));
        AddToggle("\u25D4", "Field of View: drag up or down in a perspective viewport", NavTool.FieldOfView);
        AddToggle("\u2725", "Pan: drag in a viewport to move the view", NavTool.Pan);
        _orbit = AddToggle("\u27F3", "Orbit: drag to rotate the view. Right click this button for Orbit, Orbit Selected and Orbit Sub-Object", NavTool.Orbit);
        _orbit.ContextFlyout = new Flyout { Content = orbitMenu, Placement = PlacementMode.TopEdgeAlignedRight };
        Children.Add(Action("\u25A3", "Maximize Viewport Toggle (Alt+W)", maximize));
        state.Changed += Sync;
        Sync();
    }

    private ToggleButton AddToggle(string glyph, string tip, NavTool tool)
    {
        var button = new ToggleButton { Content = glyph, Width = 30, Padding = new Thickness(0, 2), FontSize = 15 };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) =>
        {
            // The click toggles the button itself; the state decides what is on.
            _state.NavTool = _state.NavTool == tool ? NavTool.None : tool;
            Sync();
        };
        _toggles.Add((button, tool));
        Children.Add(button);
        return button;
    }

    private static Button Action(string glyph, string tip, Action run)
    {
        var button = new Button { Content = glyph, Width = 30, Padding = new Thickness(0, 2), FontSize = 15 };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => run();
        return button;
    }

    private void Sync()
    {
        foreach (var (button, tool) in _toggles)
            button.IsChecked = _state.NavTool == tool;
    }
}
