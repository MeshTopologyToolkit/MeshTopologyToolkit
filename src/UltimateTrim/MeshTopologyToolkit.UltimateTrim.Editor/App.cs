using Avalonia;
using Avalonia.Controls;

namespace MeshTopologyToolkit.UltimateTrim.Editor;

class App : Application
{
    private readonly string? _input;
    private readonly string? _mapping;
    private readonly string? _sheet;

    public App(string? input, string? mapping, string? sheet)
    {
        _input = input;
        _mapping = mapping;
        _sheet = sheet;
    }

    public override void Initialize() => Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new EditorWindow(_input, _mapping, _sheet)
            {
                Width = 1400,
                Height = 800,
                WindowState = WindowState.Maximized
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
