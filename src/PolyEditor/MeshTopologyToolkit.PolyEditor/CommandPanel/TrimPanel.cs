using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.EditablePoly.Input;
using MeshTopologyToolkit.PolyEditor.Tools;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The Ultimate Trim rollout of the Modify tab: the sheet, its rows and the per-polygon trim settings.</summary>
internal sealed class TrimPanel : StackPanel
{
    private readonly PolyDocument _document;
    private readonly OperationCaddy _caddy;
    private readonly Action<string> _prompt;
    private readonly ListBox _rows = new() { MinHeight = 40, MaxHeight = 170 };
    private readonly TextBlock _sheetInfo = new() { Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _info = new() { Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
    private readonly NumericUpDown _scale = new() { Value = 1, Minimum = 0.01m, Maximum = 100, Increment = 0.25m, FormatString = "0.###", Width = 90 };
    private readonly NumericUpDown _offset = new() { Value = 0, Minimum = -100, Maximum = 100, Increment = 0.05m, FormatString = "0.###", Width = 90 };
    private bool _updating;

    public TrimPanel(PolyDocument document, OperationCaddy caddy, Action<string> runCommand, Action<string> prompt)
    {
        _document = document;
        _caddy = caddy;
        _prompt = prompt;
        Spacing = 4;

        Children.Add(Buttons(Button("Load Sheet...", () => runCommand(CommandIds.TrimLoadSheet)), Button("Default Sheet", () => runCommand(CommandIds.TrimDefaultSheet))));
        Children.Add(_sheetInfo);
        Children.Add(_rows);
        _rows.SelectionChanged += (_, _) =>
        {
            if (_updating || _rows.SelectedIndex < 0)
                return;
            int row = _rows.SelectedIndex;
            Run("Assign Trim", (m, faces, sheet, s) =>
                (faces ?? Enumerable.Range(0, m.Faces.Count)).Any(f => m.Faces[f].Trim != null)
                    ? TrimOps.Modify(m, faces, t => t with { Trim = row }, sheet, s)
                    : TrimOps.Assign(m, faces, new TrimAssignment(0, row), sheet, s));
        };

        Children.Add(Buttons(Button("Auto Trim", () => runCommand(CommandIds.TrimAuto)), Button("Refit", () => runCommand(CommandIds.TrimRefit)), Button("Clear", () => runCommand(CommandIds.TrimClear))));
        Children.Add(Buttons(
            Button("Rotate -90", () => Modify("Rotate Trim", t => t with { Rotation = (t.Rotation + 3) % 4 })),
            Button("Rotate +90", () => Modify("Rotate Trim", t => t with { Rotation = (t.Rotation + 1) % 4 }))));
        Children.Add(Buttons(
            Button("Flip U", () => Modify("Flip Trim", t => t with { FlipU = !t.FlipU })),
            Button("Flip V", () => Modify("Flip Trim", t => t with { FlipV = !t.FlipV }))));
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new TextBlock { Text = "Scale", Width = 54, VerticalAlignment = VerticalAlignment.Center }, _scale } });
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { new TextBlock { Text = "Offset U", Width = 54, VerticalAlignment = VerticalAlignment.Center }, _offset } });
        Children.Add(Buttons(
            Button("Set Scale/Offset", () => Modify("Trim Scale", t => t with { Scale = (float)(_scale.Value ?? 1), OffsetU = (float)(_offset.Value ?? 0) })),
            Button("Cut at Bevels", () => runCommand(CommandIds.TrimCutBevels))));
        Children.Add(_info);

        document.Changed += Refresh;
        document.SubObjectChanged += Refresh;
        document.SelectionChanged += Refresh;
        Refresh();
    }

    private static Button Button(string label, Action click)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 0, 4, 4) };
        b.Click += (_, _) => click();
        return b;
    }

    private static Control Buttons(params Control[] buttons)
    {
        var panel = new WrapPanel();
        foreach (var b in buttons)
            panel.Children.Add(b);
        return panel;
    }

    private void Run(string name, Func<PolyMesh, IEnumerable<int>?, TrimSheet, SubSelection, OpResult> operation) =>
        _prompt(TrimActions.Run(_document, _caddy, name, operation) ?? name + " done.");

    private void Modify(string name, Func<TrimAssignment, TrimAssignment> change) =>
        Run(name, (m, faces, sheet, s) => TrimOps.Modify(m, faces, change, sheet, s));

    private void Refresh()
    {
        _updating = true;
        var sheet = _document.TrimSheet;
        if (sheet == null)
        {
            _sheetInfo.Text = "No trim sheet. Load one or use the default; Auto Trim also adds the default.";
            _rows.ItemsSource = null;
        }
        else
        {
            var args = sheet.ToArguments();
            _sheetInfo.Text = $"{sheet.Width} px wide, {sheet.WidthInUnits:0.##} m, {sheet.TrimHeights.Count} rows" + (string.IsNullOrEmpty(sheet.Albedo) ? ", no texture" : "");
            _rows.ItemsSource = sheet.TrimHeights.Select((h, i) => $"Row {i + 1}: {h} px  ({args.TrimRecepies[i].SizeInUnits.Y:0.###} m)").ToList();
        }
        _info.Text = Describe();
        _updating = false;
    }

    /// <summary>A line about the trim settings of the selected polygons.</summary>
    private string Describe()
    {
        var targets = _document.EditObject is { } edited && _document.Level is SubLevel.Polygon or SubLevel.Element ? (Mesh: edited.Mesh, Faces: (IEnumerable<int>)_document.SubSelection.Faces)
            : _document.Level == SubLevel.Object && _document.SelectedObjects.Count == 1 ? (Mesh: _document.SelectedObjects[0].Mesh, Faces: Enumerable.Range(0, _document.SelectedObjects[0].Mesh.Faces.Count))
            : default;
        if (targets.Mesh == null)
            return "";
        var charts = TrimCharts.Charts(targets.Mesh, targets.Faces);
        if (charts.Count == 0)
            return "Not trim mapped.";
        var rows = charts.Select(c => targets.Mesh.Faces[c.Faces[0]].Trim!.Value.Trim).Distinct().ToList();
        var rowText = rows.Count == 1 ? (rows[0] < 0 ? "auto row" : $"row {rows[0] + 1}") : "several rows";
        bool cut = charts.Any(c => targets.Mesh.Faces[c.Faces[0]].Trim!.Value.CutBevels);
        return $"{charts.Count} chart{(charts.Count == 1 ? "" : "s")}, {rowText}{(cut ? ", cut at bevels" : "")}";
    }
}
