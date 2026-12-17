using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class FilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("polyedit").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static PolyDocument SampleDocument()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams { Width = 2, Height = 3 }, new Vector3(1, 0, -2));
        var cyl = doc.AddPrimitive(new CylinderParams { Sides = 7 }, new Vector3(-3, 0, 1));
        doc.SetTransform(cyl.Id, rotation: Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.7f), scale: new Vector3(1, 2, 1));
        doc.ConvertToPoly(new[] { cyl.Id });
        doc.Convention = CoordinateConvention.Max3ds;
        return doc;
    }

    // ---- serializer ----

    [Fact]
    public void SceneJsonRoundTripsExactly()
    {
        var doc = SampleDocument();
        var loaded = PolySceneSerializer.Deserialize(PolySceneSerializer.Serialize(doc));
        Assert.Equal(CoordinateConvention.Max3ds, loaded.Convention);
        Assert.Equal(doc.Materials, loaded.Materials);
        Assert.Equal(doc.Objects.Count, loaded.Objects.Count);
        for (int i = 0; i < loaded.Objects.Count; ++i)
        {
            var a = doc.Objects[i];
            var b = loaded.Objects[i];
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Position, b.Position);
            Assert.Equal(a.Rotation, b.Rotation);
            Assert.Equal(a.Scale, b.Scale);
            Assert.Equal(a.Primitive, b.Primitive);
            Assert.Equal(a.Mesh, b.Mesh);
        }
    }

    [Fact]
    public void LoadedDocumentContinuesNumberingAfterTheLargestId()
    {
        var doc = SampleDocument();
        var loaded = PolySceneSerializer.Deserialize(PolySceneSerializer.Serialize(doc));
        var fresh = new PolyDocument();
        fresh.Load(loaded.Objects, loaded.Materials, loaded.Convention, null);
        Assert.Equal(3, fresh.AddPrimitive(new BoxParams(), Vector3.Zero).Id);
    }

    [Fact]
    public void SaveAndLoadThroughAFile()
    {
        var doc = SampleDocument();
        var path = Path.Combine(_dir, "a" + PolySceneSerializer.Extension);
        PolySceneSerializer.Save(doc, path);
        Assert.Equal(doc.Objects[0].Mesh, PolySceneSerializer.Load(path).Objects[0].Mesh);
    }

    [Fact]
    public void UnknownPropertiesAreIgnored()
    {
        var text = PolySceneSerializer.Serialize(SampleDocument()).Replace("\"format\"", "\"future\": 1,\n  \"format\"");
        Assert.Equal(2, PolySceneSerializer.Deserialize(text).Objects.Count);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"format\":\"polyscene\",\"version\":99,\"objects\":[]}")]
    [InlineData("{\"format\":\"polyscene\",\"version\":1,\"objects\":[{\"id\":1}]}")]
    public void BadFilesFailWithFormatException(string text)
    {
        Assert.Throws<FormatException>(() => PolySceneSerializer.Deserialize(text));
    }

    [Fact]
    public void OutOfRangeIndicesAndBrokenNumbersAreRejected()
    {
        var good = PolySceneSerializer.Serialize(SampleDocument());
        Assert.Throws<FormatException>(() => PolySceneSerializer.Deserialize(good.Replace("\"mat\": 1", "\"mat\": 0")));
        var broken = System.Text.Json.Nodes.JsonNode.Parse(good)!;
        broken["objects"]![0]!["mesh"]!["faces"]![0]!["v"]![0] = 9999;
        Assert.Throws<FormatException>(() => PolySceneSerializer.Deserialize(broken.ToJsonString()));
        Assert.Throws<FormatException>(() => PolySceneSerializer.Deserialize(good.Replace("\"scale\": [", "\"scale\": [1e999,")));
    }

    // ---- SceneBuilder ----

    [Fact]
    public void ContainerHasOneNodePerObjectWithItsTransform()
    {
        var doc = SampleDocument();
        var container = SceneBuilder.ToContainer(doc);
        var nodes = container.Scenes[0].Children;
        Assert.Equal(2, nodes.Count);
        foreach (var o in doc.Objects)
        {
            var node = nodes.Single(n => n.Name == o.Name);
            var matrix = node.GetWorldSpaceTransform().ToMatrix();
            Assert.True(Matrix4x4.Invert(o.LocalToWorld, out var inverse));
            var delta = matrix * inverse;
            Assert.True(MathF.Abs(delta.M11 - 1) < 1e-4f && MathF.Abs(delta.M22 - 1) < 1e-4f && MathF.Abs(delta.M33 - 1) < 1e-4f && delta.Translation.Length() < 1e-4f);
        }
    }

    [Fact]
    public void ContainerCanBeImportedBackWithTheSameGeometry()
    {
        var doc = SampleDocument();
        var imported = SceneBuilder.FromContainer(SceneBuilder.ToContainer(doc));
        Assert.Equal(2, imported.Objects.Count);
        var box = imported.Objects.Single(o => o.Name == "Box001");
        Assert.True(Vector3.Distance(box.Position, new Vector3(1, 0, -2)) < 1e-4f);
        Assert.Equal(12, box.Mesh.Faces.Count);
        Assert.Empty(box.Mesh.Validate());
        Assert.NotEmpty(imported.Materials);
        Assert.All(box.Mesh.Faces, f => Assert.InRange(f.MaterialId, 1, imported.Materials.Count));
    }

    [Fact]
    public void OnlyTheRequestedObjectsAreExported()
    {
        var doc = SampleDocument();
        var container = SceneBuilder.ToContainer(doc, new[] { doc.Objects[0].Id });
        Assert.Single(container.Scenes[0].Children);
    }

    // ---- ModelFiles ----

    [Theory]
    [InlineData(".glb")]
    [InlineData(".gltf")]
    [InlineData(".fbx")]
    public void ExportAndReimportKeepsThePositions(string extension)
    {
        var doc = SampleDocument();
        var path = Path.Combine(_dir, "out" + extension);
        Assert.True(ModelFiles.TryWrite(SceneBuilder.ToContainer(doc), path, doc.Convention));
        Assert.True(ModelFiles.TryRead(path, out var container));
        var imported = SceneBuilder.FromContainer(container);
        Assert.Equal(2, imported.Objects.Count);

        float WorldMaxY(IEnumerable<(PolyMesh Mesh, Matrix4x4 World)> items) =>
            items.SelectMany(i => i.Mesh.Positions.Select(p => Vector3.Transform(p, i.World).Y)).Max();
        var expected = WorldMaxY(doc.Objects.Select(o => (o.Mesh, o.LocalToWorld)));
        var actual = WorldMaxY(imported.Objects.Select(o =>
            (o.Mesh, Matrix4x4.CreateScale(o.Scale) * Matrix4x4.CreateFromQuaternion(o.Rotation) * Matrix4x4.CreateTranslation(o.Position))));
        Assert.Equal(expected, actual, 3);
    }

    [Fact]
    public void ObjExportBakesTheConvention()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams { Width = 1, Depth = 1, Height = 4 }, Vector3.Zero);
        double HeightAlong(CoordinateConvention c, int axis)
        {
            var path = Path.Combine(_dir, $"{c.Name}.obj");
            Assert.True(ModelFiles.TryWrite(SceneBuilder.ToContainer(doc), path, c));
            var values = File.ReadLines(path).Where(l => l.StartsWith("v ")).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToList();
            return values.Max(v => v[axis]) - values.Min(v => v[axis]);
        }
        Assert.Equal(4, HeightAlong(CoordinateConvention.Unity, 1), 3);
        Assert.Equal(4, HeightAlong(CoordinateConvention.Max3ds, 2), 3);
        Assert.Equal(1, HeightAlong(CoordinateConvention.Max3ds, 1), 3);
    }

    [Fact]
    public void LeftHandedObjExportKeepsTheSurfaceFacingOutward()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var path = Path.Combine(_dir, "u.obj");
        Assert.True(ModelFiles.TryWrite(SceneBuilder.ToContainer(doc), path, CoordinateConvention.Unity));
        Assert.True(ModelFiles.TryRead(path, out var container));
        // The mirror that makes the data left-handed reverses the orientation, and the flipped indices undo that, so the plain
        // right-handed reading of the file still has every face pointing away from the center.
        var mesh = PolyMeshConverter.FromMesh(container.Meshes[0])!;
        var center = mesh.Bounds.Center();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var c = mesh.Faces[f].Vertices.Aggregate(Vector3.Zero, (a, v) => a + mesh.Positions[v]) / mesh.Faces[f].Count;
            Assert.True(Vector3.Dot(mesh.Topology.FaceNormal(f), c - center) > 0);
        }
    }
}
