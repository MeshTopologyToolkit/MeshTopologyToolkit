using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.Tools;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The Modeling rollout: mirror, array and boolean operations on the selected objects (all one-shot and undoable).</summary>
internal sealed class ModelingPanel : StackPanel
{
    private readonly PolyDocument _document;
    private readonly Action<string> _prompt;
    private readonly ComboBox _axis = new() { ItemsSource = new[] { "X", "Y", "Z" }, SelectedIndex = 0, MinWidth = 60 };
    private readonly ComboBox _keep = new() { ItemsSource = new[] { "Both sides", "Keep positive", "Keep negative" }, SelectedIndex = 0, MinWidth = 120 };
    private readonly NumericUpDown _offset = Field(0, -10000, 10000, 0.1m);
    private readonly NumericUpDown _weld = Field(0.001m, 0, 10, 0.001m);
    private readonly NumericUpDown _count = new() { Value = 3, Minimum = 1, Maximum = ArrayOps.MaxCount, Increment = 1, FormatString = "0", ShowButtonSpinner = false, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumericUpDown[] _move = { Field(1, -10000, 10000, 0.1m), Field(0, -10000, 10000, 0.1m), Field(0, -10000, 10000, 0.1m) };
    private readonly NumericUpDown[] _rotate = { Field(0, -360, 360, 5), Field(0, -360, 360, 5), Field(0, -360, 360, 5) };
    private readonly NumericUpDown _scale = Field(1, 0.01m, 100, 0.05m);
    private readonly CheckBox _swap = new() { Content = "Swap A and B" };

    public ModelingPanel(PolyDocument document, Action<string> prompt)
    {
        _document = document;
        _prompt = prompt;
        Spacing = 4;

        Children.Add(new TextBlock { Text = "Works on the selected objects, along their local axes.", Opacity = 0.6, TextWrapping = TextWrapping.Wrap });
        Children.Add(new TextBlock { Text = "Mirror", Opacity = 0.7 });
        Children.Add(Row("Axis", _axis, _keep));
        Children.Add(Row("Offset", _offset));
        Children.Add(Row("Weld", _weld));
        Children.Add(Button("Mirror", Mirror));

        Children.Add(new TextBlock { Text = "Array", Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0) });
        Children.Add(Row("Count", _count));
        Children.Add(Row("Move", _move));
        Children.Add(Row("Rotate", _rotate));
        Children.Add(Row("Scale", _scale));
        Children.Add(Button("Array", Array));

        Children.Add(new TextBlock { Text = "Boolean (A = first created)", Opacity = 0.7, Margin = new Thickness(0, 4, 0, 0) });
        Children.Add(_swap);
        var boolean = new WrapPanel();
        foreach (var kind in Enum.GetValues<BooleanKind>())
        {
            var captured = kind;
            boolean.Children.Add(Button(kind.ToString(), () => _prompt(ModelingActions.Boolean(_document, captured, _swap.IsChecked == true))));
        }
        Children.Add(boolean);
    }

    private static NumericUpDown Field(decimal value, decimal min, decimal max, decimal step) =>
        new() { Value = value, Minimum = min, Maximum = max, Increment = step, FormatString = "0.###", ShowButtonSpinner = false, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };

    /// <summary>A label and its fields; the fields share the rest of the row, so they stay wide enough for their numbers.</summary>
    private static Control Row(string label, params Control[] fields)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("52," + string.Join(",", fields.Select(_ => "*"))), ColumnSpacing = 4 };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        for (int i = 0; i < fields.Length; ++i)
        {
            Grid.SetColumn(fields[i], i + 1);
            row.Children.Add(fields[i]);
        }
        return row;
    }

    private static Button Button(string label, Action click)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 0, 4, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private void Run(string name, Func<PolyMesh, OpResult> op)
    {
        if (_document.Level != SubLevel.Object)
        {
            _prompt("Leave the sub-object level first.");
            return;
        }
        _prompt(ObjectOps.ApplyToSelected(_document, name, op) ?? name + " done.");
    }

    private void Mirror() =>
        Run("Mirror", m => MirrorOps.Mirror(m, Math.Max(0, _axis.SelectedIndex), (float)(_offset.Value ?? 0), (MirrorKeep)Math.Max(0, _keep.SelectedIndex), (float)(_weld.Value ?? 0)));

    private void Array()
    {
        var move = new Vector3((float)(_move[0].Value ?? 0), (float)(_move[1].Value ?? 0), (float)(_move[2].Value ?? 0));
        var rotate = new Vector3((float)(_rotate[0].Value ?? 0), (float)(_rotate[1].Value ?? 0), (float)(_rotate[2].Value ?? 0));
        float scale = (float)(_scale.Value ?? 1);
        Run("Array", m => ArrayOps.Array(m, (int)(_count.Value ?? 1), move, rotate, new Vector3(scale), Vector3.Zero));
    }
}
