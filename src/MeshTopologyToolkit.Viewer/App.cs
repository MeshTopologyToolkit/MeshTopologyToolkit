using Avalonia;
using Avalonia.Controls;

namespace MeshTopologyToolkit.Viewer;

class App : Application
{
    private readonly FileContainer? _content;
    private readonly int? _clip;
    private readonly string? _path;
    private readonly AxisConvention _axes;

    public App(FileContainer? content, int? clip, string? path = null, AxisConvention axes = AxisConvention.Auto)
    {
        _axes = axes;
        _content = content;
        _clip = clip;
        _path = path;
    }

    public override void Initialize() => Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new SceneViewerWindow(_content, _clip, _path, _axes)
            {
                Width = 1024,
                Height = 720,
                WindowState = WindowState.Maximized
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
