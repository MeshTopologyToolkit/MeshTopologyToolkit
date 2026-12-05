using MeshTopologyToolkit.Bsp;

namespace MeshTopologyToolkit.Tests.Models;

public class SourceMdlRejectionTests
{
    private static byte[] Header(int version, int length = 400)
    {
        var d = new byte[length];
        d[0] = (byte)'I'; d[1] = (byte)'D'; d[2] = (byte)'S'; d[3] = (byte)'T';
        BitConverter.GetBytes(version).CopyTo(d, 4);
        return d;
    }

    private static bool Read(byte[] data)
        => new GameModelFileFormat().TryReadModel(new InMemoryFileSystemEntry("test.mdl", data), out _);

    [Fact]
    public void SourceVersionsAreRecognised()
    {
        Assert.True(SourceMdlReader.IsSource(Header(44)));
        Assert.True(SourceMdlReader.IsSource(Header(49)));
        Assert.False(SourceMdlReader.IsSource(Header(10)));
        Assert.False(SourceMdlReader.IsSource(Header(50)));
        Assert.False(SourceMdlReader.IsSource(Header(48, 100)));
    }

    [Fact]
    public void ModelWithoutCompanionFilesIsRejected() => Assert.False(Read(Header(48)));

    [Fact]
    public void GarbageBoneTableIsRejectedWithoutThrowing()
    {
        var d = Header(48);
        BitConverter.GetBytes(100000).CopyTo(d, 156);
        BitConverter.GetBytes(99999999).CopyTo(d, 160);
        Assert.False(Read(d));
    }
}
