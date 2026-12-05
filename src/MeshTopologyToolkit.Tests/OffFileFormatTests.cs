using MeshTopologyToolkit.Off;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Tests;

public class OffFileFormatTests
{
    private static bool TryReadText(string text, out FileContainer content)
        => new ObjectFileFormat().TryRead(new InMemoryFileSystemEntry("test.off", Encoding.UTF8.GetBytes(text)), out content);

    private static bool TryReadBytes(byte[] bytes, out FileContainer content)
        => new ObjectFileFormat().TryRead(new InMemoryFileSystemEntry("test.off", bytes), out content);

    private static IMesh Mesh(FileContainer content) => Assert.Single(content.Meshes);

    private static List<Vector3> CornerPositions(IMesh mesh)
    {
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var indices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        return indices.Select(i => positions[i]).ToList();
    }

    private static double Area(IMesh mesh)
    {
        var corners = CornerPositions(mesh);
        double area = 0;
        foreach (var draw in mesh.DrawCalls.Where(d => d.Type == MeshTopology.TriangleList))
            for (int i = draw.StartIndex; i + 2 < draw.StartIndex + draw.NumIndices; i += 3)
                area += Vector3.Cross(corners[i + 1] - corners[i], corners[i + 2] - corners[i]).Length() * 0.5;
        return area;
    }

    private static int TriangleCount(IMesh mesh) => mesh.DrawCalls.Where(d => d.Type == MeshTopology.TriangleList).Sum(d => d.NumIndices / 3);

    [Fact]
    public void ReadsSamplePolyhedron()
    {
        Assert.True(new ObjectFileFormat().TryRead(StreamFileSystemEntry.FromEmbeddedResource(GetType().Namespace + ".samples.primitives.abstr.off"), out var content));
        var mesh = Mesh(content);
        Assert.Equal(36, mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Count);
        // 20 faces of five and more vertices.
        Assert.True(TriangleCount(mesh) > 20 * 2);
        Assert.True(Area(mesh) > 0);
        Assert.Single(content.Scenes);
    }

    [Fact]
    public void ReadsPlainOffWithCommentsAndCountsOnTheHeaderLine()
    {
        Assert.True(TryReadText("OFF 4 2 0 # counts\n# a comment line\n0 0 0\n1 0 0 # corner\n1 1 0\n0 1 0\n3 0 1 2\n3 0 2 3\n", out var content));
        var mesh = Mesh(content);
        Assert.Equal(2, TriangleCount(mesh));
        Assert.Equal(1.0, Area(mesh), 5);
    }

    [Fact]
    public void ReadsWithoutEdgeCount()
    {
        Assert.True(TryReadText("OFF\n3 1\n0 0 0\n1 0 0\n0 1 0\n3 0 1 2\n", out var content));
        Assert.Equal(1, TriangleCount(Mesh(content)));
    }

    [Fact]
    public void TriangulatesQuadsAndConcavePolygons()
    {
        // An L shape: area 3.
        Assert.True(TryReadText("OFF\n6 1 0\n0 0 0\n2 0 0\n2 1 0\n1 1 0\n1 2 0\n0 2 0\n6 0 1 2 3 4 5\n", out var content));
        var mesh = Mesh(content);
        Assert.Equal(4, TriangleCount(mesh));
        Assert.Equal(3.0, Area(mesh), 4);
    }

    [Fact]
    public void PolygonsKeepTheirWinding()
    {
        Assert.True(TryReadText("OFF\n4 1 0\n0 0 0\n1 0 0\n1 1 0\n0 1 0\n4 0 1 2 3\n", out var content));
        var corners = CornerPositions(Mesh(content));
        for (int i = 0; i < corners.Count; i += 3)
            Assert.True(Vector3.Cross(corners[i + 1] - corners[i], corners[i + 2] - corners[i]).Z > 0);
    }

    [Fact]
    public void ReadsNormalsColorsAndTexCoords()
    {
        Assert.True(TryReadText("STCNOFF\n3 1 0\n0 0 0  0 0 1  1 0 0 1  0 0\n1 0 0  0 0 1  0 1 0 1  1 0\n0 1 0  0 0 1  0 0 1 1  0 1\n3 0 1 2\n", out var content));
        var mesh = Mesh(content);
        Assert.Equal(new Vector3(0, 0, 1), mesh.GetAttribute<Vector3>(MeshAttributeKey.Normal)[0]);
        Assert.Equal(new Vector2(1, 0), mesh.GetAttribute<Vector2>(MeshAttributeKey.TexCoord)[1]);
        var colors = mesh.GetAttribute<Vector4>(MeshAttributeKey.Color);
        Assert.Equal(new Vector4(0, 0, 1, 1), colors[2]);
    }

