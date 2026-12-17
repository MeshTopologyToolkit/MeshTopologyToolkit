using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>
/// The floating panel shown after a primitive was created: its parameters (size, radius, segments...) as numbers, so exact values
/// can be typed. Changes apply to the new object at once; the panel goes away when something else is selected or a new object is started.
/// </summary>
internal sealed class CreationPanel : Border
{
    private readonly PolyDocument _document;
    private readonly StackPanel _fields = new() { Spacing = 4 };
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold };
    private readonly Dictionary<string, Control> _editors = new();
    private int _objectId = -1;
    private bool _updating;

    public CreationPanel(PolyDocument document)
    {
        _document = document;
        Background = new SolidColorBrush(Color.FromArgb(235, 40, 40, 44));
        BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 100));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(8);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(8);
        IsVisible = false;

        var done = new Button { Content = "OK", MinWidth = 60 };
        done.Click += (_, _) => Hide();
        Child = new StackPanel { Spacing = 6, Children = { _title, new ScrollViewer { Content = _fields, MaxHeight = 360 }, done } };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                Hide();
                e.Handled = true;
            }
        };
        document.Changed += OnDocumentChanged;
        document.SelectionChanged += () =>
        {
            if (_objectId >= 0 && !(_document.Selection.Count == 1 && _document.Selection.First() == _objectId))
                Hide();
        };
    }

    /// <summary>Shows the parameters of the object that was just created.</summary>
    public void Show(int objectId)
    {
        if (_document.Find(objectId) is not { Primitive: { } primitive })
            return;
        _objectId = objectId;
        _title.Text = $"Create {primitive.DisplayName}";
        Build(primitive);
        IsVisible = true;
    }

    public void Hide()
    {
        if (_objectId < 0 && !IsVisible)
            return;
        _objectId = -1;
        IsVisible = false;
        // Hand the keyboard back to the window so the hotkeys work again.
        TopLevel.GetTopLevel(this)?.Focus();
    }

    private void OnDocumentChanged()
    {
        if (_objectId < 0)
            return;
        if (_document.Find(_objectId) is not { Primitive: { } primitive })
        {
            Hide();
            return;
        }
        // Show values changed elsewhere (undo, the Modify tab) without rebuilding, so a field being typed in keeps its focus.
        _updating = true;
        try
        {
            foreach (var d in primitive.Describe())
            {
                double value = primitive.GetValue(d.Name);
                switch (_editors.GetValueOrDefault(d.Name))
                {
                    case NumericUpDown n when n.Value != (decimal)value:
                        n.Value = (decimal)value;
                        break;
                    case CheckBox c:
                        c.IsChecked = value >= 0.5;
                        break;
                }
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void Build(PrimitiveParams primitive)
    {
        _updating = true;
        try
        {
            _fields.Children.Clear();
            _editors.Clear();
            foreach (var d in primitive.Describe())
            {
                var name = d.Name;
                double current = primitive.GetValue(name);
                if (d.Kind == ParamKind.Bool)
                {
                    var check = new CheckBox { Content = Humanize(name), IsChecked = current >= 0.5 };
                    check.IsCheckedChanged += (_, _) => Apply(name, check.IsChecked == true ? 1 : 0);
                    _fields.Children.Add(check);
                    _editors[name] = check;
                    continue;
                }
                var box = new NumericUpDown
                {
                    Minimum = (decimal)d.Min,
                    Maximum = (decimal)d.Max,
                    Increment = (decimal)d.Step,
                    Value = (decimal)current,
                    FormatString = d.Kind == ParamKind.Int ? "0" : "0.###",
                    MinWidth = 120,
                };
                box.ValueChanged += (_, e) =>
                {
                    if (e.NewValue != null)
                        Apply(name, (double)e.NewValue.Value);
                };
                _fields.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { new TextBlock { Text = Humanize(name), Width = 90, VerticalAlignment = VerticalAlignment.Center }, box },
                });
                _editors[name] = box;
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void Apply(string name, double value)
    {
        if (_updating || _objectId < 0 || _document.Find(_objectId) is not { Primitive: { } primitive })
            return;
        _document.SetPrimitive(_objectId, primitive.WithValue(name, value));
    }

    /// <summary>"HeightSegs" becomes "Height Segs".</summary>
    private static string Humanize(string name) => System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
}
