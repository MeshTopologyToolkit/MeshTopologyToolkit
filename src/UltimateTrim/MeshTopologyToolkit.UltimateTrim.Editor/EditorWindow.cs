using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using MeshTopologyToolkit.Viewer.Controls;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.UltimateTrim.Editor;

/// <summary>Main window: the 3D view of the mapped model on the left; the trim sheet, the properties of the selected charts and the list of charts on the right.</summary>
internal sealed class EditorWindow : Window
{
    private enum TextureMode { Checker, NormalMap, CheckerAndNormals, SheetTextures, None }

    private const string BaseTitle = "Ultimate Trim Editor";

    private readonly EditorDocument _doc = new();
    private readonly SceneViewerView _view = new();
    private readonly TrimSheetView _sheetView = new();
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock _info = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.85 };

    private readonly ComboBox _trim = new() { MinWidth = 140 };
    private readonly ComboBox _kind = new() { MinWidth = 140, ItemsSource = Enum.GetNames<ChartKind>() };
    private readonly CheckBox _flipU = new() { Content = "Flip U" };
    private readonly CheckBox _flipV = new() { Content = "Flip V" };
    private readonly CheckBox _slice = new() { Content = "Cut at bevels" };
    private readonly CheckBox _snapRight = new() { Content = "Snap right" };
    private readonly CheckBox _snapBottom = new() { Content = "Snap bottom" };
    private readonly CheckBox _locked = new() { Content = "Locked" };
    private readonly NumericUpDown _scale = new() { Minimum = 0.05m, Maximum = 32m, Increment = 0.1m, FormatString = "0.00", Value = 1m, MinWidth = 120 };
    private readonly Dictionary<TextureMode, MenuItem> _textureItems = new();
    private readonly MenuItem _paintItem = new() { Header = "_Color by chart", ToggleType = MenuItemToggleType.CheckBox };
    private readonly MenuItem _undoItem = new() { Header = "_Undo", HotKey = KeyGesture.Parse("Ctrl+Z") };
    private readonly MenuItem _redoItem = new() { Header = "_Redo", HotKey = KeyGesture.Parse("Ctrl+Y") };

    private TextureMode _textureMode = TextureMode.CheckerAndNormals;
    private Material? _material;
    private TrimSheet? _materialSheet;
    private TextureMode _materialMode;
    private bool _updating;
    private string? _lastDirectory;
    private string? _mappingPath;
    private string? _sheetPath;
    private List<ChartMapping> _listCharts = new();

    public EditorWindow(string? input, string? mapping, string? sheet)
    {
        Title = BaseTitle;
        _sheetPath = sheet;
        _view.Viewer.AutoFrame = false;
        _view.Viewer.ShowAxes = true;

        Content = BuildLayout();
        WireEvents();

        _doc.Changed += OnDocumentChanged;
        _doc.SelectionChanged += OnSelectionChanged;
        _view.Viewer.Clicked += OnViewerClicked;

        Opened += async (_, _) =>
        {
            _view.Viewer.Focus();
            if (!string.IsNullOrEmpty(input))
                await OpenModelAsync(input, mapping);
        };
        UpdateMenu();
        RefreshSheetView();
    }

    // ---- layout ----

    private Control BuildLayout()
    {
        var open = new MenuItem { Header = "_Open model...", HotKey = KeyGesture.Parse("Ctrl+O") };
        open.Click += async (_, _) => await OpenModelAsync();
        var openMapping = new MenuItem { Header = "Open _mapping..." };
        openMapping.Click += async (_, _) => await OpenMappingAsync();
        var saveMapping = new MenuItem { Header = "_Save mapping", HotKey = KeyGesture.Parse("Ctrl+S") };
        saveMapping.Click += async (_, _) => await SaveMappingAsync(false);
        var saveMappingAs = new MenuItem { Header = "Save mapping _as..." };
        saveMappingAs.Click += async (_, _) => await SaveMappingAsync(true);
        var loadSheet = new MenuItem { Header = "Load trim s_heet..." };
        loadSheet.Click += async (_, _) => await LoadSheetAsync();
        var export = new MenuItem { Header = "_Export model...", HotKey = KeyGesture.Parse("Ctrl+E") };
        export.Click += async (_, _) => await ExportModelAsync();
        var exit = new MenuItem { Header = "E_xit" };
        exit.Click += (_, _) => Close();
        var file = new MenuItem { Header = "_File", ItemsSource = new object[] { open, openMapping, new Separator(), saveMapping, saveMappingAs, new Separator(), loadSheet, export, new Separator(), exit } };

        _undoItem.Click += (_, _) => _doc.Undo();
        _redoItem.Click += (_, _) => _doc.Redo();
        var redetectAll = new MenuItem { Header = "Re-detect _all charts" };
        redetectAll.Click += (_, _) => _doc.RedetectAll();
        var redetect = new MenuItem { Header = "Re-detect _selected" };
        redetect.Click += (_, _) => _doc.RedetectSelected();
        var merge = new MenuItem { Header = "_Merge selected charts" };
        merge.Click += (_, _) => _doc.MergeSelected();
        var split = new MenuItem { Header = "S_plit selected charts" };
        split.Click += (_, _) => _doc.SplitSelected();
        var edit = new MenuItem { Header = "_Edit", ItemsSource = new object[] { _undoItem, _redoItem, new Separator(), redetect, redetectAll, merge, split } };

        var textures = new List<object>();
        foreach (var (mode, header) in new[]
        {
            (TextureMode.CheckerAndNormals, "Checker and normal map"),
            (TextureMode.Checker, "Checker"),
            (TextureMode.NormalMap, "Normal map"),
            (TextureMode.SheetTextures, "Textures of the trim sheet"),
            (TextureMode.None, "Original materials"),
        })
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, GroupName = "texture", IsChecked = mode == _textureMode };
            var selected = mode;
            item.Click += (_, _) => SetTextureMode(selected);
            _textureItems[mode] = item;
            textures.Add(item);
        }
        _paintItem.Click += (_, _) => RebuildView();
        var viewMenu = new MenuItem { Header = "_View", ItemsSource = new object[] { new MenuItem { Header = "_Texture", ItemsSource = textures }, _paintItem } };

        var menu = new Menu { ItemsSource = new[] { file, edit, viewMenu } };

        var rotateLeft = new Button { Content = "Rotate -90" };
        rotateLeft.Click += (_, _) => _doc.Edit(c => c.Rotation = (c.Rotation + 3) % 4);
        var rotateRight = new Button { Content = "Rotate +90" };
        rotateRight.Click += (_, _) => _doc.Edit(c => c.Rotation = (c.Rotation + 1) % 4);
        var rotateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { rotateLeft, rotateRight } };

        var mergeButton = new Button { Content = "Merge" };
        mergeButton.Click += (_, _) => _doc.MergeSelected();
        var splitButton = new Button { Content = "Split" };
        splitButton.Click += (_, _) => _doc.SplitSelected();
        var redetectButton = new Button { Content = "Re-detect" };
        redetectButton.Click += (_, _) => _doc.RedetectSelected();
        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { mergeButton, splitButton, redetectButton } };

        var properties = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(8),
            Children =
            {
                _info,
                Labeled("Trim", _trim),
                Labeled("Kind", _kind),
                Labeled("Density", _scale),
                rotateRow,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _flipU, _flipV } },
                _slice,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { _snapRight, _snapBottom } },
                _locked,
                actionRow,
            },
        };

        var right = new Grid { RowDefinitions = new RowDefinitions("320,Auto,*") };
        var sheetBorder = new Border { Child = _sheetView, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Avalonia.Media.Brushes.Gray };
        Grid.SetRow(sheetBorder, 0);
        var propertiesScroll = new ScrollViewer { Content = properties, MaxHeight = 380, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetRow(propertiesScroll, 1);
        Grid.SetRow(_list, 2);
        right.Children.Add(sheetBorder);
        right.Children.Add(propertiesScroll);
        right.Children.Add(_list);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,400") };
        Grid.SetColumn(_view, 0);
        Grid.SetColumn(right, 1);
        body.Children.Add(_view);
        body.Children.Add(right);

        var dock = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        dock.Children.Add(menu);
        dock.Children.Add(body);
        return dock;
    }

    private static Control Labeled(string label, Control control)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = label, Width = 56, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(control);
        return panel;
    }

    private void WireEvents()
    {
        _trim.SelectionChanged += (_, _) =>
        {
            if (_updating || _trim.SelectedIndex < 0)
                return;
            var trim = _trim.SelectedIndex;
            _doc.Edit(c => { c.Trim = trim; });
        };
        _kind.SelectionChanged += (_, _) =>
        {
            if (_updating || _kind.SelectedIndex < 0)
                return;
            _doc.SetKindOfSelected((ChartKind)_kind.SelectedIndex);
        };
        _scale.ValueChanged += (_, e) =>
        {
            if (_updating || e.NewValue == null)
                return;
            var value = (float)e.NewValue.Value;
            _doc.Edit(c => c.Scale = value);
        };
        void Bind(CheckBox box, Action<ChartMapping, bool> set)
        {
            box.IsCheckedChanged += (_, _) =>
            {
                if (_updating)
                    return;
                var value = box.IsChecked == true;
                _doc.Edit(c => set(c, value));
            };
        }
        Bind(_flipU, (c, v) => c.FlipU = v);
        Bind(_flipV, (c, v) => c.FlipV = v);
        Bind(_slice, (c, v) => c.Slice = v);
        Bind(_snapRight, (c, v) => c.SnapToRight = v);
        Bind(_snapBottom, (c, v) => c.SnapToBottom = v);
        _locked.IsCheckedChanged += (_, _) =>
        {
            if (_updating)
                return;
            var value = _locked.IsChecked == true;
            _doc.BeginEdit();
            foreach (var chart in _doc.SelectedCharts)
                chart.Locked = value;
            RefreshProperties();
        };

        _list.SelectionChanged += (_, _) =>
        {
            if (_updating)
                return;
            var ids = _list.SelectedItems?.Cast<object>().Select(o => _list.Items.IndexOf(o)).Where(i => i >= 0 && i < _listCharts.Count).Select(i => _listCharts[i].Id).ToList() ?? new List<int>();
            _doc.Select(ids, false);
        };

        _sheetView.ChartClicked += (chart, additive) =>
        {
            if (chart == null)
                _doc.ClearSelection();
            else
                _doc.Select(new[] { chart.Id }, additive);
        };
        _sheetView.TrimClicked += trim => _doc.Edit(c =>
        {
            c.Trim = trim;
        });
        _sheetView.DragStarted += () => _doc.BeginEdit();
        _sheetView.Dragged += (dx, dy) =>
        {
            var args = _doc.Args;
            _doc.Modify(c =>
            {
                var recepie = args.TrimRecepies[Math.Clamp(c.Trim, 0, args.TrimRecepies.Count - 1)];
                c.Slice = false;
                c.OffsetU += dx / Math.Max(1, args.WidthInPixels * recepie.TexCoordSize.X);
                c.OffsetV += dy / Math.Max(1, args.HeightInPixels * recepie.TexCoordSize.Y);
            });
        };
        _sheetView.Wheel += delta => _doc.Edit(c => c.Scale = Math.Clamp(c.Scale * MathF.Pow(1.1f, -delta), 0.05f, 32f));
    }

    // ---- files ----

    private async Task<string?> PickOpenAsync(string title, string? filterName = null, params string[] patterns)
    {
        var options = new FilePickerOpenOptions { Title = title, AllowMultiple = false };
        if (patterns.Length > 0)
            options.FileTypeFilter = new[] { new FilePickerFileType(filterName ?? "Files") { Patterns = patterns }, FilePickerFileTypes.All };
        if (_lastDirectory != null)
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(_lastDirectory);
        var files = await StorageProvider.OpenFilePickerAsync(options);
        var path = files.Count == 0 ? null : files[0].TryGetLocalPath();
        if (path != null)
            _lastDirectory = Path.GetDirectoryName(path);
        return path;
    }

    private async Task<string?> PickSaveAsync(string title, string suggestedName, string extension)
    {
        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            ShowOverwritePrompt = true,
        };
        if (_lastDirectory != null)
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(_lastDirectory);
        var file = await StorageProvider.SaveFilePickerAsync(options);
        var path = file?.TryGetLocalPath();
        if (path != null && !Path.HasExtension(path))
            path += "." + extension.TrimStart('.');
        if (path != null)
            _lastDirectory = Path.GetDirectoryName(path);
        return path;
    }

    private async Task OpenModelAsync(string? path = null, string? mappingPath = null)
    {
        path ??= await PickOpenAsync("Open model");
        if (path == null)
            return;
        FileContainer container;
        try
        {
            if (!ModelIO.TryRead(path, out container) || container.Meshes.Count == 0)
            {
                Report($"Could not read {Path.GetFileName(path)}.");
                return;
            }
        }
        catch (Exception e)
        {
            Report($"Could not read {Path.GetFileName(path)}: {e.Message}");
            return;
        }

        TrimSheet? sheet = null;
        TrimMapping? mapping = null;
        try
        {
            // A mapping describes the mesh it was made for. When the opened file is an export, edit the original model instead.
            var exportMapping = mappingPath ?? TrimMapping.GetDefaultPath(path);
            if (File.Exists(exportMapping))
            {
                var peek = TrimMapping.Load(exportMapping);
                var originalPath = peek.Source == null ? null : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", peek.Source);
                if (originalPath != null && !string.Equals(Path.GetFileName(path), peek.Source, StringComparison.OrdinalIgnoreCase) && File.Exists(originalPath)
                    && ModelIO.TryRead(originalPath, out var original) && original.Meshes.Count > 0)
                {
                    Report($"{Path.GetFileName(path)} is an export; opening the original {peek.Source} with the mapping.");
                    path = originalPath;
                    container = original;
                    mappingPath = exportMapping;
                }
            }

            if (!string.IsNullOrEmpty(_sheetPath))
                sheet = TrimSheet.Load(_sheetPath);
            var sidecar = mappingPath ?? TrimMapping.GetDefaultPath(path);
            if (File.Exists(sidecar))
            {
                mapping = TrimMapping.Load(sidecar);
                _mappingPath = sidecar;
            }
            else
            {
                _mappingPath = null;
            }
        }
        catch (Exception e)
        {
            Report($"Could not read the trim sheet or mapping: {e.Message}");
        }

        _lastDirectory = Path.GetDirectoryName(Path.GetFullPath(path));
        _view.Viewer.AutoFrame = true;
        _hasContent = false;
        _doc.Open(container, path, sheet, mapping);
        Title = $"{Path.GetFileName(path)} - {BaseTitle}";
        Report(mapping != null ? $"Opened {Path.GetFileName(path)} with its mapping ({_doc.Mapping.Charts.Count} charts)." : $"Opened {Path.GetFileName(path)}: {_doc.Mapping.Charts.Count} charts detected.");
        UpdateMenu();
    }

    private bool _hasContent;

    private async Task OpenMappingAsync()
    {
        if (_doc.Source == null)
        {
            Report("Open a model first.");
            return;
        }
        var path = await PickOpenAsync("Open mapping", "Trim mapping", "*.json");
        if (path == null)
            return;
        try
        {
            var loaded = TrimMapping.Load(path);
            var detected = TrimUnwrapper.AutoMap(_doc.Source, loaded.Sheet, _doc.Options, loaded.Source);
            var result = loaded.Matches(detected) ? loaded : loaded.Rebind(detected);
            _doc.SetMapping(result);
            _mappingPath = path;
            Report($"Loaded {Path.GetFileName(path)}.");
        }
        catch (Exception e)
        {
            Report($"Could not read {Path.GetFileName(path)}: {e.Message}");
        }
    }

    private async Task SaveMappingAsync(bool askForPath)
    {
        if (_doc.ModelPath == null)
            return;
        var path = _mappingPath;
        if (askForPath || path == null)
        {
            var suggested = Path.GetFileName(path ?? TrimMapping.GetDefaultPath(_doc.ModelPath));
            path = await PickSaveAsync("Save mapping", suggested, "json");
            if (path == null)
                return;
        }
        try
        {
            _doc.Mapping.Save(path);
            _mappingPath = path;
            Report($"Saved {Path.GetFileName(path)}.");
        }
        catch (Exception e)
        {
            Report($"Could not save {Path.GetFileName(path)}: {e.Message}");
        }
    }

    private async Task LoadSheetAsync()
    {
        var path = await PickOpenAsync("Load trim sheet", "Trim sheet", "*.json");
        if (path == null)
            return;
        try
        {
            _sheetPath = path;
            _doc.SetSheet(TrimSheet.Load(path));
            Report($"Loaded trim sheet {Path.GetFileName(path)}. The locked charts kept their settings.");
        }
        catch (Exception e)
        {
            Report($"Could not read {Path.GetFileName(path)}: {e.Message}");
        }
    }

    private async Task ExportModelAsync()
    {
        if (_doc.Source == null || _doc.ModelPath == null)
            return;
        var suggested = Path.GetFileNameWithoutExtension(_doc.ModelPath) + ".trim";
        var path = await PickSaveAsync("Export model", suggested, "glb");
        if (path == null)
            return;
        try
        {
            var result = _doc.BuildResult(false)!;
            if (_textureMode != TextureMode.None)
                TrimMaterial.Assign(result, GetMaterial());
            if (!ModelIO.TryWrite(result, path))
            {
                Report($"Could not write {Path.GetFileName(path)}: unsupported format.");
                return;
            }
            _doc.Mapping.Save(TrimMapping.GetDefaultPath(path));
            Report($"Exported {Path.GetFileName(path)} and its mapping.");
        }
        catch (Exception e)
        {
            Report($"Could not export {Path.GetFileName(path)}: {e.Message}");
        }
    }

    private void Report(string message)
    {
        _view.ShowStatus(message);
        Console.Error.WriteLine(message);
    }

    // ---- display ----

    private void SetTextureMode(TextureMode mode)
    {
        _textureMode = mode;
        foreach (var (key, item) in _textureItems)
            item.IsChecked = key == mode;
        RebuildView();
    }

    private Material GetMaterial()
    {
        var sheet = _doc.Mapping.Sheet;
        if (_material == null || !ReferenceEquals(_materialSheet, sheet) || _materialMode != _textureMode)
        {
            var args = _doc.Args;
            _material = _textureMode switch
            {
                TextureMode.Checker => TrimMaterial.Create(false, true, null, args),
                TextureMode.NormalMap => TrimMaterial.Create(true, false, null, args),
                TextureMode.SheetTextures => TrimMaterial.Create(false, false, sheet.Albedo, args),
                _ => TrimMaterial.Create(true, true, null, args),
            };
            _materialSheet = sheet;
            _materialMode = _textureMode;
        }
        return _material;
    }

    private void RebuildView()
    {
        if (_doc.Source == null)
            return;
        try
        {
            var paint = _paintItem.IsChecked;
            var result = _doc.BuildResult(paint);
            if (result == null)
                return;
            if (_textureMode != TextureMode.None)
                TrimMaterial.Assign(result, GetMaterial());
            _view.Viewer.Content = result;
            if (_hasContent)
                _view.Viewer.AutoFrame = false;
            _hasContent = true;
            UpdateOverlay();
        }
        catch (Exception e)
        {
            Report($"Could not build the model: {e.Message}");
        }
    }

    private void RefreshSheetView()
    {
        TrimGenerationArguments? args = null;
        try { args = _doc.Mapping.Sheet.TrimHeights.Count > 0 ? _doc.Args : null; } catch { }
        _sheetView.SetData(args, _doc.Mapping.Charts, _uvPreview, _doc.Selection);
    }

    private Dictionary<int, List<Vector2[]>> _uvPreview = new();

    private void OnDocumentChanged()
    {
        _uvPreview = _doc.BuildUvPreview();
        RebuildView();
        RefreshList();
        RefreshSheetView();
        RefreshProperties();
        UpdateMenu();
    }

    private void OnSelectionChanged()
    {
        UpdateOverlay();
        RefreshSheetView();
        RefreshProperties();
        RefreshListSelection();
    }

    private void UpdateOverlay()
    {
        var lines = new List<OverlayLine>();
        if (_doc.Model != null)
        {
            var color = new Vector4(1f, 0.85f, 0.2f, 1f);
            foreach (var chart in _doc.SelectedCharts)
                foreach (var (from, to) in _doc.Model.GetOutline(chart))
                    lines.Add(new OverlayLine(from, to, color));
        }
        _view.Viewer.OverlayLines = lines;
    }

    private void OnViewerClicked(Point point, KeyModifiers modifiers)
    {
        if (_doc.Model == null || !_view.Viewer.TryGetPickRay(point, out var origin, out var direction))
            return;
        var hit = _doc.Model.Raycast(origin, direction);
        var additive = (modifiers & KeyModifiers.Shift) != 0;
        if (hit == null)
        {
            if (!additive)
                _doc.ClearSelection();
            return;
        }
        var chart = TrimModel.FindChart(_doc.Mapping, hit.Value.Mesh, hit.Value.Triangle);
        if (chart != null)
            _doc.Select(new[] { chart.Id }, additive);
    }

    private void RefreshList()
    {
        _updating = true;
        try
        {
            _listCharts = _doc.Mapping.Charts.ToList();
            _list.ItemsSource = _listCharts.Select(c => $"#{c.Id}  {c.Kind}  trim {c.Trim}  {c.Width:0.##} x {c.Height:0.##}  fill {c.Fill * 100:0}%{(c.Locked ? "  (locked)" : "")}").ToList();
        }
        finally
        {
            _updating = false;
        }
        RefreshListSelection();
    }

    private void RefreshListSelection()
    {
        _updating = true;
        try
        {
            var items = _list.Items.Cast<object>().ToList();
            _list.SelectedItems?.Clear();
            for (int i = 0; i < _listCharts.Count && i < items.Count; ++i)
                if (_doc.Selection.Contains(_listCharts[i].Id))
                    _list.SelectedItems?.Add(items[i]);
        }
        finally
        {
            _updating = false;
        }
    }

    private void RefreshProperties()
    {
        _updating = true;
        try
        {
            var selected = _doc.SelectedCharts;
            var trims = _doc.Mapping.Sheet.TrimHeights;
            _trim.ItemsSource = trims.Select((h, i) => $"{i}: {h}px").ToList();
            var first = selected.FirstOrDefault();
            bool has = first != null;
            foreach (Control c in new Control[] { _trim, _kind, _flipU, _flipV, _slice, _snapRight, _snapBottom, _locked, _scale })
                c.IsEnabled = has;
            if (first == null)
            {
                _info.Text = _doc.Source == null
                    ? "Open a model (File > Open model). Click a surface in the 3D view or an island in the trim sheet to select it. Click an empty trim row to move the selection to that trim."
                    : $"{_doc.Mapping.Charts.Count} charts. Click a surface in the 3D view or an island in the trim sheet to select it. Shift adds to the selection.";
                return;
            }
            _trim.SelectedIndex = first.Trim;
            _kind.SelectedIndex = (int)first.Kind;
            _flipU.IsChecked = first.FlipU;
            _flipV.IsChecked = first.FlipV;
            _slice.IsChecked = first.Slice;
            _snapRight.IsChecked = first.SnapToRight;
            _snapBottom.IsChecked = first.SnapToBottom;
            _locked.IsChecked = first.Locked;
            _scale.Value = (decimal)first.Scale;
            _info.Text = selected.Count == 1
                ? $"Chart #{first.Id}: {first.Kind}, {first.Width:0.###} x {first.Height:0.###} units, {first.TriangleCount} triangles, fills {first.Fill * 100:0}% of its rectangle."
                : $"{selected.Count} charts selected (showing the first).";
        }
        finally
        {
            _updating = false;
        }
    }

    private void UpdateMenu()
    {
        _undoItem.IsEnabled = _doc.CanUndo;
        _redoItem.IsEnabled = _doc.CanRedo;
    }
}
