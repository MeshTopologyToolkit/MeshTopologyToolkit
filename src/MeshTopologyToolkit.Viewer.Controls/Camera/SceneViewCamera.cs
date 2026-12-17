using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Camera;

/// <summary>Which mouse and key scheme drives the camera.</summary>
public enum CameraNavigation
{
    /// <summary>Unity scene view: RMB fly, MMB pan, Alt+LMB orbit, F frames.</summary>
    Unity,
    /// <summary>3ds Max: MMB pan, Alt+MMB orbit, Ctrl+Alt+MMB dolly, wheel zooms at the cursor. Keys and LMB/RMB are left to the host.</summary>
    Max,
}

public enum ProjectionMode
{
    Perspective,
    Orthographic,
}

/// <summary>The named views of a modeling viewport. All of them look along the canonical axes (glTF space), whatever the display convention is.</summary>
public enum ViewPreset
{
    Perspective,
    /// <summary>An orthographic view at a free angle, e.g. after orbiting a Top view.</summary>
    User,
    Top,
    Bottom,
    Front,
    Back,
    Left,
    Right,
}

/// <summary>
/// Camera controlled like the Unity editor's Scene view (ported from Toe.Engine's SceneViewCamera).
/// <list type="bullet">
/// <item>Right mouse + mouse: look around; + W/A/S/D/Q/E: fly (Shift is 10x slower, the speed ramps up while moving, the wheel changes the base speed).</item>
/// <item>Middle mouse drag: pan. Wheel: zoom toward the pivot.</item>
/// <item>Alt + left mouse drag: orbit around the pivot. Alt + right mouse drag: zoom.</item>
/// <item>F: frame the bounds last given to <see cref="FrameBounds"/>.</item>
/// </list>
/// Right-handed (glTF), Y up; at yaw = pitch = 0 the camera looks down -Z. Positive yaw turns toward -X, positive pitch looks up.
/// The pivot is the point <see cref="PivotDistance"/> in front of the camera.
/// </summary>
public sealed class SceneViewCamera
{
    private enum Mode { None, Fly, Pan, Orbit, Dolly }

    private const float MaxPitch = MathF.PI / 2f;
    private const float RampSeconds = 2f;
    private const float DefaultNear = 0.1f;
    private const float DefaultFar = 1000f;

    private static readonly Vector3 DefaultPosition = new Vector3(0f, 1f, 5f);

    private Mode _mode;
    private float _movingTime;
    private BoundingBox3? _lastBounds;
    private float _lastAspect = 1f;

    /// <summary>Camera position in world space.</summary>
    public Vector3 Position { get; set; } = DefaultPosition;

    /// <summary>Rotation about Y in radians; positive turns toward -X.</summary>
    public float Yaw { get; set; }

    /// <summary>Rotation about X in radians; positive looks up. Clamped to +-90 degrees while the camera is driven by input (the Top and Bottom views are exactly +-90).</summary>
    public float Pitch { get; set; }

    /// <summary>Distance from the camera to the orbit/zoom pivot.</summary>
    public float PivotDistance { get; set; } = 5f;

    /// <summary>Closest the zoom pivot can get to the camera.</summary>
    public float MinPivotDistance { get; set; } = 0.1f;

    /// <summary>Vertical field of view in radians.</summary>
    public float FieldOfView { get; set; } = MathF.PI / 4f;

    /// <summary>
    /// Distance from the pivot to the farthest point of the scene along any direction. The orthographic depth range is derived from it
    /// (and from the pivot distance), which keeps depth precision high; 0 = unknown.
    /// </summary>
    public float SceneExtent { get; set; }

    /// <summary>Center and radius of the scene's bounding sphere. The perspective clip planes are fitted around it every frame (radius 0 = unknown).</summary>
    public Vector3 SceneCenter { get; set; }

    public float SceneRadius { get; set; }

    public float NearPlane { get; private set; } = DefaultNear;

    public float FarPlane { get; private set; } = DefaultFar;

    /// <summary>Base fly speed in world units per second; the wheel changes it while flying. <see cref="FrameBounds"/> scales it to the scene.</summary>
    public float BaseSpeed { get; set; } = 6f;

