using System.Numerics;
using System.Text;
using MeshTopologyToolkit.TreeGen;

namespace MeshTopologyToolkit.Tests;

public class TreeGenFileFormatTests
{
    /// <summary>A file of one leaf triangle at two levels of detail, with 1x1 maps.</summary>
    private static byte[] Sample()
    {
        const string header = """
            {"height":2.5,"recipe":{"species":"Test"},"wind":{"strength":0.5,"direction":90,"speed":2,"flutter":1,"flutterHz":3,"rigid":false},
             "capsules":[{"part":"trunk","start":[0,0,0],"end":[0,2,0],"radius":0.25}],
             "materials":[{"name":"leaf","opacity":0.8,"maps":[{"width":1,"height":1},{"width":1,"height":1},{"width":1,"height":1}]}],
             "levels":[{"below":1,"parts":[{"name":"leaf","n":3,"i":3}]},{"below":0.25,"parts":[{"name":"leaf","n":3,"i":3}]}]}
            """;
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes("TGE1"));
        var json = Encoding.UTF8.GetBytes(header);
        writer.Write(json.Length);
        writer.Write(json);
        writer.Write(new byte[] { 10, 20, 30, 255, 128, 128, 255, 255, 200, 100, 0, 255 });
        for (int level = 0; level < 2; level++)
        {
            foreach (var v in new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }) Write(v);
            for (int i = 0; i < 3; i++) Write(Vector3.UnitZ);
            for (int i = 0; i < 3; i++) Write(new Vector3(0.5f, 1.5f, 0.25f));
            for (int i = 0; i < 3; i++)
            {
                writer.Write(0.25f);
                writer.Write(0.75f);
            }
            for (int i = 0; i < 3; i++) writer.Write(new byte[] { 255, 0, 51, 102 });
            for (int i = 0; i < 3; i++) writer.Write(i);
        }
        writer.Flush();
        return stream.ToArray();

        void Write(Vector3 v)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
        }
    }

    [Fact]
    public void ReadsTheDocument()
    {
        var document = TreeGenDocument.Read(new MemoryStream(Sample()));
        Assert.Equal(2.5f, document.Height);
        Assert.Equal(90f, document.Wind.Direction);
        Assert.Equal(3f, document.Wind.FlutterHz);
        Assert.Equal("""{"species":"Test"}""", document.Recipe);
        Assert.Equal(0.25f, Assert.Single(document.Capsules).Radius);
        var material = Assert.Single(document.Materials);
        Assert.Equal(new byte[] { 200, 100, 0, 255 }, material.Orm.Rgba);
        Assert.Equal(2, document.Levels.Count);
        Assert.Equal(0.25f, document.Levels[1].Below);
        var part = Assert.Single(document.Levels[0].Parts);
        Assert.Equal(new Vector3(0.5f, 1.5f, 0.25f), part.Colors[0]);
        Assert.Equal(new[] { 0, 1, 2 }, part.Indices);
        Assert.Equal((byte)51, part.Wind[2]);
    }

    [Fact]
    public void ReadsAsMeshWithLevelsOfDetail()
    {
        var entry = new InMemoryFileSystemEntry("oak.treegen", Sample());
        Assert.True(new TreeGenFileFormat().TryRead(entry, out var content));
        var mesh = Assert.Single(content.Meshes).AsUnified();
        Assert.Equal(new[] { 0, 1 }, mesh.DrawCalls.Select(d => d.LodLevel));
        Assert.Equal(6, mesh.Indices.Count);
        Assert.True(mesh.TryGetAttribute<Vector4>(TreeGenFileFormat.WindAttribute, out var wind));
        Assert.Equal(new Vector4(1f, 0f, 0.2f, 0.4f), wind[0]);
        var material = Assert.Single(content.Materials);
        Assert.Equal(AlphaMode.Mask, material.AlphaMode);
        Assert.True(material.DoubleSided);
        Assert.Equal(3, content.Textures.Count);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(20)]
    [InlineData(-1)]
    [InlineData(1)]
    public void RejectsTruncatedAndLongerFiles(int cut)
    {
        var data = Sample();
        var changed = cut > 0 ? data.AsSpan(0, data.Length - cut).ToArray() : data.Concat(new byte[] { 0 }).ToArray();
        Assert.Throws<InvalidDataException>(() => TreeGenDocument.Read(new MemoryStream(changed)));
    }

    [Theory]
    [InlineData("\"n\":3", "\"n\":2000000000")]
    [InlineData("\"i\":3", "\"i\":4")]
    [InlineData("\"width\":1", "\"width\":100000")]
    [InlineData("\"height\":2.5", "\"height\":\"x\"")]
    [InlineData("\"name\":\"leaf\",\"n\"", "\"name\":\"moss\",\"n\"")]
    public void RejectsBadHeaders(string from, string to)
    {
        var data = Sample();
        int size = BitConverter.ToInt32(data, 4);
        var header = Encoding.UTF8.GetString(data, 8, size);
        Assert.Contains(from, header);
        var json = Encoding.UTF8.GetBytes(header.Replace(from, to));
        var changed = data.Take(4).Concat(BitConverter.GetBytes(json.Length)).Concat(json).Concat(data.Skip(8 + size)).ToArray();
        Assert.Throws<InvalidDataException>(() => TreeGenDocument.Read(new MemoryStream(changed)));
    }
}
