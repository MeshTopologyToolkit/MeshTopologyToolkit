using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>The small floating panel of an open <see cref="OperationCaddy"/>: its numbers, OK, "+" (apply and continue) and Cancel.</summary>
internal sealed class OperationCaddyPanel : Border
{
    private readonly OperationCaddy _caddy;
    private readonly StackPanel _fields = new() { Spacing = 4 };
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _message = new() { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap, MaxWidth = 220 };
    private bool _building;
    private readonly EditorState _state;
    private VectorRow? _slicePosition;
    private VectorRow? _sliceNormal;
    private ComboBox? _sliceSpace;

    public OperationCaddyPanel(OperationCaddy caddy, EditorState state)
    {
        _caddy = caddy;
        _state = state;
        Background = new SolidColorBrush(Color.FromArgb(235, 40, 40, 44));
        BorderBrush = new SolidColorBrush(Color.FromRgb(90, 90, 100));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(8);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(8);
        IsVisible = false;

        var ok = new Button { Content = "OK", MinWidth = 52 };
        var plus = new Button { Content = "+", MinWidth = 36 };
        var cancel = new Button { Content = "Cancel", MinWidth = 60 };
        ok.Click += (_, _) => Finish(caddy.Ok);
        plus.Click += (_, _) => Finish(caddy.Apply);
        cancel.Click += (_, _) => Finish(caddy.Cancel);
        ToolTip.SetTip(plus, "Apply and continue with the result");
        Child = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                _title,
                _fields,
                _message,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { ok, plus, cancel } },
            },
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                Finish(caddy.Ok);
            else if (e.Key == Key.Escape)
                Finish(caddy.Cancel);
            else
                return;
            e.Handled = true;
        };
        caddy.StateChanged += Rebuild;
        caddy.PreviewChanged += () =>
        {
            _message.Text = caddy.PreviewMessage ?? string.Empty;
            ShowSliceValues();
        };
    }

    private void Finish(Action action)
    {
        action();
        // Hand the keyboard back to the window so the hotkeys work again.
        TopLevel.GetTopLevel(this)?.Focus();
    }

    private void Rebuild()
    {
        IsVisible = _caddy.IsOpen;
        _fields.Children.Clear();
        _message.Text = string.Empty;
        if (_caddy.Operation is not { } operation)
            return;
        _building = true;
        try
        {
            _title.Text = operation.Name;
            if (operation.Id == "slice")
            {
                BuildSliceEditor();
                return;
            }
            foreach (var p in operation.Parameters)
            {
                var id = p.Id;
                var editor = BuildEditor(p, id);
                _fields.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { new TextBlock { Text = p.Name, Width = 80, VerticalAlignment = VerticalAlignment.Center }, editor },
                });
            }
        }
        finally
        {
            _building = false;
        }
    }

    // ---- slice plane: typed position and normal in the display convention ----

    private void BuildSliceEditor()
    {
        _sliceSpace = new ComboBox { ItemsSource = new[] { "World", "Local" }, SelectedIndex = (int)_caddy.Values.GetValueOrDefault("space"), MinWidth = 120 };
        _sliceSpace.SelectionChanged += (_, _) =>
        {
            if (!_building && _sliceSpace.SelectedIndex >= 0)
                ChangeSliceSpace(_sliceSpace.SelectedIndex);
        };
        _slicePosition = new VectorRow(78);
        _sliceNormal = new VectorRow(78);
        _slicePosition.Committed += v => SetSlice(position: v);
        _sliceNormal.Committed += v => SetSlice(normal: v);
        var flip = new Button { Content = "Flip" };
        flip.Click += (_, _) =>
        {
            var n = ReadNormal();
            _caddy.SetValues(new Dictionary<string, float> { ["nx"] = -n.X, ["ny"] = -n.Y, ["nz"] = -n.Z });
        };
        var align = new Button { Content = "Align to polygon" };
        align.Click += (_, _) => AlignToPolygon();
        ToolTip.SetTip(align, "Put the plane through the first selected polygon, along its normal");
        var reset = new Button { Content = "Reset" };
        reset.Click += (_, _) =>
        {
            if (_caddy.Operation?.Seed is { } seed && _caddy.Source is { } source)
                _caddy.SetValues(seed(source.Mesh, source.Level, source.Selection, source.ObjectToWorld));
        };
        _fields.Children.Add(Row("Space", _sliceSpace));
        _fields.Children.Add(new TextBlock { Text = "Position", Opacity = 0.7 });
        _fields.Children.Add(_slicePosition);
        _fields.Children.Add(new TextBlock { Text = "Normal", Opacity = 0.7 });
        _fields.Children.Add(_sliceNormal);
        _fields.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { flip, align, reset } });
        _fields.Children.Add(new TextBlock { Text = "Drag the gizmo in the viewport (Move / Rotate tools) or type values.", Opacity = 0.6, TextWrapping = TextWrapping.Wrap, MaxWidth = 280 });
        ShowSliceValues();
    }

    private static Control Row(string label, Control editor) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children = { new TextBlock { Text = label, Width = 80, VerticalAlignment = VerticalAlignment.Center }, editor },
    };

    private System.Numerics.Vector3 ReadPosition() => new(_caddy.Values.GetValueOrDefault("px"), _caddy.Values.GetValueOrDefault("py"), _caddy.Values.GetValueOrDefault("pz"));

    private System.Numerics.Vector3 ReadNormal() => new(_caddy.Values.GetValueOrDefault("nx"), _caddy.Values.GetValueOrDefault("ny", 1f), _caddy.Values.GetValueOrDefault("nz"));

    private void ShowSliceValues()
    {
        if (_slicePosition == null || _sliceNormal == null || _caddy.Operation?.Id != "slice")
            return;
        var convention = _state.DisplayConvention;
        var names = new[] { "X", "Y", "Z" };
        _slicePosition.SetLabels(names[0], names[1], names[2]);
        _sliceNormal.SetLabels(names[0], names[1], names[2]);
        _slicePosition.Set(convention.ToDisplayPosition(ReadPosition()), true);
        _sliceNormal.Set(convention.ToDisplayDirection(ReadNormal()), true);
        if (_sliceSpace != null)
        {
            _building = true;
            _sliceSpace.SelectedIndex = (int)_caddy.Values.GetValueOrDefault("space");
            _building = false;
        }
    }

    private void SetSlice(System.Numerics.Vector3? position = null, System.Numerics.Vector3? normal = null)
    {
        var convention = _state.DisplayConvention;
        var p = position is { } dp ? convention.FromDisplayPosition(dp) : ReadPosition();
        var n = normal is { } dn ? convention.FromDisplayDirection(dn) : ReadNormal();
        _caddy.SetValues(new Dictionary<string, float> { ["px"] = p.X, ["py"] = p.Y, ["pz"] = p.Z, ["nx"] = n.X, ["ny"] = n.Y, ["nz"] = n.Z });
    }

    /// <summary>Switches between world and local space and converts the plane so it stays where it is.</summary>
    private void ChangeSliceSpace(int space)
    {
        if (_caddy.Source is not { } source || (int)_caddy.Values.GetValueOrDefault("space") == space)
            return;
        var point = ReadPosition();
        var normal = ReadNormal();
        if (space == 1)
        {
            if (!System.Numerics.Matrix4x4.Invert(source.ObjectToWorld, out var inverse))
                return;
            point = System.Numerics.Vector3.Transform(point, inverse);
            normal = System.Numerics.Vector3.TransformNormal(normal, System.Numerics.Matrix4x4.Transpose(source.ObjectToWorld));
        }
        else
        {
            point = System.Numerics.Vector3.Transform(point, source.ObjectToWorld);
            if (System.Numerics.Matrix4x4.Invert(source.ObjectToWorld, out var inverse))
                normal = System.Numerics.Vector3.TransformNormal(normal, System.Numerics.Matrix4x4.Transpose(inverse));
        }
        if (normal.Length() > 1e-6f)
            normal = System.Numerics.Vector3.Normalize(normal);
        _caddy.SetValues(new Dictionary<string, float>
        {
            ["space"] = space, ["px"] = point.X, ["py"] = point.Y, ["pz"] = point.Z, ["nx"] = normal.X, ["ny"] = normal.Y, ["nz"] = normal.Z,
        });
    }

    private void AlignToPolygon()
    {
        if (_caddy.Source is not { } source || source.Selection.Faces.Count == 0)
        {
            _message.Text = "Select a polygon first.";
            return;
        }
        int face = source.Selection.Faces.Min();
        var mesh = source.Mesh;
        var center = mesh.Faces[face].Vertices.Aggregate(System.Numerics.Vector3.Zero, (s, v) => s + mesh.Positions[v]) / mesh.Faces[face].Count;
        var normal = mesh.Topology.FaceNormalVector(face);
        if (_caddy.Values.GetValueOrDefault("space") < 0.5f)
        {
            center = System.Numerics.Vector3.Transform(center, source.ObjectToWorld);
            if (System.Numerics.Matrix4x4.Invert(source.ObjectToWorld, out var inverse))
                normal = System.Numerics.Vector3.TransformNormal(normal, System.Numerics.Matrix4x4.Transpose(inverse));
        }
        if (normal.Length() > 1e-6f)
            normal = System.Numerics.Vector3.Normalize(normal);
        _caddy.SetValues(new Dictionary<string, float> { ["px"] = center.X, ["py"] = center.Y, ["pz"] = center.Z, ["nx"] = normal.X, ["ny"] = normal.Y, ["nz"] = normal.Z });
    }

    private Control BuildEditor(MeshTopologyToolkit.EditablePoly.OpParam p, string id)
    {
        float current = _caddy.Values.TryGetValue(id, out var v) ? v : p.Default;
        switch (p.Kind)
        {
            case MeshTopologyToolkit.EditablePoly.OpParamKind.Bool:
            {
                var box = new CheckBox { IsChecked = current > 0.5f };
                box.IsCheckedChanged += (_, _) =>
                {
                    if (!_building)
                        _caddy.SetValue(id, box.IsChecked == true ? 1f : 0f);
                };
                return box;
            }
            case MeshTopologyToolkit.EditablePoly.OpParamKind.Choice:
            {
                var combo = new ComboBox { ItemsSource = p.Choices, SelectedIndex = (int)current, MinWidth = 120 };
                combo.SelectionChanged += (_, _) =>
                {
                    if (!_building && combo.SelectedIndex >= 0)
                        _caddy.SetValue(id, combo.SelectedIndex);
                };
                return combo;
            }
            default:
            {
                var spinner = new NumericUpDown
                {
                    Minimum = (decimal)Math.Max(p.Min, -1e6f),
                    Maximum = (decimal)Math.Min(p.Max, 1e6f),
                    Increment = (decimal)p.Step,
                    Value = (decimal)current,
                    FormatString = p.Kind == MeshTopologyToolkit.EditablePoly.OpParamKind.Int ? "0" : "0.###",
                    MinWidth = 120,
                };
                spinner.ValueChanged += (_, e) =>
                {
                    if (!_building && e.NewValue is { } value)
                        _caddy.SetValue(id, (float)value);
                };
                return spinner;
            }
        }
    }
}
