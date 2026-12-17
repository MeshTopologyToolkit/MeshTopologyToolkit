using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;

namespace MeshTopologyToolkit.PolyEditor;

class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(desktop.Args is { Length: > 0 } args ? args[0] : null)
            {
                Width = 1400,
                Height = 850,
                WindowState = WindowState.Maximized
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
