using System.Numerics;
using MeshTopologyToolkit.Csg;

namespace MeshTopologyToolkit.Tests;

public class CsgTests
{
    private static IMesh Box(Vector3 center, float size = 1.0f)
    {
        var options = new ShapeGenerationOptions(Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(center), MeshAttributeMask.All, false);
        return Shapes.BuildBox(options);
    }

    private static IMesh Sphere(Vector3 center, float radius, int segments = 16)
    {
        var options = new ShapeGenerationOptions(Matrix4x4.CreateScale(radius) * Matrix4x4.CreateTranslation(center), MeshAttributeMask.All, false);
        return Shapes.BuildSphere(segments, options);
    }

    private static double SignedVolume(IMesh mesh)
    {
        var unified = mesh.AsUnified();
        if (unified.Indices.Count == 0)
            return 0;
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        double volume = 0;
        foreach (var dc in unified.DrawCalls)
        {
            foreach (var f in dc.GetFaces(unified.Indices))
            {
                var a = positions[f.A];
                var b = positions[f.B];
                var c = positions[f.C];
                volume += Vector3.Dot(a, Vector3.Cross(b, c)) / 6.0;
            }
        }
        return volume;
    }

    [Fact]
    public void BoxIsPositiveVolume()
    {
        Assert.Equal(1.0, SignedVolume(Box(Vector3.Zero)), 4);
    }

    [Fact]
    public void RoundTripKeepsVolume()
    {
        var mesh = CsgSolid.FromMesh(Box(Vector3.Zero)).ToMesh();
        Assert.Equal(1.0, SignedVolume(mesh), 4);
    }

    [Fact]
    public void UnionOfOverlappingBoxes()
    {
        var result = Box(Vector3.Zero).Union(Box(new Vector3(0.5f, 0.5f, 0.5f)));
        Assert.Equal(1.875, SignedVolume(result), 4);
    }

    [Fact]
    public void SubtractOfOverlappingBoxes()
    {
        var result = Box(Vector3.Zero).Subtract(Box(new Vector3(0.5f, 0.5f, 0.5f)));
        Assert.Equal(0.875, SignedVolume(result), 4);
    }

    [Fact]
    public void IntersectOfOverlappingBoxes()
    {
        var result = Box(Vector3.Zero).Intersect(Box(new Vector3(0.5f, 0.5f, 0.5f)));
        Assert.Equal(0.125, SignedVolume(result), 4);
    }

    [Fact]
    public void IdenticalBoxes()
    {
        var a = Box(Vector3.Zero);
        var b = Box(Vector3.Zero);
        Assert.Equal(1.0, SignedVolume(a.Union(b)), 4);
        Assert.Equal(1.0, SignedVolume(a.Intersect(b)), 4);
        Assert.Equal(0.0, SignedVolume(a.Subtract(b)), 4);
    }

    [Fact]
    public void BoxesSharingAFace()
    {
        var result = Box(Vector3.Zero).Union(Box(new Vector3(1, 0, 0)));
        Assert.Equal(2.0, SignedVolume(result), 4);
    }

    [Fact]
    public void DisjointBoxes()
    {
        var a = Box(Vector3.Zero);
        var b = Box(new Vector3(5, 0, 0));
        var union = a.Union(b);
        Assert.Equal(2.0, SignedVolume(union), 4);
        Assert.Equal(a.AsUnified().Indices.Count + b.AsUnified().Indices.Count, union.AsUnified().Indices.Count);
        Assert.Equal(0.0, SignedVolume(a.Intersect(b)), 4);
    }

    [Fact]
    public void InverseNegatesVolumeAndNormals()
    {
        var box = Box(Vector3.Zero);
        var inverse = box.Inverse();
        Assert.Equal(-1.0, SignedVolume(inverse), 4);

        var unified = inverse.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var normals = unified.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        for (int i = 0; i < positions.Count; ++i)
        {
            // Normals of an inverted box point towards the center.
            Assert.True(Vector3.Dot(normals[i], positions[i]) < 0);
            Assert.Equal(1.0f, normals[i].Length(), 3);
        }
    }

    [Fact]
    public void BoxMinusSphere()
    {
        var box = Box(Vector3.Zero, 2.0f);
        var sphere = Sphere(Vector3.Zero, 1.3f);
        var result = box.Subtract(sphere);
        var volume = SignedVolume(result);
        Assert.InRange(volume, 8.0 - SignedVolume(sphere) - 1e-3, 8.0 - 0.5 * SignedVolume(sphere));
        Assert.True(volume > 0);

        var normals = result.AsUnified().GetAttribute<Vector3>(MeshAttributeKey.Normal);
        foreach (var n in normals)
            Assert.Equal(1.0f, n.Length(), 3);
    }

    [Fact]
    public void AttributesAreInterpolated()
    {
        var a = Box(Vector3.Zero);
        var b = Box(new Vector3(0.5f, 0.5f, 0.5f));
        var result = a.Union(b).AsUnified();
        Assert.True(result.HasAttribute(MeshAttributeKey.Position));
        Assert.True(result.HasAttribute(MeshAttributeKey.Normal));
        var positions = result.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var uvs = result.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        Assert.Equal(positions.Count, uvs.Count);
        foreach (var uv in uvs)
        {
            Assert.InRange(uv.X, -1e-4f, 1.0001f);
            Assert.InRange(uv.Y, -1e-4f, 1.0001f);
        }
    }

