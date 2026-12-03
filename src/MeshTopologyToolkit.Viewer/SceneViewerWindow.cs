using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using MeshTopologyToolkit.Viewer.Controls;
using MeshTopologyToolkit.Viewer.Playback;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Viewer;

/// <summary>Main window of the viewer: a File menu on top of the reusable <see cref="SceneViewerView"/>.</summary>
public class SceneViewerWindow : Window
{
    private const string BaseTitle = "Mesh Topology Toolkit Viewer";

    private readonly SceneViewerView _view = new();
    private readonly MenuItem _import = new() { Header = "_Import animations..." };
    private readonly MenuItem _save = new() { Header = "_Save model as..." };
    private readonly MenuItem _exportCurrent = new() { Header = "_Current clip..." };
    private readonly MenuItem _exportAll = new() { Header = "_All clips..." };
    private readonly Dictionary<AxisConvention, MenuItem> _axisItems = new();
    private string? _lastDirectory;
    private string? _currentName;
    private FileContainer? _rawContent;
    private AxisConvention _axes;

    /// <param name="content">Content as read from the file (not yet converted to glTF space).</param>
    public SceneViewerWindow(FileContainer? content, int? clip = null, string? path = null, AxisConvention axes = AxisConvention.Auto, ViewMode mode = ViewMode.Shaded)
    {
        _axes = axes;
        _view.ViewMode = mode;
        var open = new MenuItem { Header = "_Open model...", HotKey = KeyGesture.Parse("Ctrl+O") };
        open.Click += async (_, _) => await OpenModelAsync();
        _import.HotKey = KeyGesture.Parse("Ctrl+I");
        _import.Click += async (_, _) => await ImportAnimationsAsync();
        _save.HotKey = KeyGesture.Parse("Ctrl+Shift+S");
        _save.Click += async (_, _) => await SaveModelAsync();
        _exportCurrent.Click += async (_, _) => await ExportAnimationsAsync(allClips: false);
        _exportAll.Click += async (_, _) => await ExportAnimationsAsync(allClips: true);
        var exit = new MenuItem { Header = "E_xit" };
        exit.Click += (_, _) => Close();

        var export = new MenuItem { Header = "_Export animations", ItemsSource = new[] { _exportCurrent, _exportAll } };
        var file = new MenuItem
        {
            Header = "_File",
            ItemsSource = new object[] { open, _import, new Separator(), _save, export, new Separator(), exit },
        };
        var menu = new Menu { ItemsSource = new[] { file, BuildViewMenu() } };

        var dock = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        dock.Children.Add(menu);
        dock.Children.Add(_view);
        Content = dock;

        _view.Viewer.ContentChanged += UpdateMenu;
        Title = BaseTitle;
        if (content != null)
        {
            _rawContent = content;
            _view.Viewer.Content = _axes.ApplyTo(content);
            if (path != null)
                SetPath(path);
            if (clip.HasValue)
                _view.PlayClip(clip.Value);
        }
        UpdateMenu();
        Opened += (_, _) => _view.Viewer.Focus();
    }

    private MenuItem BuildViewMenu()
    {
        var items = new List<object>();
        foreach (var convention in Enum.GetValues<AxisConvention>())
        {
            var item = new MenuItem
            {
                Header = convention == AxisConvention.Auto ? "_Auto (from file)" : convention.Describe(),
                ToggleType = MenuItemToggleType.Radio,
                GroupName = "axes",
                IsChecked = convention == _axes,
            };
            var selected = convention;
            item.Click += (_, _) => SetAxes(selected);
            _axisItems[convention] = item;
            items.Add(item);
        }
        return new MenuItem { Header = "_View", ItemsSource = new object[] { new MenuItem { Header = "_Axes of file data", ItemsSource = items } } };
    }

    private void SetAxes(AxisConvention axes)
    {
        _axes = axes;
        foreach (var pair in _axisItems)
            pair.Value.IsChecked = pair.Key == axes;
        if (_rawContent == null)
            return;
        _view.Viewer.Content = axes.ApplyTo(_rawContent);
        _view.ShowStatus($"Axes: {axes.Describe()}.");
    }

    private void UpdateMenu()
    {
        bool hasModel = _view.Viewer.DisplayedContent != null;
        bool hasClips = _view.Viewer.AnimationPlayer != null;
        _import.IsEnabled = hasModel;
        _save.IsEnabled = hasModel;
        _exportCurrent.IsEnabled = hasClips;
        _exportAll.IsEnabled = hasClips;
    }

    private void SetPath(string path)
    {
        _lastDirectory = Path.GetDirectoryName(path);
        _currentName = Path.GetFileNameWithoutExtension(path);
        Title = $"{Path.GetFileName(path)} - {BaseTitle}";
    }

    private async Task<IStorageFolder?> StartFolderAsync()
        => _lastDirectory == null ? null : await StorageProvider.TryGetFolderFromPathAsync(_lastDirectory);

