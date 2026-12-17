using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MeshTopologyToolkit.PolyEditor.Commands;
using MeshTopologyToolkit.PolyEditor.Input;

namespace MeshTopologyToolkit.PolyEditor;

/// <summary>Lists every command with its hotkey, and the problems found in the key map file.</summary>
internal sealed class ShortcutsWindow : Window
{
    public ShortcutsWindow(CommandRegistry commands, KeyMapService keys)
    {
        Title = "Keyboard Shortcuts";
        Width = 460;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var rows = commands.All
            .OrderBy(c => c.Id, StringComparer.Ordinal)
            .Select(c =>
            {
                var gestures = keys.Bindings.Get(c.Id);
                return $"{c.Header.Replace("_", string.Empty),-32}{(gestures.Count == 0 ? "-" : string.Join(", ", gestures))}";
            })
            .ToList();

        var panel = new DockPanel { Margin = new Thickness(8) };
        var footer = new TextBlock
        {
            Text = $"Edit {keys.Path} and use Customize > Reload Hotkeys.",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 0),
            Opacity = 0.8,
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        panel.Children.Add(footer);
        if (keys.Problems.Count > 0)
        {
            var problems = new TextBlock { Text = string.Join(Environment.NewLine, keys.Problems), Foreground = Avalonia.Media.Brushes.Orange, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(problems, Dock.Top);
            panel.Children.Add(problems);
        }
        panel.Children.Add(new ListBox { ItemsSource = rows, FontFamily = new Avalonia.Media.FontFamily("Consolas, Menlo, monospace") });
        Content = panel;
    }
}
