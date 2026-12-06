using System.IO.Compression;
using MeshTopologyToolkit.Blend;

namespace MeshTopologyToolkit.Tests.Blend;

public class BlendContainerTests
{
    internal static byte[] ReadSample(string resource)
    {
        var entry = StreamFileSystemEntry.FromEmbeddedResource("MeshTopologyToolkit.Tests.samples." + resource);
        using var stream = entry.OpenRead()!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    [Fact]
    public void ParsesHeaderAndSchemaOfBlender42File()
    {
        var file = BlendFile.Parse(ReadSample("primitives.TangentFaces.blend"));

        Assert.Equal(402, file.Version);
        Assert.Equal(8, file.PointerSize);
        Assert.False(file.Header.BigEndian);

        var mesh = file.Sdna.FindStruct("Mesh");
        Assert.NotNull(mesh);
        Assert.NotNull(mesh!.FindField(new[] { "verts_num", "totvert" }));
        Assert.NotNull(file.Sdna.FindStruct("Object"));
        Assert.NotNull(file.Sdna.FindStruct("Material"));
    }

    [Fact]
    public void ListsIdBlocksAndResolvesPointers()
    {
        var file = BlendFile.Parse(ReadSample("primitives.TangentFaces.blend"));

        var objects = file.Ids("OB").ToList();
        Assert.NotEmpty(objects);
        var meshObject = objects.First(o => o.Deref("data") is { TypeName: "Mesh" });
        var mesh = meshObject.Deref("data")!.Value;
        Assert.True(mesh.GetInt("verts_num", "totvert") > 0);
        Assert.True(mesh.GetInt("faces_num", "totpoly") > 0);
        Assert.False(string.IsNullOrEmpty(meshObject.IdName));
        Assert.Equal(3, meshObject.GetFloats("loc").Length);
    }

    [Fact]
    public void ParsesBlender5HeaderWithLargeBlockHeaders()
    {
        var file = BlendFile.Parse(ReadSample("blend.ngon_materials.blend"));

        Assert.True(file.Version >= 500);
        Assert.Equal(1, file.Header.FormatVersion);
        Assert.Equal(17, file.Header.HeaderSize);
        Assert.Equal(8, file.PointerSize);
        var mesh = Assert.Single(file.Ids("ME"), m => m.IdName == "MainMesh");
        Assert.Equal(13, mesh.GetInt("verts_num", "totvert"));
        Assert.Equal(7, mesh.GetInt("faces_num", "totpoly"));
        Assert.Equal(29, mesh.GetInt("corners_num", "totloop"));
    }

    [Fact]
    public void ReadsZstdCompressedFile()
    {
        var raw = ReadSample("blend.ngon_materials_compressed.blend");
        Assert.Equal(0x28, raw[0]); // zstd magic
        var file = BlendFile.Parse(raw, out var compressed);

        Assert.True(compressed);
        Assert.Equal(13, Assert.Single(file.Ids("ME"), m => m.IdName == "MainMesh").GetInt("verts_num", "totvert"));
    }

    [Fact]
    public void ReadsGzipCompressedFile()
    {
        var plain = ReadSample("primitives.TangentFaces.blend");
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, true))
            gzip.Write(plain, 0, plain.Length);

        var file = BlendFile.Parse(packed.ToArray(), out var compressed);
        Assert.True(compressed);
        Assert.Equal(402, file.Version);
    }

    [Fact]
    public void RejectsGarbageTruncatedAndOldFiles()
    {
        Assert.False(BlendFile.LooksLikeBlend(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
        Assert.Throws<InvalidDataException>(() => BlendFile.Parse(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13 }));

        var plain = ReadSample("primitives.TangentFaces.blend");
        Assert.Throws<InvalidDataException>(() => BlendFile.Parse(plain.Take(plain.Length / 2).ToArray()));

        var old = (byte[])plain.Clone();
        old[9] = (byte)'2'; old[10] = (byte)'7'; old[11] = (byte)'9'; // pretend 2.79
        Assert.Throws<InvalidDataException>(() => BlendFile.Parse(old));
    }

    [Fact]
    public void FormatReturnsFalseForNonBlendData()
    {
        var format = new BlendFileFormat();
        var entry = new InMemoryFileSystemEntry("junk.blend", new byte[] { 1, 2, 3 });
        Assert.False(format.TryRead(entry, out _));
    }
}
