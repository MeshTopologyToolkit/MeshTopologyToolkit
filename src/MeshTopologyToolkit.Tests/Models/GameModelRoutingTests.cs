using MeshTopologyToolkit.Bsp;

namespace MeshTopologyToolkit.Tests.Models;

public class GameModelRoutingTests
{
    [Theory]
    [InlineData("UMD2")]            // Urho3D model
    [InlineData("IDSTxxxx")]        // not a version 10 header
    [InlineData("")]
    public void ForeignMdlFilesAreNotClaimed(string magic)
    {
        var bytes = new byte[400];
        System.Text.Encoding.ASCII.GetBytes(magic).CopyTo(bytes, 0);
        Assert.False(new GameModelFileFormat().TryRead(new InMemoryFileSystemEntry("thing.mdl", bytes), out _));
    }

    [Fact]
    public void TruncatedHalfLifeModelIsRejectedWithoutThrowing()
    {
        var bytes = new byte[300];
        BitConverter.GetBytes(0x54534449).CopyTo(bytes, 0); // "IDST"
        BitConverter.GetBytes(10).CopyTo(bytes, 4);
        BitConverter.GetBytes(5).CopyTo(bytes, 140);        // five bones that are not in the file
        BitConverter.GetBytes(100000).CopyTo(bytes, 144);
        Assert.False(new GameModelFileFormat().TryRead(new InMemoryFileSystemEntry("bad.mdl", bytes), out _));
    }
}