    /// <summary>Radians of rotation per pixel of mouse movement.</summary>
    public float LookSensitivity { get; set; } = 0.003f;

    /// <summary>Speed multiplier while Shift is held (for precise positioning): 0.1 is ten times slower.</summary>
    public float SlowFactor { get; set; } = 0.1f;

    /// <summary>Speed multiplier reached after flying for a while without stopping.</summary>
    public float MaxAcceleration { get; set; } = 4f;

    /// <summary>Pan distance per pixel, as a fraction of <see cref="PivotDistance"/>.</summary>
    public float PanSensitivity { get; set; } = 0.0015f;

    /// <summary>True when the last <see cref="Update"/> changed the pose, so the host should keep rendering.</summary>
    public bool IsMoving { get; private set; }

    /// <summary>True while a mouse drag owns the camera (the host may hide and lock the cursor).</summary>
    public bool IsCapturingMouse => _mode != Mode.None;

    public Quaternion Rotation => Quaternion.CreateFromYawPitchRoll(Yaw, Pitch, 0f);

    public Vector3 Forward => Vector3.Transform(-Vector3.UnitZ, Rotation);

    public Vector3 Right => Vector3.Transform(Vector3.UnitX, Rotation);

    public Vector3 Up => Vector3.Transform(Vector3.UnitY, Rotation);

    public Vector3 Pivot => Position + Forward * PivotDistance;

    /// <summary>The mouse and key scheme. <see cref="CameraNavigation.Unity"/> is the default.</summary>
    public CameraNavigation Navigation { get; set; } = CameraNavigation.Unity;

    private ProjectionMode _projection;

    /// <summary>
    /// Perspective or orthographic. The orthographic view shows the same height at the pivot as the perspective one,
    /// so switching keeps the apparent size.
    /// </summary>
    public ProjectionMode Projection
    {
        get => _projection;
        set
        {
            if (_projection == value)
                return;
            _projection = value;
            // The named view must follow the projection: perspective is the Perspective view, an orthographic one at a free angle is User.
            _currentView = value == ProjectionMode.Perspective ? ViewPreset.Perspective : (_currentView == ViewPreset.Perspective ? ViewPreset.User : _currentView);
            ViewChanged?.Invoke();
        }
    }

    private ViewPreset _currentView = ViewPreset.Perspective;

    /// <summary>The named view the camera is in; becomes <see cref="ViewPreset.User"/> when an orthographic preset is orbited.</summary>
    public ViewPreset CurrentView => _currentView;

    /// <summary>Raised when <see cref="Projection"/> or <see cref="CurrentView"/> changed.</summary>
    public event Action? ViewChanged;

    /// <summary>When set (Max navigation), orbiting turns around this point instead of the pivot, e.g. the center of the selection.</summary>
    public Vector3? OrbitCenter { get; set; }

    /// <summary>
    /// Switches to a named view around the current pivot. <see cref="ViewPreset.Perspective"/> goes back to the perspective projection
    /// (keeping the orientation); <see cref="ViewPreset.User"/> keeps the orientation and goes orthographic; the others look along an axis.
    /// </summary>
    public void SetView(ViewPreset view)
    {
        var pivot = Pivot;
        switch (view)
        {
            case ViewPreset.Top: Yaw = 0f; Pitch = -MathF.PI / 2f; break;
            case ViewPreset.Bottom: Yaw = 0f; Pitch = MathF.PI / 2f; break;
            case ViewPreset.Front: Yaw = 0f; Pitch = 0f; break;
            case ViewPreset.Back: Yaw = MathF.PI; Pitch = 0f; break;
            case ViewPreset.Left: Yaw = -MathF.PI / 2f; Pitch = 0f; break;
            case ViewPreset.Right: Yaw = MathF.PI / 2f; Pitch = 0f; break;
        }
        Position = pivot - Forward * PivotDistance;
        _currentView = view;
        _projection = view == ViewPreset.Perspective ? ProjectionMode.Perspective : ProjectionMode.Orthographic;
        _mode = Mode.None;
        ViewChanged?.Invoke();
    }

