using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>Export settings: file, format, scope and the options of <see cref="ExportOptions"/>. Returns null when cancelled.</summary>
internal sealed class ExportWindow : Window
{
    private readonly PolyDocument _document;
    private readonly TextBox _path = new() { MinWidth = 340 };
    private readonly CheckBox _selected = new() { Content = "Selected objects only" };
    private readonly CheckBox _hidden = new() { Content = "Include hidden polygons" };
    private readonly CheckBox _merge = new() { Content = "Merge all objects into one mesh" };
    private readonly CheckBox _flipV = new() { Content = "Flip V (for engines with a top-left texture origin)" };
    private readonly CheckBox _pivotAtOrigin = new() { Content = "Pivot at origin (bake object transforms into the vertices)" };
    private readonly CheckBox _rig = new() { Content = "Include rig (skeleton and skin weights)" };
    private readonly CheckBox _tangents = new() { Content = "Write normals and tangents (for normal maps)" };
    private readonly NumericUpDown _scale = new() { Minimum = 0.0001m, Maximum = 10000m, Increment = 0.01m, FormatString = "0.####", Width = 110 };
    private readonly TextBlock _info = new() { Opacity = 0.8, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 440 };
    private readonly TextBlock _note = new() { Opacity = 0.8, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxWidth = 440 };
    private (string Path, ExportOptions Options)? _result;

    private ExportWindow(PolyDocument document, ExportOptions options, string path)
    {
        _document = document;
        Title = "Export";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _path.Text = path;
        _selected.IsChecked = options.SelectedOnly && document.Selection.Count > 0;
        _selected.IsEnabled = document.Selection.Count > 0;
        _hidden.IsChecked = options.IncludeHidden;
        _merge.IsChecked = options.MergeObjects;
        _flipV.IsChecked = options.FlipV;
        _pivotAtOrigin.IsChecked = options.PivotAtOrigin;
        _tangents.IsChecked = options.Tangents;
        _rig.IsChecked = options.IncludeRig;
        _rig.IsEnabled = document.Rig != null;
        _scale.Value = (decimal)options.Scale;

        var browse = new Button { Content = "Browse..." };
        browse.Click += async (_, _) =>
        {
            var types = ModelFiles.WriteFormatList.Select(f => new FilePickerFileType(f.Description) { Patterns = new[] { "*" + f.Extension } }).ToList();
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export",
                SuggestedFileName = System.IO.Path.GetFileName(_path.Text ?? "export.glb"),
                DefaultExtension = "glb",
                FileTypeChoices = types,
            });
            if (file?.TryGetLocalPath() is { } chosen)
                _path.Text = chosen;
        };
        var ok = new Button { Content = "Export", IsDefault = true, MinWidth = 80 };
        ok.Click += (_, _) =>
        {
            var text = _path.Text?.Trim();
            if (string.IsNullOrEmpty(text) || !ModelFiles.WriteFormatList.Any(f => text.EndsWith(f.Extension, StringComparison.OrdinalIgnoreCase)))
            {
                _note.Text = "Choose a file name ending in " + string.Join(", ", ModelFiles.WriteFormatList.Select(f => f.Extension)) + ".";
                return;
            }
            _result = (text, Current());
            Close();
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        var fileRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _path, browse } };
        var scaleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Scale", VerticalAlignment = VerticalAlignment.Center }, _scale, new TextBlock { Text = "(0.01 = centimeters)", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center } } };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children = { new TextBlock { Text = "File" }, fileRow, _selected, _hidden, _merge, _pivotAtOrigin, _tangents, _rig, _flipV, scaleRow, new TextBlock { Text = "Meshes are always written as triangles.", Opacity = 0.7 }, _info, _note, buttons },
        };
        foreach (var box in new[] { _selected, _hidden, _merge, _pivotAtOrigin })
            box.IsCheckedChanged += (_, _) => UpdateInfo();
        _scale.ValueChanged += (_, _) => UpdateInfo();
        _path.TextChanged += (_, _) => UpdateNote();
        UpdateInfo();
        UpdateNote();
    }

    private ExportOptions Current() => new()
    {
        SelectedOnly = _selected.IsChecked == true,
        IncludeHidden = _hidden.IsChecked == true,
        MergeObjects = _merge.IsChecked == true,
        FlipV = _flipV.IsChecked == true,
        PivotAtOrigin = _pivotAtOrigin.IsChecked == true,
        Tangents = _tangents.IsChecked == true,
        IncludeRig = _rig.IsChecked == true,
        Scale = (float)(_scale.Value ?? 1m),
    };

    private void UpdateInfo()
    {
        var items = SceneBuilder.ExportItems(_document, Current());
        _info.Text = $"{items.Count} object(s), {items.Sum(i => i.Mesh.Faces.Count)} polygons.";
    }

    private void UpdateNote()
    {
        var text = _path.Text ?? string.Empty;
        string extension = System.IO.Path.GetExtension(text);
        bool baked = new[] { ".obj", ".stl", ".off", ".ase" }.Contains(extension, StringComparer.OrdinalIgnoreCase);
        _note.Text = extension.Length == 0 ? string.Empty
            : baked ? $"{extension} has no transform conventions: the {_document.Convention.Name} axes are baked into the vertices."
            : $"{extension} stores objects with transforms in the glTF/FBX space; the {_document.Convention.Name} convention is applied on export.";
    }

    public static async Task<(string Path, ExportOptions Options)?> Show(Window owner, PolyDocument document, ExportOptions options, string suggestedPath)
    {
        var window = new ExportWindow(document, options, suggestedPath);
        await window.ShowDialog(owner);
        return window._result;
    }
}
