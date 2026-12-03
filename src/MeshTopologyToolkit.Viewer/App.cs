using Avalonia;
using Avalonia.Controls;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Viewer;

class App : Application
{
    private readonly FileContainer? _content;
    private readonly int? _clip;
    private readonly string? _path;
    private readonly AxisConvention _axes;
    private readonly ViewMode _mode;

    public App(FileContainer? content, int? clip, string? path = null, AxisConvention axes = AxisConvention.Auto, ViewMode mode = ViewMode.Shaded)
    {
        _axes = axes;
        _mode = mode;
        _content = content;
        _clip = clip;
        _path = path;
    }

    public override void Initialize() => Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new SceneViewerWindow(_content, _clip, _path, _axes, _mode)
            {
                Width = 1024,
                Height = 720,
                WindowState = WindowState.Maximized
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
