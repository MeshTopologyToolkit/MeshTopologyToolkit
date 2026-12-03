using System.Numerics;
using MeshTopologyToolkit.Lwo;
using MeshTopologyToolkit.Tests.Doom3;

namespace MeshTopologyToolkit.Tests;

public class LwoFileFormatTests
{
    [Fact]
    public void ReadsPointsPolygonsSurfacesAndUvs()
    {
        var data = Doom3TestBuilder.Lwo2Triangle();
        Assert.True(LwoReader.HasMagic(data));

        var obj = LwoReader.Read(data);
        Assert.Equal(new[] { "textures/test/wall" }, obj.Tags);
        Assert.Equal(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) }, obj.Points);
        var polygon = Assert.Single(obj.Polygons);
        Assert.Equal(new[] { 0, 1, 2 }, polygon.Points);
        Assert.Equal(0, polygon.SurfaceTag);
        Assert.True(obj.TryGetUv(0, 2, out var uv));
        Assert.Equal(new Vector2(0, 1), uv); // as stored: V points up
        Assert.False(obj.TryGetUv(0, 7, out _));
        Assert.Null(obj.GetSurface(-1));
    }

    [Fact]
    public void BuildsTrianglesWhoseOutwardNormalIsTheSumOfCrossProducts()
    {
        var surface = Assert.Single(LwoMeshBuilder.Build(LwoReader.Read(Doom3TestBuilder.Lwo2Triangle())));
        Assert.Equal("textures/test/wall", surface.Name);
        Assert.Equal(new[] { 0, 1, 2 }, surface.Indices);
        // Points (0,0,0), (1,0,0), (0,1,0): the sum of cross(a, b) over the edges is +Z.
        Assert.All(surface.Normals, n => Assert.Equal(Vector3.UnitZ, n));
    }

    [Fact]
    public void DoesNotReadLightWave6Files()
    {
        var data = Doom3TestBuilder.Lwo2Triangle();
        data[11] = (byte)'B'; // LWOB
        Assert.Throws<InvalidDataException>(() => LwoReader.Read(data));
        Assert.Throws<InvalidDataException>(() => LwoReader.Read(new byte[40]));
        Assert.False(new LwoFileFormat().TryRead(new InMemoryFileSystemEntry("old.lwo", data), out _));
    }

    [Fact]
    public void ReadsAMeshThatFacesTheSameWayInGltfSpace()
    {
        var collection = new FileFormatCollection(true, new LwoFileFormat());
        Assert.True(collection.TryRead(new InMemoryFileSystemEntry("tri.lwo", Doom3TestBuilder.Lwo2Triangle()), out var content));

        var node = Assert.Single(Assert.Single(content.Scenes).Children);
        var mesh = node.Mesh!.Mesh;
        var material = Assert.Single(node.Mesh.Materials);
        Assert.Equal("textures/test/wall", material.Name);

        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var normals = mesh.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        var uvs = mesh.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var normalIndices = mesh.GetAttributeIndices(MeshAttributeKey.Normal);
        var uvIndices = mesh.GetAttributeIndices(MeshAttributeKey.TexCoord);

        var face = Assert.Single(Assert.Single(mesh.DrawCalls).GetFaces());
        var a = positions[positionIndices[face.A]];
        var b = positions[positionIndices[face.B]];
        var c = positions[positionIndices[face.C]];

        // LightWave is left-handed: X is mirrored, and the triangle is re-wound so that it is counter-clockwise for the front side in glTF.
        Assert.Equal(new[] { new Vector3(0, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 1, 0) }, new[] { a, b, c }.OrderBy(p => p.Y).ThenBy(p => -p.X));
        var geometric = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        foreach (var index in new[] { face.A, face.B, face.C })
        {
            var normal = normals[normalIndices[index]];
            Assert.True(Vector3.Dot(normal, geometric) > 0.99f, $"vertex normal {normal} against the winding {geometric}");
        }

        // V points down in glTF: the point (0, 1, 0) had V = 1 in the file.
        var top = new[] { face.A, face.B, face.C }.Single(i => positions[positionIndices[i]] == new Vector3(0, 1, 0));
        Assert.Equal(new Vector2(0, 0), uvs[uvIndices[top]]);
    }

    [Fact]
    public void GivesPolygonsWithoutASurfaceAMaterialOfTheirOwn()
    {
        var obj = new LwoObjectBuilder()
            .Point(0, 0, 0).Point(1, 0, 0).Point(0, 1, 0)
            .Build();
        var surfaces = LwoMeshBuilder.Build(obj);
        var surface = Assert.Single(surfaces);
        Assert.Equal("", surface.Name);
        Assert.Null(surface.Surface);
    }

    [Fact]
    public void SmoothsNormalsOnlyWithinTheSmoothingAngle()
    {
        // Two triangles that share an edge and meet at 90 degrees.
        var flat = new LwoObjectBuilder().Point(0, 0, 0).Point(1, 0, 0).Point(0, 1, 0).Point(0, 0, 1).Triangle(0, 1, 2).Triangle(0, 3, 1);
        var hard = LwoMeshBuilder.Build(flat.Build()).Single();
        Assert.Equal(6, hard.Positions.Count); // not welded: the normals differ
        Assert.NotEqual(hard.Normals[0], hard.Normals[3]);

        var soft = LwoMeshBuilder.Build(flat.Smoothing(MathF.PI * 0.75f).Build()).Single();
        Assert.Equal(4, soft.Positions.Count); // welded: one averaged normal on the shared edge
        Assert.Equal(1f, soft.Normals.Max(n => n.Length()), 3);
    }

    /// <summary>A small builder of <see cref="LwoObject"/>s without a file, through the reader's public data.</summary>
    private sealed class LwoObjectBuilder
    {
        private readonly List<Vector3> _points = new();
        private readonly List<int[]> _polygons = new();
        private float _smoothing;

        public LwoObjectBuilder Point(float x, float y, float z)
        {
            _points.Add(new Vector3(x, y, z));
            return this;
        }

        public LwoObjectBuilder Triangle(int a, int b, int c)
        {
            _polygons.Add(new[] { a, b, c });
            return this;
        }

        public LwoObjectBuilder Smoothing(float radians)
        {
            _smoothing = radians;
            return this;
        }

        public LwoObject Build()
        {
            var obj = new LwoObject();
            obj.Points.AddRange(_points);
            if (_polygons.Count == 0) _polygons.Add(Enumerable.Range(0, _points.Count).ToArray());
            // A surface tag is only given when smoothing is wanted; otherwise the polygons have no surface.
            var tag = -1;
            if (_smoothing > 0)
            {
                obj.Tags.Add("s");
                obj.Surfaces["s"] = new LwoSurface("s") { SmoothingAngle = _smoothing };
                tag = 0;
            }
            foreach (var polygon in _polygons) obj.Polygons.Add(new LwoPolygon(polygon, tag));
            return obj;
        }
    }
}
