using System.Numerics;
using MeshTopologyToolkit.Viewer.Camera;

namespace MeshTopologyToolkit.Tests.Viewer;

public class SceneViewCameraTests
{
    private const float Dt = 0.1f;

    private static bool Near(Vector3 a, Vector3 b, float eps = 1e-3f) => Vector3.Distance(a, b) < eps;

    /// <summary>One frame: update the camera, then end the input frame like the host does.</summary>
    private static void Step(SceneViewCamera camera, ViewportInput input, float dt = Dt)
    {
        camera.Update(dt, input);
        input.EndFrame();
    }

    private static (SceneViewCamera Camera, ViewportInput Input) Flying(params ViewKey[] keys)
    {
        var camera = new SceneViewCamera { Position = Vector3.Zero, Yaw = 0.7f, Pitch = -0.3f };
        var input = new ViewportInput();
        input.SetButton(ViewMouseButton.Right, true);
        foreach (var key in keys)
            input.SetKey(key, true);
        return (camera, input);
    }

    [Fact]
    public void ViewMatrixIsInverseOfCameraTransform()
    {
        var camera = new SceneViewCamera { Position = new Vector3(1, 2, 3), Yaw = 0.5f, Pitch = -0.4f, PivotDistance = 7f };
        var world = Matrix4x4.CreateFromQuaternion(camera.Rotation) * Matrix4x4.CreateTranslation(camera.Position);
        var product = camera.GetView() * world;
        Assert.True(Math.Abs(product.M11 - 1) < 1e-4f && Math.Abs(product.M22 - 1) < 1e-4f && Math.Abs(product.M33 - 1) < 1e-4f);
        Assert.True(Near(Vector3.Transform(camera.Position, camera.GetView()), Vector3.Zero));
        // The pivot lies straight ahead: -Z in view space.
        Assert.True(Near(Vector3.Transform(camera.Pivot, camera.GetView()), new Vector3(0, 0, -7)));
    }

    [Fact]
    public void IdentityCameraLooksDownMinusZWithYUp()
    {
        var camera = new SceneViewCamera();
        Assert.True(Near(camera.Forward, -Vector3.UnitZ));
        Assert.True(Near(camera.Right, Vector3.UnitX));
        Assert.True(Near(camera.Up, Vector3.UnitY));
    }

    [Fact]
    public void WMovesAlongForwardAndSMovesBack()
    {
        var (camera, input) = Flying(ViewKey.W);
        var forward = camera.Forward;
        Step(camera, input);
        var delta = camera.Position;
        Assert.True(delta.Length() > 0f);
        Assert.True(Near(Vector3.Normalize(delta), forward));

        var (camera2, input2) = Flying(ViewKey.S);
        Step(camera2, input2);
        Assert.True(Near(Vector3.Normalize(camera2.Position), -forward));
    }

    [Fact]
    public void AAndDStrafe()
    {
        var (camera, input) = Flying(ViewKey.D);
        var right = camera.Right;
        Step(camera, input);
        Assert.True(Near(Vector3.Normalize(camera.Position), right));

        var (camera2, input2) = Flying(ViewKey.A);
        Step(camera2, input2);
        Assert.True(Near(Vector3.Normalize(camera2.Position), -right));
    }

    [Fact]
    public void QAndEMoveVerticallyInCameraSpace()
    {
        var (camera, input) = Flying(ViewKey.E);
        var up = camera.Up;
        Step(camera, input);
        Assert.True(Near(Vector3.Normalize(camera.Position), up));

        var (camera2, input2) = Flying(ViewKey.Q);
        Step(camera2, input2);
        Assert.True(Near(Vector3.Normalize(camera2.Position), -up));
    }

    [Fact]
    public void FlyingWithoutRightButtonDoesNothing()
    {
        var camera = new SceneViewCamera { Position = Vector3.Zero };
        var input = new ViewportInput();
        input.SetKey(ViewKey.W, true);
        Step(camera, input);
        Assert.Equal(Vector3.Zero, camera.Position);
        Assert.False(camera.IsMoving);
    }