    public void Update(float deltaSeconds, ViewportInput input)
    {
        var positionBefore = Position;
        float yawBefore = Yaw, pitchBefore = Pitch, distanceBefore = PivotDistance;

        if (Navigation == CameraNavigation.Unity && input.WasKeyPressed(ViewKey.F) && _lastBounds.HasValue)
            FrameBounds(_lastBounds.Value, _lastAspect);

        UpdateMode(input);

        float dx = input.MouseDeltaX, dy = input.MouseDeltaY;
        switch (_mode)
        {
            case Mode.Fly:
                Fly(input, dx, dy, deltaSeconds);
                break;
            case Mode.Pan:
                if (Navigation == CameraNavigation.Max)
                    PanExact(dx, dy, input.ViewportHeight);
                else
                    Pan(dx, dy);
                break;
            case Mode.Orbit:
                Orbit(dx, dy);
                break;
            case Mode.Dolly:
                SetDistance(PivotDistance * MathF.Exp((dx + dy) * 0.005f));
                break;
            default:
                if (input.WheelDelta != 0f)
                {
                    if (Navigation == CameraNavigation.Max)
                        ZoomAtPointer(MathF.Pow(0.9f, input.WheelDelta), input.PointerNdcX, input.PointerNdcY);
                    else
                        SetDistance(PivotDistance * MathF.Pow(0.9f, input.WheelDelta));
                }
                break;
        }
        if (_mode != Mode.Fly)
            _movingTime = 0f;

        IsMoving = Position != positionBefore || Yaw != yawBefore || Pitch != pitchBefore || PivotDistance != distanceBefore;
    }

