using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;

namespace MeshTopologyToolkit.Tests.Rigging.Retargeting;

public class MathConventionTests
{
    // three.js a.multiply(b) == Hamilton product a*b: the rotation b is applied first, then a. This is also System.Numerics' operator*.
    [Fact]
    public void QuaternionProduct_IsHamiltonLikeThreeJs()
    {
        var a = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        var b = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
        var v = new Vector3(0, 0, 1);

        var viaProduct = Vector3.Transform(v, a * b);
        var viaSteps = Vector3.Transform(Vector3.Transform(v, b), a);

        Assert.True(Vector3.Distance(viaProduct, viaSteps) < 1e-6f);
        // Expected by hand: b maps +Z to +X, then a (90 degrees about X) leaves +X unchanged.
        Assert.True(Vector3.Distance(viaProduct, Vector3.UnitX) < 1e-6f);

        // Hand-computed Hamilton product components (x, y, z, w) to lock the convention in.
        var p = a * b;
        float s = MathF.Sqrt(0.5f);
        Assert.Equal(0.5f, p.X, 5);
        Assert.Equal(0.5f, p.Y, 5);
        Assert.Equal(0.5f, p.Z, 5);
        Assert.Equal(0.5f, p.W, 5);
        Assert.True(s > 0);
    }

    [Fact]
    public void FromSwing_RotatesFirstDirectionOntoSecond()
    {
        var a = Vector3.Normalize(new Vector3(1, 2, 3));
        var b = Vector3.Normalize(new Vector3(-2, 0.5f, 1));
        Assert.True(Vector3.Distance(Vector3.Transform(a, QuaternionUtils.FromSwing(a, b)), b) < 1e-5f);
    }

    [Fact]
    public void FromSwing_HandlesParallelAndOppositeDirections()
    {
        Assert.Equal(Quaternion.Identity, QuaternionUtils.FromSwing(Vector3.UnitY, Vector3.UnitY));

        var q = QuaternionUtils.FromSwing(Vector3.UnitX, -Vector3.UnitX);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitX, q), -Vector3.UnitX) < 1e-5f);

        q = QuaternionUtils.FromSwing(Vector3.UnitY, -Vector3.UnitY);
        Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, q), -Vector3.UnitY) < 1e-5f);
    }

    [Fact]
    public void RigTransform_CombineAndToLocalAreInverse()
    {
        var parent = new RigTransform(Quaternion.CreateFromYawPitchRoll(0.4f, 0.2f, -0.3f), new Vector3(1, 2, 3), new Vector3(0.5f));
        var child = new RigTransform(Quaternion.CreateFromYawPitchRoll(-0.1f, 0.6f, 0.2f), new Vector3(0.3f, -0.2f, 0.8f), Vector3.One);

        var world = RigTransform.Combine(parent, child);

        Assert.True(Vector3.Distance(parent.ToLocalPosition(world.Position), child.Position) < 1e-5f);
        Assert.True(Quaternion.Dot(parent.ToLocalRotation(world.Rotation), child.Rotation) > 0.99999f);
    }
}