    [Fact]
    public void SpeedRampsUpWhileMoving()
    {
        var (camera, input) = Flying(ViewKey.W);
        var before = camera.Position;
        Step(camera, input);
        float firstStep = Vector3.Distance(before, camera.Position);

        for (int i = 0; i < 30; i++)
            Step(camera, input);
        before = camera.Position;
        Step(camera, input);
        float laterStep = Vector3.Distance(before, camera.Position);

        Assert.True(laterStep > firstStep * 2f, $"first {firstStep}, later {laterStep}");
        // Fully ramped: MaxAcceleration times the base speed.
        Assert.Equal(camera.BaseSpeed * camera.MaxAcceleration * Dt, laterStep, 3);
    }

    [Fact]
    public void RampResetsWhenKeysAreReleased()
    {
        var (camera, input) = Flying(ViewKey.W);
        for (int i = 0; i < 30; i++)
            Step(camera, input);
        input.SetKey(ViewKey.W, false);
        Step(camera, input);
        input.SetKey(ViewKey.W, true);
        var before = camera.Position;
        Step(camera, input);
        Assert.True(Vector3.Distance(before, camera.Position) < camera.BaseSpeed * Dt * 1.5f);
    }

    [Fact]
    public void ShiftSlowsTheCameraDownTenTimes()
    {
        var (normal, normalInput) = Flying(ViewKey.W);
        var (slow, slowInput) = Flying(ViewKey.W, ViewKey.Shift);
        Assert.Equal(0.1f, slow.SlowFactor);
        for (int i = 0; i < 5; i++)
        {
            Step(normal, normalInput);
            Step(slow, slowInput);
        }
        Assert.Equal(normal.Position.Length() * 0.1f, slow.Position.Length(), 3);
    }

    [Fact]
    public void WheelWhileFlyingChangesBaseSpeedNotDistance()
    {
        var (camera, input) = Flying();
        float speed = camera.BaseSpeed, distance = camera.PivotDistance;
        input.AddWheel(1f);
        Step(camera, input);
        Assert.True(camera.BaseSpeed > speed);
        Assert.Equal(distance, camera.PivotDistance);
    }

    [Fact]
    public void RightMouseLookChangesYawAndPitch()
    {
        var (camera, input) = Flying();
        camera.Yaw = 0f;
        camera.Pitch = 0f;
        input.AddMouseDelta(100f, 0f);
        Step(camera, input);
        // Mouse right turns right: yaw decreases.
        Assert.Equal(-100f * camera.LookSensitivity, camera.Yaw, 4);
        Assert.Equal(0f, camera.Pitch, 4);

        input.AddMouseDelta(0f, -50f);
        Step(camera, input);
        // Mouse up looks up: pitch increases.
        Assert.Equal(50f * camera.LookSensitivity, camera.Pitch, 4);
    }

    [Fact]
    public void PitchIsClampedToNinetyDegrees()
    {
        var (camera, input) = Flying();
        input.AddMouseDelta(0f, -1_000_000f);
        Step(camera, input);
        Assert.Equal(90f * MathF.PI / 180f, camera.Pitch, 5);
        input.AddMouseDelta(0f, 2_000_000f);
        Step(camera, input);
        Assert.Equal(-90f * MathF.PI / 180f, camera.Pitch, 5);
    }

    [Fact]
    public void TopViewSurvivesALookWithoutJumping()
    {
        var camera = new SceneViewCamera();
        camera.SetView(ViewPreset.Top);
        float before = camera.Pitch;
        var (flying, input) = Flying();
        flying.SetView(ViewPreset.Top);
        input.AddMouseDelta(0f, 0f);
        Step(flying, input);
        Assert.Equal(before, flying.Pitch, 5);
    }

    [Fact]
    public void ChangingTheProjectionUpdatesTheNamedView()
    {
        var camera = new SceneViewCamera();
        camera.SetView(ViewPreset.Top);
        camera.Projection = ProjectionMode.Perspective;
        Assert.Equal(ViewPreset.Perspective, camera.CurrentView);
        camera.Projection = ProjectionMode.Orthographic;
        Assert.Equal(ViewPreset.User, camera.CurrentView);
    }

