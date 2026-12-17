using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.PolyEditor.Tools;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>The F12 window: absolute and offset values for position, rotation and scale of the selection, in the display convention.</summary>
internal sealed class TransformTypeInWindow : Window
{
    private readonly PolyDocument _document;
    private readonly TypeInController _controller;
    private readonly (TransformKind Kind, VectorRow Absolute, VectorRow Offset)[] _rows;

    public TransformTypeInWindow(PolyDocument document, TypeInController controller)
    {
        _document = document;
        _controller = controller;
        Title = "Transform Type-In";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        var rows = new List<(TransformKind, VectorRow, VectorRow)>();
        foreach (var (kind, title, unit) in new[] { (TransformKind.Move, "Position", ""), (TransformKind.Rotate, "Rotation (degrees)", ""), (TransformKind.Scale, "Scale (percent)", "") })
        {
            var absolute = new VectorRow(80);
            var offset = new VectorRow(80);
            var captured = kind;
            absolute.Committed += v => _controller.Apply(captured, true, v);
            offset.Committed += v =>
            {
                _controller.Apply(captured, false, v);
                Refresh();
            };
            rows.Add((kind, absolute, offset));
            panel.Children.Add(new TextBlock { Text = title + unit, FontWeight = Avalonia.Media.FontWeight.SemiBold });
            panel.Children.Add(Labeled("Absolute", absolute));
            panel.Children.Add(Labeled("Offset", offset));
        }
        _rows = rows.ToArray();
        Content = panel;

        void Handler() => Refresh();
        document.Changed += Handler;
        document.SelectionChanged += Handler;
        Closed += (_, _) =>
        {
            document.Changed -= Handler;
            document.SelectionChanged -= Handler;
        };
        Refresh();
    }

    private static Control Labeled(string label, Control row)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("70,*") };
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(row, 1);
        grid.Children.Add(row);
        return grid;
    }

    public void Refresh()
    {
        foreach (var (kind, absolute, offset) in _rows)
        {
            absolute.Set(_controller.Current(kind, true), _controller.CanApply(kind, true));
            offset.Set(_controller.Current(kind, false), _controller.CanApply(kind, false));
        }
    }
}
