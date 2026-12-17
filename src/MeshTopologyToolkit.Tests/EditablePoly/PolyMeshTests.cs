using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class PolyMeshTests
{
    private static PolyMesh Quad() =>
        new(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) }, new[] { new PolyFace(new[] { 0, 1, 2, 3 }) });

    [Fact]
    public void AQuadIsValidAndOpen()
    {
        var mesh = Quad();
        Assert.Empty(mesh.Validate());
        Assert.False(mesh.Topology.IsClosed);
        Assert.Equal(4, mesh.Topology.BoundaryEdges.Count);
        Assert.Equal(1f, mesh.Topology.FaceArea(0), 5);
        Assert.Equal(Vector3.UnitZ, mesh.Topology.FaceNormal(0));
    }

    [Fact]
    public void ValidateFindsProblems()
    {
        var bad = new PolyMesh(new[] { Vector3.Zero, Vector3.UnitX, new Vector3(float.NaN, 0, 0) }, new[]
        {
            new PolyFace(new[] { 0, 1, 7 }),
            new PolyFace(new[] { 0, 1, 1 }),
            new PolyFace(new[] { 0, 1, 2 }, null, 0),
        });
        var problems = bad.Validate();
        Assert.Contains(problems, p => p.Contains("not finite"));
        Assert.Contains(problems, p => p.Contains("does not exist"));
        Assert.Contains(problems, p => p.Contains("twice"));
        Assert.Contains(problems, p => p.Contains("material ID"));
    }

    [Fact]
    public void ValidateFindsWindingAndNonManifoldEdges()
    {
        var positions = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, new Vector3(1, 1, 0), new Vector3(0, 0, 1), new Vector3(0, 0, -1) };
        var inconsistent = new PolyMesh(positions, new[] { new PolyFace(new[] { 0, 1, 2 }), new PolyFace(new[] { 0, 1, 3 }) });
        Assert.Contains(inconsistent.Validate(), p => p.Contains("opposite"));

        var fin = new PolyMesh(positions, new[]
        {
            new PolyFace(new[] { 0, 1, 2 }), new PolyFace(new[] { 1, 0, 4 }), new PolyFace(new[] { 1, 0, 5 }),
        });
        Assert.Contains(fin.Validate(), p => p.Contains("shared by 3"));
    }

    [Fact]
    public void FaceNeedsOneUvPerCorner()
    {
        Assert.Throws<ArgumentException>(() => new PolyFace(new[] { 0, 1, 2 }, new[] { Vector2.Zero }));
    }

    [Fact]
    public void ElementsCountSeparateParts()
    {
        var a = PrimitiveBuilder.Build(new BoxParams());
        var builder = a.ToBuilder();
        int offset = builder.Positions.Count;
        builder.Positions.AddRange(a.Positions.Select(p => p + new Vector3(5, 0, 0)));
        builder.Faces.AddRange(a.Faces.Select(f => f.WithVertices(f.Vertices.Select(v => v + offset).ToArray(), f.Uv)));
        var two = builder.ToMesh();
        Assert.Empty(two.Validate());
        Assert.Equal(2, two.Topology.ElementCount);
        Assert.Equal(4, two.Topology.EulerCharacteristic);
        Assert.NotEqual(0, two.Topology.ElementOfFace(0) - two.Topology.ElementOfFace(6));
    }

    [Fact]
    public void MeshesAreImmutableAndEqualByContent()
    {
        var a = PrimitiveBuilder.Build(new BoxParams());
        var b = PrimitiveBuilder.Build(new BoxParams());
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        var changed = a.ToBuilder();
        changed.Positions[0] += Vector3.One;
        Assert.NotEqual(a, changed.ToMesh());
        Assert.Equal(b, a);
    }

    [Fact]
    public void FlippedFaceReversesWindingAndUvs()
    {
        var face = new PolyFace(new[] { 0, 1, 2 }, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1) }, 3, 5);
        var flipped = face.Flipped();
        Assert.Equal(new[] { 2, 1, 0 }, flipped.Vertices);
        Assert.Equal(new Vector2(0, 1), flipped.Uv[0]);
        Assert.Equal(3, flipped.MaterialId);
        Assert.Equal(5u, flipped.SmoothingGroups);
    }

    // ---- shading and conversion ----

    [Fact]
    public void FlatFacesGetTheirFaceNormal()
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams());
        var normals = Shading.CornerNormals(mesh);
        for (int f = 0; f < mesh.Faces.Count; ++f)
            Assert.All(normals[f], n => Assert.Equal(mesh.Topology.FaceNormal(f), n));
    }

    [Fact]
    public void SmoothedFacesShareNormalsAtTheirVertices()
    {
        var mesh = PrimitiveBuilder.Build(new CylinderParams { Sides = 8 });
        var normals = Shading.CornerNormals(mesh);
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (mesh.Faces[f].MaterialId != 1)
                continue;
            foreach (var n in normals[f])
                Assert.Equal(0f, n.Y, 4);
        }
        // The two corners of adjacent side quads that meet at one vertex have the same normal.
        var first = mesh.Faces.Select((f, i) => i).First(i => mesh.Faces[i].MaterialId == 1);
        var vertex = mesh.Faces[first].Vertices[0];
        var seen = new List<Vector3>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
            for (int c = 0; c < mesh.Faces[f].Count; ++c)
                if (mesh.Faces[f].Vertices[c] == vertex && mesh.Faces[f].MaterialId == 1)
                    seen.Add(normals[f][c]);
        Assert.True(seen.Count >= 2);
        Assert.All(seen, n => Assert.True(Vector3.Distance(n, seen[0]) < 1e-5f));
    }

    [Fact]
    public void ToMeshMakesOneDrawCallPerMaterialId()
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams());
        var converted = PolyMeshConverter.ToMesh(mesh);
        Assert.Equal(6, converted.DrawCalls.Count);
        Assert.Equal(Enumerable.Range(0, 6), converted.DrawCalls.Select(d => d.MaterialIndex));
        Assert.All(converted.DrawCalls, d => Assert.Equal(6, d.NumIndices));
        Assert.Equal(36, converted.Indices.Count);
    }

    [Fact]
    public void FlatBoxHasFourVerticesPerSideSmoothSphereSharesThem()
    {
        var box = PolyMeshConverter.ToMesh(PrimitiveBuilder.Build(new BoxParams()));
        Assert.Equal(24, box.GetAttribute<Vector3>(MeshAttributeKey.Position).Count);

        var sphere = PrimitiveBuilder.Build(new SphereParams { Segments = 8 });
        var converted = PolyMeshConverter.ToMesh(sphere);
        // Positions are shared along smooth edges, so there are fewer vertices than corners; the UV seam keeps one column duplicated.
        int corners = sphere.Faces.Sum(f => f.Count);
        Assert.True(converted.GetAttribute<Vector3>(MeshAttributeKey.Position).Count < corners);
    }

    [Fact]
    public void ToMeshKeepsPositionsNormalsAndUvsAligned()
    {
        var converted = PolyMeshConverter.ToMesh(PrimitiveBuilder.Build(new CylinderParams()));
        int count = converted.GetAttribute<Vector3>(MeshAttributeKey.Position).Count;
        Assert.Equal(count, converted.GetAttribute<Vector3>(MeshAttributeKey.Normal).Count);
        Assert.Equal(count, converted.GetAttribute<Vector2>(MeshAttributeKey.TexCoord).Count);
        Assert.All(converted.Indices, i => Assert.InRange(i, 0, count - 1));
    }

    [Fact]
    public void NGonsAreTriangulatedWithTheirWinding()
    {
        var converted = PolyMeshConverter.ToMesh(PrimitiveBuilder.Build(new CylinderParams { Sides = 12 }));
        // 12 quads (2 triangles) + 2 caps (10 triangles).
        Assert.Equal((12 * 2 + 2 * 10) * 3, converted.Indices.Count);
        var positions = converted.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var center = new Vector3(0, 0.5f, 0);
        foreach (var f in converted.GetFaces())
        {
            var a = positions[converted.Indices[f.A]];
            var b = positions[converted.Indices[f.B]];
            var c = positions[converted.Indices[f.C]];
            var normal = Vector3.Cross(b - a, c - a);
            Assert.True(Vector3.Dot(normal, (a + b + c) / 3 - center) > 0);
        }
    }

    [Fact]
    public void FromMeshWeldsPositionsAndKeepsTheSurface()
    {
        var original = PrimitiveBuilder.Build(new SphereParams { Segments = 8 });
        var converted = PolyMeshConverter.ToMesh(original);
        var back = PolyMeshConverter.FromMesh(converted)!;
        Assert.Empty(back.Validate());
        Assert.Equal(original.Positions.Count, back.Positions.Count);
        Assert.Equal(original.Topology.EulerCharacteristic, back.Topology.EulerCharacteristic);
        Assert.All(back.Faces, f => Assert.Equal(3, f.Count));
        float AreaOf(PolyMesh m) => Enumerable.Range(0, m.Faces.Count).Sum(i => m.Topology.FaceArea(i));
        Assert.Equal(AreaOf(original), AreaOf(back), 3);
    }

    [Fact]
    public void FromMeshKeepsMaterialsAndUvs()
    {
        var box = PrimitiveBuilder.Build(new BoxParams());
        var back = PolyMeshConverter.FromMesh(PolyMeshConverter.ToMesh(box))!;
        Assert.Equal(box.Faces.Select(f => f.MaterialId).Distinct().OrderBy(x => x), back.Faces.Select(f => f.MaterialId).Distinct().OrderBy(x => x));
        Assert.Contains(back.Faces, f => f.Uv.Any(uv => uv.X > 0.5f));
        Assert.Equal(12, back.Faces.Count);
    }

    [Fact]
    public void FromMeshReturnsNullWithoutTriangles()
    {
        Assert.Null(PolyMeshConverter.FromMesh(new UnifiedIndexedMesh()));
    }
}
