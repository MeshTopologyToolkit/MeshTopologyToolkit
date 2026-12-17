using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.UvEditor;

/// <summary>A non-modal window with the UVs of the selected object: selection, move/rotate/scale by mouse or numbers, flip, fit and weld.</summary>
internal sealed class UvEditorWindow : Window
{
    private readonly PolyDocument _document;
    private readonly UvCanvas _canvas;

    public UvCanvas Canvas => _canvas;
    private readonly NumericUpDown _u = Number(-1000, 1000, 0.01m);
    private readonly NumericUpDown _v = Number(-1000, 1000, 0.01m);
    private readonly NumericUpDown _angle = Number(-360, 360, 5m);
    private readonly NumericUpDown _scale = Number(0.001m, 1000, 0.1m);
    private readonly TextBlock _info = new() { Margin = new Thickness(8, 4), Opacity = 0.7 };
    private bool _updating;

    public UvEditorWindow(PolyDocument document)
    {
        _document = document;
        Title = "UV Editor";
        Width = 760;
        Height = 700;
        _canvas = new UvCanvas(document);
        _angle.Value = 90;
        _scale.Value = 1;

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6) };
        var toolButtons = new List<ToggleButton>();
        void AddTool(string label, UvTool tool)
        {
            var b = new ToggleButton { Content = label, IsChecked = tool == UvTool.Select };
            b.Click += (_, _) =>
            {
                _canvas.Tool = tool;
                foreach (var other in toolButtons)
                    other.IsChecked = other == b;
            };
            toolButtons.Add(b);
            tools.Children.Add(b);
        }
        AddTool("Select", UvTool.Select);
        AddTool("Move", UvTool.Move);
        AddTool("Rotate", UvTool.Rotate);
        AddTool("Scale", UvTool.Scale);

        var mode = new ComboBox { ItemsSource = new[] { "Corner", "Edge", "Polygon" }, SelectedIndex = 0, MinWidth = 90 };
        mode.SelectionChanged += (_, _) => _canvas.PickMode = (UvPickMode)Math.Max(0, mode.SelectedIndex);
        tools.Children.Add(mode);
        tools.Children.Add(Button("All", () => _canvas.SelectAll()));
        tools.Children.Add(Button("Frame", _canvas.Frame));

        var edits = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 0, 6, 6) };
        edits.Children.Add(Button("Flip H", () => Run("Flip UVs", m => UvEdit.Flip(m, _canvas.Selection.ToHashSet(), true))));
        edits.Children.Add(Button("Flip V", () => Run("Flip UVs", m => UvEdit.Flip(m, _canvas.Selection.ToHashSet(), false))));
        edits.Children.Add(Button("Rotate 90", () => Run("Rotate UVs", m => UvEdit.Rotate90(m, _canvas.Selection.ToHashSet()))));
        edits.Children.Add(Button("Fit", () => Run("Fit UVs", m => UvEdit.FitToSquare(m, _canvas.Selection.ToHashSet(), true))));
        edits.Children.Add(Button("Weld", () => Run("Weld UVs", m => UvEdit.Weld(m, _canvas.Selection.ToHashSet()))));
        edits.Children.Add(new TextBlock { Text = "U", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        edits.Children.Add(_u);
        edits.Children.Add(new TextBlock { Text = "V", VerticalAlignment = VerticalAlignment.Center });
        edits.Children.Add(_v);

        var numeric = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 0, 6, 6) };
        numeric.Children.Add(new TextBlock { Text = "Angle", VerticalAlignment = VerticalAlignment.Center });
        numeric.Children.Add(_angle);
        numeric.Children.Add(Button("Rotate", () => Run("Rotate UVs", m => UvEdit.Rotate(m, _canvas.Selection.ToHashSet(), UvEdit.Center(m, _canvas.Selection), (float)(_angle.Value ?? 0)))));
        numeric.Children.Add(new TextBlock { Text = "Scale", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) });
        numeric.Children.Add(_scale);
        numeric.Children.Add(Button("Scale", () => Run("Scale UVs", m => UvEdit.Scale(m, _canvas.Selection.ToHashSet(), UvEdit.Center(m, _canvas.Selection), new Vector2((float)(_scale.Value ?? 1))))));

        var header = new StackPanel { Children = { tools, edits, numeric } };
        var layout = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        layout.Children.Add(header);
        layout.Children.Add(_info);
        layout.Children.Add(_canvas);
        Content = layout;

        _u.ValueChanged += (_, _) => MoveCenterTo();
        _v.ValueChanged += (_, _) => MoveCenterTo();
        _canvas.StateChanged += Refresh;
        KeyDown += (_, e) =>
        {
            if (e.Source is TextBox)
                return;
            if (e.Key == Key.F)
                _canvas.Frame();
            else if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control)
                _canvas.SelectAll();
            else if (e.Key == Key.Escape)
                _canvas.SetSelection(new());
            else if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
                _document.Undo();
            else if (e.Key == Key.Y && e.KeyModifiers == KeyModifiers.Control)
                _document.Redo();
            else
                return;
            e.Handled = true;
        };
        Closed += (_, _) => _canvas.StateChanged -= Refresh;
        Refresh();
    }

    private static NumericUpDown Number(decimal min, decimal max, decimal step) =>
        new() { Minimum = min, Maximum = max, Increment = step, FormatString = "0.####", Width = 110, Value = 0 };

    private static Button Button(string label, Action click)
    {
        var b = new Button { Content = label };
        b.Click += (_, _) => click();
        return b;
    }

    private void Run(string name, Func<PolyMesh, PolyMesh> edit)
    {
        if (_canvas.Mesh == null || _canvas.Selection.Count == 0)
            return;
        var edited = edit(_canvas.Mesh);
        var changes = new Dictionary<(int Face, int Corner), Vector2>();
        for (int f = 0; f < edited.Faces.Count; ++f)
            for (int c = 0; c < edited.Faces[f].Count; ++c)
                if (edited.Faces[f].Uv[c] != _canvas.Mesh.Faces[f].Uv[c])
                    changes[(f, c)] = edited.Faces[f].Uv[c];
        _document.BreakCoalescing();
        _document.SetCornerUvs(_canvas.ObjectId, changes, name);
        _document.BreakCoalescing();
    }

    private void MoveCenterTo()
    {
        if (_updating || _canvas.Mesh == null || _canvas.Selection.Count == 0)
            return;
        var center = UvEdit.Center(_canvas.Mesh, _canvas.Selection);
        var target = new Vector2((float)(_u.Value ?? 0), (float)(_v.Value ?? 0));
        if (Vector2.Distance(center, target) < 1e-6f)
            return;
        Run("Move UVs", m => UvEdit.Move(m, _canvas.Selection.ToHashSet(), target - center));
    }

    private void Refresh()
    {
        _updating = true;
        var mesh = _canvas.Mesh;
        bool any = mesh != null && _canvas.Selection.Count > 0;
        _u.IsEnabled = _v.IsEnabled = any;
        if (any)
        {
            var c = UvEdit.Center(mesh!, _canvas.Selection);
            _u.Value = (decimal)Math.Round(c.X, 4);
            _v.Value = (decimal)Math.Round(c.Y, 4);
        }
        Title = _canvas.Title == null ? "UV Editor" : "UV Editor - " + _canvas.Title;
        _info.Text = mesh == null
            ? "Select one object."
            : $"{_canvas.Selection.Count} UV corners selected. Wheel zooms, middle drag pans, F frames. Click picks, drag marquees (Ctrl toggles, Shift adds, Alt removes).";
        _updating = false;
    }
}
