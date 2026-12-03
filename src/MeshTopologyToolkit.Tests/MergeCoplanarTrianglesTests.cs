using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using MeshTopologyToolkit.Operators;
using System.Numerics;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests;

public class MergeCoplanarTrianglesTests
{
    private readonly ITestOutputHelper _output;

    public MergeCoplanarTrianglesTests(ITestOutputHelper output) => _output = output;

    private sealed record Poly(Vector3[] Points, int Material, Func<Vector3, Vector2> Uv);

    private static Vector2 UvXY(Vector3 p) => new Vector2(p.X, p.Y);
    private static Vector2 UvXZ(Vector3 p) => new Vector2(p.X, p.Z);

    /// <summary>Builds a mesh like the BSP builder: every polygon has its own vertices and is fanned into triangles.</summary>
    private static UnifiedIndexedMesh Build(IEnumerable<Poly> polys)
    {
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var mesh = new UnifiedIndexedMesh();

        foreach (var group in polys.GroupBy(p => p.Material).OrderBy(g => g.Key))
        {
            int start = mesh.Indices.Count;
            foreach (var poly in group)
            {
                var normal = Vector3.Normalize(Vector3.Cross(poly.Points[1] - poly.Points[0], poly.Points[2] - poly.Points[0]));
                int baseIndex = positions.Count;
                foreach (var p in poly.Points)
                {
                    positions.Add(p);
                    normals.Add(normal);
                    uvs.Add(poly.Uv(p));
                }
                for (int i = 1; i + 1 < poly.Points.Length; i++)
                {
                    mesh.Indices.Add(baseIndex);
                    mesh.Indices.Add(baseIndex + i);
                    mesh.Indices.Add(baseIndex + i + 1);
                }
            }
            mesh.DrawCalls.Add(new MeshDrawCall(group.Key, MeshTopology.TriangleList, start, mesh.Indices.Count - start));
        }

        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        return mesh;
    }