    private async Task<string?> PickOpenPathAsync(string title)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = ViewerFileFormats.OpenTypes(),
            SuggestedStartLocation = await StartFolderAsync(),
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    private async Task<string?> PickSavePathAsync(string title, IReadOnlyList<FilePickerFileType> types, string suggestedName, string defaultExtension)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            FileTypeChoices = types,
            SuggestedFileName = suggestedName,
            DefaultExtension = defaultExtension,
            ShowOverwritePrompt = true,
            SuggestedStartLocation = await StartFolderAsync(),
        });
        var path = file?.TryGetLocalPath();
        if (path != null && !Path.HasExtension(path))
            path += "." + defaultExtension.TrimStart('.');
        return path;
    }

    private bool TryReadFile(string path, bool raw, out FileContainer content)
    {
        content = new FileContainer();
        try
        {
            if (ViewerInput.TryRead(path, raw, out content))
                return true;
            Report($"Could not read {Path.GetFileName(path)}.");
        }
        catch (Exception e)
        {
            Report($"Could not read {Path.GetFileName(path)}: {e.Message}");
        }
        return false;
    }

    private void Report(string message)
    {
        _view.ShowStatus(message);
        Console.Error.WriteLine(message);
    }

    private async Task OpenModelAsync()
    {
        var path = await PickOpenPathAsync("Open model");
        if (path == null)
            return;
        if (ViewerInput.IsBareArchive(path))
        {
            var entries = ArchiveEntryPicker.ListModels(path);
            if (entries.Count == 0)
            {
                Report($"{Path.GetFileName(path)} contains no models the viewer can read.");
                return;
            }
            var choice = await new ArchiveEntryPicker(Path.GetFileName(path), entries).ShowDialog<string?>(this);
            if (choice == null)
                return;
            path = Path.Combine(path, choice.Replace('/', Path.DirectorySeparatorChar));
        }
        if (!TryReadFile(path, raw: true, out var content))
            return;
        if (content.Scenes.Count == 0)
        {
            Report($"{Path.GetFileName(path)} contains no scene to show. Use File > Import animations for animation files.");
            return;
        }
        _rawContent = content;
        _view.Viewer.Content = _axes.ApplyTo(content);
        SetPath(path);
        _view.ShowStatus($"Opened {Path.GetFileName(path)}.");
    }

    private async Task ImportAnimationsAsync()
    {
        var path = await PickOpenPathAsync("Import animations");
        if (path == null || !TryReadFile(path, raw: false, out var source))
            return;
        if (source.Animations.Count == 0)
        {
            Report($"{Path.GetFileName(path)} has no animations.");
            return;
        }

        var name = Path.GetFileNameWithoutExtension(path);
        var result = _view.Viewer.ImportAnimations(source.Animations, name);
        if (result == null)
            return;
        _lastDirectory = Path.GetDirectoryName(path);
        _view.ShowStatus(result.Describe(Path.GetFileName(path)));
        if (result.ClipsAdded > 0)
            _view.PlayClip(_view.Viewer.AnimationPlayer!.Clips.ToList().IndexOf(result.Added[0]));
    }

    private async Task SaveModelAsync()
    {
        var viewer = _view.Viewer;
        var content = viewer.DisplayedContent;
        if (content == null)
            return;
        var path = await PickSavePathAsync("Save model", ViewerFileFormats.ModelSaveTypes(), CurrentName() ?? "model", "glb");
        if (path == null)
            return;

        bool ok = false;
        try
        {
            viewer.WithRestPose(() => ok = ViewerFileFormats.Collection.TryWrite(new FileSystemEntry(path), content));
        }
        catch (Exception e)
        {
            Report($"Could not save {Path.GetFileName(path)}: {e.Message}");
            return;
        }
        if (ok)
            _lastDirectory = Path.GetDirectoryName(path);
        _view.ShowStatus(ok ? $"Saved {Path.GetFileName(path)}." : $"Could not save {Path.GetFileName(path)}: unsupported format or nothing to write.");
    }

    private async Task ExportAnimationsAsync(bool allClips)
    {
        var viewer = _view.Viewer;
        var player = viewer.AnimationPlayer;
        var root = viewer.SceneRoot;
        if (player == null || root == null)
            return;

        var current = player.Current ?? player.Clips[0];
        var suggested = allClips ? (CurrentName() ?? "animations") : (current.Name ?? "clip");
        var path = await PickSavePathAsync(allClips ? "Export all animations" : "Export animation", ViewerFileFormats.AnimationSaveTypes(), suggested, allClips ? "glb" : "glb");
        if (path == null)
            return;

        // .ani holds a single clip, so it always gets the current one.
        bool singleClip = !allClips || path.EndsWith(".ani", StringComparison.OrdinalIgnoreCase);
        var clips = singleClip ? new[] { current } : player.Clips.ToArray();

        bool ok = false;
        try
        {
            viewer.WithRestPose(() =>
            {
                var container = AnimationExport.BuildSkeletonContainer(root, clips);
                ok = ViewerFileFormats.Collection.TryWrite(new FileSystemEntry(path), container);
            });
        }
        catch (Exception e)
        {
            Report($"Could not export {Path.GetFileName(path)}: {e.Message}");
            return;
        }
        if (ok)
            _lastDirectory = Path.GetDirectoryName(path);
        _view.ShowStatus(ok
            ? $"Exported {clips.Length} clip{(clips.Length == 1 ? "" : "s")} to {Path.GetFileName(path)}."
            : $"Could not export {Path.GetFileName(path)}.");
    }

    private string? CurrentName() => _currentName;
}
