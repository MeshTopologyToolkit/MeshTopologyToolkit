using MeshTopologyToolkit.UltimateTrim;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.UltimateTrim;

public class TrimUnwrapperTests
{
    private static TrimSheet Sheet() => new TrimSheet(new[] { 8, 16, 32, 64, 128, 256, 448 }, 1024, 8, 5.0f);

    private static FileContainer BoxContainer(Vector3 size)
    {
        var mesh = Shapes.BuildBox(new ShapeGenerationOptions(Matrix4x4.CreateScale(size), MeshAttributeMask.All, false));
        var container = new FileContainer();
        container.AddSingleMeshScene(mesh);
        return container;
    }

    private static FileContainer CylinderContainer(float radius, float height, int segments)
    {
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var indices = new List<int>();
        for (int i = 0; i <= segments; ++i)
        {
            var a = MathF.PI * 2 * i / segments;
            var n = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            positions.Add(n * radius + new Vector3(0, -height / 2, 0));
            positions.Add(n * radius + new Vector3(0, height / 2, 0));
            normals.Add(n);
            normals.Add(n);
        }
        for (int i = 0; i < segments; ++i)
        {
            var b = i * 2;
            indices.AddRange(new[] { b, b + 1, b + 2, b + 1, b + 3, b + 2 });
        }
        foreach (var sign in new[] { 1, -1 })
        {
            var center = positions.Count;
            positions.Add(new Vector3(0, sign * height / 2, 0));
            normals.Add(new Vector3(0, sign, 0));
            var ring = positions.Count;
            for (int i = 0; i < segments; ++i)
            {
                var a = MathF.PI * 2 * i / segments;
                positions.Add(new Vector3(MathF.Cos(a) * radius, sign * height / 2, MathF.Sin(a) * radius));
                normals.Add(new Vector3(0, sign, 0));
            }
            for (int i = 0; i < segments; ++i)
            {
                var a = ring + i;
                var b = ring + (i + 1) % segments;
                if (sign > 0)
                    indices.AddRange(new[] { center, b, a });
                else
                    indices.AddRange(new[] { center, a, b });
            }
        }
        var mesh = new UnifiedIndexedMesh();
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddIndices(indices);
        mesh.WithTriangleList();
        var container = new FileContainer();
        container.AddSingleMeshScene(mesh);
        return container;
    }

    [Fact]
    public void BoxHasSixPlanarCharts()
    {
        var mapping = TrimUnwrapper.AutoMap(BoxContainer(new Vector3(1, 0.25f, 2)), Sheet());
        Assert.Equal(6, mapping.Charts.Count);
        Assert.All(mapping.Charts, c => Assert.Equal(ChartKind.Planar, c.Kind));
        Assert.Equal(12, mapping.Charts.Sum(c => c.TriangleCount));
    }

    [Fact]
    public void CylinderIsOneBandAndTwoCaps()
    {
        var mapping = TrimUnwrapper.AutoMap(CylinderContainer(0.5f, 2.0f, 36), Sheet());
        Assert.Equal(1, mapping.Charts.Count(c => c.Kind == ChartKind.Band));
        Assert.Equal(2, mapping.Charts.Count(c => c.Kind == ChartKind.Planar));
        var band = mapping.Charts.Single(c => c.Kind == ChartKind.Band);
        var circumference = 2.0f * MathF.PI * 0.5f;
        // The polygon with 36 sides is a bit shorter than the circle.
        Assert.InRange(band.Width, circumference * 0.99f, circumference * 1.001f);
        Assert.Equal(2.0f, band.Height, 3);
    }

    [Fact]
    public void UnwrappedUvsStayInsideTheTrimRows()
    {
        var sheet = Sheet();
        var args = sheet.ToArguments();
        foreach (var container in new[] { BoxContainer(new Vector3(1, 0.25f, 2)), CylinderContainer(0.5f, 2.0f, 36) })
        {
            var mapping = TrimUnwrapper.AutoMap(container, sheet);
            var result = TrimUnwrapper.Apply(container, mapping);
            var mesh = result.Meshes[0].AsSeparated();
            var uvs = mesh.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
            var uvIndices = mesh.GetAttributeIndices(MeshAttributeKey.TexCoord);
            var source = container.Meshes[0].AsSeparated();
            Assert.True(uvIndices.Count >= source.GetAttributeIndices(MeshAttributeKey.Position).Count);
            Assert.Equal(0, uvIndices.Count % 3);

            var rows = args.TrimRecepies.Select(r => (r.TexCoord.Y - 1e-4f, r.TexCoord.Y + r.TexCoordSize.Y + 1e-4f)).ToList();
            for (int i = 0; i < uvIndices.Count; i += 3)
            {
                var vs = Enumerable.Range(0, 3).Select(k => uvs[uvIndices[i + k]].Y).ToList();
                Assert.Contains(rows, r => vs.All(v => v >= r.Item1 && v <= r.Item2));
                foreach (var k in Enumerable.Range(0, 3))
                    Assert.InRange(uvs[uvIndices[i + k]].X, -1e-4f, 1.0f + 1e-4f);
            }
        }
    }

