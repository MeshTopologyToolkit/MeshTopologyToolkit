using System.Numerics;
using MeshTopologyToolkit.Viewer.Camera;

namespace MeshTopologyToolkit.Tests.Viewer;

public class SceneViewCameraMaxTests
{
    private static bool Near(Vector3 a, Vector3 b, float eps = 1e-3f) => Vector3.Distance(a, b) < eps;

    private static SceneViewCamera NewCamera()
    {
        var camera = new SceneViewCamera { Navigation = CameraNavigation.Max, Position = new Vector3(0, 0, 10), PivotDistance = 10f };
        return camera;
    }

    private static ViewportInput NewInput(float width = 800, float height = 600)
    {
        var input = new ViewportInput();
        input.SetViewportSize(width, height);
        return input;
    }

    private static void Step(SceneViewCamera camera, ViewportInput input)
    {
        camera.Update(0.016f, input);
        input.EndFrame();
    }

    /// <summary>Where a world point lands on screen, in normalized device coordinates.</summary>
    private static Vector2 ToNdc(SceneViewCamera camera, Vector3 world, float aspect)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), camera.GetView() * camera.GetProjection(aspect));
        return new Vector2(clip.X / clip.W, clip.Y / clip.W);
    }

    [Theory]
    [InlineData(ViewPreset.Front, 0, 0, -1, 0, 1, 0)]
    [InlineData(ViewPreset.Back, 0, 0, 1, 0, 1, 0)]
    [InlineData(ViewPreset.Left, 1, 0, 0, 0, 1, 0)]
    [InlineData(ViewPreset.Right, -1, 0, 0, 0, 1, 0)]
    [InlineData(ViewPreset.Top, 0, -1, 0, 0, 0, -1)]
    [InlineData(ViewPreset.Bottom, 0, 1, 0, 0, 0, 1)]
    public void ViewPresetsLookAlongTheCanonicalAxes(ViewPreset preset, float fx, float fy, float fz, float ux, float uy, float uz)
    {
        var camera = NewCamera();
        camera.SetView(preset);
        Assert.True(Near(new Vector3(fx, fy, fz), camera.Forward), $"forward {camera.Forward}");
        Assert.True(Near(new Vector3(ux, uy, uz), camera.Up), $"up {camera.Up}");
        Assert.Equal(preset, camera.CurrentView);
        Assert.Equal(ProjectionMode.Orthographic, camera.Projection);
    }

    [Fact]
    public void SettingAViewKeepsThePivot()
    {
        var camera = NewCamera();
        camera.Yaw = 0.8f;
        camera.Pitch = -0.4f;
        var pivot = camera.Pivot;
        camera.SetView(ViewPreset.Top);
        Assert.True(Near(pivot, camera.Pivot));
    }

    [Fact]
    public void PerspectiveViewReturnsToPerspectiveKeepingOrientation()
    {
        var camera = NewCamera();
        camera.SetView(ViewPreset.Left);
        var forward = camera.Forward;
        camera.SetView(ViewPreset.Perspective);
        Assert.Equal(ProjectionMode.Perspective, camera.Projection);
        Assert.True(Near(forward, camera.Forward));
    }

    [Fact]
    public void ViewChangedIsRaisedForPresetsAndProjection()
    {
        var camera = NewCamera();
        int count = 0;
        camera.ViewChanged += () => ++count;
        camera.SetView(ViewPreset.Front);
        camera.Projection = ProjectionMode.Perspective;
        camera.Projection = ProjectionMode.Perspective;
        Assert.Equal(2, count);
    }

    [Fact]
    public void OrthographicKeepsTheApparentSizeAtThePivot()
    {
        var camera = NewCamera();
        var point = camera.Pivot + camera.Up * 1.5f;
        var perspective = ToNdc(camera, point, 1.5f);
        camera.Projection = ProjectionMode.Orthographic;
        var ortho = ToNdc(camera, point, 1.5f);
        Assert.True(Vector2.Distance(perspective, ortho) < 1e-4f, $"{perspective} vs {ortho}");
    }

    [Fact]
    public void OrthographicDoesNotClipGeometryBehindTheCamera()
    {
        var camera = NewCamera();
        camera.Projection = ProjectionMode.Orthographic;
        var behind = Vector4.Transform(new Vector4(camera.Position - camera.Forward * 3f, 1f), camera.GetView() * camera.GetProjection(1f));
        float depth = behind.Z / behind.W;
        Assert.InRange(depth, 0f, 1f);
    }

    [Theory]
    [InlineData(ProjectionMode.Perspective)]
    [InlineData(ProjectionMode.Orthographic)]
    public void WheelZoomKeepsThePointUnderTheCursor(ProjectionMode projection)
    {
        var camera = NewCamera();
        camera.Projection = projection;
        camera.Yaw = 0.3f;
        camera.Pitch = -0.2f;
        camera.Position = camera.Pivot - camera.Forward * 10f;
        const float aspect = 1.5f;
        var input = NewInput();
        camera.GetProjection(aspect);
        input.SetPointer(0.6f, -0.4f);

        // The world point on the pivot plane that is under the cursor.
        float t = MathF.Tan(camera.FieldOfView * 0.5f);
        var point = camera.Position + (camera.Forward + camera.Right * (0.6f * t * aspect) + camera.Up * (-0.4f * t)) * camera.PivotDistance;
        var before = ToNdc(camera, point, aspect);
        float distanceBefore = camera.PivotDistance;

        input.AddWheel(3f);
        Step(camera, input);

        Assert.True(camera.PivotDistance < distanceBefore);
        var after = ToNdc(camera, point, aspect);
        Assert.True(Vector2.Distance(before, after) < 1e-3f, $"{before} -> {after}");
    }

    [Fact]
    public void MiddleDragPansSoThePivotFollowsTheMouse()
    {
        var camera = NewCamera();
        const float aspect = 4f / 3f;
        var input = NewInput(800, 600);
        camera.GetProjection(aspect);
        var pivot = camera.Pivot;
        var before = ToNdc(camera, pivot, aspect);

        input.SetButton(ViewMouseButton.Middle, true);
        Step(camera, input);
        input.AddMouseDelta(40f, -30f);
        Step(camera, input);

        // 40 px right of 800 is 0.1 of the full NDC width; 30 px up of 600 is 0.1 of the NDC height.
        var after = ToNdc(camera, pivot, aspect);
        Assert.Equal(before.X + 0.1f, after.X, 3);
        Assert.Equal(before.Y + 0.1f, after.Y, 3);
    }

    [Fact]
    public void LeftAndRightButtonsAndKeysDoNotMoveTheMaxCamera()
    {
        var camera = NewCamera();
        var input = NewInput();
        var position = camera.Position;
        input.SetButton(ViewMouseButton.Right, true);
        input.SetKey(ViewKey.W, true);
        Step(camera, input);
        input.AddMouseDelta(30f, 30f);
        Step(camera, input);
        input.SetButton(ViewMouseButton.Right, false);
        input.SetButton(ViewMouseButton.Left, true);
        input.SetKey(ViewKey.Alt, true);
        Step(camera, input);
        input.AddMouseDelta(30f, 30f);
        Step(camera, input);
        Assert.Equal(position, camera.Position);
        Assert.False(camera.IsCapturingMouse);
    }

    [Fact]
    public void FKeyDoesNotFrameInMaxMode()
    {
        var camera = NewCamera();
        camera.FrameBounds(new BoundingBox3(new Vector3(-1), new Vector3(1)));
        camera.Position = new Vector3(50, 50, 50);
        var input = NewInput();
        input.SetKey(ViewKey.F, true);
        Step(camera, input);
        Assert.Equal(new Vector3(50, 50, 50), camera.Position);
    }

    [Fact]
    public void AltMiddleOrbitsAroundTheOrbitCenterKeepingTheDistance()
    {
        var camera = NewCamera();
        var center = new Vector3(1, 2, -3);
        camera.OrbitCenter = center;
        float distance = Vector3.Distance(camera.Position, center);
        var screenBefore = ToNdc(camera, center, 1f);
        var input = NewInput();
        input.SetKey(ViewKey.Alt, true);
        input.SetButton(ViewMouseButton.Middle, true);
        Step(camera, input);
        input.AddMouseDelta(80f, 20f);
        Step(camera, input);

        Assert.True(camera.Yaw != 0f);
        Assert.Equal(distance, Vector3.Distance(camera.Position, center), 2);
        // The center stays where it was on the screen.
        var screenAfter = ToNdc(camera, center, 1f);
        Assert.True(Vector2.Distance(screenBefore, screenAfter) < 1e-3f, $"{screenBefore} -> {screenAfter}");
    }

    [Fact]
    public void OrbitingAnOrthographicPresetTurnsItIntoAUserView()
    {
        var camera = NewCamera();
        camera.SetView(ViewPreset.Top);
        var input = NewInput();
        input.SetKey(ViewKey.Alt, true);
        input.SetButton(ViewMouseButton.Middle, true);
        Step(camera, input);
        input.AddMouseDelta(30f, 0f);
        Step(camera, input);
        Assert.Equal(ViewPreset.User, camera.CurrentView);
        Assert.Equal(ProjectionMode.Orthographic, camera.Projection);
    }

    [Fact]
    public void OrbitingPerspectiveStaysPerspective()
    {
        var camera = NewCamera();
        var input = NewInput();
        input.SetKey(ViewKey.Alt, true);
        input.SetButton(ViewMouseButton.Middle, true);
        Step(camera, input);
        input.AddMouseDelta(30f, 10f);
        Step(camera, input);
        Assert.Equal(ViewPreset.Perspective, camera.CurrentView);
        Assert.Equal(ProjectionMode.Perspective, camera.Projection);
    }

    [Fact]
    public void CtrlAltMiddleDollies()
    {
        var camera = NewCamera();
        var input = NewInput();
        input.SetKey(ViewKey.Alt, true);
        input.SetKey(ViewKey.Ctrl, true);
        input.SetButton(ViewMouseButton.Middle, true);
        Step(camera, input);
        input.AddMouseDelta(0f, -40f);
        Step(camera, input);
        Assert.True(camera.PivotDistance < 10f);
    }

    [Fact]
    public void ZoomExtentsKeepsTheOrientationAndProjection()
    {
        var camera = NewCamera();
        camera.SetView(ViewPreset.Left);
        camera.ZoomExtents(new BoundingBox3(new Vector3(10, 0, 0), new Vector3(12, 2, 2)), 1.5f);
        Assert.Equal(ViewPreset.Left, camera.CurrentView);
        Assert.Equal(ProjectionMode.Orthographic, camera.Projection);
        Assert.True(Near(new Vector3(1, 0, 0), camera.Forward));
        // The center of the box is in the middle of the screen.
        Assert.True(ToNdc(camera, new Vector3(11, 1, 1), 1.5f).Length() < 1e-3f);
    }

    [Fact]
    public void UnityNavigationIsStillTheDefault()
    {
        Assert.Equal(CameraNavigation.Unity, new SceneViewCamera().Navigation);
        Assert.Equal(ProjectionMode.Perspective, new SceneViewCamera().Projection);
    }
}