    [Fact]
    public void MaterialsAreKept()
    {
        var a = new MeshReference(Box(Vector3.Zero), new Material(), new Material());
        var b = new MeshReference(Box(new Vector3(0.5f, 0.5f, 0.5f)), new Material());
        var result = a.Union(b);
        Assert.Equal(3, result.Materials.Count);
        var indices = result.Mesh.DrawCalls.Select(d => d.MaterialIndex).OrderBy(i => i).ToList();
        Assert.Equal(new[] { 0, 2 }, indices);
    }

    [Fact]
    public void SeamVerticesAreWelded()
    {
        var result = Box(Vector3.Zero).Subtract(Sphere(new Vector3(0.5f, 0.5f, 0.5f), 0.7f)).AsUnified();
        var positions = result.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var normals = result.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        var uvs = result.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        int duplicates = 0;
        for (int i = 0; i < positions.Count; ++i)
        {
            for (int j = i + 1; j < positions.Count; ++j)
            {
                if ((positions[i] - positions[j]).Length() < 1e-5f
                    && (normals[i] - normals[j]).Length() < 1e-4f
                    && (uvs[i] - uvs[j]).Length() < 1e-4f)
                    ++duplicates;
            }
        }
        Assert.Equal(0, duplicates);
    }

    [Fact]
    public void InversePreservesBitangents()
    {
        var box = Box(Vector3.Zero);
        var tangents = box.AsUnified().GetAttribute<Vector4>(MeshAttributeKey.Tangent);
        Assert.True(tangents.Count > 0);

        HashSet<(int, int, int)> Bitangents(IMesh mesh)
        {
            var u = mesh.AsUnified();
            var n = u.GetAttribute<Vector3>(MeshAttributeKey.Normal);
            var t = u.GetAttribute<Vector4>(MeshAttributeKey.Tangent);
            var set = new HashSet<(int, int, int)>();
            for (int i = 0; i < n.Count; ++i)
            {
                var b = Vector3.Cross(n[i], new Vector3(t[i].X, t[i].Y, t[i].Z)) * t[i].W;
                set.Add(((int)Math.Round(b.X * 100), (int)Math.Round(b.Y * 100), (int)Math.Round(b.Z * 100)));
            }
            return set;
        }

        Assert.True(Bitangents(box).SetEquals(Bitangents(box.Inverse())));
    }

    [Fact]
    public void SkinningAttributesAreDropped()
    {
        var box = Box(Vector3.Zero).AsUnified();
        var count = box.GetAttribute<Vector3>(MeshAttributeKey.Position).Count;
        box.AddAttribute(MeshAttributeKey.Joints, new ListMeshVertexAttribute<Vector4>(Enumerable.Repeat(new Vector4(1, 2, 3, 4), count)));
        var result = box.Union(Box(new Vector3(0.5f, 0.5f, 0.5f)));
        Assert.False(result.HasAttribute(MeshAttributeKey.Joints));
        Assert.True(result.HasAttribute(MeshAttributeKey.Normal));
    }

    [Fact]
    public void DegenerateTrianglesAreCounted()
    {
        var box = Box(Vector3.Zero).AsUnified();
        int start = box.Indices.Count;
        box.Indices.Add(0);
        box.Indices.Add(0);
        box.Indices.Add(1);
        box.DrawCalls.Add(new MeshDrawCall(MeshTopology.TriangleList, start, 3));
        Assert.Equal(1, CsgSolid.FromMesh(box).SkippedTriangleCount);
    }

    [Fact]
    public void EpsilonScalesWithMeshSize()
    {
        var small = Box(Vector3.Zero, 0.001f).Union(Box(new Vector3(0.0005f, 0.0005f, 0.0005f), 0.001f));
        Assert.InRange(SignedVolume(small), 1.874e-9, 1.876e-9);
        var large = Box(Vector3.Zero, 1000f).Union(Box(new Vector3(500f, 500f, 500f), 1000f));
        Assert.InRange(SignedVolume(large), 1.874e9, 1.876e9);
    }

    [Fact]
    public void MergeCoplanarTrianglesOption()
    {
        var a = Box(Vector3.Zero);
        var b = Box(new Vector3(0.5f, 0.5f, 0.5f));
        var plain = a.Union(b);
        var merged = a.Union(b, new CsgOptions { MergeCoplanarTriangles = true });
        Assert.Equal(1.875, SignedVolume(merged), 3);
        Assert.True(merged.AsUnified().Indices.Count <= plain.AsUnified().Indices.Count);
    }

    [Fact]
    public void MaterialsOfAMeshWithoutMaterialListDoNotCollide()
    {
        // The faces of the first mesh use material index 0, but its reference lists no materials.
        var material = new Material("b");
        var a = new MeshReference(Box(Vector3.Zero));
        var b = new MeshReference(Box(new Vector3(0.5f, 0.5f, 0.5f)), material);
        var result = a.Union(b);
        Assert.Equal(2, result.Materials.Count);
        Assert.Same(material, result.Materials[1]);
        Assert.Equal(new[] { 0, 1 }, result.Mesh.DrawCalls.Select(d => d.MaterialIndex).OrderBy(i => i).ToArray());
    }

    [Fact]
    public void UnionOfTessellatedSpheres()
    {
        // The BSP of a convex surface is a deep chain, which must not overflow the stack.
        var a = Sphere(Vector3.Zero, 1.0f, 12);
        var b = Sphere(new Vector3(0.5f, 0.0f, 0.0f), 1.0f, 12);
        var result = a.Union(b);
        Assert.InRange(SignedVolume(result), SignedVolume(a), SignedVolume(a) + SignedVolume(b));
    }
}
