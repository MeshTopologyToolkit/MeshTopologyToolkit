using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class CoordinateConventionTests
{
    public static IEnumerable<object[]> Presets => CoordinateConvention.Presets.Select(p => new object[] { p });

    public static IEnumerable<object[]> Orders => Enum.GetValues<EulerOrder>().Select(o => new object[] { o });

    private static void AssertClose(Vector3 expected, Vector3 actual, float tolerance = 1e-4f) =>
        Assert.True((expected - actual).Length() < tolerance, $"expected {expected} but was {actual}");

    private static void AssertSameRotation(Quaternion a, Quaternion b) =>
        Assert.True(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))) > 1 - 1e-4f, $"{a} != {b}");

    [Theory]
    [MemberData(nameof(Presets))]
    public void PositionRoundTrips(CoordinateConvention convention)
    {
        var p = new Vector3(1.5f, -2.25f, 3.75f);
        AssertClose(p, convention.FromDisplayPosition(convention.ToDisplayPosition(p)));
    }

    [Fact]
    public void UnityIsYUpLeftHanded()
    {
        var unity = CoordinateConvention.Unity;
        Assert.True(unity.IsLeftHanded);
        Assert.Equal(1, unity.UpAxis);
        // Canonical up stays up, canonical forward (-Z in glTF) becomes +Z.
        AssertClose(Vector3.UnitY, unity.ToDisplayDirection(Vector3.UnitY));
        AssertClose(Vector3.UnitZ, unity.ToDisplayDirection(-Vector3.UnitZ));
    }

    [Fact]
    public void MaxIsZUpRightHanded()
    {
        var max = CoordinateConvention.Max3ds;
        Assert.False(max.IsLeftHanded);
        Assert.Equal(2, max.UpAxis);
        AssertClose(Vector3.UnitZ, max.ToDisplayDirection(Vector3.UnitY));
    }

    [Fact]
    public void UnrealIsCentimeters()
    {
        AssertClose(new Vector3(0, 0, 100), CoordinateConvention.Unreal.ToDisplayPosition(Vector3.UnitY));
        Assert.True(CoordinateConvention.Unreal.IsLeftHanded);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void UpAxisMatchesCanonicalUp(CoordinateConvention convention)
    {
        var display = convention.ToDisplayDirection(Vector3.UnitY);
        Assert.Equal(1f, display[convention.UpAxis], 4);
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void EulerRoundTripsInEveryOrder(EulerOrder order)
    {
        foreach (var degrees in new[]
        {
            new Vector3(10, 20, 30), new Vector3(-45, 80, 15), new Vector3(170, -35, 120), new Vector3(0, 0, 0), new Vector3(30, 0, 0),
        })
        {
            var m = CoordinateConvention.FromEuler(degrees * (MathF.PI / 180f), order);
            var back = CoordinateConvention.ToEuler(m, order) * (180f / MathF.PI);
            var again = CoordinateConvention.FromEuler(back * (MathF.PI / 180f), order);
            for (int i = 0; i < 3; ++i)
                for (int j = 0; j < 3; ++j)
                    Assert.Equal(m[i, j], again[i, j], 4);
        }
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void EulerAtGimbalLockStillReproducesTheRotation(EulerOrder order)
    {
        var m = CoordinateConvention.FromEuler(new Vector3(20, 90, 40) * (MathF.PI / 180f), order);
        var again = CoordinateConvention.FromEuler(CoordinateConvention.ToEuler(m, order), order);
        for (int i = 0; i < 3; ++i)
            for (int j = 0; j < 3; ++j)
                Assert.Equal(m[i, j], again[i, j], 3);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void DisplayEulerRoundTrips(CoordinateConvention convention)
    {
        var q = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.4f, -0.7f, 1.1f));
        AssertSameRotation(q, convention.FromDisplayEuler(convention.ToDisplayEuler(q)));
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void TypedEulerKeepsTheValuesTheUserTyped(CoordinateConvention convention)
    {
        var typed = new Vector3(10, 20, 30);
        var shown = convention.ToDisplayEuler(convention.FromDisplayEuler(typed));
        AssertClose(typed, shown, 1e-2f);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void RotatingAPointAgreesInBothSpaces(CoordinateConvention convention)
    {
        // Rotating canonically, then viewing the result, equals viewing the point and rotating by the displayed Euler angles.
        var q = Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(0.3f, 0.5f, -0.9f));
        var p = new Vector3(1, 2, 3);
        var expected = convention.ToDisplayDirection(Vector3.Transform(p, q));

        var euler = convention.ToDisplayEuler(q);
        var m = CoordinateConvention.FromEuler(euler * (MathF.PI / 180f), convention.EulerOrder);
        var d = convention.ToDisplayDirection(p);
        var actual = new Vector3(
            m[0, 0] * d.X + m[0, 1] * d.Y + m[0, 2] * d.Z,
            m[1, 0] * d.X + m[1, 1] * d.Y + m[1, 2] * d.Z,
            m[2, 0] * d.X + m[2, 1] * d.Y + m[2, 2] * d.Z);
        AssertClose(expected, actual);
    }

    [Theory]
    [MemberData(nameof(Presets))]
    public void ExportTransformAgreesWithDisplay(CoordinateConvention convention)
    {
        var export = convention.ToExportTransform();
        Assert.Equal(convention.IsLeftHanded, export.FlipFaceIndices);
        var p = new Vector3(1, -2, 3);
        AssertClose(convention.ToDisplayPosition(p), export.Transformer.TransformPosition(p));
    }

    [Fact]
    public void RejectsAxesThatAreNotDistinct()
    {
        Assert.Throws<ArgumentException>(() => new CoordinateConvention("bad", Vector3.UnitX, Vector3.UnitX, Vector3.UnitZ, EulerOrder.XYZ, 1f, 1));
    }
}
