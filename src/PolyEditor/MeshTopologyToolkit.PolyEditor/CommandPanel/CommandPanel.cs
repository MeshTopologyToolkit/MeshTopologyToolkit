using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using MeshTopologyToolkit.EditablePoly;
using Avalonia.Layout;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The right hand panel with the Create, Modify, Hierarchy and Utilities tabs. Create and Modify work; the other tabs arrive with the next phases.</summary>
internal sealed class CommandPanel : TabControl
{
    private readonly EditorState _state;
    private readonly List<(ToggleButton Button, string Kind)> _createButtons = new();

    // A subclass only gets the TabControl template when it says so.
    protected override Type StyleKeyOverride => typeof(TabControl);

    public CommandPanel(PolyDocument document, EditorState state, MeshTopologyToolkit.PolyEditor.Tools.TypeInController typeIn, Action<SubLevel> enterLevel, Action<string> runCommand, MeshTopologyToolkit.PolyEditor.Tools.OperationCaddy caddy, Action<string> prompt)
    {
        _state = state;
        MinWidth = 240;
        ItemsSource = new[]
        {
            IconTab("Create", "M12 3l8 4.5v9L12 21l-8-4.5v-9z M4 7.5l8 4.5 8-4.5 M12 12v9", BuildCreate()),
            IconTab("Modify", "M4 7h9 M17 7h3 M13 4.5v5 M4 17h3 M11 17h9 M7 14.5v5", new ScrollViewer { Content = new ModifyPanel(document, typeIn, state, enterLevel, runCommand, caddy, prompt) }),
            IconTab("Rig", "M12 3a2 2 0 100 4 2 2 0 000-4z M12 7v6 M7 10h10 M12 13l-4 8 M12 13l4 8", new ScrollViewer { Content = _rigPanel = new RigPanel(document, state, prompt) }),
            IconTab("Hierarchy", "M9 3h6v4H9z M3 17h6v4H3z M15 17h6v4h-6z M12 7v5 M6 17v-5h12v5", new ScrollViewer { Content = new HierarchyPanel(state, runCommand) }),
            IconTab("Utilities", "M3 8h18v12H3z M9 8V5h6v3 M3 13h18", Placeholder("Utilities will appear here.")),
        };
        state.Changed += Refresh;
        // Switching tabs puts the current tool (move, rotate, create...) down: back to plain selection.
        SelectionChanged += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, this))
                return;
            if (_showingModify)
                return;
            state.CreateKind = null;
            state.NavTool = NavTool.None;
            state.Tool = ToolMode.Select;
            state.EditBones = false;
            state.PaintWeights = false;
            // Sub-object editing belongs to the Modify tab: leaving it goes back to the object level.
            if (SelectedIndex != 1 && document.Level != SubLevel.Object)
                document.ExitSubObject();
        };
        Refresh();
    }

    /// <summary>A tab with a line icon (24 x 24 path data) instead of a text header; the name is its tooltip.</summary>
    private static TabItem IconTab(string name, string pathData, Control content)
    {
        var tab = new TabItem { Content = content, Padding = new Thickness(10, 6) };
        var icon = new Avalonia.Controls.Shapes.Path
        {
            Data = Avalonia.Media.Geometry.Parse(pathData),
            StrokeThickness = 1.6,
            StrokeLineCap = Avalonia.Media.PenLineCap.Round,
            StrokeJoin = Avalonia.Media.PenLineJoin.Round,
            Stretch = Avalonia.Media.Stretch.Uniform,
            Width = 20,
            Height = 20,
        };
        // The icon takes the color of the tab text, so the selected tab is bright like a text header would be.
        icon.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, tab.GetObservable(TemplatedControl.ForegroundProperty));
        tab.Header = icon;
        ToolTip.SetTip(tab, name);
        AutomationProperties.SetName(tab, name);
        return tab;
    }

    private RigPanel? _rigPanel;

    /// <summary>Brings the Rig tab to the front (without putting the current tool down) and returns its panel.</summary>
    public RigPanel? ShowRig()
    {
        _showingModify = true;
        try
        {
            SelectedIndex = 2;
        }
        finally
        {
            _showingModify = false;
        }
        return _rigPanel;
    }

    private bool _showingModify;

    /// <summary>Brings the Modify tab to the front without putting the current tool down (used when a sub-object key is pressed).</summary>
    public void ShowModify()
    {
        if (SelectedIndex == 1)
            return;
        _showingModify = true;
        try
        {
            SelectedIndex = 1;
        }
        finally
        {
            _showingModify = false;
        }
    }

    private Control BuildCreate()
    {
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var primitive in PrimitiveParams.Defaults)
        {
            var kind = primitive.Kind;
            var button = new ToggleButton { Content = primitive.DisplayName, MinWidth = 100, Margin = new Thickness(2) };
            button.Click += (_, _) => _state.CreateKind = _state.CreateKind == kind ? null : kind;
            ToolTip.SetTip(button, $"Drag in the viewport to size the base, move the mouse for the height and click to confirm. Right click or Esc cancels.");
            _createButtons.Add((button, kind));
            buttons.Children.Add(button);
        }
        return new StackPanel
        {
            Margin = new Thickness(8),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Standard Primitives", FontWeight = Avalonia.Media.FontWeight.SemiBold },
                buttons,
            },
        };
    }

    private void Refresh()
    {
        foreach (var (button, kind) in _createButtons)
            button.IsChecked = _state.CreateKind == kind;
    }

    private static Control Placeholder(string text) => new TextBlock { Text = text, Margin = new Thickness(8), Opacity = 0.7, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
}
