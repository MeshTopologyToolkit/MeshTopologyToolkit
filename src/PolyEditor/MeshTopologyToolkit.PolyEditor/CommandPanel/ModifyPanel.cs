using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.EditablePoly.Input;
using MeshTopologyToolkit.PolyEditor.Tools;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>
/// The Modify tab: the list of the scene's objects (until picking in the viewport arrives), the name of the selected object and a
/// rollout of its primitive parameters, generated from <see cref="PrimitiveParams.Describe"/>.
/// </summary>
internal sealed class ModifyPanel : StackPanel
{
    private readonly PolyDocument _document;
    private readonly TypeInController _typeIn;
    private readonly EditorState _state;
    private readonly Action<SubLevel> _enterLevel;
    private readonly Action<string> _runCommand;
    private readonly StackPanel _editPanel = new() { Spacing = 4 };
    private SubLevel? _editPanelLevel;
    private readonly StackPanel _subPanel = new() { Spacing = 4 };
    private readonly List<(SubLevel Level, ToggleButton Button)> _levelButtons = new();
    private readonly List<(string Command, Button Button)> _subButtons = new();
    private readonly CheckBox _ignoreBack = new() { Content = "Ignore Backfacing" };
    private readonly TextBlock _subCount = new() { Opacity = 0.7 };
    private readonly (TransformKind Kind, VectorRow Row)[] _transformRows =
    {
        (TransformKind.Move, new VectorRow(64)), (TransformKind.Rotate, new VectorRow(64)), (TransformKind.Scale, new VectorRow(64)),
    };
    private readonly TextBox _name = new() { IsEnabled = false };
    private readonly StackPanel _rollout = new() { Spacing = 4 };
    private readonly TextBlock _summary = new() { Opacity = 0.7, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly Button _convert = new() { Content = "Convert to Editable Poly", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Dictionary<string, Control> _editors = new();
    private bool _updating;
    private readonly TextBlock _editHeader = new() { Text = "Edit", FontWeight = Avalonia.Media.FontWeight.SemiBold };
    private int _rolloutObject = -1;
    private string? _rolloutKind;

    public ModifyPanel(PolyDocument document, TypeInController typeIn, EditorState state, Action<SubLevel> enterLevel, Action<string> runCommand, OperationCaddy caddy, Action<string> prompt)
    {
        _document = document;
        _typeIn = typeIn;
        _state = state;
        _enterLevel = enterLevel;
        _runCommand = runCommand;
        Margin = new Thickness(8);
        Spacing = 8;
        Children.Add(_name);
        BuildSubObjectPanel();
        Children.Add(Section.Create("Selection", _subPanel));
        Children.Add(Section.Create("Edit", _editPanel, true, _editHeader));
        Children.Add(Section.Create("Materials", new MaterialPanel(document, caddy, enterLevel, prompt)));
        Children.Add(Section.Create("UV Mapping", new UvPanel(document, caddy, runCommand, prompt), false));
        Children.Add(Section.Create("Ultimate Trim", new TrimPanel(document, caddy, runCommand, prompt), false));
        Children.Add(Section.Create("Modeling", new ModelingPanel(document, prompt), false));
        var transform = new StackPanel { Spacing = 4 };
        Children.Add(Section.Create("Transform", transform));
        foreach (var (kind, row) in _transformRows)
        {
            var captured = kind;
            row.Committed += v => _typeIn.Apply(captured, true, v);
            transform.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children = { new TextBlock { Text = captured == TransformKind.Move ? "Position" : captured == TransformKind.Rotate ? "Rotation (degrees)" : "Scale (percent)", Opacity = 0.7 }, row },
            });
        }
        Children.Add(_summary);
        Children.Add(Section.Create("Parameters", _rollout));
        Children.Add(_convert);

        _name.LostFocus += (_, _) => CommitName();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
                CommitName();
        };
        _convert.Click += (_, _) => _document.ConvertToPoly(_document.Selection.ToList());

