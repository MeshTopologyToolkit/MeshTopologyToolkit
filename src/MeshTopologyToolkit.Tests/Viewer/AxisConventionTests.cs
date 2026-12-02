using MeshTopologyToolkit.Viewer;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.Viewer;

public class AxisConventionTests
{
    private static Vector3 Apply(AxisConvention convention, Vector3 v)
        => convention.ToTransform(null)!.Transformer.TransformPosition(v);

    [Fact]
    public void AutoDefersToFileFormat()
    {
        Assert.Null(AxisConvention.Auto.ToTransform(null));
        Assert.Null(AxisConvention.Auto.ToTransform(new SpaceTransform(SpaceTransform.X_ZY, 0.5f)));
    }

    [Fact]
    public void YUpRightIsIdentityRotation()
    {
        var transform = AxisConvention.YUpRight.ToTransform(null)!;
        Assert.False(transform.FlipHandedness);
        Assert.False(transform.FlipFaceIndices);
        Assert.Equal(new Vector3(1, 2, 3), Apply(AxisConvention.YUpRight, new Vector3(1, 2, 3)));
    }

    [Fact]
    public void ZUpRightRotatesUpAxisWithoutMirroring()
    {
        var transform = AxisConvention.ZUpRight.ToTransform(null)!;
        Assert.False(transform.FlipHandedness);
        Assert.False(transform.FlipFaceIndices);
        Assert.Equal(new Vector3(0, 1, 0), Apply(AxisConvention.ZUpRight, Vector3.UnitZ)); // up stays up
        Assert.Equal(new Vector3(0, 0, -1), Apply(AxisConvention.ZUpRight, Vector3.UnitY)); // forward (Quake +Y is left) rotates about X
        Assert.Equal(Vector3.UnitX, Apply(AxisConvention.ZUpRight, Vector3.UnitX));
    }

    [Fact]
    public void LeftHandedConventionsMirrorAndFlipFaces()
    {
        var yUp = AxisConvention.YUpLeft.ToTransform(null)!;
        Assert.True(yUp.FlipHandedness);
        Assert.True(yUp.FlipFaceIndices);
        Assert.Equal(new Vector3(1, 2, -3), Apply(AxisConvention.YUpLeft, new Vector3(1, 2, 3)));

        var zUp = AxisConvention.ZUpLeft.ToTransform(null)!;
        Assert.True(zUp.FlipHandedness);
        Assert.True(zUp.FlipFaceIndices);
        Assert.Equal(new Vector3(0, 1, 0), Apply(AxisConvention.ZUpLeft, Vector3.UnitZ));
        Assert.Equal(new Vector3(0, 0, 1), Apply(AxisConvention.ZUpLeft, Vector3.UnitY));
    }

    [Fact]
    public void OverrideKeepsUnitScaleAndVFlipOfTheFile()
    {
        var transform = AxisConvention.ZUpRight.ToTransform(new SpaceTransform(SpaceTransform.XYZ, 0.0254f, flipV: true))!;
        Assert.Equal(0.0254f, transform.Scale);
        Assert.True(transform.FlipV);
    }

    [Fact]
    public void ApplyToConvertsWholeScene_WindingFollowsHandedness()
    {
        // A triangle on the floor of a Z-up right handed world, counter-clockwise seen from +Z.
        FileContainer MakeRaw()
        {
            var mesh = new UnifiedIndexedMesh("tri");
            mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3>(new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }));
            mesh.AddAttribute(MeshAttributeKey.Normal, new ListMeshVertexAttribute<Vector3>(new[] { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ }));
            mesh.Indices.Add(0);
            mesh.Indices.Add(1);
            mesh.Indices.Add(2);
            mesh.DrawCalls.Add(new MeshDrawCall(0, 0, MeshTopology.TriangleList, 0, 3));
            var content = new FileContainer();
            content.AddSingleMeshScene(mesh);
            return content;
        }

        Vector3 GeometricNormal(FileContainer content)
        {
            var mesh = Assert.IsType<UnifiedIndexedMesh>(content.Meshes[0]);
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
            return Vector3.Cross(p[mesh.Indices[1]] - p[mesh.Indices[0]], p[mesh.Indices[2]] - p[mesh.Indices[0]]);
        }

        var zUp = AxisConvention.ZUpRight.ApplyTo(MakeRaw());
        Assert.True(GeometricNormal(zUp).Y > 0); // still faces up after the rotation

        // Declaring the same data left handed mirrors it; face order is flipped so the surface keeps facing outwards.
        var mirrored = AxisConvention.ZUpLeft.ApplyTo(MakeRaw());
        Assert.True(GeometricNormal(mirrored).Y > 0);
    }
}
