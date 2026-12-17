using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Bindings = MeshTopologyToolkit.EditablePoly.Input.KeyBindings;
using MeshTopologyToolkit.PolyEditor.Commands;
using MeshTopologyToolkit.PolyEditor.Input;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>Edits the hotkeys: pick a command, press Record, press the keys. Conflicts are shown in orange; Save writes the key map file.</summary>
internal sealed class HotkeyWindow : Window
{
    private readonly KeyMapService _keys;
    private readonly CommandRegistry _commands;
    private readonly Bindings _defaults = Bindings.CreateDefault();
    private Bindings _work;
    private readonly TextBox _search = new() { Watermark = "Search commands" };
    private readonly ListBox _list = new();
    private readonly TextBlock _hint = new() { Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
    private readonly Button _record = new() { Content = "Record" };
    private bool _recording;
    private bool _saved;

    private HotkeyWindow(KeyMapService keys, CommandRegistry commands)
    {
        _keys = keys;
        _commands = commands;
        _work = keys.Bindings.Merge(new Bindings());
        Title = "Hotkeys";
        Width = 560;
        Height = 620;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var clear = new Button { Content = "Clear" };
        clear.Click += (_, _) => Change(c => _work.Set(c));
        var reset = new Button { Content = "Reset" };
        reset.Click += (_, _) => Change(c => _work.Set(c, _defaults.Get(c).ToArray()));
        var resetAll = new Button { Content = "Reset All" };
        resetAll.Click += (_, _) =>
        {
            _work = _defaults.Merge(new Bindings());
            Rebuild();
        };
        _record.Click += (_, _) =>
        {
            if (SelectedCommand == null)
                return;
            _recording = !_recording;
            _record.Content = _recording ? "Press keys..." : "Record";
            _hint.Text = _recording ? "Press the key combination (Esc cancels)." : string.Empty;
        };
        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 80 };
        save.Click += (_, _) =>
        {
            _keys.Save(_work);
            _saved = true;
            Close();
        };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 6), Children = { _record, clear, reset, resetAll } };
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { save, cancel } };
        var top = new StackPanel { Spacing = 4, Children = { _search, tools, _hint } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(8), Children = { top, bottom, _list } };
        _search.TextChanged += (_, _) => Rebuild();
        // Tunnel so that a recorded key is not also used as a command or as list navigation.
        AddHandler(KeyDownEvent, OnRecordKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Rebuild();
    }

    private string? SelectedCommand => (_list.SelectedItem as ListBoxItem)?.Tag as string;

    private void Change(Action<string> change)
    {
        if (SelectedCommand is not { } command)
            return;
        change(command);
        Rebuild();
    }

    private void OnRecordKey(object? sender, KeyEventArgs e)
    {
        if (!_recording)
            return;
        e.Handled = true;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;
        _recording = false;
        _record.Content = "Record";
        _hint.Text = string.Empty;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            return;
        if (SelectedCommand is { } command)
        {
            var gesture = new KeyGesture(e.Key, e.KeyModifiers).ToString();
            _work.Set(command, gesture);
            Rebuild();
            var owners = _work.FindConflicts().FirstOrDefault(c => c.Gesture == Bindings.Normalize(gesture));
            if (owners.Commands != null)
                _hint.Text = $"{gesture} is also used by: {string.Join(", ", owners.Commands.Where(c => c != command))}.";
        }
    }

    private void Rebuild()
    {
        var selected = SelectedCommand;
        var conflicted = _work.FindConflicts().SelectMany(c => c.Commands).ToHashSet();
        var filter = _search.Text?.Trim() ?? string.Empty;
        var items = new List<ListBoxItem>();
        foreach (var command in _commands.All.OrderBy(c => c.Header.Replace("_", string.Empty), StringComparer.OrdinalIgnoreCase))
        {
            var header = command.Header.Replace("_", string.Empty).Replace("...", string.Empty);
            var gestures = _work.Get(command.Id);
            if (filter.Length > 0 && !header.Contains(filter, StringComparison.OrdinalIgnoreCase) && !command.Id.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !gestures.Any(g => g.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                continue;
            bool changed = !gestures.Select(Bindings.Normalize).OrderBy(g => g).SequenceEqual(_defaults.Get(command.Id).Select(Bindings.Normalize).OrderBy(g => g));
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,160") };
            row.Children.Add(new TextBlock { Text = header + (changed ? " *" : string.Empty) });
            var keyText = new TextBlock
            {
                Text = gestures.Count == 0 ? "-" : string.Join(", ", gestures),
                Foreground = conflicted.Contains(command.Id) ? Brushes.Orange : null,
            };
            Grid.SetColumn(keyText, 1);
            row.Children.Add(keyText);
            items.Add(new ListBoxItem { Content = row, Tag = command.Id });
        }
        _list.ItemsSource = items;
        _list.SelectedItem = items.FirstOrDefault(i => (string?)i.Tag == selected);
    }

    /// <summary>Returns true when the hotkeys were saved.</summary>
    public static async Task<bool> Show(Window owner, KeyMapService keys, CommandRegistry commands)
    {
        var window = new HotkeyWindow(keys, commands);
        await window.ShowDialog(owner);
        return window._saved;
    }
}
