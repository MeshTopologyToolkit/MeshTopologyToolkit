using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>Whole-selection actions at a sub-object level, shared by commands and the Modify panel.</summary>
internal static class SubObjectActions
{
    private static void Change(PolyDocument document, Func<SubLevel, SubSelection, PolyMesh, SubSelection> change)
    {
        if (document.EditObject is { } o)
            document.SetSubSelection(change(document.Level, document.SubSelection, o.Mesh));
    }

    public static void Grow(PolyDocument document) => Change(document, SubSelectionOps.Grow);

    public static void Shrink(PolyDocument document) => Change(document, SubSelectionOps.Shrink);

    public static void SelectAll(PolyDocument document) => Change(document, SubSelectionOps.SelectAll);

    public static void Invert(PolyDocument document) => Change(document, SubSelectionOps.Invert);

    public static void SelectNone(PolyDocument document) => Change(document, (level, sel, _) => SubSelectionOps.Clear(level, sel));

    public static void Loop(PolyDocument document) => Change(document, (_, sel, mesh) => SubSelectionOps.Loop(sel, mesh));

    public static void Ring(PolyDocument document) => Change(document, (_, sel, mesh) => SubSelectionOps.Ring(sel, mesh));

    /// <summary>Goes to another level and carries the selection over (Ctrl + the level key).</summary>
    public static void ConvertTo(PolyDocument document, SubLevel to)
    {
        var from = document.Level;
        if (from == SubLevel.Object || document.EditObject is not { } o)
            return;
        var converted = SubSelectionOps.Convert(from, to, document.SubSelection, o.Mesh);
        if (document.EnterSubObject(to, out _))
            document.SetSubSelection(converted);
    }
}
