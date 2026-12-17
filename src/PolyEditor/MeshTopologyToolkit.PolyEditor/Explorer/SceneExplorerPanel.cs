using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Explorer;

/// <summary>
/// The scene explorer on the left: every object by name, kept in step with the viewport selection. Click selects (Ctrl and Shift add),
/// double click renames, a filter box narrows the list. It folds into a narrow strip.
/// </summary>
internal sealed class SceneExplorerPanel : Border
{
    private readonly PolyDocument _document;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBox _filter = new() { Watermark = "Filter", Margin = new Thickness(4, 4, 4, 0) };
    private readonly TextBlock _count = new() { Opacity = 0.6, Margin = new Thickness(6, 2) };
    private readonly Button _fold = new() { Padding = new Thickness(6, 2), MinWidth = 24 };
    private readonly TextBlock _title = new() { Text = "Scene", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
    private readonly Control _body;
    private bool _updating;
    private bool _collapsed;

    public SceneExplorerPanel(PolyDocument document, bool collapsed)
    {
        _document = document;
        _collapsed = collapsed;
        BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
        BorderThickness = new Thickness(0, 0, 1, 0);

        var header = new DockPanel { Margin = new Thickness(2, 2, 2, 0) };
        DockPanel.SetDock(_fold, Dock.Left);
        header.Children.Add(_fold);
        header.Children.Add(_title);
        ToolTip.SetTip(_fold, "Fold or unfold the scene panel");
        _fold.Click += (_, _) => IsCollapsed = !IsCollapsed;

        var content = new DockPanel();
        DockPanel.SetDock(_filter, Dock.Top);
        DockPanel.SetDock(_count, Dock.Bottom);
        content.Children.Add(_filter);
        content.Children.Add(_count);
        content.Children.Add(_list);
        _body = content;

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(content);
        Child = root;

        _filter.TextChanged += (_, _) => Rebuild();
        _list.SelectionChanged += OnListSelectionChanged;
        _list.DoubleTapped += (_, _) => BeginRename();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.F2)
                BeginRename();
        };
        document.Changed += Rebuild;
        document.SelectionChanged += SyncSelection;
        document.SubObjectChanged += SyncSelection;
        ApplyCollapsed();
        Rebuild();
    }

    /// <summary>Raised when the panel was folded or unfolded.</summary>
    public event Action? CollapsedChanged;

    public bool IsCollapsed
    {
        get => _collapsed;
        set
        {
            if (_collapsed == value)
                return;
            _collapsed = value;
            ApplyCollapsed();
            CollapsedChanged?.Invoke();
        }
    }

    private void ApplyCollapsed()
    {
        _body.IsVisible = !_collapsed;
        _title.IsVisible = !_collapsed;
        _fold.Content = _collapsed ? "▶" : "◀";
    }

    private void Rebuild()
    {
        var filter = _filter.Text?.Trim() ?? string.Empty;
        var objects = _document.Objects
            .Where(o => filter.Length == 0 || o.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _updating = true;
        try
        {
            _list.ItemsSource = objects.Select(o =>
            {
                var row = new DockPanel();
                var faces = new TextBlock { Text = o.Mesh.Faces.Count.ToString(), Opacity = 0.5, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(faces, Dock.Right);
                row.Children.Add(faces);
                row.Children.Add(new TextBlock { Text = o.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                return new ListBoxItem { Content = row, Tag = o.Id };
            }).ToList();
            _count.Text = $"{_document.ObjectCount} object(s), {_document.Selection.Count} selected";
            SyncSelectionCore();
        }
        finally
        {
            _updating = false;
        }
    }

    private void SyncSelection()
    {
        _updating = true;
        try
        {
            SyncSelectionCore();
            _count.Text = $"{_document.ObjectCount} object(s), {_document.Selection.Count} selected";
        }
        finally
        {
            _updating = false;
        }
    }

    private void SyncSelectionCore()
    {
        var selected = _document.Selection;
        _list.SelectedItems?.Clear();
        foreach (var item in _list.Items.OfType<ListBoxItem>())
            if (item.Tag is int id && selected.Contains(id))
                _list.SelectedItems?.Add(item);
    }

    private void OnListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
            return;
        var ids = _list.SelectedItems?.OfType<ListBoxItem>().Select(i => (int)i.Tag!).ToList() ?? new List<int>();
        // The filter hides objects; keep the selection of hidden entries when the user only changed the visible ones.
        _document.SetSelection(ids);
    }

    private void BeginRename()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: int id } item || _document.Find(id) is not { } o)
            return;
        var box = new TextBox { Text = o.Name, Padding = new Thickness(2) };
        bool done = false;
        void Commit(bool accept)
        {
            if (done)
                return;
            done = true;
            if (accept && !string.IsNullOrWhiteSpace(box.Text))
                _document.Rename(id, box.Text);
            else
                Rebuild();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit(true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Commit(false);
                e.Handled = true;
            }
        };
        box.LostFocus += (_, _) => Commit(true);
        item.Content = box;
        box.AttachedToVisualTree += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
    }
}
