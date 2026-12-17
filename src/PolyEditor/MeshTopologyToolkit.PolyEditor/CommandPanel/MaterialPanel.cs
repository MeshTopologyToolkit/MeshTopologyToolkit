using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.Tools;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The Materials and Smoothing rollouts of the Modify tab.</summary>
internal sealed class MaterialPanel : StackPanel
{
    private readonly PolyDocument _document;
    private readonly OperationCaddy _caddy;
    private readonly Action<SubLevel> _enterLevel;
    private readonly Action<string> _prompt;
    private readonly ListBox _list = new() { MinHeight = 60, MaxHeight = 160 };
    private readonly TextBox _name = new();
    private readonly TextBox _hex = new() { Width = 80 };
    private readonly Border _swatch = new() { Width = 22, Height = 22, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
    private readonly ToggleButton[] _groups = new ToggleButton[32];
    private readonly NumericUpDown _angle = new() { Minimum = 0, Maximum = 180, Increment = 5, Value = 45, FormatString = "0", Width = 100 };
    private bool _updating;
    private bool _ctrl;
    private int _selected = 1;

    public MaterialPanel(PolyDocument document, OperationCaddy caddy, Action<SubLevel> enterLevel, Action<string> prompt)
    {
        _document = document;
        _caddy = caddy;
        _enterLevel = enterLevel;
        _prompt = prompt;
        Spacing = 4;

        Children.Add(_list);
        var add = new Button { Content = "Add" };
        var remove = new Button { Content = "Remove" };
        add.Click += (_, _) =>
        {
            int id = _document.AddMaterial($"Material {_document.Materials.Count + 1}", new Vector4(0.8f, 0.8f, 0.8f, 1f));
            _selected = id;
        };
        remove.Click += (_, _) =>
        {
            if (!_document.RemoveMaterial(_selected))
                _prompt("The last material cannot be removed.");
            _selected = Math.Clamp(_selected, 1, _document.Materials.Count);
        };
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { add, remove } });
        Children.Add(_name);
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _swatch, _hex, new TextBlock { Text = "#RRGGBB", Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center } } });

        var assign = new Button { Content = "Assign ID" };
        var select = new Button { Content = "Select by ID" };
        assign.Click += (_, _) => Assign();
        select.Click += (_, _) => SelectById();
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { assign, select } });

        Children.Add(new TextBlock { Text = "Smoothing Groups", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        var grid = new WrapPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < 32; ++i)
        {
            int bit = i;
            var button = new ToggleButton { Content = (i + 1).ToString(CultureInfo.InvariantCulture), Width = 34, Margin = new Thickness(1), Padding = new Thickness(0, 2) };
            button.AddHandler(PointerPressedEvent, (_, e) => _ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
            button.Click += (_, _) => GroupClicked(bit);
            ToolTip.SetTip(button, "Click: toggle this group on the selected polygons. Ctrl+click: select the polygons in this group.");
            _groups[i] = button;
            grid.Children.Add(button);
        }
        Children.Add(grid);
        var clear = new Button { Content = "Clear" };
        var auto = new Button { Content = "Auto Smooth" };
        clear.Click += (_, _) => RunSmoothing("Clear Smoothing", (m, faces, s) => SmoothingOps.Clear(m, faces, s));
        auto.Click += (_, _) =>
        {
            float angle = (float)(_angle.Value ?? 45m);
            RunSmoothing("Auto Smooth", (m, faces, s) => SmoothingOps.AutoSmooth(m, faces, angle, s));
        };
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { clear, auto, _angle, new TextBlock { Text = "degrees", Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center } } });

        _list.SelectionChanged += (_, _) =>
        {
            if (_updating || _list.SelectedIndex < 0)
                return;
            _selected = _list.SelectedIndex + 1;
            RefreshEditors();
        };
        _name.LostFocus += (_, _) => CommitName();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                CommitName();
        };
        var picker = new ColorPickerPopup();
        picker.ColorChanged += color =>
        {
            if (_updating)
                return;
            _document.SetMaterial(_selected, color: color, coalesceKey: "materialColor");
        };
        _swatch.PointerPressed += (_, e) =>
        {
            picker.SetColor(_document.Materials[_selected - 1].Color);
            picker.ShowAt(_swatch);
            e.Handled = true;
        };
        _swatch.Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(_swatch, "Click to pick a colour");
        _hex.LostFocus += (_, _) => CommitColor();
        _hex.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                CommitColor();
        };

        document.Changed += Refresh;
        document.SelectionChanged += Refresh;
        document.SubObjectChanged += Refresh;
        Refresh();
    }

    // ---- materials ----

    private SceneObject? Target => _document.Level == SubLevel.Object ? (_document.Selection.Count == 1 ? _document.SelectedObjects[0] : null) : _document.EditObject;

    private void Refresh()
    {
        IsVisible = _document.Selection.Count >= 1;
        _updating = true;
        try
        {
            _selected = Math.Clamp(_selected, 1, _document.Materials.Count);
            var counts = Target is { } o ? MaterialOps.UsedMaterialIds(o.Mesh, _document.Materials.Count) : null;
            var items = new List<Control>();
            for (int i = 0; i < _document.Materials.Count; ++i)
            {
                var m = _document.Materials[i];
                int used = counts != null && counts.TryGetValue(i + 1, out var n) ? n : 0;
                items.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new Border { Width = 14, Height = 14, Background = new SolidColorBrush(ToColor(m.Color)), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) },
                        new TextBlock { Text = $"{i + 1}  {m.Name}" + (counts != null ? $"  ({used})" : string.Empty) },
                    },
                });
            }
            _list.ItemsSource = items;
            _list.SelectedIndex = _selected - 1;
            RefreshEditors();
            RefreshGroups();
        }
        finally
        {
            _updating = false;
        }
    }

    private void RefreshEditors()
    {
        var wasUpdating = _updating;
        _updating = true;
        try
        {
            var m = _document.Materials[_selected - 1];
            if (!_name.IsFocused)
                _name.Text = m.Name;
            if (!_hex.IsFocused)
                _hex.Text = ToHex(m.Color);
            _swatch.Background = new SolidColorBrush(ToColor(m.Color));
        }
        finally
        {
            _updating = wasUpdating;
        }
    }

    private void CommitName()
    {
        if (_updating || string.IsNullOrWhiteSpace(_name.Text))
            return;
        _document.SetMaterial(_selected, name: _name.Text.Trim());
    }

    private void CommitColor()
    {
        if (_updating)
            return;
        var text = (_hex.Text ?? string.Empty).Trim().TrimStart('#');
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            _prompt("Type the colour as #RRGGBB.");
            RefreshEditors();
            return;
        }
        var color = new Vector4(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
        _document.SetMaterial(_selected, color: color, coalesceKey: "materialColor");
    }

    private static string ToHex(Vector4 c) => $"#{(int)MathF.Round(c.X * 255):X2}{(int)MathF.Round(c.Y * 255):X2}{(int)MathF.Round(c.Z * 255):X2}";

    private static Color ToColor(Vector4 c) => Color.FromRgb((byte)Math.Clamp(MathF.Round(c.X * 255), 0, 255), (byte)Math.Clamp(MathF.Round(c.Y * 255), 0, 255), (byte)Math.Clamp(MathF.Round(c.Z * 255), 0, 255));

    private void Assign()
    {
        int id = _selected;
        string? message = ApplyToTarget("Assign Material ID", (m, faces, s) => MaterialOps.SetMaterialId(m, faces, id, s));
        _prompt(message ?? $"Material ID {id} assigned.");
    }

    private void SelectById()
    {
        int id = _selected;
        int count = _document.Materials.Count;
        if (_document.Selection.Count != 1)
        {
            _prompt("Select one object first.");
            return;
        }
        if (_document.Level is not (SubLevel.Polygon or SubLevel.Element))
            _enterLevel(SubLevel.Polygon);
        if (_document.Level is not (SubLevel.Polygon or SubLevel.Element))
            return;
        _caddy.Commit("Select by Material ID", (m, l, s) => MaterialOps.SelectByMaterial(m, id, s, count));
    }

    // ---- smoothing ----

    private void RunSmoothing(string name, Func<PolyMesh, IEnumerable<int>?, SubSelection, OpResult> op) => _prompt(ApplyToTarget(name, op) ?? name + " done.");

    /// <summary>The polygons the rollouts act on: the selected polygons at a polygon level, every polygon of the selected objects at Object level.</summary>
    private string? ApplyToTarget(string name, Func<PolyMesh, IEnumerable<int>?, SubSelection, OpResult> op)
    {
        switch (_document.Level)
        {
            case SubLevel.Object:
                return ObjectOps.ApplyToSelected(_document, name, m => op(m, null, SubSelection.Empty));
            case SubLevel.Polygon:
            case SubLevel.Element:
                if (_document.SubSelection.Faces.Count == 0)
                    return "Select polygons first.";
                _caddy.Commit(name, (m, l, s) => op(m, s.Faces, s));
                return null;
            default:
                return "Switch to the Polygon level or leave the sub-object level.";
        }
    }

    private void GroupClicked(int bit)
    {
        if (_ctrl)
        {
            _ctrl = false;
            if (_document.Selection.Count != 1)
            {
                _prompt("Select one object first.");
                RefreshGroups();
                return;
            }
            if (_document.Level is not (SubLevel.Polygon or SubLevel.Element))
                _enterLevel(SubLevel.Polygon);
            if (_document.Level is SubLevel.Polygon or SubLevel.Element)
                _caddy.Commit("Select by Smoothing Group", (m, l, s) => SmoothingOps.SelectByGroup(m, bit, s));
            RefreshGroups();
            return;
        }
        bool turnOn = StateOf(bit) != true;
        _prompt(ApplyToTarget("Smoothing Group", (m, faces, s) => SmoothingOps.SetGroup(m, faces, bit, turnOn, s)) ?? $"Smoothing group {bit + 1} {(turnOn ? "set" : "cleared")}.");
        RefreshGroups();
    }

    /// <summary>True when every target polygon has the group, false when none, null when some.</summary>
    private bool? StateOf(int bit)
    {
        var meshes = new List<(PolyMesh Mesh, IEnumerable<int> Faces)>();
        if (_document.Level == SubLevel.Object)
            meshes.AddRange(_document.SelectedObjects.Select(o => (o.Mesh, (IEnumerable<int>)Enumerable.Range(0, o.Mesh.Faces.Count))));
        else if (_document.Level is SubLevel.Polygon or SubLevel.Element && _document.EditObject is { } e && _document.SubSelection.Faces.Count > 0)
            meshes.Add((e.Mesh, _document.SubSelection.Faces));
        uint mask = 1u << bit;
        int on = 0, total = 0;
        foreach (var (mesh, faces) in meshes)
            foreach (var f in faces)
            {
                ++total;
                if ((mesh.Faces[f].SmoothingGroups & mask) != 0)
                    ++on;
            }
        return total == 0 || on == 0 ? false : on == total ? true : null;
    }

    private void RefreshGroups()
    {
        for (int bit = 0; bit < 32; ++bit)
        {
            var state = StateOf(bit);
            _groups[bit].IsChecked = state == true;
            _groups[bit].Opacity = state == null ? 0.6 : 1.0;
            _groups[bit].Foreground = state == null ? Brushes.Orange : null;
        }
    }
}