    /// <summary>Slices a convex polygon with the plane through <paramref name="point"/>; the pieces get the intersection vertices, their neighbours do not.</summary>
    private static List<Vector3[]> Slice(Vector3[] poly, Vector3 point, Vector3 normal)
    {
        var front = new List<Vector3>();
        var back = new List<Vector3>();
        for (int i = 0; i < poly.Length; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Length];
            float sa = Vector3.Dot(a - point, normal);
            float sb = Vector3.Dot(b - point, normal);
            if (sa >= 0) front.Add(a);
            if (sa <= 0) back.Add(a);
            if ((sa > 0 && sb < 0) || (sa < 0 && sb > 0))
            {
                var hit = a + (b - a) * (sa / (sa - sb));
                front.Add(hit);
                back.Add(hit);
            }
        }
        var result = new List<Vector3[]>();
        if (front.Count >= 3) result.Add(front.ToArray());
        if (back.Count >= 3) result.Add(back.ToArray());
        return result;
    }

    private static List<Vector3[]> SliceAll(Vector3[] poly, params (Vector3 point, Vector3 normal)[] cuts)
    {
        var pieces = new List<Vector3[]> { poly };
        foreach (var (point, normal) in cuts)
        {
            var next = new List<Vector3[]>();
            foreach (var piece in pieces)
            {
                var parts = Slice(piece, point, normal);
                if (parts.Count == 2) next.AddRange(parts);
                else next.Add(piece);
            }
            pieces = next;
        }
        return pieces;
    }

    private static Vector3[] Rect(float x0, float y0, float x1, float y1, float z = 0)
        => new[] { new Vector3(x0, y0, z), new Vector3(x1, y0, z), new Vector3(x1, y1, z), new Vector3(x0, y1, z) };

    private static IEnumerable<Poly> Polys(IEnumerable<Vector3[]> pieces, int material, Func<Vector3, Vector2>? uv = null)
        => pieces.Select(p => new Poly(p, material, uv ?? UvXY));

    private static (Vector3 a, Vector3 b, Vector3 c)[] Triangles(IMesh mesh, int drawCall = -1)
    {
        var unified = mesh.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var result = new List<(Vector3, Vector3, Vector3)>();
        for (int d = 0; d < unified.DrawCalls.Count; d++)
        {
            if (drawCall >= 0 && d != drawCall)
                continue;
            foreach (var face in unified.DrawCalls[d].GetFaces(unified.Indices))
                result.Add((positions[face.A], positions[face.B], positions[face.C]));
        }
        return result.ToArray();
    }

    private static double Area(IMesh mesh, int drawCall = -1)
        => Triangles(mesh, drawCall).Sum(t => 0.5 * Vector3.Cross(t.b - t.a, t.c - t.a).Length());

    private static int DistinctPositions(IMesh mesh)
    {
        var unified = mesh.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var set = new HashSet<(int, int, int)>();
        foreach (var index in unified.Indices)
        {
            var p = positions[index];
            set.Add(((int)MathF.Round(p.X * 1000), (int)MathF.Round(p.Y * 1000), (int)MathF.Round(p.Z * 1000)));
        }
        return set.Count;
    }

    private static void AssertUvMatches(IMesh mesh, Func<Vector3, Vector2> uv)
    {
        var unified = mesh.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var uvs = unified.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        foreach (var index in unified.Indices)
        {
            var expected = uv(positions[index]);
            Assert.True(Vector2.Distance(expected, uvs[index]) < 1e-3f, $"UV {uvs[index]} differs from {expected} at {positions[index]}");
        }
    }

    private static void AssertFacing(IMesh mesh, Vector3 normal)
    {
        foreach (var t in Triangles(mesh))
            Assert.True(Vector3.Dot(Vector3.Cross(t.b - t.a, t.c - t.a), normal) > 0, "Triangle is flipped");
    }

    private static IMesh Merge(IMesh mesh) => new MergeCoplanarTrianglesOperator().Transform(mesh);

    [Fact]
    public void SlicedQuad_MergesToTwoTriangles()
    {
        var pieces = SliceAll(Rect(0, 0, 1, 1),
            (new Vector3(0.5f, 0, 0), Vector3.UnitX),
            (new Vector3(0, 0.3f, 0), Vector3.UnitY),
            (new Vector3(0.2f, 0, 0), Vector3.UnitX),
            (new Vector3(0, 0.7f, 0), new Vector3(1, 1, 0)),
            (new Vector3(0.8f, 0, 0), new Vector3(1, -0.5f, 0)));
        var source = Build(Polys(pieces, 0));
        Assert.True(source.Indices.Count / 3 >= 10);

        var result = Merge(source);

        Assert.Equal(2, Triangles(result).Length);
        Assert.Equal(4, DistinctPositions(result));
        Assert.Equal(1.0, Area(result), 4);
        AssertFacing(result, Vector3.UnitZ);
        AssertUvMatches(result, UvXY);
        Assert.Single(result.DrawCalls);
    }

    [Fact]
    public void QuadWithHole_PreservesHole()
    {
        var pieces = new List<Vector3[]>();
        var cuts = new (Vector3, Vector3)[] {
            (new Vector3(1.2f, 0, 0), Vector3.UnitX),
            (new Vector3(2.5f, 0, 0), Vector3.UnitX),
            (new Vector3(0, 0.4f, 0), Vector3.UnitY),
            (new Vector3(0, 2.6f, 0), Vector3.UnitY),
        };
        pieces.AddRange(SliceAll(Rect(0, 0, 3, 1), cuts));
        pieces.AddRange(SliceAll(Rect(0, 2, 3, 3), cuts));
        pieces.AddRange(SliceAll(Rect(0, 1, 1, 2), cuts));
        pieces.AddRange(SliceAll(Rect(2, 1, 3, 2), cuts));
        var source = Build(Polys(pieces, 0));

        var result = Merge(source);
        var triangles = Triangles(result);

        Assert.Equal(8, triangles.Length);
        Assert.Equal(8, DistinctPositions(result));
        Assert.Equal(8.0, Area(result), 4);
        foreach (var t in triangles)
        {
            var c = (t.a + t.b + t.c) / 3;
            Assert.False(c.X > 1 && c.X < 2 && c.Y > 1 && c.Y < 2, $"Triangle covers the hole at {c}");
        }
        AssertFacing(result, Vector3.UnitZ);
        AssertUvMatches(result, UvXY);
    }

    [Fact]
    public void HoleTouchingTheBoundary_PreservesHole()
    {
        var o0 = new Vector3(0, 0, 0);
        var o1 = new Vector3(3, 0, 0);
        var o2 = new Vector3(3, 3, 0);
        var o3 = new Vector3(0, 3, 0);
        var h1 = new Vector3(2, 1, 0);
        var h2 = new Vector3(1, 2, 0);
        var cuts = new (Vector3, Vector3)[] {
            (new Vector3(1.5f, 0, 0), Vector3.UnitX),
            (new Vector3(0, 2.5f, 0), Vector3.UnitY),
            (new Vector3(0, 0.5f, 0), new Vector3(1, 1, 0)),
        };
        var pieces = new List<Vector3[]>();
        foreach (var tri in new[] { new[] { o0, o1, h1 }, new[] { o1, o2, h1 }, new[] { h1, o2, h2 }, new[] { o2, o3, h2 }, new[] { o3, o0, h2 } })
            pieces.AddRange(SliceAll(tri, cuts));
        var source = Build(Polys(pieces, 0));

        var result = Merge(source);
        var triangles = Triangles(result);

        Assert.Equal(5, triangles.Length);
        Assert.Equal(7.5, Area(result), 4);
        foreach (var t in triangles)
        {
            var c = (t.a + t.b + t.c) / 3;
            // The hole is the triangle (0,0), (2,1), (1,2).
            bool inHole = c.X > 0 && c.Y > c.X / 2 && c.Y < 2 * c.X && c.X + c.Y < 3;
            Assert.False(inHole, $"Triangle covers the hole at {c}");
        }
    }

    [Fact]
    public void DisjointCoplanarQuads_StaySeparate()
    {
        var cuts = new (Vector3, Vector3)[] { (new Vector3(0.5f, 0, 0), Vector3.UnitX), (new Vector3(0, 0.5f, 0), Vector3.UnitY) };
        var pieces = SliceAll(Rect(0, 0, 1, 1), cuts).Concat(SliceAll(Rect(3, 0, 4, 1), cuts.Select(c => (c.Item1 + new Vector3(3, 0, 0), c.Item2)).ToArray()));
        var source = Build(Polys(pieces, 0));

        var result = Merge(source);

        Assert.Equal(4, Triangles(result).Length);
        Assert.Equal(8, DistinctPositions(result));
        Assert.Equal(2.0, Area(result), 4);
    }

    [Fact]
    public void QuadsTouchingAtOneVertex_StaySeparate()
    {
        var cuts = new (Vector3, Vector3)[] { (new Vector3(0.5f, 0, 0), Vector3.UnitX) };
        var cuts2 = new (Vector3, Vector3)[] { (new Vector3(1.5f, 0, 0), Vector3.UnitX) };
        var pieces = SliceAll(Rect(0, 0, 1, 1), cuts).Concat(SliceAll(Rect(1, 1, 2, 2), cuts2));
        var source = Build(Polys(pieces, 0));

        var result = Merge(source);

        Assert.Equal(4, Triangles(result).Length);
        Assert.Equal(7, DistinctPositions(result));
        Assert.Equal(2.0, Area(result), 4);
    }

    [Fact]
    public void DifferentMaterials_AreNotMerged()
    {
        var left = SliceAll(Rect(0, 0, 1, 1), (new Vector3(0.5f, 0, 0), Vector3.UnitX), (new Vector3(0, 0.5f, 0), Vector3.UnitY));
        var right = SliceAll(Rect(1, 0, 2, 1), (new Vector3(1.5f, 0, 0), Vector3.UnitX), (new Vector3(0, 0.5f, 0), Vector3.UnitY));
        var source = Build(Polys(left, 0).Concat(Polys(right, 1)));

        var result = Merge(source);

        Assert.Equal(2, result.DrawCalls.Count);
        Assert.Equal(2, Triangles(result, 0).Length);
        Assert.Equal(2, Triangles(result, 1).Length);
        Assert.Equal(0, result.DrawCalls[0].MaterialIndex);
        Assert.Equal(1, result.DrawCalls[1].MaterialIndex);
    }

    [Fact]
    public void FoldedSurface_IsNotMerged()
    {
        var floor = SliceAll(Rect(0, 0, 1, 1), (new Vector3(0.5f, 0, 0), Vector3.UnitX), (new Vector3(0, 0.5f, 0), Vector3.UnitY));
        // A wall rising from the far edge of the floor: (0,1,0) .. (1,1,1).
        var wallRect = new[] { new Vector3(1, 1, 0), new Vector3(0, 1, 0), new Vector3(0, 1, 1), new Vector3(1, 1, 1) };
        var wall = SliceAll(wallRect, (new Vector3(0.5f, 1, 0), Vector3.UnitX), (new Vector3(0, 1, 0.5f), Vector3.UnitZ));
        var source = Build(Polys(floor, 0, UvXY).Concat(Polys(wall, 0, UvXZ)));

        var result = Merge(source);

        Assert.Equal(4, Triangles(result).Length);
        Assert.Equal(2.0, Area(result), 4);
    }

    [Fact]
    public void UvSeam_IsNotMerged()
    {
        var left = SliceAll(Rect(0, 0, 1, 1), (new Vector3(0.5f, 0, 0), Vector3.UnitX), (new Vector3(0, 0.5f, 0), Vector3.UnitY));
        var right = SliceAll(Rect(1, 0, 2, 1), (new Vector3(1.5f, 0, 0), Vector3.UnitX), (new Vector3(0, 0.5f, 0), Vector3.UnitY));
        var source = Build(Polys(left, 0).Concat(Polys(right, 0, p => UvXY(p) + new Vector2(0.25f, 0))));

        var result = Merge(source);

        Assert.Equal(4, Triangles(result).Length);
        Assert.Equal(2.0, Area(result), 4);
    }

    [Fact]
    public void SharedVertexNeededByNeighbour_IsKept()
    {
        // The floor is one region whose edge y=0 passes through (0.5, 0, 0). Two walls with different materials meet exactly there,
        // so the floor must keep that vertex, otherwise a T-junction would open a crack.
        var floor = SliceAll(Rect(0, 0, 1, 1),
            (new Vector3(0.5f, 0, 0), Vector3.UnitX),
            (new Vector3(0, 0.5f, 0), Vector3.UnitY));
        var wallLeft = new[] { new Vector3(0, 0, 0), new Vector3(0.5f, 0, 0), new Vector3(0.5f, 0, 1), new Vector3(0, 0, 1) };
        var wallRight = new[] { new Vector3(0.5f, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 0, 1), new Vector3(0.5f, 0, 1) };
        var source = Build(Polys(floor, 0).Concat(Polys(new[] { wallLeft }, 1, UvXZ)).Concat(Polys(new[] { wallRight }, 2, UvXZ)));

        var result = Merge(source);

        Assert.Equal(3, Triangles(result, 0).Length);
        Assert.Equal(2, Triangles(result, 1).Length);
        Assert.Equal(2, Triangles(result, 2).Length);
        Assert.Equal(1.0, Area(result, 0), 4);

        // The vertex is really used by the floor.
        var unified = result.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        Assert.Contains(Triangles(result, 0), t => new[] { t.a, t.b, t.c }.Any(p => Vector3.Distance(p, new Vector3(0.5f, 0, 0)) < 1e-4f));
    }

    [Fact]
    public void SlicedQuadWithoutNeighbours_IsFullyReduced_WhenAttributesAreLinear()
    {
        // A quad with a lightmap-like second UV set that is still one linear function.
        var pieces = SliceAll(Rect(0, 0, 4, 4), (new Vector3(1, 0, 0), Vector3.UnitX), (new Vector3(0, 2, 0), Vector3.UnitY), (new Vector3(3, 0, 0), Vector3.UnitX));
        var source = Build(Polys(pieces, 0, p => new Vector2(p.X * 0.25f + 0.1f, p.Y * 0.5f)));

        var result = Merge(source);

        Assert.Equal(2, Triangles(result).Length);
        AssertUvMatches(result, p => new Vector2(p.X * 0.25f + 0.1f, p.Y * 0.5f));
    }

    /// <summary>Opt-in: runs the operator on real Quake levels (without lightmaps, which stop most merges) when the game is installed.</summary>
    [Fact]
    public void QuakeLevels_AreReducedAndKeepTheirArea()
    {
        var quake = Environment.GetEnvironmentVariable("MTT_QUAKE_DIR");
        if (string.IsNullOrEmpty(quake))
            quake = @"C:\Program Files (x86)\Steam\steamapps\common\Quake";
        var pakPath = Path.Combine(quake, "Id1", "PAK0.PAK");
        if (!File.Exists(pakPath))
        {
            _output.WriteLine("Quake is not installed; skipping.");
            return;
        }

        var options = new BspReadOptions { IncludeLightmaps = false };
        using var pak = PakArchive.Open(pakPath);
        foreach (var name in new[] { "maps/e1m1.bsp", "maps/start.bsp", "maps/e2m2.bsp" })
        {
            var entry = pak.Entries.FirstOrDefault(e => e.FullName.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                continue;
            Assert.True(new BspFileFormat(options).TryRead(new ArchiveFileSystemEntry(pak, entry.FullName), out var content), name);

            int before = 0, after = 0;
            foreach (var mesh in content.Meshes)
            {
                var result = Merge(mesh);
                before += Triangles(mesh).Length;
                after += Triangles(result).Length;
                double areaBefore = Area(mesh), areaAfter = Area(result);
                Assert.True(Math.Abs(areaBefore - areaAfter) <= areaBefore * 1e-3 + 1e-3, $"{name}: area changed from {areaBefore} to {areaAfter}");
            }
            _output.WriteLine($"{name}: {before} -> {after} triangles");
            Assert.True(after < before, name);
        }
    }
}
