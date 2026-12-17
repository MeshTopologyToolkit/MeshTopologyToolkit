namespace MeshTopologyToolkit.Viewer.Camera;

/// <summary>Keys the viewport camera cares about. The host maps its own key type onto these.</summary>
public enum ViewKey
{
    W,
    A,
    S,
    D,
    Q,
    E,
    F,
    Shift,
    Alt,
    Ctrl,
}

public enum ViewMouseButton
{
    Left,
    Middle,
    Right,
}

/// <summary>
/// Input state of one viewport. The host feeds events in (from any UI toolkit), the camera reads it once per frame,
/// then the host calls <see cref="EndFrame"/> to zero the per-frame deltas and the pressed edges.
/// </summary>
public sealed class ViewportInput
{
    private static readonly int KeyCount = Enum.GetValues<ViewKey>().Length;
    private static readonly int ButtonCount = Enum.GetValues<ViewMouseButton>().Length;

    private readonly bool[] _keyDown = new bool[KeyCount];
    private readonly bool[] _keyPressed = new bool[KeyCount];
    private readonly bool[] _buttonDown = new bool[ButtonCount];
    private readonly bool[] _buttonPressed = new bool[ButtonCount];

    public float MouseDeltaX { get; private set; }
    public float MouseDeltaY { get; private set; }

    /// <summary>Wheel movement this frame; positive is scrolling away from the user (zoom in).</summary>
    public float WheelDelta { get; private set; }

    /// <summary>Pointer position inside the viewport in normalized device coordinates: x to the right, y up, both in [-1, 1].</summary>
    public float PointerNdcX { get; private set; }

    public float PointerNdcY { get; private set; }

    /// <summary>Size of the viewport in the same units as the mouse deltas (device independent pixels). Zero when unknown.</summary>
    public float ViewportWidth { get; private set; }

    public float ViewportHeight { get; private set; }

    public void SetPointer(float ndcX, float ndcY)
    {
        PointerNdcX = Math.Clamp(ndcX, -1f, 1f);
        PointerNdcY = Math.Clamp(ndcY, -1f, 1f);
    }

    public void SetViewportSize(float width, float height)
    {
        ViewportWidth = width;
        ViewportHeight = height;
    }

    public void SetKey(ViewKey key, bool down)
    {
        int i = (int)key;
        if (down && !_keyDown[i])
            _keyPressed[i] = true;
        _keyDown[i] = down;
    }

    public bool IsKeyDown(ViewKey key) => _keyDown[(int)key];

    /// <summary>True from the moment the key went down until <see cref="EndFrame"/>.</summary>
    public bool WasKeyPressed(ViewKey key) => _keyPressed[(int)key];

    public void SetButton(ViewMouseButton button, bool down)
    {
        int i = (int)button;
        if (down && !_buttonDown[i])
            _buttonPressed[i] = true;
        _buttonDown[i] = down;
    }

    public bool IsButtonDown(ViewMouseButton button) => _buttonDown[(int)button];

    /// <summary>True from the moment the button went down until <see cref="EndFrame"/>.</summary>
    public bool WasButtonPressed(ViewMouseButton button) => _buttonPressed[(int)button];

    public void AddMouseDelta(float dx, float dy)
    {
        MouseDeltaX += dx;
        MouseDeltaY += dy;
    }

    public void AddWheel(float delta) => WheelDelta += delta;

    /// <summary>Releases everything, e.g. when the viewport loses focus so keys cannot stay stuck.</summary>
    public void Clear()
    {
        Array.Clear(_keyDown);
        Array.Clear(_keyPressed);
        Array.Clear(_buttonDown);
        Array.Clear(_buttonPressed);
        MouseDeltaX = 0f;
        MouseDeltaY = 0f;
        WheelDelta = 0f;
    }

    /// <summary>Zeroes the mouse and wheel deltas and the pressed edges. Held keys and buttons stay down.</summary>
    public void EndFrame()
    {
        Array.Clear(_keyPressed);
        Array.Clear(_buttonPressed);
        MouseDeltaX = 0f;
        MouseDeltaY = 0f;
        WheelDelta = 0f;
    }
}
