using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.EditablePoly.Input;

namespace MeshTopologyToolkit.PolyEditor.CommandPanel;

/// <summary>The Hierarchy tab: pivot editing (Affect Pivot Only, center, bottom, align to world, reset transform) and Align.</summary>
internal sealed class HierarchyPanel : StackPanel
{
    private readonly EditorState _state;
    private readonly ToggleButton _affect = new() { Content = "Affect Pivot Only" };

    public HierarchyPanel(EditorState state, Action<string> runCommand)
    {
        _state = state;
        Margin = new Thickness(8);
        Spacing = 6;
        Children.Add(new TextBlock { Text = "Pivot", FontWeight = FontWeight.SemiBold });
        _affect.Click += (_, _) => _state.AffectPivotOnly = !_state.AffectPivotOnly;
        ToolTip.SetTip(_affect, "While on, Move and Rotate change the pivot of the selected objects and leave the geometry where it is.");
        Children.Add(_affect);
        var buttons = new WrapPanel();
        void Add(string label, string command, string tip)
        {
            var b = new Button { Content = label, Margin = new Thickness(0, 0, 4, 4) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => runCommand(command);
            buttons.Children.Add(b);
        }
        Add("Center to Object", CommandIds.PivotCenter, "Moves the pivot to the center of the object's bounds.");
        Add("Bottom Center", CommandIds.PivotBottom, "Moves the pivot to the middle of the lowest face of the bounds.");
        Add("Align to World", CommandIds.PivotAlignWorld, "Turns the pivot to the world axes.");
        Add("Reset XForm", CommandIds.PivotResetXForm, "Bakes rotation and scale into the mesh; the object keeps its position.");
        Children.Add(buttons);
        Children.Add(new TextBlock { Text = "Align", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        var align = new Button { Content = "Align... (Alt+A)" };
        ToolTip.SetTip(align, "Select one object, press this, then click the target object.");
        align.Click += (_, _) => runCommand(CommandIds.ToolAlign);
        Children.Add(align);
        state.Changed += Refresh;
        Refresh();
    }

    private void Refresh() => _affect.IsChecked = _state.AffectPivotOnly;
}