        document.Changed += Refresh;
        document.SelectionChanged += Refresh;
        document.SubObjectChanged += Refresh;
        state.Changed += RefreshSubObjectPanel;
        Refresh();
    }

    private void BuildSubObjectPanel()
    {
        var levels = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (level, text) in new[] { (SubLevel.Vertex, "Vertex"), (SubLevel.Edge, "Edge"), (SubLevel.Border, "Border"), (SubLevel.Polygon, "Polygon"), (SubLevel.Element, "Element") })
        {
            var captured = level;
            var button = new ToggleButton { Content = text, MinWidth = 70, Margin = new Thickness(1) };
            button.Click += (_, _) => _enterLevel(_document.Level == captured ? SubLevel.Object : captured);
            _levelButtons.Add((level, button));
            levels.Children.Add(button);
        }
        _subPanel.Children.Add(levels);

        _ignoreBack.IsCheckedChanged += (_, _) =>
        {
            if (!_updating)
                _state.IgnoreBackfacing = _ignoreBack.IsChecked == true;
        };
        _subPanel.Children.Add(_ignoreBack);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var (text, command, action) in new (string, string, Action)[]
        {
            ("Grow", "grow", () => SubObjectActions.Grow(_document)),
            ("Shrink", "shrink", () => SubObjectActions.Shrink(_document)),
            ("Loop", "loop", () => SubObjectActions.Loop(_document)),
            ("Ring", "ring", () => SubObjectActions.Ring(_document)),
        })
        {
            var button = new Button { Content = text, MinWidth = 70, Margin = new Thickness(1) };
            button.Click += (_, _) => action();
            _subButtons.Add((command, button));
            actions.Children.Add(button);
        }
        _subPanel.Children.Add(actions);
        _subPanel.Children.Add(_subCount);
    }

    private void RefreshSubObjectPanel()
    {
        var level = _document.Level;
        _subPanel.IsVisible = level != SubLevel.Object || _document.Selection.Count == 1;
        bool wasUpdating = _updating;
        _updating = true;
        try
        {
            foreach (var (l, button) in _levelButtons)
                button.IsChecked = l == level;
            _ignoreBack.IsChecked = _state.IgnoreBackfacing;
        }
        finally
        {
            _updating = wasUpdating;
        }
        foreach (var (command, button) in _subButtons)
            button.IsEnabled = command is "loop" or "ring" ? level == SubLevel.Edge : level != SubLevel.Object;
        RebuildEditPanel(level);
        _subCount.Text = level == SubLevel.Object ? "Pick a level to edit vertices, edges or polygons." : Plural(level, _document.SubSelection.Count(level)) + " selected.";
    }

    /// <summary>The buttons of the editing operations that work at the current level (Edit Vertices, Edit Edges, ...).</summary>
    private void RebuildEditPanel(SubLevel level)
    {
        if (_editPanelLevel == level)
            return;
        _editPanelLevel = level;
        _editPanel.Children.Clear();
        if (level == SubLevel.Object)
        {
            _editPanel.IsVisible = false;
            return;
        }
        _editPanel.IsVisible = true;
        _editHeader.Text = $"Edit {level}";
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(string text, string command)
        {
            var button = new Button { Content = text, MinWidth = 70, Margin = new Thickness(1) };
            button.Click += (_, _) => _runCommand(command);
            buttons.Children.Add(button);
        }
        foreach (var op in EditOperations.For(level))
            Add(op.Name, EditOperations.CommandId(op.Id));
        Add("Cut", CommandIds.SubCut);
        Add("QuickSlice", CommandIds.SubQuickSlice);
        if (level is SubLevel.Vertex or SubLevel.Edge)
            Add("Target Weld", CommandIds.SubTargetWeld);
        if (level == SubLevel.Vertex)
            Add("Weld To...", CommandIds.SubWeldTarget);
        if (level is SubLevel.Polygon or SubLevel.Element)
            Add("Detach", CommandIds.SubDetach);
        _editPanel.Children.Add(buttons);
    }

    private static string Plural(SubLevel level, int n) => level switch
    {
        SubLevel.Vertex => n == 1 ? "1 vertex" : $"{n} vertices",
        SubLevel.Edge => n == 1 ? "1 edge" : $"{n} edges",
        SubLevel.Border => n == 1 ? "1 border edge" : $"{n} border edges",
        SubLevel.Polygon => n == 1 ? "1 polygon" : $"{n} polygons",
        _ => n == 1 ? "1 polygon of elements" : $"{n} polygons of elements",
    };

    private void CommitName()
    {
        if (_updating || _document.Selection.Count != 1)
            return;
        var id = _document.Selection.First();
        _document.Rename(id, _name.Text ?? string.Empty);
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var selected = _document.SelectedObjects;
            var one = selected.Count == 1 ? selected[0] : null;
            _name.IsEnabled = one != null;
            _name.Text = one?.Name ?? string.Empty;
            _convert.IsVisible = _document.Level == SubLevel.Object && selected.Any(o => o.Primitive != null);
            _summary.Text = selected.Count switch
            {
                0 => "Nothing selected.",
                1 => Describe(selected[0]),
                _ => $"{selected.Count} objects selected.",
            };
            ShowRollout(_document.Level == SubLevel.Object ? one : null);
            RefreshSubObjectPanel();
            foreach (var (kind, row) in _transformRows)
                row.Set(_typeIn.Current(kind, true), _typeIn.CanApply(kind, true));
        }
        finally
        {
            _updating = false;
        }
    }

    private static string Describe(SceneObject o)
    {
        var t = o.Mesh.Topology;
        return $"{(o.Primitive?.DisplayName ?? "Editable Poly")}: {o.Mesh.Positions.Count} vertices, {t.Edges.Count} edges, {o.Mesh.Faces.Count} polygons.";
    }

    private void ShowRollout(SceneObject? o)
    {
        if (o?.Primitive == null)
        {
            _rollout.Children.Clear();
            _editors.Clear();
            _rolloutObject = -1;
            _rolloutKind = null;
            _rollout.IsVisible = false;
            return;
        }
        _rollout.IsVisible = true;

        // Rebuild only for another object; for the same one just show the new values, so a field being typed in keeps its focus.
        if (_rolloutObject != o.Id || _rolloutKind != o.Primitive.Kind)
        {
            _rolloutObject = o.Id;
            _rolloutKind = o.Primitive.Kind;
            Build(o.Primitive);
        }
        foreach (var d in o.Primitive.Describe())
        {
            double value = o.Primitive.GetValue(d.Name);
            switch (_editors[d.Name])
            {
                case NumericUpDown n when n.Value != (decimal)value:
                    n.Value = (decimal)value;
                    break;
                case CheckBox c:
                    c.IsChecked = value >= 0.5;
                    break;
            }
        }
    }

    private void Build(PrimitiveParams primitive)
    {
        _rollout.Children.Clear();
        _editors.Clear();
        foreach (var d in primitive.Describe())
        {
            var name = d.Name;
            Control editor;
            if (d.Kind == ParamKind.Bool)
            {
                var check = new CheckBox { Content = Humanize(name) };
                check.IsCheckedChanged += (_, _) => Apply(name, check.IsChecked == true ? 1 : 0);
                _rollout.Children.Add(check);
                _editors[name] = check;
                continue;
            }
            var box = new NumericUpDown
            {
                Minimum = (decimal)d.Min,
                Maximum = (decimal)d.Max,
                Increment = (decimal)d.Step,
                FormatString = d.Kind == ParamKind.Int ? "0" : "0.###",
                MinWidth = 120,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            box.ValueChanged += (_, e) =>
            {
                if (e.NewValue != null)
                    Apply(name, (double)e.NewValue.Value);
            };
            editor = box;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var label = new TextBlock { Text = Humanize(name), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(editor, 1);
            row.Children.Add(label);
            row.Children.Add(editor);
            _rollout.Children.Add(row);
            _editors[name] = editor;
        }
    }

    private void Apply(string name, double value)
    {
        if (_updating || _document.Selection.Count != 1)
            return;
        var o = _document.Find(_document.Selection.First());
        if (o?.Primitive == null)
            return;
        _document.SetPrimitive(o.Id, o.Primitive.WithValue(name, value));
    }

    /// <summary>"HeightSegs" becomes "Height Segs".</summary>
    private static string Humanize(string name) => System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
}
