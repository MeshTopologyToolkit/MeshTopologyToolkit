using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class CreationPlaneTests
{
    [Fact]
    public void HitsTheGround()
    {
        var hit = CreationPlane.Intersect(new Vector3(1, 5, 2), Vector3.Normalize(new Vector3(0, -1, 0)), Vector3.UnitY);
        Assert.Equal(new Vector3(1, 0, 2), hit);
    }

    [Fact]
    public void HitsTheFrontAndSidePlanes()
    {
        Assert.Equal(new Vector3(1, 2, 0), CreationPlane.Intersect(new Vector3(1, 2, 10), -Vector3.UnitZ, Vector3.UnitZ));
        Assert.Equal(new Vector3(0, 2, 3), CreationPlane.Intersect(new Vector3(-10, 2, 3), Vector3.UnitX, Vector3.UnitX));
    }

    [Fact]
    public void ObliqueRayLandsOnThePlane()
    {
        var hit = CreationPlane.Intersect(new Vector3(0, 4, 0), Vector3.Normalize(new Vector3(1, -1, 1)), Vector3.UnitY)!.Value;
        Assert.Equal(0f, hit.Y);
        Assert.Equal(4f, hit.X, 4);
        Assert.Equal(4f, hit.Z, 4);
    }

    [Fact]
    public void ParallelOrBackwardRaysMissTheMark()
    {
        Assert.Null(CreationPlane.Intersect(new Vector3(0, 5, 0), Vector3.UnitX, Vector3.UnitY));
        Assert.Null(CreationPlane.Intersect(new Vector3(0, 5, 0), Vector3.UnitY, Vector3.UnitY));
        Assert.Null(CreationPlane.Intersect(Vector3.Zero, Vector3.UnitY, Vector3.Zero));
    }

    [Fact]
    public void SnapRoundsToTheGridInThePlane()
    {
        var hit = CreationPlane.Intersect(new Vector3(1.4f, 5, 2.6f), -Vector3.UnitY, Vector3.UnitY, 0.5f)!.Value;
        Assert.Equal(new Vector3(1.5f, 0, 2.5f), hit);
        var side = CreationPlane.Intersect(new Vector3(7, 1.2f, 2.7f), -Vector3.UnitX, Vector3.UnitX, 1f)!.Value;
        Assert.Equal(new Vector3(0, 1, 3), side);
    }
}
