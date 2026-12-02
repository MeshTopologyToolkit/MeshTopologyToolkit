using System.Numerics;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Tests.Viewer;

public class AxisGizmoTests
{
    private static Vector3 Tip(List<GizmoSegment> segments, Vector4 color)
        => segments.First(s => s.Color == color).To;

    private static Vector3 Origin => new(0, 0, -AxisGizmo.Distance);

    [Fact]
    public void ProducesAxesStubsAndLetters()
    {
        var segments = AxisGizmo.Build(Matrix4x4.Identity);
        // 3 axes + 3 negative stubs + X(2) + Y(3) + Z(3) strokes.
        Assert.Equal(14, segments.Count);
    }

    [Fact]
    public void IdentityViewPointsXRightYUpZTowardViewer()
    {
        var segments = AxisGizmo.Build(Matrix4x4.Identity);

        var x = Tip(segments, AxisGizmo.XColor) - Origin;
        var y = Tip(segments, AxisGizmo.YColor) - Origin;
        var z = Tip(segments, AxisGizmo.ZColor) - Origin;

        Assert.Equal(new Vector3(1, 0, 0), x);
        Assert.Equal(new Vector3(0, 1, 0), y);
        Assert.Equal(new Vector3(0, 0, 1), z); // +Z is toward the viewer (view space looks down -Z)
    }

    [Fact]
    public void FollowsTheCameraRotationAndIgnoresItsPosition()
    {
        // Camera yawed 90 degrees: it looks along world -X and its right vector is world -Z, so +Z points to the left.
        var camera = Matrix4x4.CreateFromYawPitchRoll(MathF.PI / 2, 0, 0);
        camera.Translation = new Vector3(5, 6, 7);
        Matrix4x4.Invert(camera, out var view);

        var segments = AxisGizmo.Build(view);
        var x = Tip(segments, AxisGizmo.XColor) - Origin;
        var z = Tip(segments, AxisGizmo.ZColor) - Origin;

        Assert.Equal(0f, x.X, 4);
        Assert.Equal(1f, x.Z, 4); // world +X points toward the viewer, so -X is in front
        Assert.Equal(-1f, z.X, 4);
        Assert.Equal(0f, z.Z, 4);
    }

    [Fact]
    public void EverythingFitsInTheOrthographicVolume()
    {
        foreach (var yaw in new[] { 0f, 0.7f, 2f, 4f })
        foreach (var pitch in new[] { -1f, 0f, 1f })
        {
            Matrix4x4.Invert(Matrix4x4.CreateFromYawPitchRoll(yaw, pitch, 0), out var view);
            foreach (var s in AxisGizmo.Build(view))
            foreach (var p in new[] { s.From, s.To })
            {
                var clip = Vector4.Transform(new Vector4(p, 1), AxisGizmo.Projection);
                Assert.InRange(clip.X, -1f, 1f);
                Assert.InRange(clip.Y, -1f, 1f);
                Assert.InRange(clip.Z / clip.W, -1f, 1f);
            }
        }
    }

    [Fact]
    public void LettersFaceTheCamera()
    {
        // Glyph strokes are laid out in the view plane: constant view-space depth for each letter.
        Matrix4x4.Invert(Matrix4x4.CreateFromYawPitchRoll(0.6f, 0.4f, 0), out var view);
        var segments = AxisGizmo.Build(view);
        foreach (var color in new[] { AxisGizmo.XColor, AxisGizmo.YColor, AxisGizmo.ZColor })
        {
            var letter = segments.Skip(0).Where(s => s.Color == color).Skip(2).ToList(); // skip axis and stub
            Assert.NotEmpty(letter);
            Assert.All(letter, s => Assert.Equal(letter[0].From.Z, s.From.Z, 5));
            Assert.All(letter, s => Assert.Equal(letter[0].From.Z, s.To.Z, 5));
        }
    }
}