    [Fact]
    public void ReadsVertexColorsOfThreeIntegers()
    {
        Assert.True(TryReadText("COFF\n3 1 0\n0 0 0 255 0 0\n1 0 0 0 255 0\n0 1 0 0 0 255\n3 0 1 2\n", out var content));
        var colors = Mesh(content).GetAttribute<Vector4>(MeshAttributeKey.Color);
        Assert.Equal(new Vector4(1, 0, 0, 1), colors[0]);
        Assert.Equal(new Vector4(0, 1, 0, 1), colors[1]);
    }

    [Fact]
    public void ReadsFaceColorsOfIntegersAndFloats()
    {
        Assert.True(TryReadText("OFF\n4 2 0\n0 0 0\n1 0 0\n1 1 0\n0 1 0\n3 0 1 2 255 0 0\n3 0 2 3 0.0 0.5 1.0 0.25\n", out var content));
        var mesh = Mesh(content);
        var colors = mesh.GetAttribute<Vector4>(MeshAttributeKey.Color);
        var indices = mesh.GetAttributeIndices(MeshAttributeKey.Color);
        Assert.Equal(new Vector4(1, 0, 0, 1), colors[indices[0]]);
        Assert.Equal(new Vector4(0, 0.5f, 1, 0.25f), colors[indices[3]]);
    }

    [Fact]
    public void ReadsHomogeneousCoordinates()
    {
        Assert.True(TryReadText("4OFF\n3 1 0\n2 0 0 2\n0 4 0 2\n0 0 6 2\n3 0 1 2\n", out var content));
        var positions = Mesh(content).GetAttribute<Vector3>(MeshAttributeKey.Position);
        Assert.Equal(new Vector3(1, 0, 0), positions[0]);
        Assert.Equal(new Vector3(0, 2, 0), positions[1]);
        Assert.Equal(new Vector3(0, 0, 3), positions[2]);
    }

    [Fact]
    public void ReadsHigherDimensionsUsingTheFirstThreeCoordinates()
    {
        Assert.True(TryReadText("nOFF\n4\n3 1 0\n1 2 3 9\n4 5 6 9\n7 8 9 9\n3 0 1 2\n", out var content));
        var positions = Mesh(content).GetAttribute<Vector3>(MeshAttributeKey.Position);
        Assert.Equal(new Vector3(4, 5, 6), positions[1]);
    }

    [Fact]
    public void FacesOfOneOrTwoVerticesAreLinesAndPoints()
    {
        Assert.True(TryReadText("OFF\n3 3 0\n0 0 0\n1 0 0\n0 1 0\n3 0 1 2\n2 0 1\n1 2\n", out var content));
        var mesh = Mesh(content);
        Assert.Contains(mesh.DrawCalls, d => d.Type == MeshTopology.TriangleList && d.NumIndices == 3);
        Assert.Contains(mesh.DrawCalls, d => d.Type == MeshTopology.LineList && d.NumIndices == 2);
        Assert.Contains(mesh.DrawCalls, d => d.Type == MeshTopology.Points && d.NumIndices == 1);
    }

    [Fact]
    public void FileWithoutFacesIsAPointCloud()
    {
        Assert.True(TryReadText("OFF\n2 0 0\n0 0 0\n1 1 1\n", out var content));
        Assert.Contains(Mesh(content).DrawCalls, d => d.Type == MeshTopology.Points && d.NumIndices == 2);
    }

