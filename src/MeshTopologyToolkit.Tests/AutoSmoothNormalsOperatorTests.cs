using MeshTopologyToolkit.Operators;
using System.Numerics;

namespace MeshTopologyToolkit.Tests;

public class AutoSmoothNormalsOperatorTests
{
    private static readonly Vector3[] CubeCorners =
    {
        new(-1, -1, -1), new(1, -1, -1), new(1, 1, -1), new(-1, 1, -1),
        new(-1, -1, 1), new(1, -1, 1), new(1, 1, 1), new(-1, 1, 1),
    };

    // Counter clockwise seen from outside.
    private static readonly int[][] CubeQuads =
    {
        new[] { 4, 5, 6, 7 }, new[] { 1, 0, 3, 2 }, new[] { 5, 1, 2, 6 },
        new[] { 0, 4, 7, 3 }, new[] { 7, 6, 2, 3 }, new[] { 0, 1, 5, 4 },
    };

    private static IEnumerable<int> Triangles(int[] quad) => new[] { quad[0], quad[1], quad[2], quad[0], quad[2], quad[3] };

    private static UnifiedIndexedMesh Mesh(IReadOnlyList<Vector3> positions, IReadOnlyList<int> indices, params MeshDrawCall[] calls)
    {
        var values = new ListMeshVertexAttribute<Vector3>();
        foreach (var p in positions)
            values.Add(p);
        var mesh = new UnifiedIndexedMesh(indices, (MeshAttributeKey.Position, (IMeshVertexAttribute)values));
        if (calls.Length == 0)
            calls = new[] { new MeshDrawCall(MeshTopology.TriangleList, 0, indices.Count) };
        foreach (var call in calls)
            mesh.DrawCalls.Add(call);
        return mesh;
    }

    private static UnifiedIndexedMesh Cube() => Mesh(CubeCorners, CubeQuads.SelectMany(Triangles).ToList());

    private static IMesh Smooth(IMesh mesh, float angle = 45f) => new AutoSmoothNormalsOperator(angle).Transform(mesh);

    private static List<(Vector3 Position, Vector3 Normal)> Corners(IMesh mesh, int drawCall = -1)
    {
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var normals = mesh.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        var normalIndices = mesh.GetAttributeIndices(MeshAttributeKey.Normal);
        var faces = drawCall < 0 ? mesh.GetFaces() : mesh.DrawCalls[drawCall].GetFaces();
        return faces.SelectMany(f => new[] { f.A, f.B, f.C })
            .Select(c => (positions[positionIndices[c]], normals[normalIndices[c]]))
            .ToList();
    }

    private static Vector3 FaceNormal(IReadOnlyList<(Vector3 Position, Vector3 Normal)> corners, int corner)
    {
        int first = corner - corner % 3;
        var a = corners[first].Position;
        return Vector3.Normalize(Vector3.Cross(corners[first + 1].Position - a, corners[first + 2].Position - a));
    }

    private static void AssertClose(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"Expected {expected}, got {actual}");

    private static void AssertFlat(IMesh mesh)
    {
        var corners = Corners(mesh);
        for (int i = 0; i < corners.Count; ++i)
            AssertClose(FaceNormal(corners, i), corners[i].Normal);
    }

    [Fact]
    public void CubeWithSharedVerticesStaysHardAtFortyFiveDegrees()
    {
        var result = Smooth(Cube());

        AssertFlat(result);
        Assert.Equal(24, ((UnifiedIndexedMesh)result).GetNumVertices());
    }

    [Fact]
    public void CubeIsSmoothAtOneHundredDegrees()
    {
        var result = Smooth(Cube(), 100f);

        Assert.Equal(8, ((UnifiedIndexedMesh)result).GetNumVertices());
        foreach (var (position, normal) in Corners(result))
            Assert.True(Vector3.Dot(Vector3.Normalize(position), normal) > 0.9f);
    }

    [Fact]
    public void CylinderHasASmoothSideAndHardCaps()
    {
        const int sides = 16;
        var positions = new List<Vector3>();
        for (int y = -1; y <= 1; y += 2)
            for (int i = 0; i < sides; ++i)
            {
                float a = MathF.PI * 2f * i / sides;
                positions.Add(new Vector3(MathF.Cos(a), y, -MathF.Sin(a)));
            }
        var indices = new List<int>();
        for (int i = 0; i < sides; ++i)
        {
            int j = (i + 1) % sides;
            indices.AddRange(Triangles(new[] { i, j, j + sides, i + sides }));
        }
        for (int i = 1; i + 1 < sides; ++i)
        {
            indices.AddRange(new[] { sides, sides + i, sides + i + 1 });
            indices.AddRange(new[] { 0, i + 1, i });
        }

        var corners = Corners(Smooth(Mesh(positions, indices)));

        int sideCorners = sides * 6;
        for (int i = 0; i < sideCorners; ++i)
        {
            Assert.True(MathF.Abs(corners[i].Normal.Y) < 1e-4f);
            var radial = Vector3.Normalize(new Vector3(corners[i].Position.X, 0, corners[i].Position.Z));
            Assert.True(Vector3.Dot(radial, corners[i].Normal) > 0.99f);
        }
        for (int i = sideCorners; i < corners.Count; ++i)
            AssertClose(FaceNormal(corners, i), corners[i].Normal);
    }

