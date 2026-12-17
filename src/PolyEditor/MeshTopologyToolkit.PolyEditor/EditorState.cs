using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Camera;

namespace MeshTopologyToolkit.PolyEditor;

internal enum ToolMode { Select, Move, Rotate, Scale }

/// <summary>What the viewport camera turns around.</summary>
internal enum OrbitMode { Viewport, Selected, SubObject }

/// <summary>The viewport navigation button that is active: left drags navigate until right click or Esc.</summary>
internal enum NavTool { None, Zoom, FieldOfView, Pan, Orbit }

internal enum PivotMode { Pivot, SelectionCenter, TransformCenter }

/// <summary>The tool settings the toolbar and menus show and the commands change. Knows nothing about the UI controls.</summary>
internal sealed class EditorState
{
    private ToolMode _tool = ToolMode.Select;
    private RefCoordSystem _refCoordSystem = RefCoordSystem.View;
    private PivotMode _pivot = PivotMode.Pivot;
    private bool _snap3D;
    private bool _snapAngle;
    private bool _snapPercent;
    private bool _showGrid = true;
    private CoordinateConvention _convention = CoordinateConvention.Unity;
    private CameraNavigation _navigation = CameraNavigation.Max;
    private string? _createKind;
    private bool _ignoreBackfacing = true;

    /// <summary>Raised after any setting changed.</summary>
    public event Action? Changed;

    public ToolMode Tool
    {
        get => _tool;
        set
        {
            // Picking a transform tool puts the navigation button down.
            if (_navTool != NavTool.None)
                _navTool = NavTool.None;
            Set(ref _tool, value);
        }
    }

    public RefCoordSystem RefCoordSystem { get => _refCoordSystem; set => Set(ref _refCoordSystem, value); }

    public PivotMode Pivot { get => _pivot; set => Set(ref _pivot, value); }

    public bool Snap3D { get => _snap3D; set => Set(ref _snap3D, value); }

    public bool SnapAngle { get => _snapAngle; set => Set(ref _snapAngle, value); }

    public bool SnapPercent { get => _snapPercent; set => Set(ref _snapPercent, value); }

    public bool ShowGrid { get => _showGrid; set => Set(ref _showGrid, value); }

    /// <summary>How positions and angles are shown and typed; the geometry itself is always canonical.</summary>
    public CoordinateConvention Convention { get => _convention; set => Set(ref _convention, value); }

    private NavTool _navTool;

    /// <summary>The navigation button in use (Max's Zoom, Field of View, Pan, Orbit at the bottom right).</summary>
    public NavTool NavTool { get => _navTool; set => Set(ref _navTool, value); }

    private bool _showBackgrounds = true;

    /// <summary>Draw the reference pictures behind the viewports (they are kept when off).</summary>
    public bool ShowBackgrounds { get => _showBackgrounds; set => Set(ref _showBackgrounds, value); }

    private OrbitMode _orbitMode;

    /// <summary>Orbit around the center of the view, of the selected objects, or of the selected sub-objects.</summary>
    public OrbitMode OrbitMode { get => _orbitMode; set => Set(ref _orbitMode, value); }

    private bool _showBones = true;

    /// <summary>Draw the bones of the rig over the scene.</summary>
    public bool ShowBones { get => _showBones; set => Set(ref _showBones, value); }

    private bool _editBones;

    /// <summary>Clicks select bones and Move drags them, instead of working on objects.</summary>
    public bool EditBones { get => _editBones; set => Set(ref _editBones, value); }

    private bool _poseMode;

    /// <summary>Rotate turns the selected bone and the skinned meshes follow the pose.</summary>
    public bool PoseMode { get => _poseMode; set => Set(ref _poseMode, value); }

    private int _selectedBone = -1;

    /// <summary>The ID of the selected bone, or -1.</summary>
    public int SelectedBone { get => _selectedBone; set => Set(ref _selectedBone, value); }

    private bool _paintWeights;

    /// <summary>Dragging in the viewport paints the weights of the selected bone on the selected skinned objects.</summary>
    public bool PaintWeights { get => _paintWeights; set => Set(ref _paintWeights, value); }

    private WeightPaintMode _brushMode = WeightPaintMode.Add;

    public WeightPaintMode BrushMode { get => _brushMode; set => Set(ref _brushMode, value); }

    private float _brushRadius = 40f;

    /// <summary>The brush radius in pixels.</summary>
    public float BrushRadius { get => _brushRadius; set => Set(ref _brushRadius, Math.Clamp(value, 5f, 400f)); }

    private float _brushStrength = 0.25f;

    /// <summary>How much one brush event changes a weight at the center of the brush (0..1).</summary>
    public float BrushStrength { get => _brushStrength; set => Set(ref _brushStrength, Math.Clamp(value, 0.01f, 1f)); }

    private bool _viewWeights;

    /// <summary>Color the skinned meshes by the weights of the selected bone.</summary>
    public bool ViewWeights { get => _viewWeights; set => Set(ref _viewWeights, value); }

    private bool _affectPivotOnly;

    /// <summary>Move and Rotate change the pivot of the selected objects and leave their geometry where it is.</summary>
    public bool AffectPivotOnly { get => _affectPivotOnly; set => Set(ref _affectPivotOnly, value); }

    private float? _displayUnitScale;

    /// <summary>Display units per meter chosen in the preferences (null = the unit of the convention).</summary>
    public float? DisplayUnitScale { get => _displayUnitScale; set => Set(ref _displayUnitScale, value); }

    /// <summary>The convention with the preferred display unit; for showing and typing values only.</summary>
    public CoordinateConvention DisplayConvention => _displayUnitScale is { } unit ? _convention.WithUnitScale(unit) : _convention;

    public CameraNavigation Navigation { get => _navigation; set => Set(ref _navigation, value); }

    /// <summary>The kind of primitive a click in the viewport creates ("box"...), or null when not creating.</summary>
    public string? CreateKind { get => _createKind; set => Set(ref _createKind, value); }

    /// <summary>When on, vertices, edges and polygons facing away from the camera are not picked at sub-object levels.</summary>
    public bool IgnoreBackfacing { get => _ignoreBackfacing; set => Set(ref _ignoreBackfacing, value); }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        Changed?.Invoke();
    }
}