    [Fact]
    public void MouseMovementWithoutButtonDoesNotLook()
    {
        var camera = new SceneViewCamera();
        var input = new ViewportInput();
        input.AddMouseDelta(100f, 100f);
        Step(camera, input);
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);
    }

    [Fact]
    public void AltLeftDragOrbitsAroundFixedPivot()
    {
        var camera = new SceneViewCamera { Position = new Vector3(0, 1, 6), Yaw = 0.2f, Pitch = -0.2f, PivotDistance = 6f };
        var pivot = camera.Pivot;
        var input = new ViewportInput();
        input.SetKey(ViewKey.Alt, true);
        input.SetButton(ViewMouseButton.Left, true);
        float yaw = camera.Yaw;
        for (int i = 0; i < 10; i++)
        {
            input.AddMouseDelta(20f, 5f);
            Step(camera, input);
        }
        Assert.NotEqual(yaw, camera.Yaw);
        Assert.True(Near(camera.Pivot, pivot, 1e-3f), $"{camera.Pivot} vs {pivot}");
        Assert.Equal(6f, Vector3.Distance(camera.Position, pivot), 3);
    }

    [Fact]
    public void LeftDragWithoutAltDoesNothing()
    {
        var camera = new SceneViewCamera();
        var input = new ViewportInput();
        input.SetButton(ViewMouseButton.Left, true);
        input.AddMouseDelta(50f, 50f);
        Step(camera, input);
        Assert.Equal(0f, camera.Yaw);
        Assert.False(camera.IsMoving);
    }

    [Fact]
    public void MiddleDragPansPerpendicularToForward()
    {
        var camera = new SceneViewCamera { Position = new Vector3(2, 3, 4), Yaw = 0.8f, Pitch = -0.3f, PivotDistance = 10f };
        var forward = camera.Forward;
        var right = camera.Right;
        var start = camera.Position;
        var input = new ViewportInput();
        input.SetButton(ViewMouseButton.Middle, true);
        input.AddMouseDelta(10f, 0f);
        Step(camera, input);

        var moved = camera.Position - start;
        Assert.True(moved.Length() > 0f);
        Assert.True(MathF.Abs(Vector3.Dot(moved, forward)) < 1e-4f);
        // The scene follows the mouse, so dragging right moves the camera left.
        Assert.True(Vector3.Dot(moved, right) < 0f);
        Assert.Equal(forward.X, camera.Forward.X, 5);
        Assert.Equal(10f, camera.PivotDistance, 5);
    }

    [Fact]
    public void MiddleDragDownMovesCameraUp()
    {
        var camera = new SceneViewCamera { Position = Vector3.Zero, PivotDistance = 10f };
        var input = new ViewportInput();
        input.SetButton(ViewMouseButton.Middle, true);
        input.AddMouseDelta(0f, 10f);
        Step(camera, input);
        Assert.True(camera.Position.Y > 0f);
    }

    [Fact]
    public void WheelDollyMovesTowardPivot()
    {
        var camera = new SceneViewCamera { Position = new Vector3(0, 0, 10), PivotDistance = 10f };
        var pivot = camera.Pivot;
        var input = new ViewportInput();
        input.AddWheel(1f);
        Step(camera, input);
        Assert.Equal(9f, camera.PivotDistance, 4);
        Assert.True(Near(camera.Pivot, pivot));
        Assert.True(camera.Position.Z < 10f);
    }

    [Fact]
    public void WheelDollyNeverGoesBelowMinimumDistance()
    {
        var camera = new SceneViewCamera { Position = new Vector3(0, 0, 10), PivotDistance = 10f };
        var input = new ViewportInput();
        for (int i = 0; i < 200; i++)
        {
            input.AddWheel(5f);
            Step(camera, input);
        }
        Assert.True(camera.PivotDistance >= camera.MinPivotDistance);
        Assert.Equal(camera.MinPivotDistance, camera.PivotDistance, 5);
        Assert.False(float.IsNaN(camera.Position.X + camera.Position.Y + camera.Position.Z));
    }

    [Fact]
    public void AltRightDragDollies()
    {
        var camera = new SceneViewCamera { Position = new Vector3(0, 0, 10), PivotDistance = 10f };
        var pivot = camera.Pivot;
        var input = new ViewportInput();
        input.SetKey(ViewKey.Alt, true);
        input.SetButton(ViewMouseButton.Right, true);
        input.AddMouseDelta(-30f, -30f);
        Step(camera, input);
        Assert.True(camera.PivotDistance < 10f);
        Assert.True(Near(camera.Pivot, pivot));
    }

    [Theory]
    [InlineData(16f / 9f)]
    [InlineData(1f)]
    [InlineData(0.5f)]
    public void FrameBoundsPutsWholeBoxInsideFrustum(float aspect)
    {
        var bounds = new BoundingBox3(new Vector3(-2, 0, -1), new Vector3(4, 10, 3));
        var camera = new SceneViewCamera();
        camera.FrameBounds(bounds, aspect);

        var viewProjection = camera.GetView() * camera.GetProjection(aspect);
        foreach (var corner in Corners(bounds))
        {
            var clip = Vector4.Transform(new Vector4(corner, 1f), viewProjection);
            Assert.True(clip.W > 0f, $"corner {corner} behind the camera");
            Assert.True(MathF.Abs(clip.X) <= clip.W && MathF.Abs(clip.Y) <= clip.W, $"corner {corner} outside the frustum: {clip}");
            Assert.True(clip.Z >= 0f && clip.Z <= clip.W, $"corner {corner} outside the depth range: {clip}");
        }
        Assert.True(camera.NearPlane > 0f);
        Assert.True(camera.NearPlane < camera.FarPlane);
    }

    [Fact]
    public void FrameBoundsLooksAtCenterAndScalesWithSize()
    {
        var small = new SceneViewCamera();
        small.FrameBounds(new BoundingBox3(new Vector3(-0.01f), new Vector3(0.01f)));
        var large = new SceneViewCamera();
        var bounds = new BoundingBox3(new Vector3(100, 100, 100), new Vector3(300, 300, 300));
        large.FrameBounds(bounds);

        Assert.True(Near(large.Pivot, new Vector3(200, 200, 200), 1e-2f));
        Assert.True(large.BaseSpeed > small.BaseSpeed * 1000f);
        Assert.True(large.FarPlane > small.FarPlane * 1000f);
        Assert.True(small.NearPlane < 0.01f);
        Assert.True(small.NearPlane < small.FarPlane);
        // 3/4 view from above.
        Assert.True(large.Position.Y > 200f);
    }

    [Fact]
    public void FrameBoundsWithEmptyBoundsFallsBackToUnitScene()
    {
        var camera = new SceneViewCamera();
        camera.FrameBounds(BoundingBox3.Empty);
        Assert.False(float.IsNaN(camera.Position.X));
        Assert.True(camera.PivotDistance > 0f);
        Assert.True(camera.NearPlane < camera.FarPlane);
    }

    [Fact]
    public void FKeyReframesLastBounds()
    {
        var bounds = new BoundingBox3(new Vector3(-1, -1, -1), new Vector3(1, 1, 1));
        var camera = new SceneViewCamera();
        camera.FrameBounds(bounds);
        var framed = camera.Position;

        camera.Position = new Vector3(50, 50, 50);
        camera.Yaw = 2f;
        var input = new ViewportInput();
        input.SetKey(ViewKey.F, true);
        Step(camera, input);

        Assert.True(Near(camera.Position, framed, 1e-3f));
        Assert.True(camera.IsMoving);
    }

    [Fact]
    public void FKeyWithoutBoundsDoesNothing()
    {
        var camera = new SceneViewCamera { Position = new Vector3(5, 5, 5) };
        var input = new ViewportInput();
        input.SetKey(ViewKey.F, true);
        Step(camera, input);
        Assert.Equal(new Vector3(5, 5, 5), camera.Position);
    }

    [Fact]
    public void ResetReturnsToFramedPose()
    {
        var camera = new SceneViewCamera();
        camera.FrameBounds(new BoundingBox3(new Vector3(-3), new Vector3(3)));
        var framed = camera.Position;
        camera.Position += new Vector3(10, 0, 0);
        camera.Yaw = 1f;
        camera.Reset();
        Assert.True(Near(camera.Position, framed));
    }

    [Fact]
    public void ResetWithoutBoundsRestoresDefaults()
    {
        var camera = new SceneViewCamera { Position = new Vector3(9, 9, 9), Yaw = 1f, Pitch = 0.5f };
        camera.Reset();
        Assert.Equal(0f, camera.Yaw);
        Assert.Equal(0f, camera.Pitch);
        Assert.Equal(0.1f, camera.NearPlane);
        Assert.Equal(1000f, camera.FarPlane);
    }

    [Fact]
    public void IsMovingFollowsActivity()
    {
        var camera = new SceneViewCamera { Position = Vector3.Zero };
        var input = new ViewportInput();
        Step(camera, input);
        Assert.False(camera.IsMoving);

        input.SetButton(ViewMouseButton.Right, true);
        input.SetKey(ViewKey.W, true);
        Step(camera, input);
        Assert.True(camera.IsMoving);

        input.SetKey(ViewKey.W, false);
        input.SetButton(ViewMouseButton.Right, false);
        Step(camera, input);
        Assert.False(camera.IsMoving);

        input.AddWheel(1f);
        Step(camera, input);
        Assert.True(camera.IsMoving);
        Step(camera, input);
        Assert.False(camera.IsMoving);
    }

    [Fact]
    public void IsCapturingMouseOnlyDuringDrag()
    {
        var camera = new SceneViewCamera();
        var input = new ViewportInput();
        input.SetButton(ViewMouseButton.Right, true);
        Step(camera, input);
        Assert.True(camera.IsCapturingMouse);
        input.SetButton(ViewMouseButton.Right, false);
        Step(camera, input);
        Assert.False(camera.IsCapturingMouse);
    }

    [Fact]
    public void ProjectionUsesFieldOfViewAndPlanes()
    {
        var camera = new SceneViewCamera { FieldOfView = MathF.PI / 3f };
        var expected = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 2f, camera.NearPlane, camera.FarPlane);
        Assert.Equal(expected, camera.GetProjection(2f));
    }

    // ---- ViewportInput ----

    [Fact]
    public void PressedEdgeIsClearedByEndFrameButKeyStaysDown()
    {
        var input = new ViewportInput();
        input.SetKey(ViewKey.F, true);
        Assert.True(input.WasKeyPressed(ViewKey.F));
        Assert.True(input.IsKeyDown(ViewKey.F));
        input.EndFrame();
        Assert.False(input.WasKeyPressed(ViewKey.F));
        Assert.True(input.IsKeyDown(ViewKey.F));

        // Key repeat (a second "down" while held) is not a new press.
        input.SetKey(ViewKey.F, true);
        Assert.False(input.WasKeyPressed(ViewKey.F));
        input.SetKey(ViewKey.F, false);
        input.SetKey(ViewKey.F, true);
        Assert.True(input.WasKeyPressed(ViewKey.F));
    }

    [Fact]
    public void ButtonEdgesAndDeltasAreZeroedByEndFrame()
    {
        var input = new ViewportInput();
        input.SetButton(ViewMouseButton.Middle, true);
        input.AddMouseDelta(3f, 4f);
        input.AddMouseDelta(1f, 1f);
        input.AddWheel(2f);
        Assert.True(input.WasButtonPressed(ViewMouseButton.Middle));
        Assert.Equal(4f, input.MouseDeltaX);
        Assert.Equal(5f, input.MouseDeltaY);
        Assert.Equal(2f, input.WheelDelta);

        input.EndFrame();
        Assert.False(input.WasButtonPressed(ViewMouseButton.Middle));
        Assert.True(input.IsButtonDown(ViewMouseButton.Middle));
        Assert.Equal(0f, input.MouseDeltaX);
        Assert.Equal(0f, input.MouseDeltaY);
        Assert.Equal(0f, input.WheelDelta);
    }

    [Fact]
    public void ClearReleasesEverything()
    {
        var input = new ViewportInput();
        input.SetKey(ViewKey.W, true);
        input.SetKey(ViewKey.Shift, true);
        input.SetButton(ViewMouseButton.Right, true);
        input.AddMouseDelta(1f, 1f);
        input.AddWheel(1f);
        input.Clear();
        foreach (var key in Enum.GetValues<ViewKey>())
        {
            Assert.False(input.IsKeyDown(key));
            Assert.False(input.WasKeyPressed(key));
        }
        foreach (var button in Enum.GetValues<ViewMouseButton>())
        {
            Assert.False(input.IsButtonDown(button));
            Assert.False(input.WasButtonPressed(button));
        }
        Assert.Equal(0f, input.MouseDeltaX);
        Assert.Equal(0f, input.WheelDelta);
    }

    private static IEnumerable<Vector3> Corners(BoundingBox3 b)
    {
        foreach (var x in new[] { b.Min.X, b.Max.X })
            foreach (var y in new[] { b.Min.Y, b.Max.Y })
                foreach (var z in new[] { b.Min.Z, b.Max.Z })
                    yield return new Vector3(x, y, z);
    }
}
