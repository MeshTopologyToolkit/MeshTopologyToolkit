using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.Tools;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The UVW Map rollout of the Modify tab: projections, flatten, pack and the UV editor.</summary>
internal sealed class UvPanel : StackPanel
{
    private readonly PolyDocument _document;
    private readonly OperationCaddy _caddy;
    private readonly Action<string> _prompt;
    private readonly ComboBox _axis = new() { ItemsSource = new[] { "X", "Y", "Z" }, SelectedIndex = 2, MinWidth = 60 };
    private readonly CheckBox _fit = new() { Content = "Fit to bounds", IsChecked = true };
    private readonly NumericUpDown _tileU = Field(1, 0.01m, 1000, 0.25m);
    private readonly NumericUpDown _tileV = Field(1, 0.01m, 1000, 0.25m);
    private readonly NumericUpDown _offU = Field(0, -1000, 1000, 0.05m);
    private readonly NumericUpDown _offV = Field(0, -1000, 1000, 0.05m);
    private readonly NumericUpDown _rotate = Field(0, -360, 360, 5);
    private readonly NumericUpDown _angle = Field(45, 0, 180, 5);
    private readonly NumericUpDown _spacing = Field(0.01m, 0, 0.2m, 0.005m);
    private readonly CheckBox _allowRotate = new() { Content = "Allow 90° rotation", IsChecked = true };
    private readonly CheckBox _islands = new() { Content = "Unfold: cut at existing UV islands" };

    public UvPanel(PolyDocument document, OperationCaddy caddy, Action<string> runCommand, Action<string> prompt)
    {
        _document = document;
        _caddy = caddy;
        _prompt = prompt;
        Spacing = 4;

        Children.Add(new TextBlock { Text = "UVW Map", Opacity = 0.7 });
        var projections = new WrapPanel();
        foreach (var (id, label) in new[] { ("uvPlanar", "Planar"), ("uvBox", "Box"), ("uvCylindrical", "Cylindrical"), ("uvSpherical", "Spherical") })
            projections.Children.Add(Run(label, id));
        Children.Add(projections);
        Children.Add(Row("Axis", _axis));
        Children.Add(_fit);
        Children.Add(Row("Tiling", _tileU, _tileV));
        Children.Add(Row("Offset", _offU, _offV));
        Children.Add(Row("Rotate", _rotate));

        Children.Add(new TextBlock { Text = "Unwrap", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        Children.Add(Row("Angle", _angle));
        Children.Add(Row("Spacing", _spacing));
        Children.Add(_allowRotate);
        Children.Add(_islands);
        var unwrap = new WrapPanel();
        unwrap.Children.Add(Run("Flatten", "uvFlatten"));
        unwrap.Children.Add(Run("Unfold (LSCM)", "uvUnfold"));
        unwrap.Children.Add(Run("Pack", "uvPack"));
        unwrap.Children.Add(Run("Normalize Density", "uvNormalize"));
        Children.Add(unwrap);

        var editor = new Button { Content = "UV Editor..." };
        editor.Click += (_, _) => runCommand(MeshTopologyToolkit.EditablePoly.Input.CommandIds.EditUvEditor);
        var checker = new Button { Content = "Checker" };
        checker.Click += (_, _) => runCommand(MeshTopologyToolkit.EditablePoly.Input.CommandIds.ViewChecker);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { editor, checker } });
    }

    private static NumericUpDown Field(decimal value, decimal min, decimal max, decimal step) =>
        new() { Value = value, Minimum = min, Maximum = max, Increment = step, FormatString = "0.###", Width = 90 };

    private static Control Row(string label, params Control[] fields)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Children.Add(new TextBlock { Text = label, Width = 54, VerticalAlignment = VerticalAlignment.Center });
        foreach (var f in fields)
            row.Children.Add(f);
        return row;
    }

    private Button Run(string label, string operationId)
    {
        var button = new Button { Content = label, Margin = new Thickness(0, 0, 4, 4) };
        button.Click += (_, _) => Apply(operationId);
        return button;
    }

    private Dictionary<string, float> Values() => new()
    {
        ["axis"] = Math.Max(0, _axis.SelectedIndex),
        ["fit"] = _fit.IsChecked == true ? 1f : 0f,
        ["tileU"] = (float)(_tileU.Value ?? 1),
        ["tileV"] = (float)(_tileV.Value ?? 1),
        ["offU"] = (float)(_offU.Value ?? 0),
        ["offV"] = (float)(_offV.Value ?? 0),
        ["rotate"] = (float)(_rotate.Value ?? 0),
        ["angle"] = (float)(_angle.Value ?? 45),
        ["spacing"] = (float)(_spacing.Value ?? 0.01m),
        ["padding"] = (float)(_spacing.Value ?? 0.01m),
        ["islands"] = _islands.IsChecked == true ? 1f : 0f,
    };

    private void Apply(string id)
    {
        var op = EditOperations.Find(id);
        if (op == null)
            return;
        var values = Values();
        // Pack and Normalize use "rotate" for the allow-rotate flag, mapping uses it as the angle.
        if (id is "uvPack" or "uvNormalize" or "uvUnfold")
            values["rotate"] = _allowRotate.IsChecked == true ? 1f : 0f;
        switch (_document.Level)
        {
            case SubLevel.Object:
                var error = ObjectOps.ApplyToSelected(_document, op.Name, m => op.Run(m, SubLevel.Polygon, SubSelection.Empty, values));
                _prompt(error ?? op.Name + " applied.");
                break;
            case SubLevel.Polygon:
            case SubLevel.Element:
                if (_document.SubSelection.Faces.Count == 0)
                {
                    _prompt("Select polygons first, or leave the sub-object level to map the whole object.");
                    return;
                }
                _caddy.Run(op, values);
                _prompt(op.Name + ": adjust the values in the preview, then OK.");
                break;
            default:
                _prompt("Switch to the Polygon level or leave the sub-object level.");
                break;
        }
    }
}
