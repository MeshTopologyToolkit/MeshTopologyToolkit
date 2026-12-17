using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.Viewport;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>
/// Viewport Background: the reference picture of the view the active viewport shows. Every change applies at once;
/// the window stays open and follows the active viewport.
/// </summary>
internal sealed class BackgroundWindow : Window
{
    private readonly PolyDocument _document;
    private readonly EditorState _state;
    private readonly BackdropController _controller;
    private readonly Func<string> _currentKey;
    private readonly Func<Task<string?>> _browse;
    private readonly TextBlock _view = new() { FontWeight = Avalonia.Media.FontWeight.SemiBold };
    private readonly TextBlock _note = new() { Opacity = 0.65, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 340 };
    private readonly TextBox _path = new() { IsReadOnly = true, MinWidth = 200 };
    private readonly CheckBox _visible = new() { Content = "Show" };
    private readonly ComboBox _by = new() { ItemsSource = new[] { "Width", "Height" }, SelectedIndex = 1, MinWidth = 90 };
    private readonly NumericUpDown _size = Number(1, 0.0001m, 1000000, 0.1m);
    private readonly NumericUpDown _offsetX = Number(0, -1000000, 1000000, 0.1m);
    private readonly NumericUpDown _offsetY = Number(0, -1000000, 1000000, 0.1m);
    private readonly Slider _opacity = new() { Minimum = 0, Maximum = 1, Width = 200 };
    private readonly Slider _contrast = new() { Minimum = 0, Maximum = 3, Width = 200 };
    private readonly Slider _saturation = new() { Minimum = 0, Maximum = 3, Width = 200 };
    private readonly Slider _brightness = new() { Minimum = -1, Maximum = 1, Width = 200 };
    private readonly CheckBox _flipX = new() { Content = "Flip horizontal" };
    private readonly CheckBox _flipY = new() { Content = "Flip vertical" };
    private readonly TextBlock _unit = new() { Opacity = 0.7 };
    private bool _loading;
    private string _key = string.Empty;

    public BackgroundWindow(PolyDocument document, EditorState state, BackdropController controller, Func<string> currentKey, Func<Task<string?>> browse)
    {
        _document = document;
        _state = state;
        _controller = controller;
        _currentKey = currentKey;
        _browse = browse;
        Title = "Viewport Background";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var browseButton = new Button { Content = "Browse..." };
        browseButton.Click += async (_, _) =>
        {
            if (await _browse() is { } file)
                Commit(Current() with { Path = file });
        };
        var clear = new Button { Content = "Clear" };
        clear.Click += (_, _) => _document.SetBackdrop(_key, null);
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 80, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        foreach (var box in new[] { _visible, _flipX, _flipY })
            box.IsCheckedChanged += (_, _) => Changed();
        _by.SelectionChanged += (_, _) => Changed();
        foreach (var n in new[] { _size, _offsetX, _offsetY })
            n.ValueChanged += (_, _) => Changed();
        foreach (var s in new[] { _opacity, _contrast, _saturation, _brightness })
            s.PropertyChanged += (_, e) =>
            {
                if (e.Property == Slider.ValueProperty)
                    Changed();
            };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 6,
            Children =
            {
                _view,
                _note,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _path, browseButton, clear } },
                _visible,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Size by", Width = 70, VerticalAlignment = VerticalAlignment.Center }, _by, _size, _unit } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Offset", Width = 70, VerticalAlignment = VerticalAlignment.Center }, _offsetX, _offsetY } },
                Row("Opacity", _opacity),
                Row("Contrast", _contrast),
                Row("Saturation", _saturation),
                Row("Brightness", _brightness),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _flipX, _flipY } },
                close,
            },
        };

        _document.BackdropsChanged += Reload;
        _controller.Applied += OnApplied;
        _state.Changed += Reload;
        Closed += (_, _) =>
        {
            _document.BackdropsChanged -= Reload;
            _controller.Applied -= OnApplied;
            _state.Changed -= Reload;
        };
        Reload();
    }

    private static NumericUpDown Number(decimal value, decimal min, decimal max, decimal step) =>
        new() { Value = value, Minimum = min, Maximum = max, Increment = step, FormatString = "0.###", MinWidth = 110, ShowButtonSpinner = false };

    private static Control Row(string label, Control control) =>
        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = label, Width = 70, VerticalAlignment = VerticalAlignment.Center }, control } };

    private float UnitScale => _state.DisplayConvention.UnitScale;

    private static string UnitName(float scale) => scale switch { 1f => "m", 100f => "cm", 1000f => "mm", _ => "units" };

    /// <summary>The window follows the active viewport: another view means another picture.</summary>
    private void OnApplied()
    {
        if (_currentKey() != _key)
            Reload();
    }

    private void Reload()
    {
        _loading = true;
        try
        {
            _key = _currentKey();
            bool screenFit = _key == "Perspective";
            _view.Text = $"View: {_key}";
            _note.Text = screenFit
                ? "Perspective and User views fit the picture to the viewport; size and offset apply to the orthographic views (Top, Front, Left...)."
                : "The picture lies on the view plane with this size, so it pans and zooms with the scene. Offset moves it along the view's horizontal and vertical axes.";
            _unit.Text = UnitName(UnitScale);
            bool has = _document.Backdrops.TryGetValue(_key, out var b);
            b ??= new ViewBackdrop(string.Empty);
            _path.Text = b.Path;
            _visible.IsChecked = b.Visible;
            _by.SelectedIndex = b.By == BackdropSizeBy.Width ? 0 : 1;
            _size.Value = (decimal)(b.Size * UnitScale);
            _offsetX.Value = (decimal)(b.Offset.X * UnitScale);
            _offsetY.Value = (decimal)(b.Offset.Y * UnitScale);
            _opacity.Value = b.Opacity;
            _contrast.Value = b.Contrast;
            _saturation.Value = b.Saturation;
            _brightness.Value = b.Brightness;
            _flipX.IsChecked = b.FlipX;
            _flipY.IsChecked = b.FlipY;
            foreach (var c in new Control[] { _visible, _by, _size, _offsetX, _offsetY, _opacity, _contrast, _saturation, _brightness, _flipX, _flipY })
                c.IsEnabled = has;
        }
        finally
        {
            _loading = false;
        }
    }

    private ViewBackdrop Current()
    {
        _document.Backdrops.TryGetValue(_key, out var existing);
        float scale = UnitScale;
        return (existing ?? new ViewBackdrop(string.Empty, BackdropSizeBy.Height, 2f)) with
        {
            By = _by.SelectedIndex == 0 ? BackdropSizeBy.Width : BackdropSizeBy.Height,
            Size = (float)(_size.Value ?? 1m) / scale,
            Offset = new System.Numerics.Vector2((float)(_offsetX.Value ?? 0m) / scale, (float)(_offsetY.Value ?? 0m) / scale),
            Opacity = (float)_opacity.Value,
            Contrast = (float)_contrast.Value,
            Saturation = (float)_saturation.Value,
            Brightness = (float)_brightness.Value,
            FlipX = _flipX.IsChecked == true,
            FlipY = _flipY.IsChecked == true,
            Visible = _visible.IsChecked == true,
        };
    }

    private void Changed()
    {
        if (_loading || !_document.Backdrops.ContainsKey(_key))
            return;
        Commit(Current());
    }

    private void Commit(ViewBackdrop backdrop) => _document.SetBackdrop(_key, backdrop);
}
