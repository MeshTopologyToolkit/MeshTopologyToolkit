namespace MeshTopologyToolkit.EditablePoly.Input;

/// <summary>Identifiers of the editor commands that can have a hotkey.</summary>
public static class CommandIds
{
    public const string ToolSelect = "tool.select";
    public const string ToolMove = "tool.move";
    public const string ToolRotate = "tool.rotate";
    public const string ToolScale = "tool.scale";

    public const string ViewTop = "view.top";
    public const string ViewBottom = "view.bottom";
    public const string ViewFront = "view.front";
    public const string ViewBack = "view.back";
    public const string ViewLeft = "view.left";
    public const string ViewRight = "view.right";
    public const string ViewUser = "view.user";
    public const string ViewPerspective = "view.perspective";
    public const string ViewZoomExtents = "view.zoomExtents";
    public const string ViewWireframe = "view.wireframe";
    public const string ViewEdgedFaces = "view.edgedFaces";
    public const string ViewGrid = "view.grid";

    public const string SnapToggle3D = "snap.3d";
    public const string SnapToggleAngle = "snap.angle";
    public const string SnapTogglePercent = "snap.percent";

    public const string EditUndo = "edit.undo";
    public const string EditRedo = "edit.redo";

    public const string EditDelete = "edit.delete";
    public const string EditSelectAll = "edit.selectAll";
    public const string EditSelectNone = "edit.selectNone";
    /// <summary>Leaves the current mode (creating objects) and clears nothing else.</summary>
    public const string EditCancel = "edit.cancel";

    public const string EditClone = "edit.clone";
    public const string EditSelectInvert = "edit.selectInvert";
    public const string EditTypeIn = "edit.typeIn";
    public const string EditResetPosition = "edit.resetPosition";
    public const string EditResetRotation = "edit.resetRotation";
    public const string EditResetScale = "edit.resetScale";

    public const string SubObject = "sub.level.object";
    public const string SubVertex = "sub.level.vertex";
    public const string SubEdge = "sub.level.edge";
    public const string SubBorder = "sub.level.border";
    public const string SubPolygon = "sub.level.polygon";
    public const string SubElement = "sub.level.element";
    public const string SubConvertVertex = "sub.convert.vertex";
    public const string SubConvertEdge = "sub.convert.edge";
    public const string SubConvertBorder = "sub.convert.border";
    public const string SubConvertPolygon = "sub.convert.polygon";
    public const string SubConvertElement = "sub.convert.element";
    public const string SubGrow = "sub.grow";
    public const string SubShrink = "sub.shrink";
    public const string SubLoop = "sub.loop";
    public const string SubRing = "sub.ring";
    public const string SubIgnoreBackfacing = "sub.ignoreBackfacing";
    public const string SubWeldTarget = "sub.weldTarget";
    public const string SubCut = "sub.cut";
    public const string ViewChecker = "view.checker";
    public const string ViewMaximize = "view.maximize";
    public const string ViewExplorer = "view.explorer";
    public const string ViewBackground = "view.background";
    public const string ViewShowBackgrounds = "view.showBackgrounds";
    public const string RigAutoRig = "rig.autoRig";
    public const string RigSkin = "rig.skin";
    public const string RigShowBones = "rig.showBones";
    public const string RigEditBones = "rig.editBones";
    public const string RigPoseMode = "rig.poseMode";
    public const string OrbitViewport = "view.orbit.viewport";
    public const string OrbitSelected = "view.orbit.selected";
    public const string OrbitSubObject = "view.orbit.subobject";
    public const string BooleanUnion = "model.union";
    public const string BooleanSubtract = "model.subtract";
    public const string BooleanIntersect = "model.intersect";
    public const string EditPreferences = "edit.preferences";
    public const string FileExportAgain = "file.exportAgain";
    public const string HelpAxisTest = "help.axisTest";
    public const string PivotCenter = "pivot.center";
    public const string PivotBottom = "pivot.bottom";
    public const string PivotAlignWorld = "pivot.alignWorld";
    public const string PivotResetXForm = "pivot.resetXForm";
    public const string PivotAffectOnly = "pivot.affectOnly";
    public const string ToolAlign = "tool.align";
    public const string EditUvEditor = "edit.uvEditor";
    public const string TrimAuto = "trim.auto";
    public const string TrimRefit = "trim.refit";
    public const string TrimCutBevels = "trim.cutBevels";
    public const string TrimClear = "trim.clear";
    public const string TrimLoadSheet = "trim.loadSheet";
    public const string TrimDefaultSheet = "trim.defaultSheet";
    public const string SubQuickSlice = "sub.quickSlice";
    public const string SubTargetWeld = "sub.targetWeld";
    public const string SubDetach = "sub.detach";
    public const string EditAttach = "edit.attach";

    public const string FileNew = "file.new";
    public const string FileOpen = "file.open";
    public const string FileSave = "file.save";
    public const string FileSaveAs = "file.saveAs";
    public const string FileImport = "file.import";
    public const string FileExport = "file.export";
}