    /// <summary>View matrix (inverse of the camera's world transform), row-vector convention.</summary>
    public Matrix4x4 GetView()
    {
        var camera = Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);
        Matrix4x4.Invert(camera, out var view);
        return view;
    }

    public Matrix4x4 GetProjection(float aspect)
    {
        _lastAspect = aspect > 0f ? aspect : 1f;
        if (Projection == ProjectionMode.Orthographic)
        {
            // Near is behind the camera so that nothing in front of the pivot plane is clipped when zoomed far out.
            float halfHeight = MathF.Max(PivotDistance, 1e-6f) * MathF.Tan(FieldOfView * 0.5f);
            // The range around the pivot plane covers the scene and the zoomed view, but not the whole far plane.
            float range = MathF.Min(FarPlane, MathF.Max(MathF.Max(PivotDistance * 4f, SceneExtent * 1.1f), 10f));
            return Matrix4x4.CreateOrthographic(halfHeight * 2f * _lastAspect, halfHeight * 2f, -range, range);
        }
        // A wide near/far range wastes depth buffer precision, and the depth tested overlays (hidden edges) then show through.
        // Fit the planes to the scene as seen from the camera; never nearer than the planes chosen for the framed scene.
        float near = NearPlane;
        float far = FarPlane;
        if (SceneRadius > 0f)
        {
            float distance = Vector3.Distance(Position, SceneCenter);
            float fittedNear = (distance - SceneRadius * 1.1f) * 0.9f;
            if (fittedNear > near)
                near = fittedNear;
            float fittedFar = (distance + SceneRadius * 1.1f) * 3f;
            far = MathF.Max(MathF.Min(far, fittedFar), near * 4f);
        }
        return Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView, _lastAspect, near, far);
    }

    /// <summary>
    /// Places the camera to see <paramref name="bounds"/> entirely from a 3/4 view and scales speed, pivot and clip planes to its size.
    /// <paramref name="aspect"/> (width / height) is used so the box also fits horizontally; pass 1 if unknown.
    /// </summary>
    public void FrameBounds(BoundingBox3 bounds, float aspect = 1f) => Frame(bounds, aspect, keepOrientation: false);

    /// <summary>Like <see cref="FrameBounds"/> but keeps the orientation and the projection (Max's Zoom Extents).</summary>
    public void ZoomExtents(BoundingBox3 bounds, float aspect = 1f) => Frame(bounds, aspect, keepOrientation: true);

    private void Frame(BoundingBox3 bounds, float aspect, bool keepOrientation)
    {
        _lastBounds = bounds;
        _lastAspect = aspect > 0f ? aspect : 1f;

        Vector3 center;
        float radius;
        if (bounds.IsEmpty)
        {
            center = Vector3.Zero;
            radius = 1f;
        }
        else
        {
            center = bounds.Center();
            radius = bounds.Size().Length() * 0.5f;
            if (!(radius > 1e-6f))
                radius = 1f;
        }

        float halfVertical = FieldOfView * 0.5f;
        float halfHorizontal = MathF.Atan(MathF.Tan(halfVertical) * _lastAspect);
        float distance = radius / MathF.Sin(MathF.Min(halfVertical, halfHorizontal)) * 1.1f;

        if (!keepOrientation)
        {
            Yaw = 45f * MathF.PI / 180f;
            Pitch = -25f * MathF.PI / 180f;
        }
        PivotDistance = distance;
        Position = center - Forward * distance;

        MinPivotDistance = MathF.Max(radius * 0.01f, 1e-4f);
        BaseSpeed = MathF.Max(radius * 1.5f, 0.01f);
        NearPlane = MathF.Max(radius * 0.01f, 1e-4f);
        FarPlane = radius * 200f + distance;
        _movingTime = 0f;
    }

    /// <summary>Returns to the framed bounds, or to the default pose if none were given.</summary>
    public void Reset()
    {
        _mode = Mode.None;
        _movingTime = 0f;
        if (_lastBounds.HasValue)
        {
            FrameBounds(_lastBounds.Value, _lastAspect);
            return;
        }
        Position = DefaultPosition;
        Yaw = 0f;
        Pitch = 0f;
        PivotDistance = 5f;
        MinPivotDistance = 0.1f;
        BaseSpeed = 6f;
        NearPlane = DefaultNear;
        FarPlane = DefaultFar;
    }

    /// <summary>A drag picks its mode when the button goes down and keeps it until that button is released.</summary>
    private void UpdateMode(ViewportInput input)
    {
        if (_mode == Mode.None && Navigation == CameraNavigation.Max)
        {
            if (input.WasButtonPressed(ViewMouseButton.Middle))
            {
                if (!input.IsKeyDown(ViewKey.Alt))
                    _mode = Mode.Pan;
                else
                    _mode = input.IsKeyDown(ViewKey.Ctrl) ? Mode.Dolly : Mode.Orbit;
            }
        }
        else if (_mode == Mode.None)
        {
            bool alt = input.IsKeyDown(ViewKey.Alt);
            if (input.WasButtonPressed(ViewMouseButton.Left) && alt)
                _mode = Mode.Orbit;
            else if (input.WasButtonPressed(ViewMouseButton.Right))
                _mode = alt ? Mode.Dolly : Mode.Fly;
            else if (input.WasButtonPressed(ViewMouseButton.Middle))
                _mode = Mode.Pan;
        }
        if (_mode != Mode.None && !input.IsButtonDown(ButtonOf(_mode)))
            _mode = Mode.None;
    }

    private ViewMouseButton ButtonOf(Mode mode) => Navigation == CameraNavigation.Max ? ViewMouseButton.Middle : mode switch
    {
        Mode.Orbit => ViewMouseButton.Left,
        Mode.Pan => ViewMouseButton.Middle,
        _ => ViewMouseButton.Right,
    };

    private void Fly(ViewportInput input, float dx, float dy, float deltaSeconds)
    {
        if (input.WheelDelta != 0f)
            BaseSpeed = Math.Clamp(BaseSpeed * MathF.Pow(1.2f, input.WheelDelta), 1e-3f, 1e5f);

        Look(dx, dy);

        // Local space: -Z is forward in this right-handed camera.
        var move = Vector3.Zero;
        if (input.IsKeyDown(ViewKey.W)) move -= Vector3.UnitZ;
        if (input.IsKeyDown(ViewKey.S)) move += Vector3.UnitZ;
        if (input.IsKeyDown(ViewKey.D)) move += Vector3.UnitX;
        if (input.IsKeyDown(ViewKey.A)) move -= Vector3.UnitX;
        if (input.IsKeyDown(ViewKey.E)) move += Vector3.UnitY;
        if (input.IsKeyDown(ViewKey.Q)) move -= Vector3.UnitY;

        if (move == Vector3.Zero)
        {
            _movingTime = 0f;
            return;
        }

        _movingTime += deltaSeconds;
        float ramp = 1f + (MaxAcceleration - 1f) * Math.Clamp(_movingTime / RampSeconds, 0f, 1f);
        float speed = BaseSpeed * ramp * (input.IsKeyDown(ViewKey.Shift) ? SlowFactor : 1f);
        Position += Vector3.Transform(Vector3.Normalize(move), Rotation) * (speed * deltaSeconds);
    }

    /// <summary>Mouse right turns the camera right (yaw decreases), mouse down looks down (pitch decreases).</summary>
    private void Look(float dx, float dy)
    {
        Yaw -= dx * LookSensitivity;
        Pitch = Math.Clamp(Pitch - dy * LookSensitivity, -MaxPitch, MaxPitch);
    }

    /// <summary>The scene follows the mouse: dragging right moves the camera left.</summary>
    private void Pan(float dx, float dy)
    {
        float scale = PivotDistance * PanSensitivity;
        Position += (Up * dy - Right * dx) * scale;
    }

    /// <summary>Turns the camera around the orbit center (or the pivot) by a mouse drag of this many pixels, like the Orbit navigation button.</summary>
    public void OrbitBy(float dx, float dy) => Orbit(dx, dy);

    /// <summary>Moves the scene with a mouse drag of this many pixels (Pan navigation button).</summary>
    public void PanBy(float dx, float dy, float viewportHeight) => PanExact(dx, dy, viewportHeight);

    /// <summary>Moves toward (negative) or away from (positive) the pivot by a vertical drag in pixels (Zoom navigation button).</summary>
    public void ZoomBy(float dy) => SetDistance(MathF.Max(PivotDistance * MathF.Pow(1.01f, dy), MinPivotDistance));

    /// <summary>Widens (positive) or narrows the perspective field of view by a vertical drag in pixels.</summary>
    public void FieldOfViewBy(float dy) =>
        FieldOfView = Math.Clamp(FieldOfView + dy * 0.2f * MathF.PI / 180f, 10f * MathF.PI / 180f, 120f * MathF.PI / 180f);

    private void Orbit(float dx, float dy)
    {
        if (OrbitCenter is { } center)
        {
            // Rotate about the center: it keeps its place on the screen and its distance from the camera.
            var local = Vector3.Transform(center - Position, Quaternion.Inverse(Rotation));
            Look(dx, dy);
            Position = center - Vector3.Transform(local, Rotation);
        }
        else
        {
            var pivot = Pivot;
            Look(dx, dy);
            Position = pivot - Forward * PivotDistance;
        }
        if ((dx != 0f || dy != 0f) && _currentView != ViewPreset.Perspective && _currentView != ViewPreset.User)
        {
            _currentView = ViewPreset.User;
            ViewChanged?.Invoke();
        }
    }

    /// <summary>
    /// Pans so that the point under the cursor follows the mouse exactly: pixels are converted to world units at the pivot depth.
    /// Without a known viewport height the fixed <see cref="PanSensitivity"/> is used.
    /// </summary>
    private void PanExact(float dx, float dy, float viewportHeight)
    {
        if (!(viewportHeight > 0f))
        {
            Pan(dx, dy);
            return;
        }
        float worldPerPixel = 2f * PivotDistance * MathF.Tan(FieldOfView * 0.5f) / viewportHeight;
        Position += (Up * dy - Right * dx) * worldPerPixel;
    }

    /// <summary>
    /// Zooms by <paramref name="factor"/> (below 1 zooms in) keeping the point under the pointer fixed on screen, in both projections.
    /// </summary>
    private void ZoomAtPointer(float factor, float ndcX, float ndcY)
    {
        float distance = PivotDistance;
        float target = MathF.Max(distance * factor, MinPivotDistance);
        float f = target / distance;
        float t = MathF.Tan(FieldOfView * 0.5f);
        var toPoint = Forward + Right * (ndcX * t * _lastAspect) + Up * (ndcY * t);
        Position += toPoint * (distance * (1f - f));
        PivotDistance = target;
    }

    /// <summary>
    /// Moves the camera along its view direction to the new pivot distance. Zooming in past the minimum distance
    /// keeps the distance and pushes the pivot forward instead.
    /// </summary>
    private void SetDistance(float distance)
    {
        Position += Forward * (PivotDistance - distance);
        PivotDistance = MathF.Max(distance, MinPivotDistance);
    }
}
