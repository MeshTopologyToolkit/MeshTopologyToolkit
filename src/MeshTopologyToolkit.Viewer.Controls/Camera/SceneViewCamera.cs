using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Camera;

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

    private const float MaxPitch = 89f * MathF.PI / 180f;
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

    /// <summary>Rotation about X in radians; positive looks up. Clamped to +-89 degrees while the camera is driven by input.</summary>
    public float Pitch { get; set; }

    /// <summary>Distance from the camera to the orbit/zoom pivot.</summary>
    public float PivotDistance { get; set; } = 5f;

    /// <summary>Closest the zoom pivot can get to the camera.</summary>
    public float MinPivotDistance { get; set; } = 0.1f;

    /// <summary>Vertical field of view in radians.</summary>
    public float FieldOfView { get; set; } = MathF.PI / 4f;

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

    public void Update(float deltaSeconds, ViewportInput input)
    {
        var positionBefore = Position;
        float yawBefore = Yaw, pitchBefore = Pitch, distanceBefore = PivotDistance;

        if (input.WasKeyPressed(ViewKey.F) && _lastBounds.HasValue)
            FrameBounds(_lastBounds.Value, _lastAspect);

        UpdateMode(input);

        float dx = input.MouseDeltaX, dy = input.MouseDeltaY;
        switch (_mode)
        {
            case Mode.Fly:
                Fly(input, dx, dy, deltaSeconds);
                break;
            case Mode.Pan:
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
                    SetDistance(PivotDistance * MathF.Pow(0.9f, input.WheelDelta));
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
        return Matrix4x4.CreatePerspectiveFieldOfView(FieldOfView, _lastAspect, NearPlane, FarPlane);
    }

    /// <summary>
    /// Places the camera to see <paramref name="bounds"/> entirely from a 3/4 view and scales speed, pivot and clip planes to its size.
    /// <paramref name="aspect"/> (width / height) is used so the box also fits horizontally; pass 1 if unknown.
    /// </summary>
    public void FrameBounds(BoundingBox3 bounds, float aspect = 1f)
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

        Yaw = 45f * MathF.PI / 180f;
        Pitch = -25f * MathF.PI / 180f;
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
        if (_mode == Mode.None)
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

    private static ViewMouseButton ButtonOf(Mode mode) => mode switch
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

    private void Orbit(float dx, float dy)
    {
        var pivot = Pivot;
        Look(dx, dy);
        Position = pivot - Forward * PivotDistance;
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
