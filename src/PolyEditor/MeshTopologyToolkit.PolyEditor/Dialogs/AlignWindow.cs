using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>Max's Align dialog: lines the source object up with the target on the display axes. The result shows while the options change.</summary>
internal sealed class AlignWindow : Window
{
    private static readonly string[] Points = { "Minimum", "Center", "Pivot Point", "Maximum" };

    private readonly PolyDocument _document;
    private readonly CoordinateConvention _convention;
    private readonly int _sourceId;
    private readonly int _targetId;
    private readonly CheckBox[] _axes = { new() { Content = "X Position" }, new() { Content = "Y Position" }, new() { Content = "Z Position" } };
    private readonly CheckBox[] _orientation = { new() { Content = "X" }, new() { Content = "Y" }, new() { Content = "Z" } };
    private readonly CheckBox _scale = new() { Content = "Match Scale" };
    private readonly ComboBox _current = new() { ItemsSource = Points, SelectedIndex = 1, MinWidth = 120 };
    private readonly ComboBox _target = new() { ItemsSource = Points, SelectedIndex = 1, MinWidth = 120 };
    private bool _previewed;
    private bool _accepted;
    private int _step;

    private AlignWindow(PolyDocument document, CoordinateConvention convention, int sourceId, int targetId)
    {
        _document = document;
        _convention = convention;
        _sourceId = sourceId;
        _targetId = targetId;
        Title = $"Align Selection ({document.Find(sourceId)?.Name} to {document.Find(targetId)?.Name})";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        foreach (var box in _axes.Concat(_orientation).Append(_scale))
            box.IsCheckedChanged += (_, _) => Preview();
        _current.SelectionChanged += (_, _) => Preview();
        _target.SelectionChanged += (_, _) => Preview();
        foreach (var box in _axes)
            box.IsChecked = true;

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
        ok.Click += (_, _) =>
        {
            _accepted = true;
            Close();
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        Closed += (_, _) =>
        {
            if (!_accepted && _previewed)
                _document.Undo();
            _document.BreakCoalescing();
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 6,
            Children =
            {
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _axes[0], _axes[1], _axes[2] } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Current Object", Width = 100, VerticalAlignment = VerticalAlignment.Center }, _current } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Target Object", Width = 100, VerticalAlignment = VerticalAlignment.Center }, _target } },
                new TextBlock { Text = "Align Orientation", Margin = new Thickness(0, 6, 0, 0) },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _orientation[0], _orientation[1], _orientation[2] } },
                _scale,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0), Children = { ok, cancel } },
            },
        };
        Opened += (_, _) => Preview();
    }

    private void Preview()
    {
        if (_document.Find(_sourceId) is not { } source || _document.Find(_targetId) is not { } target)
            return;
        // Every preview replaces the previous one: undo it first, so the result is always computed from the original transform.
        if (_previewed)
        {
            _document.Undo();
            _previewed = false;
        }
        var transform = AlignOps.Align(source, target, _convention, _axes.Select(a => a.IsChecked == true).ToArray(),
            (AlignPoint)Math.Max(0, _current.SelectedIndex), (AlignPoint)Math.Max(0, _target.SelectedIndex),
            _orientation.Select(a => a.IsChecked == true).ToArray(), _scale.IsChecked == true);
        _document.BreakCoalescing();
        int before = _document.UndoNames.Count;
        _document.SetTransforms(new[] { (_sourceId, transform) }, "Align", "align" + ++_step);
        // A change that did nothing makes no undo step; there is nothing to take back then.
        _previewed = _document.UndoNames.Count > before;
    }

    public static async Task Show(Window owner, PolyDocument document, CoordinateConvention convention, int sourceId, int targetId)
    {
        var window = new AlignWindow(document, convention, sourceId, targetId);
        await window.ShowDialog(owner);
    }
}