    [Fact]
    public void ReadsBinaryOff()
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("OFF BINARY\n"));
        void Int(int v) { var b = BitConverter.GetBytes(v); Array.Reverse(b); bytes.AddRange(b); }
        void Float(float v) { var b = BitConverter.GetBytes(v); Array.Reverse(b); bytes.AddRange(b); }
        Int(3); Int(1); Int(0);
        foreach (var v in new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) })
        {
            Float(v.X); Float(v.Y); Float(v.Z);
        }
        Int(3); Int(0); Int(1); Int(2);
        Int(4); Float(1); Float(0); Float(0); Float(1);

        Assert.True(TryReadBytes(bytes.ToArray(), out var content));
        var mesh = Mesh(content);
        Assert.Equal(1, TriangleCount(mesh));
        Assert.Equal(0.5, Area(mesh), 5);
        Assert.Equal(new Vector4(1, 0, 0, 1), mesh.GetAttribute<Vector4>(MeshAttributeKey.Color)[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("OFF")]
    [InlineData("OFF\n3 1 0\n0 0 0\n1 0 0\n")]
    [InlineData("OFF\n3 1 0\n0 0 0\n1 0 0\n0 1 0\n3 0 1 7\n")]
    [InlineData("OFF\n3 1 0\n0 0 0\n1 0 0\n0 1 0\n3 0 1\n")]
    [InlineData("OFF\n-3 1 0\n")]
    [InlineData("OFF\n3 1 0\n0 0 abc\n1 0 0\n0 1 0\n3 0 1 2\n")]
    [InlineData("XOFF\n0 0 0\n")]
    [InlineData("OFF\n999999999 999999999 0\n")]
    public void MalformedFilesAreRejected(string text)
    {
        Assert.False(TryReadText(text, out _));
    }

    [Fact]
    public void TruncatedBinaryFileIsRejected()
    {
        var bytes = Encoding.ASCII.GetBytes("OFF BINARY\n").Concat(new byte[] { 0, 0, 0, 3, 0, 0, 0, 1, 0, 0, 0, 0, 1, 2, 3 }).ToArray();
        Assert.False(TryReadBytes(bytes, out _));
    }

    [Fact]
    public void WriteAndReadRoundTrip()
    {
        Assert.True(TryReadText("STCNOFF\n3 1 0\n0 0 0  0 0 1  1 0 0 1  0 0\n1 0 0  0 0 1  0 1 0 1  1 0\n0 1 0  0 0 1  0 0 1 1  0 1\n3 0 1 2\n", out var content));

        var stream = new MemoryStream();
        Assert.True(new ObjectFileFormat().TryWrite(new StreamFileSystemEntry(() => stream, "out.off"), content));
        var text = Encoding.UTF8.GetString(stream.ToArray());
        Assert.StartsWith("STCNOFF", text);

        Assert.True(TryReadText(text, out var again));
        var a = Mesh(content);
        var b = Mesh(again);
        Assert.Equal(CornerPositions(a), CornerPositions(b));
        Assert.Equal(a.GetAttribute<Vector2>(MeshAttributeKey.TexCoord).ToList(), b.GetAttribute<Vector2>(MeshAttributeKey.TexCoord).ToList());
        Assert.Equal(a.GetAttribute<Vector4>(MeshAttributeKey.Color).ToList(), b.GetAttribute<Vector4>(MeshAttributeKey.Color).ToList());
    }

    [Fact]
    public void WriterAppliesNodeTransformsAndMergesMeshes()
    {
        Assert.True(TryReadText("OFF\n3 1 0\n0 0 0\n1 0 0\n0 1 0\n3 0 1 2\n", out var content));
        var mesh = Mesh(content);
        var scene = new Scene("s");
        scene.AddChild(new Node("a") { Mesh = new MeshReference(mesh) });
        scene.AddChild(new Node("b") { Mesh = new MeshReference(mesh), Transform = new TRSTransform(new Vector3(10, 0, 0), Quaternion.Identity, Vector3.One) });
        var container = new FileContainer();
        container.Add(mesh);
        container.Add(scene);

        var stream = new MemoryStream();
        Assert.True(new ObjectFileFormat().TryWrite(new StreamFileSystemEntry(() => stream, "out.off"), container));
        Assert.True(TryReadText(Encoding.UTF8.GetString(stream.ToArray()), out var again));
        var result = Mesh(again);
        Assert.Equal(6, result.GetAttribute<Vector3>(MeshAttributeKey.Position).Count);
        Assert.Equal(2, TriangleCount(result));
        Assert.Contains(CornerPositions(result), p => p == new Vector3(11, 0, 0));
    }

    [Fact]
    public void WriterUsesInvariantCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.True(TryReadText("OFF\n3 1 0\n0.5 0 0\n1 0 0\n0 1 0\n3 0 1 2\n", out var content));
            var stream = new MemoryStream();
            Assert.True(new ObjectFileFormat().TryWrite(new StreamFileSystemEntry(() => stream, "out.off"), content));
            Assert.Contains("0.5 0 0", Encoding.UTF8.GetString(stream.ToArray()));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void EmptyContentIsNotWritten()
    {
        var stream = new MemoryStream();
        Assert.False(new ObjectFileFormat().TryWrite(new StreamFileSystemEntry(() => stream, "out.off"), new FileContainer()));
    }
}
