using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using MeshTopologyToolkit.Operators;
using MeshTopologyToolkit.Viewer.Playback;
using MeshTopologyToolkit.Viewer.Camera;
using MeshTopologyToolkit.Viewer.Lighting;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Viewer.Controls;

/// <summary>
/// OpenGL viewport that shows a <see cref="FileContainer"/>: textured, lit, skinned and animated, with a fly/orbit camera.
/// Mouse and keyboard are handled by the control itself: RMB + W/A/S/D/Q/E fly, Shift = 10x slower, MMB pan, Alt+LMB orbit,
/// wheel dolly (speed while flying), F frames the model.
/// </summary>
public class SceneViewerControl : OpenGlControlBase, ICustomHitTest
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly ViewportInput _input = new();
    private double _lastTime;
    private Avalonia.Point _lastPointer;
    private bool _hasLastPointer;

    private Avalonia.Point _pressPosition;
    private bool _pressCandidate;
    private float _lastAspect = 1f;
    private IReadOnlyList<OverlayLine>? _overlay;

    private GlContext? _glContext;
    private SceneRenderer? _renderer;
    private bool _sceneDirty;
    private Node? _sceneRoot;
    private AnimationPlayer? _player;

    public SceneViewerControl()
    {
        Focusable = true;
        // The GL surface must not take input outside its layout bounds (it did over the status bar of a host window).
        ClipToBounds = true;
        // Release held keys and buttons when focus is lost, otherwise the camera keeps flying.
        LostFocus += (_, _) =>
        {
            _input.Clear();
            CancelPointerState();
        };
        Camera.ViewChanged += () =>
        {
            CameraViewChanged?.Invoke();
            RequestNextFrameRendering();
        };
    }

    /// <summary>The viewport camera. Adjust it directly (e.g. <see cref="SceneViewCamera.FrameBounds(BoundingBox3, float)"/>) or let a new <see cref="Content"/> frame itself.</summary>
    public SceneViewCamera Camera { get; } = new();

    /// <summary>The single light and ambient term.</summary>
    public SceneLighting Lighting { get; } = new();

    public Vector4 ClearColor { get; set; } = new Vector4(0.12f, 0.14f, 0.18f, 1f);

    /// <summary>Draw skin joints as lines on top of the scene.</summary>
    public bool ShowBones { get; set; }

    /// <summary>Draw the X/Y/Z orientation gizmo in the top-right corner.</summary>
    public bool ShowAxes { get; set; } = true;

    private BackdropLayer? _backdrop;

    /// <summary>A reference picture drawn behind the scene, or null.</summary>
    public BackdropLayer? Backdrop
    {
        get => _backdrop;
        set
        {
            _backdrop = value;
            RequestNextFrameRendering();
        }
    }

    /// <summary>Cull back faces of single-sided materials.</summary>
    public bool BackfaceCulling { get; set; }

    /// <summary>How meshes are drawn: shaded, flat (unlit), without textures, or as a wireframe.</summary>
    public ViewMode ViewMode { get; set; } = ViewMode.Shaded;

    /// <summary>
    /// When true (the default) every new <see cref="Content"/> frames the camera. Editors turn it off so that the view stays
    /// where it is while the model is rebuilt; the first model is always framed.
    /// </summary>
    public bool AutoFrame { get; set; } = true;

    private bool _hasFramed;

    /// <summary>The root node being displayed (live: it is the first scene of <see cref="Content"/>).</summary>
    public Node? SceneRoot => _sceneRoot;

    /// <summary>Plays the animations of the current content; null when there are none.</summary>
    public AnimationPlayer? AnimationPlayer => _player;

    /// <summary>The model currently displayed (a normalized copy of what was assigned to <see cref="Content"/>), e.g. for saving.</summary>
    public FileContainer? DisplayedContent => _content;

    /// <summary>World space lines drawn on top of the scene, e.g. to outline a selection. Assign a new list to change them.</summary>
    public IReadOnlyList<OverlayLine>? OverlayLines
    {
        get => _overlay;
        set
        {
            _overlay = value;
            RequestNextFrameRendering();
        }
    }

    /// <summary>Raised when the camera's <see cref="SceneViewCamera.CurrentView"/> or projection changed.</summary>
    public event Action? CameraViewChanged;

    private IReadOnlyList<OverlayLayer>? _overlays;

    /// <summary>Layers of lines, points and triangles drawn over the scene (selection tint, vertex ticks, gizmos). Assign a new list to change them.</summary>
    public IReadOnlyList<OverlayLayer>? Overlays
    {
        get => _overlays;
        set
        {
            _overlays = value;
            RequestNextFrameRendering();
        }
    }

    /// <summary>Draw a grid on the ground, or on the plane facing the camera in the front, side and top views. Off by default.</summary>
    public bool ShowGrid
    {
        get => _showGrid;
        set
        {
            _showGrid = value;
            RequestNextFrameRendering();
        }
    }

    private bool _showGrid;
    private float _gridSpacing = 0.1f;
    private int _gridMajorEvery = 10;

    /// <summary>Size of a grid cell in world units; it grows by ten when the visible area needs too many lines.</summary>
    public float GridSpacing
    {
        get => _gridSpacing;
        set
        {
            _gridSpacing = value;
            RequestNextFrameRendering();
        }
    }

    /// <summary>Every n-th grid line is brighter.</summary>
    public int GridMajorEvery
    {
        get => _gridMajorEvery;
        set
        {
            _gridMajorEvery = value;
            RequestNextFrameRendering();
        }
    }

    private IReadOnlyList<GizmoAxis>? _gizmoAxes;

    /// <summary>The axes of the orientation gizmo (and the colors of the grid's axis lines); null shows the canonical X, Y and Z.</summary>
    public IReadOnlyList<GizmoAxis>? AxisGizmoAxes
    {
        get => _gizmoAxes;
        set
        {
            _gizmoAxes = value;
            _gridKey = default;
            RequestNextFrameRendering();
        }
    }

    private BoundingBox3 _sceneBounds = BoundingBox3.Empty;

    private void UpdateSceneExtent()
    {
        if (_sceneBounds.IsEmpty)
        {
            Camera.SceneExtent = 0f;
            Camera.SceneRadius = 0f;
            return;
        }
        var center = (_sceneBounds.Min + _sceneBounds.Max) * 0.5f;
        Camera.SceneCenter = center;
        Camera.SceneRadius = (_sceneBounds.Max - _sceneBounds.Min).Length() * 0.5f;
        Camera.SceneExtent = (_sceneBounds.Max - _sceneBounds.Min).Length() * 0.5f + Vector3.Distance(Camera.Pivot, center);
    }

    /// <summary>Bounds of the displayed scene as of the last rendered frame.</summary>
    public BoundingBox3 SceneBounds => _sceneBounds;

    /// <summary>Draws the next frame, e.g. after the host moved the camera.</summary>
    public void Redraw() => RequestNextFrameRendering();

    /// <summary>Switches to a named view (Top, Front, Perspective...).</summary>
    public void SetView(ViewPreset view)
    {
        Camera.SetView(view);
        RequestNextFrameRendering();
    }

    /// <summary>Shows the whole scene (or <paramref name="bounds"/>) without changing the view direction. An empty scene shows a few meters around the origin.</summary>
    public void ZoomExtents(BoundingBox3? bounds = null)
    {
        var b = bounds ?? _sceneBounds;
        if (b.IsEmpty)
            b = new BoundingBox3(new Vector3(-2.5f), new Vector3(2.5f));
        Camera.ZoomExtents(b, _lastAspect);
        RequestNextFrameRendering();
    }

    /// <summary>Raised when the left mouse button is pressed and released without moving the mouse (and without Alt, which orbits the camera).</summary>
    public event Action<Avalonia.Point, KeyModifiers>? Clicked;

    /// <summary>Raised when the right mouse button is pressed and released without moving the mouse (a drag flies or pans the camera).</summary>
    public event Action<Avalonia.Point, KeyModifiers>? RightClicked;

    private bool _rightCandidate;

    /// <summary>
    /// Lets the host take over a left button press (to drag a gizmo or a selection rectangle). Return true to capture: the control then forwards the
    /// moves to <see cref="HostDragMoved"/> and the release to <see cref="HostDragEnded"/>, and does not raise <see cref="Clicked"/>.
    /// Not asked for Alt+press in the Unity scheme (orbit) or while another button is down.
    /// </summary>
    public Func<Avalonia.Point, KeyModifiers, bool>? HostDragStarting { get; set; }

    public event Action<Avalonia.Point, KeyModifiers>? HostDragMoved;

    /// <summary>The release of a captured drag; the point is where the button went up.</summary>
    public event Action<Avalonia.Point, KeyModifiers>? HostDragEnded;

    /// <summary>Raised on every pointer move that is not a captured drag, for hover feedback.</summary>
    public event Action<Avalonia.Point>? HostHover;

    private bool _hostDragging;
    private bool _cameraMovedPending;
    private Matrix4x4 _lastViewProjection;

    /// <summary>Raised on the UI thread after a frame whose view or projection differed from the previous one (orbit, pan, zoom, resize).</summary>
    public event Action? CameraMoved;

    /// <summary>Projects a world point to control coordinates (device independent). False when it is behind the camera.</summary>
    public bool ProjectToScreen(Vector3 world, out Avalonia.Point point)
    {
        point = default;
        if (Bounds.Width < 1 || Bounds.Height < 1)
            return false;
        var clip = Vector4.Transform(new Vector4(world, 1f), Camera.GetView() * Camera.GetProjection(_lastAspect));
        if (clip.W <= 1e-6f)
            return false;
        point = new Avalonia.Point((clip.X / clip.W * 0.5 + 0.5) * Bounds.Width, (0.5 - clip.Y / clip.W * 0.5) * Bounds.Height);
        return true;
    }

    /// <summary>The length in world units that covers <paramref name="pixels"/> on screen at a world position, for constant size gizmos.</summary>
    public float WorldSizeOfPixels(Vector3 at, float pixels)
    {
        if (Bounds.Height < 1)
            return 1f;
        if (Camera.Projection == ProjectionMode.Orthographic)
        {
            // Orthographic: the same everywhere. Measure it with two projected points one unit apart.
            var right = Camera.Right;
            if (ProjectToScreen(at, out var a) && ProjectToScreen(at + right, out var b) && Math.Abs(b.X - a.X) > 1e-6)
                return (float)(pixels / Math.Abs(b.X - a.X));
            return 1f;
        }
        float depth = Math.Max(0.01f, Vector3.Dot(at - Camera.Position, Camera.Forward));
        var projection = Camera.GetProjection(_lastAspect);
        // M22 of the projection is cot(fov / 2): world height at depth d is 2 d / M22.
        float worldHeight = 2f * depth / Math.Max(1e-6f, projection.M22);
        return pixels / (float)Bounds.Height * worldHeight;
    }

    /// <summary>The world space ray through a point of the control (in device independent coordinates).</summary>
    public bool TryGetPickRay(Avalonia.Point point, out Vector3 origin, out Vector3 direction)
    {
        origin = Camera.Position;
        direction = Camera.Forward;
        if (Bounds.Width < 1 || Bounds.Height < 1)
            return false;
        var viewProjection = Camera.GetView() * Camera.GetProjection(_lastAspect);
        if (!Matrix4x4.Invert(viewProjection, out var inverse))
            return false;
        var x = (float)(point.X / Bounds.Width * 2.0 - 1.0);
        var y = (float)(1.0 - point.Y / Bounds.Height * 2.0);
        // Row vector convention: the clip space depth is 0 at the near plane and 1 at the far plane.
        var near = Unproject(inverse, new Vector4(x, y, 0f, 1f));
        var far = Unproject(inverse, new Vector4(x, y, 1f, 1f));
        var d = far - near;
        if (d.LengthSquared() < 1e-12f)
            return false;
        origin = near;
        direction = Vector3.Normalize(d);
        return true;
    }

    private static Vector3 Unproject(Matrix4x4 inverse, Vector4 clip)
    {
        var p = Vector4.Transform(clip, inverse);
        return new Vector3(p.X, p.Y, p.Z) / p.W;
    }

    /// <summary>Raised on the UI thread after <see cref="Content"/> changed (clips and bounds are available).</summary>
    public event Action? ContentChanged;

    private FileContainer? _content;

    /// <summary>The model to show. Setting it replaces the scene, resets the animation player and frames the camera.</summary>
    public FileContainer? Content
    {
        get => _content;
        set
        {
            _player?.Stop();
            if (value == null)
            {
                _content = null;
                _sceneRoot = null;
                _player = null;
            }
            else
            {
                _content = new EnsureNormalsOperator().Transform(value);
                _sceneRoot = _content.Scenes.FirstOrDefault();
                _player = _sceneRoot != null && _content.Animations.Count > 0
                    ? new AnimationPlayer(_sceneRoot, _content.Animations.ToList())
                    : null;
                if (_player != null)
                    _player.PoseChanged += RequestNextFrameRendering;
            }
            _sceneDirty = true;
            ContentChanged?.Invoke();
            RequestNextFrameRendering();
        }
    }

    /// <summary>
    /// Adds clips (from another file) to the displayed model, binding them by node name, and rebuilds the player.
    /// Returns null when no model is loaded.
    /// </summary>
    public ImportResult? ImportAnimations(IEnumerable<MeshTopologyToolkit.Animation> clips, string? fallbackName = null)
    {
        if (_content == null || _sceneRoot == null)
            return null;

        // Back to the rest pose first: the new player records the current transforms as the rest pose.
        _player?.Stop();
        var result = AnimationImport.AddClips(_content, _sceneRoot, clips, fallbackName);
        _player = _content.Animations.Count > 0 ? new AnimationPlayer(_sceneRoot, _content.Animations.ToList()) : null;
        if (_player != null)
            _player.PoseChanged += RequestNextFrameRendering;
        ContentChanged?.Invoke();
        RequestNextFrameRendering();
        return result;
    }

    /// <summary>Runs <paramref name="action"/> with the model in its rest pose (so a running animation is not saved into a file).</summary>
    public void WithRestPose(Action action)
    {
        if (_player != null)
            _player.WithRestPose(action);
        else
            action();
    }

    // ---- input ----

    public bool HitTest(Avalonia.Point point) => true;

    private void UpdateModifiers(KeyModifiers modifiers)
    {
        _input.SetKey(ViewKey.Shift, (modifiers & KeyModifiers.Shift) != 0);
        _input.SetKey(ViewKey.Alt, (modifiers & KeyModifiers.Alt) != 0);
        _input.SetKey(ViewKey.Ctrl, (modifiers & KeyModifiers.Control) != 0);
    }

    private void UpdatePointer(Avalonia.Point position)
    {
        if (Bounds.Width < 1 || Bounds.Height < 1)
            return;
        _input.SetPointer((float)(position.X / Bounds.Width * 2.0 - 1.0), (float)(1.0 - position.Y / Bounds.Height * 2.0));
        _input.SetViewportSize((float)Bounds.Width, (float)Bounds.Height);
    }

    private static bool TryMapKey(Key key, out ViewKey mapped)
    {
        switch (key)
        {
            case Key.W: mapped = ViewKey.W; return true;
            case Key.A: mapped = ViewKey.A; return true;
            case Key.S: mapped = ViewKey.S; return true;
            case Key.D: mapped = ViewKey.D; return true;
            case Key.Q: mapped = ViewKey.Q; return true;
            case Key.E: mapped = ViewKey.E; return true;
            case Key.F: mapped = ViewKey.F; return true;
        }
        mapped = default;
        return false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        UpdateModifiers(e.KeyModifiers);
        if (Camera.Navigation == CameraNavigation.Unity && TryMapKey(e.Key, out var key))
        {
            _input.SetKey(key, true);
            e.Handled = true;
        }
        RequestNextFrameRendering();
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        UpdateModifiers(e.KeyModifiers);
        if (Camera.Navigation == CameraNavigation.Unity && TryMapKey(e.Key, out var key))
        {
            _input.SetKey(key, false);
            e.Handled = true;
        }
        RequestNextFrameRendering();
        base.OnKeyUp(e);
    }

    /// <summary>Ends a host drag when the pointer is taken away (focus lost, capture stolen) so the host does not wait for a release that never comes.</summary>
    private void CancelPointerState()
    {
        _pressCandidate = false;
        _rightCandidate = false;
        if (_hostDragging)
        {
            _hostDragging = false;
            HostDragEnded?.Invoke(_lastPointer, KeyModifiers.None);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        CancelPointerState();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        Focus();
        var point = e.GetCurrentPoint(this);
        UpdateModifiers(e.KeyModifiers);
        _input.SetButton(ViewMouseButton.Left, point.Properties.IsLeftButtonPressed);
        _input.SetButton(ViewMouseButton.Middle, point.Properties.IsMiddleButtonPressed);
        _input.SetButton(ViewMouseButton.Right, point.Properties.IsRightButtonPressed);
        _lastPointer = point.Position;
        _hasLastPointer = true;
        _pressPosition = point.Position;
        UpdatePointer(point.Position);
        // Alt+LMB orbits in the Unity scheme; in the Max scheme modifier clicks belong to the host (add / remove from selection).
        _pressCandidate = point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed && !point.Properties.IsRightButtonPressed
            && (Camera.Navigation == CameraNavigation.Max || (e.KeyModifiers & KeyModifiers.Alt) == 0);
        if (_pressCandidate && HostDragStarting != null && HostDragStarting(point.Position, e.KeyModifiers))
        {
            _pressCandidate = false;
            _hostDragging = true;
        }
        _rightCandidate = point.Properties.IsRightButtonPressed && !point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed;
        e.Pointer.Capture(this);
        e.Handled = true;
        RequestNextFrameRendering();
        base.OnPointerPressed(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var position = e.GetPosition(this);
        if (_hasLastPointer)
            _input.AddMouseDelta((float)(position.X - _lastPointer.X), (float)(position.Y - _lastPointer.Y));
        _lastPointer = position;
        _hasLastPointer = true;
        UpdatePointer(position);
        UpdateModifiers(e.KeyModifiers);
        if (_hostDragging)
            HostDragMoved?.Invoke(position, e.KeyModifiers);
        else
            HostHover?.Invoke(position);
        RequestNextFrameRendering();
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        _input.SetButton(ViewMouseButton.Left, point.Properties.IsLeftButtonPressed);
        _input.SetButton(ViewMouseButton.Middle, point.Properties.IsMiddleButtonPressed);
        _input.SetButton(ViewMouseButton.Right, point.Properties.IsRightButtonPressed);
        if (_hostDragging && !point.Properties.IsLeftButtonPressed)
        {
            _hostDragging = false;
            HostDragEnded?.Invoke(point.Position, e.KeyModifiers);
        }
        if (_pressCandidate && !point.Properties.IsLeftButtonPressed)
        {
            _pressCandidate = false;
            var moved = point.Position - _pressPosition;
            if (moved.X * moved.X + moved.Y * moved.Y <= 16)
                Clicked?.Invoke(point.Position, e.KeyModifiers);
        }
        if (_rightCandidate && !point.Properties.IsRightButtonPressed)
        {
            _rightCandidate = false;
            var moved = point.Position - _pressPosition;
            if (moved.X * moved.X + moved.Y * moved.Y <= 16)
                RightClicked?.Invoke(point.Position, e.KeyModifiers);
        }
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed && !point.Properties.IsRightButtonPressed)
            e.Pointer.Capture(null);
        RequestNextFrameRendering();
        base.OnPointerReleased(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        UpdatePointer(e.GetPosition(this));
        _input.AddWheel((float)e.Delta.Y);
        e.Handled = true;
        RequestNextFrameRendering();
        base.OnPointerWheelChanged(e);
    }

    // ---- grid ----

    private readonly OverlayLayer _grid = new() { DepthTest = true, DepthBias = 0.0005f };
    private (GridPlane Plane, int U, int V, float Extent, float Spacing, int Major, Vector4 ColorU, Vector4 ColorV) _gridKey;

    /// <summary>Rebuilds the grid lines when the view moved far enough that the cached ones no longer cover the screen.</summary>
    private OverlayLayer UpdateGrid(float aspect)
    {
        var camera = Camera;
        var plane = GridBuilder.PlaneForView(camera.CurrentView);
        float need = camera.Projection == ProjectionMode.Orthographic
            ? camera.PivotDistance * MathF.Tan(camera.FieldOfView * 0.5f) * MathF.Max(aspect, 1f) * 1.2f
            : camera.PivotDistance * 4f;
        // Round the area up to a power of two and snap the center to a quarter of it, so small moves reuse the lines.
        float extent = MathF.Pow(2f, MathF.Ceiling(MathF.Log2(MathF.Max(need, 1e-3f)))) * 1.5f;
        float step = extent / 4f;
        var (uAxis, vAxis) = GridBuilder.Axes(plane);
        var pivot = camera.Pivot;
        int u = (int)MathF.Round(Vector3.Dot(pivot, uAxis) / step), v = (int)MathF.Round(Vector3.Dot(pivot, vAxis) / step);
        var colorU = AxisColor(uAxis);
        var colorV = AxisColor(vAxis);
        var key = (plane, u, v, extent, GridSpacing, GridMajorEvery, colorU, colorV);
        if (!key.Equals(_gridKey))
        {
            _gridKey = key;
            _grid.Lines.Clear();
            _grid.Lines.AddRange(GridBuilder.Build(plane, uAxis * (u * step) + vAxis * (v * step), extent, GridSpacing, GridMajorEvery, colorU, colorV));
            _grid.Version++;
        }
        return _grid;
    }

    private Vector4 AxisColor(Vector3 canonicalAxis)
    {
        foreach (var axis in _gizmoAxes ?? AxisGizmo.DefaultAxes)
            if (MathF.Abs(Vector3.Dot(axis.Direction, canonicalAxis)) > 0.5f)
                return new Vector4(axis.Color.X, axis.Color.Y, axis.Color.Z, 0.6f);
        return GridBuilder.MajorColor;
    }

    // ---- GL ----

    protected override void OnOpenGlInit(GlInterface gl)
    {
        var dialect = gl.ContextInfo.Version.Type == GlProfileType.OpenGLES
            ? GlslDialect.Es100
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? GlslDialect.Core150 : GlslDialect.Desktop120;

        _glContext = GlContext.Create(gl.GetProcAddress, dialect);
        _glContext.Log($"GL version: {_glContext.Gl.GetStringS(Silk.NET.OpenGL.StringName.Version)}, GLSL dialect: {dialect}");
        _renderer = new SceneRenderer(_glContext);
        _sceneDirty = true;
        _lastTime = _clock.Elapsed.TotalSeconds;
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        _renderer?.Dispose();
        _renderer = null;
        _glContext = null;
    }

    protected override void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (_renderer == null || _glContext == null)
            return;

        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(now - _lastTime, 0.1);
        _lastTime = now;

        double scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        int width = Math.Max(1, (int)(Bounds.Width * scaling));
        int height = Math.Max(1, (int)(Bounds.Height * scaling));
        float aspect = width / (float)height;
        _lastAspect = aspect;

        if (_sceneDirty)
        {
            _sceneDirty = false;
            _renderer.SetScene(_sceneRoot);
            _sceneBounds = _renderer.Bounds;
            UpdateSceneExtent();
            if (!_renderer.Bounds.IsEmpty && (AutoFrame || !_hasFramed))
            {
                Camera.FrameBounds(_renderer.Bounds, aspect);
                _hasFramed = true;
            }
            _input.Clear();
        }

        _input.SetViewportSize((float)Bounds.Width, (float)Bounds.Height);
        Camera.Update(dt, _input);
        _input.EndFrame();
        bool animating = _player != null && _player.Update(dt);

        UpdateSceneExtent();
        var viewProjection = Camera.GetView() * Camera.GetProjection(aspect);
        if (viewProjection != _lastViewProjection)
        {
            _lastViewProjection = viewProjection;
            if (!_cameraMovedPending)
            {
                // One callback at a time: a slow handler must not pile up one per frame.
                _cameraMovedPending = true;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    _cameraMovedPending = false;
                    CameraMoved?.Invoke();
                });
            }
        }

        var light = Lighting.Resolve(Camera.Position, Camera.Forward, Camera.Right, Camera.Up);
        _renderer.Render(new RenderFrame
        {
            View = Camera.GetView(),
            Projection = Camera.GetProjection(aspect),
            CameraPosition = Camera.Position,
            Light = light,
            AmbientSky = Lighting.AmbientSky,
            AmbientGround = Lighting.AmbientGround,
            Width = width,
            Height = height,
            ClearColor = ClearColor,
            BackfaceCulling = BackfaceCulling,
            ViewMode = ViewMode,
            ShowBones = ShowBones,
            ShowAxes = ShowAxes,
            PixelScale = (float)scaling,
            OverlayLines = _overlay,
            Overlays = _overlays,
            Backdrop = _backdrop,
            Grid = ShowGrid ? UpdateGrid(aspect) : null,
            GizmoAxes = _gizmoAxes,
        });

        // Keep rendering while something is changing; otherwise input and content changes request the next frame.
        if (animating || (_player?.IsPlaying ?? false) || Camera.IsMoving || Camera.IsCapturingMouse)
            RequestNextFrameRendering();
    }
}
