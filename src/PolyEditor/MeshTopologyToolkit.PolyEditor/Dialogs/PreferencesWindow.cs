using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.Settings;
using MeshTopologyToolkit.Viewer.Camera;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>The settings kept between sessions. Pressing OK writes them into <see cref="AppSettings"/> and returns true.</summary>
internal sealed class PreferencesWindow : Window
{
    private readonly AppSettings _settings;
    private readonly ComboBox _convention = new() { ItemsSource = CoordinateConvention.Presets, MinWidth = 140 };
    private readonly ComboBox _navigation = new() { ItemsSource = Enum.GetValues<CameraNavigation>(), MinWidth = 140 };
    private readonly CheckBox _grid = new() { Content = "Show grid" };
    private readonly CheckBox _axes = new() { Content = "Show axes" };
    private readonly CheckBox _edged = new() { Content = "Edged faces" };
    private readonly CheckBox _backfacing = new() { Content = "Ignore backfacing in sub-object selection" };
    private readonly NumericUpDown _spacing = new() { Minimum = 0.001m, Maximum = 1000m, Increment = 0.05m, FormatString = "0.###", Width = 110 };
    private readonly NumericUpDown _autosave = new() { Minimum = 0, Maximum = 120, Increment = 1, FormatString = "0", Width = 110 };
    private readonly ComboBox _units = new() { ItemsSource = new[] { "Convention", "m", "cm", "mm" }, MinWidth = 140 };
    private readonly NumericUpDown _undoDepth = new() { Minimum = 10, Maximum = 1000, Increment = 10, FormatString = "0", Width = 110 };
    private readonly CheckBox _mergeImports = new() { Content = "Merge imported triangles into polygons" };
    private bool _accepted;

    private PreferencesWindow(AppSettings settings)
    {
        _settings = settings;
        Title = "Preferences";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _convention.SelectedItem = CoordinateConvention.Presets.FirstOrDefault(c => c.Name == settings.DefaultConvention) ?? CoordinateConvention.Unity;
        _navigation.SelectedItem = Enum.TryParse<CameraNavigation>(settings.DefaultNavigation, out var nav) ? nav : CameraNavigation.Max;
        _grid.IsChecked = settings.ShowGrid;
        _axes.IsChecked = settings.ShowAxes;
        _edged.IsChecked = settings.EdgedFaces;
        _backfacing.IsChecked = settings.IgnoreBackfacing;
        _spacing.Value = (decimal)settings.GridSpacing;
        _autosave.Value = settings.AutosaveMinutes;
        _units.SelectedItem = settings.DisplayUnits;
        _undoDepth.Value = settings.UndoDepth;
        _mergeImports.IsChecked = settings.MergeImportedTriangles;

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 80 };
        ok.Click += (_, _) =>
        {
            Apply();
            _accepted = true;
            Close();
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "New sessions start with:", Opacity = 0.8 },
                Row("Display convention", _convention), Row("Camera navigation", _navigation), Row("Display units", _units), Row("Grid spacing (m)", _spacing),
                _grid, _axes, _edged, _backfacing,
                Row("Autosave every (minutes, 0 = off)", _autosave), Row("Undo steps kept", _undoDepth), _mergeImports,
                new TextBlock { Text = "Changes apply at once and are kept for the next session.", Opacity = 0.7 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
    }

    private static Control Row(string label, Control field) =>
        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = label, Width = 210, VerticalAlignment = VerticalAlignment.Center }, field } };

    private void Apply()
    {
        _settings.DefaultConvention = (_convention.SelectedItem as CoordinateConvention)?.Name;
        _settings.DefaultNavigation = _navigation.SelectedItem?.ToString();
        _settings.ShowGrid = _grid.IsChecked == true;
        _settings.ShowAxes = _axes.IsChecked == true;
        _settings.EdgedFaces = _edged.IsChecked == true;
        _settings.IgnoreBackfacing = _backfacing.IsChecked == true;
        _settings.GridSpacing = (float)(_spacing.Value ?? 0.1m);
        _settings.AutosaveMinutes = (int)(_autosave.Value ?? 0);
        _settings.DisplayUnits = _units.SelectedItem as string ?? "Convention";
        _settings.UndoDepth = (int)(_undoDepth.Value ?? 100);
        _settings.MergeImportedTriangles = _mergeImports.IsChecked == true;
        _settings.Save();
    }

    public static async Task<bool> Show(Window owner, AppSettings settings)
    {
        var window = new PreferencesWindow(settings);
        await window.ShowDialog(owner);
        return window._accepted;
    }
}
