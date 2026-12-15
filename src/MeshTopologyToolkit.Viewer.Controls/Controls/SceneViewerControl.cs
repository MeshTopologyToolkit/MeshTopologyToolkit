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
        // Release held keys and buttons when focus is lost, otherwise the camera keeps flying.
        LostFocus += (_, _) => _input.Clear();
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

    /// <summary>Raised when the left mouse button is pressed and released without moving the mouse (and without Alt, which orbits the camera).</summary>
    public event Action<Avalonia.Point, KeyModifiers>? Clicked;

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
        if (TryMapKey(e.Key, out var key))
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
        if (TryMapKey(e.Key, out var key))
        {
            _input.SetKey(key, false);
            e.Handled = true;
        }
        RequestNextFrameRendering();
        base.OnKeyUp(e);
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
        _pressCandidate = point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed && !point.Properties.IsRightButtonPressed
            && (e.KeyModifiers & KeyModifiers.Alt) == 0;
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
        UpdateModifiers(e.KeyModifiers);
        RequestNextFrameRendering();
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        _input.SetButton(ViewMouseButton.Left, point.Properties.IsLeftButtonPressed);
        _input.SetButton(ViewMouseButton.Middle, point.Properties.IsMiddleButtonPressed);
        _input.SetButton(ViewMouseButton.Right, point.Properties.IsRightButtonPressed);
        if (_pressCandidate && !point.Properties.IsLeftButtonPressed)
        {
            _pressCandidate = false;
            var moved = point.Position - _pressPosition;
            if (moved.X * moved.X + moved.Y * moved.Y <= 16)
                Clicked?.Invoke(point.Position, e.KeyModifiers);
        }
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsMiddleButtonPressed && !point.Properties.IsRightButtonPressed)
            e.Pointer.Capture(null);
        RequestNextFrameRendering();
        base.OnPointerReleased(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        _input.AddWheel((float)e.Delta.Y);
        e.Handled = true;
        RequestNextFrameRendering();
        base.OnPointerWheelChanged(e);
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
            if (!_renderer.Bounds.IsEmpty && (AutoFrame || !_hasFramed))
            {
                Camera.FrameBounds(_renderer.Bounds, aspect);
                _hasFramed = true;
            }
            _input.Clear();
        }

        Camera.Update(dt, _input);
        _input.EndFrame();
        bool animating = _player != null && _player.Update(dt);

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
        });

        // Keep rendering while something is changing; otherwise input and content changes request the next frame.
        if (animating || (_player?.IsPlaying ?? false) || Camera.IsMoving || Camera.IsCapturingMouse)
            RequestNextFrameRendering();
    }
}
