using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor;

/// <summary>The bottom bar: a prompt, the transform type-in fields (inactive until objects can be selected) and the grid and convention readouts.</summary>
internal sealed class StatusBar : Border
{
    private static readonly string[] AxisNames = { "X", "Y", "Z" };

    private readonly TextBlock _prompt = new() { Text = "Welcome to the Poly Editor.", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _info = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
    private readonly TextBlock _selection = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
    private readonly ToggleButton _mode = new() { Content = "Abs", MinWidth = 56 };

    private readonly ContentControl _navigation = new() { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Puts the viewport navigation buttons at the bottom right.</summary>
    public void SetNavigation(Control navigation) => _navigation.Content = navigation;

    public StatusBar()
    {
        Grid.SetColumn(_navigation, 3);
        Padding = new Thickness(8, 3);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };

        var typeIn = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        typeIn.Children.Add(_selection);
        ToolTip.SetTip(_mode, "Absolute / Offset");
        _mode.Click += (_, _) =>
        {
            _mode.Content = _mode.IsChecked == true ? "Offset" : "Abs";
            ModeChanged?.Invoke();
        };
        typeIn.Children.Add(_mode);
        typeIn.Children.Add(Fields);

        Grid.SetColumn(_prompt, 0);
        Grid.SetColumn(typeIn, 1);
        Grid.SetColumn(_info, 2);
        _info.Margin = new Thickness(16, 0, 0, 0);
        grid.Children.Add(_prompt);
        grid.Children.Add(typeIn);
        grid.Children.Add(_info);
        grid.Children.Add(_navigation);
        Child = grid;
    }

    /// <summary>The transform type-in fields of the current tool.</summary>
    public MeshTopologyToolkit.PolyEditor.Tools.VectorRow Fields { get; } = new(80);

    /// <summary>True when the fields are offsets instead of absolute values.</summary>
    public bool OffsetMode => _mode.IsChecked == true;

    /// <summary>Raised when the Abs / Offset button was clicked.</summary>
    public event Action? ModeChanged;

    public void ShowPrompt(string text) => _prompt.Text = text;

    public void ShowSelection(string selection, int objectCount) => _selection.Text = $"{selection}   |   {objectCount} object(s)";

    /// <summary>The fields are labeled with the axes of the convention; the values are shown in its units.</summary>
    public void ShowConvention(CoordinateConvention convention, float gridSpacing)
    {
        _info.Text = $"Grid = {gridSpacing * convention.UnitScale:0.###} {UnitName(convention.UnitScale)}   |   {convention.Name}: {Describe(convention)}";
    }

    private static string UnitName(float scale) => scale switch
    {
        1f => "m",
        100f => "cm",
        1000f => "mm",
        _ => "units",
    };

    private static string Describe(CoordinateConvention convention)
    {
        string up = AxisNames[convention.UpAxis];
        return $"{up} up, {(convention.IsLeftHanded ? "left" : "right")} handed";
    }
}
