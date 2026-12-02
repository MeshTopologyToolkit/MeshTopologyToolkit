using Avalonia.Controls;
using Avalonia.Input;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Viewer;

/// <summary>Small modal dialog that lists the loadable files inside an archive and returns the chosen path.</summary>
public sealed class ArchiveEntryPicker : Window
{
    private readonly ListBox _list = new();
    private readonly TextBox _filter = new() { Watermark = "Filter..." };
    private readonly List<string> _all;

    public ArchiveEntryPicker(string archiveName, IEnumerable<string> entries)
    {
        _all = entries.OrderBy(e => e, StringComparer.OrdinalIgnoreCase).ToList();
        Title = $"Open from {archiveName}";
        Width = 420;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var ok = new Button { Content = "Open", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(6) };
        ok.Click += (_, _) => Accept();
        _list.DoubleTapped += (_, _) => Accept();
        _filter.TextChanged += (_, _) => Refresh();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Accept();
            else if (e.Key == Key.Escape) Close(null);
        };

        var dock = new DockPanel();
        DockPanel.SetDock(_filter, Dock.Top);
        DockPanel.SetDock(ok, Dock.Bottom);
        dock.Children.Add(_filter);
        dock.Children.Add(ok);
        dock.Children.Add(_list);
        Content = dock;

        Refresh();
        Opened += (_, _) => _filter.Focus();
    }

    private void Refresh()
    {
        var text = _filter.Text ?? "";
        _list.ItemsSource = _all.Where(e => e.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (_list.ItemCount > 0)
            _list.SelectedIndex = 0;
    }

    private void Accept() => Close(_list.SelectedItem as string);

    /// <summary>Entries of <paramref name="archivePath"/> that a registered format can read.</summary>
    public static List<string> ListModels(string archivePath)
    {
        using var archive = ArchivePath.OpenArchive(archivePath);
        var extensions = ViewerFileFormats.Collection.SupportedExtensions.Select(s => s.Extension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return archive.Entries
            .Where(e => extensions.Contains(Path.GetExtension(e.FullName)))
            .Select(e => e.FullName)
            .ToList();
    }
}