    [Fact]
    public void VerticesSplitAlongASeamAreStillSmoothAndKeepTheirUvs()
    {
        // Two triangles of a roof with their own copies of the ridge vertices.
        var positions = new Vector3[] { new(0, 1, 0), new(0, 1, 1), new(-1, 0, 0), new(0, 1, 1), new(0, 1, 0), new(1, 0, 0) };
        var mesh = Mesh(positions, new[] { 0, 2, 1, 3, 5, 4 });
        var uvs = new ListMeshVertexAttribute<Vector2>();
        for (int i = 0; i < positions.Length; ++i)
            uvs.Add(new Vector2(i, i % 2));
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);

        var result = (UnifiedIndexedMesh)Smooth(mesh, 100f);

        Assert.Equal(6, result.GetNumVertices());
        foreach (var (position, normal) in Corners(result))
        {
            if (position.Y > 0.5f)
                AssertClose(Vector3.UnitY, normal);
        }
        var resultPositions = result.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var resultUvs = result.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        Assert.Equal(mesh.Indices.Select(i => (positions[i], uvs[i])), result.Indices.Select(i => (resultPositions[i], resultUvs[i])));
    }

    [Fact]
    public void MaterialsDoNotSeparatePatches()
    {
        var mesh = Mesh(CubeCorners, CubeQuads.SelectMany(Triangles).ToList(),
            new MeshDrawCall(0, MeshTopology.TriangleList, 0, 18),
            new MeshDrawCall(1, MeshTopology.TriangleList, 18, 18));

        var result = Smooth(mesh, 100f);

        Assert.Equal(8, ((UnifiedIndexedMesh)result).GetNumVertices());
        Assert.Equal(new[] { 0, 1 }, result.DrawCalls.Select(c => c.MaterialIndex));
    }

    [Fact]
    public void LevelsOfDetailDoNotAffectEachOther()
    {
        // LOD 1 is one side of the cube: it shares positions and edges with LOD 0.
        var indices = CubeQuads.SelectMany(Triangles).Concat(Triangles(CubeQuads[0])).ToList();
        var mesh = Mesh(CubeCorners, indices,
            new MeshDrawCall(0, 0, MeshTopology.TriangleList, 0, 36),
            new MeshDrawCall(1, 0, MeshTopology.TriangleList, 36, 6));
        mesh.Lods.Add(new MeshLod());

        var result = Smooth(mesh, 100f);

        foreach (var (position, normal) in Corners(result, 0))
            Assert.True(Vector3.Dot(Vector3.Normalize(position), normal) > 0.9f);
        foreach (var (_, normal) in Corners(result, 1))
            AssertClose(Vector3.UnitZ, normal);
        Assert.Equal(2, result.Lods.Count);
    }

    [Fact]
    public void TriangleStripGivesTheNormalsOfTheEquivalentList()
    {
        var positions = new Vector3[] { new(0, 0, 0), new(0, 1, 0), new(1, 0, 0), new(1, 1, 0), new(2, 0, 0.3f), new(2, 1, 0.3f) };
        // The repeated last vertex makes degenerate triangles, as strips stitched together have.
        var strip = Mesh(positions, new[] { 0, 1, 2, 3, 4, 5, 5, 5 }, new MeshDrawCall(MeshTopology.TriangleStrip, 0, 8));
        var list = Mesh(positions, new[] { 0, 1, 2, 2, 1, 3, 2, 3, 4, 4, 3, 5 });

        var fromStrip = Smooth(strip);
        var fromList = Smooth(list);

        Assert.All(fromStrip.DrawCalls, c => Assert.Equal(MeshTopology.TriangleList, c.Type));
        var expected = Corners(fromList).GroupBy(c => c.Position).ToDictionary(g => g.Key, g => g.First().Normal);
        var actual = Corners(fromStrip);
        for (int i = 0; i < actual.Count; ++i)
        {
            var (a, b, c) = (actual[i - i % 3].Position, actual[i - i % 3 + 1].Position, actual[i - i % 3 + 2].Position);
            if (a != b && b != c && a != c)
                AssertClose(expected[actual[i].Position], actual[i].Normal);
        }
    }

    [Fact]
    public void LinesKeepTheirTopology()
    {
        var mesh = Mesh(CubeCorners, new[] { 4, 5, 6, 0, 1 },
            new MeshDrawCall(MeshTopology.TriangleList, 0, 3),
            new MeshDrawCall(MeshTopology.LineList, 3, 2));

        var result = Smooth(mesh);

        Assert.Equal(MeshTopology.LineList, result.DrawCalls[1].Type);
        Assert.Equal(2, result.DrawCalls[1].NumIndices);
        var normals = result.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        var indices = result.GetAttributeIndices(MeshAttributeKey.Normal);
        AssertClose(Vector3.UnitY, normals[indices[result.DrawCalls[1].StartIndex]]);
    }

    [Fact]
    public void SeparatedMeshStaysSeparatedAndTheInputIsNotModified()
    {
        var mesh = Cube().AsSeparated();
        mesh.Name = "cube";

        var result = Smooth(mesh);

        Assert.IsType<SeparatedIndexedMesh>(result);
        Assert.Equal("cube", result.Name);
        Assert.False(mesh.HasAttribute(MeshAttributeKey.Normal));
        Assert.Equal(8, mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Count);
        AssertFlat(result);
    }

    [Fact]
    public void MorphTargetsKeepPositionDeltasAndLoseNormalDeltas()
    {
        var mesh = Cube();
        var deltas = new ListMeshVertexAttribute<Vector3>();
        foreach (var p in CubeCorners)
            deltas.Add(p * 0.5f);
        var normalDeltas = new ListMeshVertexAttribute<Vector3>();
        foreach (var p in CubeCorners)
            normalDeltas.Add(p);
        mesh.MorphTargets.Add(new MorphTarget("grow") { PositionDeltas = deltas, NormalDeltas = normalDeltas });

        var result = (UnifiedIndexedMesh)Smooth(mesh);

        var target = Assert.Single(result.MorphTargets);
        Assert.Null(target.NormalDeltas);
        var positions = result.GetAttribute<Vector3>(MeshAttributeKey.Position);
        Assert.Equal(result.GetNumVertices(), target.PositionDeltas!.Count);
        for (int i = 0; i < positions.Count; ++i)
            AssertClose(positions[i] * 0.5f, target.PositionDeltas![i]);
        Assert.NotNull(mesh.MorphTargets[0].NormalDeltas);
    }

    [Fact]
    public void TangentsAreRecomputedForTheNewNormals()
    {
        var mesh = Cube();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var tangents = new ListMeshVertexAttribute<Vector4>();
        foreach (var p in CubeCorners)
        {
            uvs.Add(new Vector2(p.X + p.Z, p.Y + p.Z * 0.5f));
            tangents.Add(Vector4.Zero);
        }
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        mesh.AddAttribute(MeshAttributeKey.Tangent, tangents);

        var result = (UnifiedIndexedMesh)Smooth(mesh);

        var resultTangents = result.GetAttribute<Vector4>(MeshAttributeKey.Tangent);
        var normals = result.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        Assert.Equal(result.GetNumVertices(), resultTangents.Count);
        for (int i = 0; i < resultTangents.Count; ++i)
        {
            var t = resultTangents[i];
            Assert.NotEqual(Vector4.Zero, t);
            Assert.True(MathF.Abs(Vector3.Dot(new Vector3(t.X, t.Y, t.Z), normals[i])) < 1e-4f || t == new Vector4(0, 0, 1, 1));
        }
    }

    [Fact]
    public void MorePatchesThanSmoothingGroupsStaySeparate()
    {
        // 80 triangles around one vertex, each folded against its neighbours, so each is a patch of its own.
        const int wedges = 40;
        var positions = new List<Vector3> { Vector3.Zero };
        for (int i = 0; i < wedges * 2; ++i)
        {
            float a = MathF.PI * i / wedges;
            float y = i % 2 == 0 ? 0f : -0.4f;
            positions.Add(new Vector3(MathF.Cos(a), y, -MathF.Sin(a)));
        }
        var indices = new List<int>();
        for (int i = 0; i < wedges * 2; ++i)
            indices.AddRange(new[] { 0, i + 1, (i + 1) % (wedges * 2) + 1 });

        AssertFlat(Smooth(Mesh(positions, indices), 1f));
    }

    [Fact]
    public void MeshFarFromTheOriginKeepsPrecision()
    {
        var offset = new Vector3(5000, -3000, 8000);
        var mesh = Mesh(CubeCorners.Select(p => p * 0.01f + offset).ToList(), CubeQuads.SelectMany(Triangles).ToList());

        AssertFlat(Smooth(mesh));
    }

    [Fact]
    public void MeshWithoutDrawCallsIsReturnedAsIs()
    {
        var mesh = Cube();
        mesh.DrawCalls.Clear();

        Assert.Same(mesh, Smooth(mesh));
    }
}