    [Fact]
    public void ThinFaceUsesMatchingTrim()
    {
        var sheet = Sheet();
        var args = sheet.ToArguments();
        var mapping = TrimUnwrapper.AutoMap(BoxContainer(new Vector3(2.0f, args.TrimRecepies[2].SizeInUnits.Y, 2.0f)), sheet);
        // The two big faces are 2x2, the four sides are 2 x trim height.
        Assert.Equal(4, mapping.Charts.Count(c => c.Trim == 2));
    }

    [Fact]
    public void MappingSurvivesJson()
    {
        var container = BoxContainer(new Vector3(1, 1, 1));
        var mapping = TrimUnwrapper.AutoMap(container, Sheet());
        mapping.Charts[0].Locked = true;
        mapping.Charts[0].Rotation = 1;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + TrimMapping.FileExtension);
        try
        {
            mapping.Save(path);
            var loaded = TrimMapping.Load(path);
            Assert.Equal(mapping.Charts.Count, loaded.Charts.Count);
            Assert.True(loaded.Charts[0].Locked);
            Assert.Equal(1, loaded.Charts[0].Rotation);
            Assert.Equal(mapping.Charts[3].Triangles.Count, loaded.Charts[3].Triangles.Count);
            Assert.Equal(mapping.Sheet.TrimHeights, loaded.Sheet.TrimHeights);

            // Applying the loaded mapping gives the same UVs.
            var a = TrimUnwrapper.Apply(container, mapping).Meshes[0].AsSeparated();
            var b = TrimUnwrapper.Apply(container, loaded).Meshes[0].AsSeparated();
            Assert.Equal(a.GetAttribute<Vector2>(MeshAttributeKey.TexCoord).ToList(), b.GetAttribute<Vector2>(MeshAttributeKey.TexCoord).ToList());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void RebindKeepsLockedCharts()
    {
        var sheet = Sheet();
        var original = TrimUnwrapper.AutoMap(BoxContainer(new Vector3(1, 1, 1)), sheet);
        var edited = original.Charts[2];
        edited.Locked = true;
        edited.Trim = 5;
        edited.FlipU = true;

        var moved = BoxContainer(new Vector3(1, 1, 1));
        moved.Scenes[0].Children[0].Transform = new TRSTransform(new Vector3(0.05f, 0, 0));
        var fresh = original.Rebind(TrimUnwrapper.AutoMap(moved, sheet));
        var match = fresh.Charts.Single(c => c.Locked);
        Assert.Equal(5, match.Trim);
        Assert.True(match.FlipU);
        Assert.Equal(edited.Normal, match.Normal);
    }

    [Fact]
    public void OrientedRectFindsRotatedRectangle()
    {
        var angle = 0.6f;
        var u = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var v = new Vector2(-u.Y, u.X);
        var points = new List<Vector2> { Vector2.Zero, u * 4, u * 4 + v * 1, v * 1, u * 2 + v * 0.5f };
        var rect = OrientedRect2.MinArea(points);
        Assert.Equal(4.0f, MathF.Max(rect.SizeU, rect.SizeV), 3);
        Assert.Equal(1.0f, MathF.Min(rect.SizeU, rect.SizeV), 3);
    }

    [Fact]
    public void StretchedWholeTrimFace()
    {
        // A face with the exact size of a trim covers the whole trim.
        var sheet = Sheet();
        var args = sheet.ToArguments();
        var recepie = args.TrimRecepies[3];
        var container = new FileContainer();
        var mesh = new UnifiedIndexedMesh();
        var half = new Vector3(recepie.SizeInUnits.X, recepie.SizeInUnits.Y, 0) * 0.5f;
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { new Vector3(-half.X, -half.Y, 0), new Vector3(half.X, -half.Y, 0), new Vector3(half.X, half.Y, 0), new Vector3(-half.X, half.Y, 0) });
        mesh.AddAttribute(MeshAttributeKey.Normal, new ListMeshVertexAttribute<Vector3> { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ });
        mesh.AddIndices(new[] { 0, 1, 2, 0, 2, 3 });
        mesh.WithTriangleList();
        container.AddSingleMeshScene(mesh);

        var mapping = TrimUnwrapper.AutoMap(container, sheet);
        Assert.Single(mapping.Charts);
        Assert.Equal(3, mapping.Charts[0].Trim);
        var result = TrimUnwrapper.Apply(container, mapping).Meshes[0].AsSeparated();
        var uvs = result.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        var box = new BoundingBox2(uvs);
        Assert.Equal(recepie.TexCoord.X, box.Min.X, 4);
        Assert.Equal(recepie.TexCoord.Y, box.Min.Y, 4);
        Assert.Equal(recepie.TexCoord.X + recepie.TexCoordSize.X, box.Max.X, 4);
        Assert.Equal(recepie.TexCoord.Y + recepie.TexCoordSize.Y, box.Max.Y, 4);
    }
}
