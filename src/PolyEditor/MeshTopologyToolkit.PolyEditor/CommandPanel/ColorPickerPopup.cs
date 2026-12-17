using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>A flyout to pick a colour: hue, saturation and value sliders, red/green/blue sliders and a palette. Changes are reported while dragging.</summary>
internal sealed class ColorPickerPopup : Flyout
{
    private static readonly string[] Palette =
    {
        "#FFFFFF", "#C0C0C0", "#808080", "#404040", "#000000", "#7B5B3A",
        "#E53935", "#FB8C00", "#FDD835", "#7CB342", "#00897B", "#039BE5",
        "#3949AB", "#8E24AA", "#D81B60", "#F48FB1", "#FFCC80", "#FFF59D",
        "#A5D6A7", "#80DEEA", "#90CAF9", "#B39DDB", "#BCAAA4", "#607D8B",
    };

    private readonly Slider _hue = new() { Minimum = 0, Maximum = 360, Width = 200 };
    private readonly Slider _saturation = new() { Minimum = 0, Maximum = 1, Width = 200 };
    private readonly Slider _value = new() { Minimum = 0, Maximum = 1, Width = 200 };
    private readonly Slider _red = new() { Minimum = 0, Maximum = 255, Width = 200 };
    private readonly Slider _green = new() { Minimum = 0, Maximum = 255, Width = 200 };
    private readonly Slider _blue = new() { Minimum = 0, Maximum = 255, Width = 200 };
    private bool _updating;

    public ColorPickerPopup()
    {
        Placement = PlacementMode.BottomEdgeAlignedLeft;
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(4) };
        panel.Children.Add(Row("H", _hue));
        panel.Children.Add(Row("S", _saturation));
        panel.Children.Add(Row("V", _value));
        panel.Children.Add(Row("R", _red));
        panel.Children.Add(Row("G", _green));
        panel.Children.Add(Row("B", _blue));
        var swatches = new WrapPanel { Width = 230, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var hex in Palette)
        {
            var color = Color.Parse(hex);
            var button = new Button
            {
                Width = 30,
                Height = 24,
                Margin = new Thickness(1),
                Background = new SolidColorBrush(color),
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
            };
            ToolTip.SetTip(button, hex);
            button.Click += (_, _) => Publish(new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, 1f), true);
            swatches.Children.Add(button);
        }
        panel.Children.Add(swatches);
        Content = panel;

        foreach (var s in new[] { _hue, _saturation, _value })
            s.PropertyChanged += (_, e) =>
            {
                if (!_updating && e.Property == RangeBase.ValueProperty)
                    Publish(FromHsv((float)_hue.Value, (float)_saturation.Value, (float)_value.Value), false);
            };
        foreach (var s in new[] { _red, _green, _blue })
            s.PropertyChanged += (_, e) =>
            {
                if (!_updating && e.Property == RangeBase.ValueProperty)
                    Publish(new Vector4((float)_red.Value / 255f, (float)_green.Value / 255f, (float)_blue.Value / 255f, 1f), true);
            };
    }

    /// <summary>Raised on every change of the colour.</summary>
    public event Action<Vector4>? ColorChanged;

    /// <summary>Shows a colour in the sliders without raising <see cref="ColorChanged"/>.</summary>
    public void SetColor(Vector4 color)
    {
        _updating = true;
        try
        {
            ShowRgb(color);
            ShowHsv(color);
        }
        finally
        {
            _updating = false;
        }
    }

    private void Publish(Vector4 color, bool updateHsv)
    {
        _updating = true;
        try
        {
            ShowRgb(color);
            if (updateHsv)
                ShowHsv(color);
        }
        finally
        {
            _updating = false;
        }
        ColorChanged?.Invoke(color);
    }

    private void ShowRgb(Vector4 c)
    {
        _red.Value = c.X * 255;
        _green.Value = c.Y * 255;
        _blue.Value = c.Z * 255;
    }

    private void ShowHsv(Vector4 c)
    {
        float max = MathF.Max(c.X, MathF.Max(c.Y, c.Z)), min = MathF.Min(c.X, MathF.Min(c.Y, c.Z)), d = max - min;
        float h = 0;
        if (d > 1e-6f)
        {
            h = max == c.X ? (c.Y - c.Z) / d % 6f : max == c.Y ? (c.Z - c.X) / d + 2f : (c.X - c.Y) / d + 4f;
            h *= 60f;
            if (h < 0)
                h += 360f;
        }
        // The hue of a grey is kept as it was.
        if (d > 1e-6f)
            _hue.Value = h;
        _saturation.Value = max <= 1e-6f ? 0 : d / max;
        _value.Value = max;
    }

    private static Vector4 FromHsv(float h, float s, float v)
    {
        float c = v * s, x = c * (1 - MathF.Abs(h / 60f % 2f - 1)), m = v - c;
        var (r, g, b) = (int)(h / 60f) switch
        {
            0 => (c, x, 0f),
            1 => (x, c, 0f),
            2 => (0f, c, x),
            3 => (0f, x, c),
            4 => (x, 0f, c),
            _ => (c, 0f, x),
        };
        return new Vector4(r + m, g + m, b + m, 1f);
    }

    private static Control Row(string label, Slider slider) =>
        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = label, Width = 14, VerticalAlignment = VerticalAlignment.Center }, slider } };
}
