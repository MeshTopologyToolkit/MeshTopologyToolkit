using MeshTopologyToolkit.Collada;
using MeshTopologyToolkit.Gltf;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests;

public class ColladaFileFormatTests
{
    private readonly ITestOutputHelper _testOutput;

    public ColladaFileFormatTests(ITestOutputHelper testOutput)
    {
        this._testOutput = testOutput;
    }

    private static FileContainer ReadResource(IFileFormat format, string resource)
    {
        Assert.True(format.TryRead(StreamFileSystemEntry.FromEmbeddedResource(typeof(ColladaFileFormatTests).Namespace + "." + resource), out var content), resource);
        return content;
    }

    /// <summary>Writes the content as COLLADA and reads it again (in the space of the file, no conversion).</summary>
    private static FileContainer RoundTrip(FileContainer content, out string xml, ColladaFileFormat? format = null)
    {
        format ??= new ColladaFileFormat();
        var stream = new MemoryStream();
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream, "out.dae"), content));
        var bytes = stream.ToArray();
        xml = Encoding.UTF8.GetString(bytes).TrimStart('﻿');
        Assert.True(format.TryRead(new InMemoryFileSystemEntry("out.dae", bytes), out var result), "The written document cannot be read back.");
        return result;
    }

    private static IEnumerable<(Node Node, Matrix4x4 World)> MeshNodes(FileContainer content)
    {
        foreach (var scene in content.Scenes)
            foreach (var node in scene.VisitAllChildren())
                if (node.Mesh?.Mesh != null)
                    yield return (node, node.GetWorldSpaceTransform().ToMatrix());
    }

    private static int TriangleCount(IMesh mesh) => mesh.GetFaces().Count();

    private static List<Vector3> WorldCornerPositions(FileContainer content)
    {
        var result = new List<Vector3>();
        foreach (var (node, world) in MeshNodes(content))
        {
            var mesh = node.Mesh!.Mesh;
            var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
            var indices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
            foreach (var drawCall in mesh.DrawCalls.Where(d => d.Type == MeshTopology.TriangleList || d.Type == MeshTopology.TriangleStrip || d.Type == MeshTopology.TriangleFan))
                foreach (var face in drawCall.GetFaces())
                    foreach (var corner in new[] { face.A, face.B, face.C })
                        result.Add(Vector3.Transform(positions[indices[corner]], world));
        }
        return result;
    }

    private static void AssertSamePositions(List<Vector3> expected, List<Vector3> actual, float tolerance = 1e-4f)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
            Assert.True(Vector3.Distance(expected[i], actual[i]) < tolerance, $"corner {i}: {expected[i]} against {actual[i]}");
    }

    [Fact]
    public void Face102030InGltfAndColladaOfBothUpAxes()
    {
        var fileFormat = new FileFormatCollection(new GltfFileFormat(), new ColladaFileFormat());
        var variants = new[] { "samples.primitives.Face102030.glb", "samples.primitives.Face102030.dae", "samples.primitives.Face102030ZUp.dae" }
            .Select(r => ReadResource(fileFormat, r)).ToList();

        var positions = variants.Select(v => v.ToGltfSpace()).Select(WorldCornerPositions).ToList();
        foreach (var p in positions)
            _testOutput.WriteLine(string.Join("  ", p.Select(v => v.ToString())));
        Assert.Equal(positions[1].Count, positions[2].Count);
        // The same mesh with two different up axes ends up in the same place in glTF space.
        AssertSamePositions(positions[1], positions[2], 1e-3f);
        foreach (var variant in variants)
            Assert.Single(variant.Meshes);
    }

    [Theory]
    [InlineData("samples.kronos.MultiUVTest.glb")]
    [InlineData("samples.kronos.NormalTangentMirrorTest.glb")]
    [InlineData("samples.kronos.SimpleInstancing.glb")]
    [InlineData("samples.kronos.SimpleMeshes.gltf")]
    [InlineData("samples.kronos.SimpleMorph.gltf")]
    [InlineData("samples.kronos.SimpleSkin.gltf")]
    [InlineData("samples.kronos.VC.glb")]
    [InlineData("samples.primitives.Primitives.glb")]
    [InlineData("samples.primitives.TangentFaces.glb")]
    public void SamplesSurviveAWriteAndRead(string fileName)
    {
        var original = ReadResource(new GltfFileFormat(), fileName);
        var result = RoundTrip(original, out _);

        Assert.Equal(original.Scenes.Count > 0 ? original.Scenes[0].VisitAllChildren().Count() : 0, result.Scenes[0].VisitAllChildren().Count());
        Assert.Equal(MeshNodes(original).Count(), MeshNodes(result).Count());
        Assert.Equal(MeshNodes(original).Sum(n => TriangleCount(n.Node.Mesh!.Mesh)), MeshNodes(result).Sum(n => TriangleCount(n.Node.Mesh!.Mesh)));
        AssertSamePositions(WorldCornerPositions(original), WorldCornerPositions(result));

        // Attributes that were written come back.
        var originalMesh = MeshNodes(original).First().Node.Mesh!.Mesh;
        var resultMesh = MeshNodes(result).First().Node.Mesh!.Mesh;
        foreach (var key in originalMesh.GetAttributeKeys().Where(k => k.Name == MeshAttributeNames.Normal || k.Name == MeshAttributeNames.TexCoord || k.Name == MeshAttributeNames.Color))
            Assert.True(resultMesh.HasAttribute(key), $"{key} is lost");

        Assert.Equal(original.Skins.Count, result.Skins.Count);
        Assert.Equal(original.Animations.Count, result.Animations.Count);
        // Materials that the meshes use come back one for one.
        Assert.Equal(original.Meshes.SelectMany(m => m.DrawCalls.Select(d => d.MaterialIndex)).Distinct().Count() > 0 ? MeshNodes(original).SelectMany(n => n.Node.Mesh!.Materials).Distinct().Count() : 0,
            MeshNodes(result).SelectMany(n => n.Node.Mesh!.Materials).Distinct().Count());
    }

    [Fact]
    public void SkinAndAnimationRoundTrip()
    {
        var original = ReadResource(new GltfFileFormat(), "samples.kronos.SimpleSkin.gltf");
        var result = RoundTrip(original, out var xml);
        Assert.Contains("<skin ", xml);

        var skinA = Assert.Single(original.Skins);
        var skinB = Assert.Single(result.Skins);
        Assert.Equal(skinA.Joints.Count, skinB.Joints.Count);
        for (int i = 0; i < skinA.Joints.Count; i++)
        {
            var a = skinA.InverseBindMatrices[i];
            var b = skinB.InverseBindMatrices[i];
            Assert.True(MathF.Abs(a.M41 - b.M41) < 1e-4f && MathF.Abs(a.M42 - b.M42) < 1e-4f && MathF.Abs(a.M11 - b.M11) < 1e-4f && MathF.Abs(a.M22 - b.M22) < 1e-4f, $"joint {i}");
        }

        // Every vertex keeps its joints and weights.
        var meshA = MeshNodes(original).First().Node.Mesh!.Mesh.AsUnified();
        var meshB = MeshNodes(result).First().Node.Mesh!.Mesh.AsUnified();
        var jointsA = meshA.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var weightsA = meshA.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        var jointsB = meshB.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var weightsB = meshB.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        var indicesB = meshB.GetAttributeIndices(MeshAttributeKey.Position);
        var positionsA = meshA.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var positionsB = meshB.GetAttribute<Vector3>(MeshAttributeKey.Position);
        Assert.Equal(positionsA.Count, positionsB.Count);
        for (int v = 0; v < positionsA.Count; v++)
        {
            Assert.True(Vector3.Distance(positionsA[v], positionsB[v]) < 1e-5f);
            static Dictionary<int, float> ByJoint(Vector4 j, Vector4 w)
            {
                var d = new Dictionary<int, float>();
                var js = new[] { j.X, j.Y, j.Z, j.W };
                var ws = new[] { w.X, w.Y, w.Z, w.W };
                for (int k = 0; k < 4; k++)
                    if (ws[k] > 1e-6f)
                        d[(int)js[k]] = d.GetValueOrDefault((int)js[k]) + ws[k];
                return d;
            }
            var ma = ByJoint(jointsA[v], weightsA[v]);
            var mb = ByJoint(jointsB[v], weightsB[v]);
            Assert.True(ma.Keys.OrderBy(x => x).SequenceEqual(mb.Keys.OrderBy(x => x)), $"vertex {v} joints");
            foreach (var kv in ma)
                Assert.True(MathF.Abs(kv.Value - mb[kv.Key]) < 1e-4f, $"vertex {v} joint {kv.Key}");
        }

        // The animation: the same pose of every node halfway through.
        var animA = Assert.Single(original.Animations);
        var animB = Assert.Single(result.Animations);
        Assert.True(MathF.Abs(animA.Duration - animB.Duration) < 1e-3f, $"{animA.Duration} against {animB.Duration}");
        float time = animA.StartTime + animA.Duration * 0.5f;
        Assert.Equal(animA.Tracks.Count, animB.Tracks.Count);
        for (int ti = 0; ti < animA.Tracks.Count; ti++)
        {
            var trackA = animA.Tracks[ti];
            var trackB = animB.Tracks.First(t => t.Target == result.Scenes[0].VisitAllChildren().ElementAt(original.Scenes[0].VisitAllChildren().ToList().IndexOf(trackA.Target!)));
            var restA = trackA.Target!.Transform.ToTRS();
            var qa = trackA.Rotation != null ? trackA.Rotation.Evaluate(time) : restA.Rotation;
            var restB = trackB.Target!.Transform.ToTRS();
            var qb = trackB.Rotation != null ? trackB.Rotation.Evaluate(time) : restB.Rotation;
            Assert.True(MathF.Abs(Quaternion.Dot(qa, qb)) > 0.999f, $"{trackA.Target.Name}: {qa} against {qb}");
            var ta = trackA.Translation != null ? trackA.Translation.Evaluate(time) : restA.Translation;
            var tb = trackB.Translation != null ? trackB.Translation.Evaluate(time) : restB.Translation;
            Assert.True(Vector3.Distance(ta, tb) < 1e-3f);
        }
    }

    [Fact]
    public void MorphTargetsAndWeightAnimationRoundTrip()
    {
        var original = ReadResource(new GltfFileFormat(), "samples.kronos.SimpleMorph.gltf");
        var result = RoundTrip(original, out var xml);
        Assert.Contains("<morph ", xml);

        var meshA = MeshNodes(original).First().Node.Mesh!.Mesh;
        var meshB = MeshNodes(result).First().Node.Mesh!.Mesh;
        Assert.Equal(meshA.MorphTargets.Count, meshB.MorphTargets.Count);
        for (int t = 0; t < meshA.MorphTargets.Count; t++)
        {
            var a = meshA.MorphTargets[t].PositionDeltas!;
            var b = meshB.MorphTargets[t].PositionDeltas!;
            Assert.Equal(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++)
                Assert.True(Vector3.Distance(a[i], b[i]) < 1e-4f);
        }

        var nodeA = MeshNodes(original).First().Node;
        var nodeB = MeshNodes(result).First().Node;
        var defaultsA = nodeA.MorphWeights ?? new float[0];
        var defaultsB = nodeB.MorphWeights ?? new float[0];
        for (int i = 0; i < defaultsB.Length; i++)
            Assert.Equal(i < defaultsA.Length ? defaultsA[i] : 0f, defaultsB[i]);

        var animA = Assert.Single(original.Animations);
        var animB = Assert.Single(result.Animations);
        var curveA = animA.Tracks.First(t => t.MorphWeights != null).MorphWeights!;
        var curveB = animB.Tracks.First(t => t.MorphWeights != null).MorphWeights!;
        var wa = new float[curveA.WeightCount];
        var wb = new float[curveB.WeightCount];
        float time = animA.StartTime + animA.Duration * 0.37f;
        curveA.Evaluate(time, wa);
        curveB.Evaluate(time, wb);
        for (int i = 0; i < wa.Length; i++)
            Assert.True(MathF.Abs(wa[i] - wb[i]) < 1e-3f, $"weight {i}: {wa[i]} against {wb[i]}");
    }

    [Fact]
    public void MaterialsKeepColorsAlphaAndFlags()
    {
        var mesh = new UnifiedIndexedMesh("quad");
        var positions = new ListMeshVertexAttribute<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.Indices.Add(0); mesh.Indices.Add(1); mesh.Indices.Add(2);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleList, 0, 3));

        var material = new Material("glass", new Vector4(0.25f, 0.5f, 0.75f, 0.4f)) { AlphaMode = AlphaMode.Blend, DoubleSided = true };
        material.SetVector4(MaterialParam.Emissive, new Vector4(0.1f, 0.2f, 0.3f, 1f));
        material.SetScalar(MaterialParam.RoughnessFactor, 0.5f);
        material.SetScalar(MaterialParam.MetallicFactor, 0f);
        var content = new FileContainer();
        content.AddSingleMeshScene(new MeshReference(mesh, material));

        var result = RoundTrip(content, out var xml);
        var read = Assert.Single(result.Materials);
        Assert.Equal("glass", read.Name);
        Assert.Equal(AlphaMode.Blend, read.AlphaMode);
        Assert.True(read.DoubleSided);
        var color = read.Vector4Params[MaterialParam.BaseColor];
        Assert.True(Vector4.Distance(color, new Vector4(0.25f, 0.5f, 0.75f, 0.4f)) < 1e-4f, color.ToString());
        var emissive = read.Vector4Params[MaterialParam.Emissive];
        Assert.True(Vector3.Distance(new Vector3(emissive.X, emissive.Y, emissive.Z), new Vector3(0.1f, 0.2f, 0.3f)) < 1e-4f);
        Assert.Equal(0.5f, read.ScalarParams[MaterialParam.RoughnessFactor], 2);
    }

    [Fact]
    public void TexturesAreWrittenNextToTheDocumentAndFound()
    {
        var mesh = new UnifiedIndexedMesh("quad");
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) });
        mesh.AddAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), new ListMeshVertexAttribute<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1) });
        mesh.Indices.Add(0); mesh.Indices.Add(1); mesh.Indices.Add(2);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleList, 0, 3));

        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 9, 8, 7, 6 };
        var texture = new Texture("textures/wall.png", bytes) { WrapU = TextureWrap.Clamp, Filter = TextureFilter.Nearest };
        var material = new Material("wall");
        material.SetTexture(MaterialParam.BaseColor, texture);
        material.SetTexCoord(MaterialParam.BaseColor, 1);
        var content = new FileContainer();
        content.AddSingleMeshScene(new MeshReference(mesh, material));

        // A folder: the image is written next to the document.
        var entry = new InMemoryFileSystemEntry("out.dae", new byte[0]);
        var format = new ColladaFileFormat();
        Assert.True(format.TryWrite(entry, content));
        Assert.True(entry.GetNeigbourEntry("wall.png").Exists);
        Assert.Equal(bytes, entry.GetNeigbourEntry("wall.png").ReadAllBytes());

        Assert.True(format.TryRead(entry, out var result));
        var read = Assert.Single(result.Materials);
        var readTexture = read.TextureParams[MaterialParam.BaseColor];
        Assert.Equal(bytes, readTexture.FileSystemEntry!.ReadAllBytes());
        Assert.Equal(TextureWrap.Clamp, readTexture.WrapU);
        Assert.Equal(TextureFilter.Nearest, readTexture.Filter);
        Assert.Equal(1, read.TexCoordParams[MaterialParam.BaseColor]);

        // No folder to write to: the image goes into the document.
        var withoutFolder = RoundTrip(content, out var xml);
        Assert.Contains("data:image/png;base64,", xml);
        Assert.Equal(bytes, withoutFolder.Materials[0].TextureParams[MaterialParam.BaseColor].FileSystemEntry!.ReadAllBytes());
    }

    [Fact]
    public void NumbersAreWrittenWithTheInvariantCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var content = ReadResource(new GltfFileFormat(), "samples.kronos.SimpleSkin.gltf");
            var result = RoundTrip(content, out var xml);
            Assert.DoesNotMatch(@"\d,\d", string.Concat(XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "float_array" || e.Name.LocalName == "matrix").Select(e => e.Value)));
            AssertSamePositions(WorldCornerPositions(content), WorldCornerPositions(result));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void NamesAreMadeUniqueAndValid()
    {
        var mesh = new UnifiedIndexedMesh();
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) });
        mesh.Indices.Add(0); mesh.Indices.Add(1); mesh.Indices.Add(2);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleList, 0, 3));

        var scene = new Scene();
        scene.AddChild(new Node("same name") { Mesh = new MeshReference(mesh) });
        scene.AddChild(new Node("same name"));
        scene.AddChild(new Node("1 starts/with a digit & <more>"));
        scene.AddChild(new Node());
        var content = new FileContainer();
        content.Add(mesh);
        content.Add(scene);

        var result = RoundTrip(content, out var xml);
        var ids = XDocument.Parse(xml).Descendants().Select(e => e.Attribute("id")?.Value).Where(i => i != null).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => System.Xml.XmlConvert.VerifyNCName(id!));
        Assert.Equal(4, result.Scenes[0].Children.Count);
        Assert.Equal("1 starts/with a digit & <more>", result.Scenes[0].Children[2].Name);
    }

    [Fact]
    public void LinesAndStripsAreWritten()
    {
        var mesh = new UnifiedIndexedMesh("lines");
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) });
        foreach (var i in new[] { 0, 1, 2, 3 }) mesh.Indices.Add(i);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleStrip, 0, 4));
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.LineStrip, 0, 4));
        var content = new FileContainer();
        content.AddSingleMeshScene(mesh);

        var result = RoundTrip(content, out _);
        var read = MeshNodes(result).Single().Node.Mesh!.Mesh;
        Assert.Equal(6, read.DrawCalls.Where(d => d.Type == MeshTopology.TriangleList).Sum(d => d.NumIndices));
        Assert.Equal(6, read.DrawCalls.Where(d => d.Type == MeshTopology.LineList).Sum(d => d.NumIndices));
    }

    [Fact]
    public void MeshesWithoutASceneAreWrittenOnNodes()
    {
        var mesh = new UnifiedIndexedMesh("loose");
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) });
        mesh.Indices.Add(0); mesh.Indices.Add(1); mesh.Indices.Add(2);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleList, 0, 3));
        var content = new FileContainer();
        content.Add(mesh);

        var result = RoundTrip(content, out _);
        Assert.Single(MeshNodes(result));
    }

    [Fact]
    public void UpAxisIsWrittenAndTheFormatKnowsItsTransform()
    {
        var content = ReadResource(new GltfFileFormat(), "samples.kronos.SimpleMeshes.gltf");
        RoundTrip(content, out var xml, new ColladaFileFormat(ColladaUpAxis.Z));
        Assert.Contains("<up_axis>Z_UP</up_axis>", xml);
        Assert.Equal(SpaceTransform.X_ZY, new ColladaFileFormat(ColladaUpAxis.Z).FormatToGltfTransform.Rotation);
        Assert.True(new ColladaFileFormat().FormatToGltfTransform.FlipV);
    }

    [Fact]
    public void WritingThroughTheCollectionConvertsToTheSpaceOfTheFile()
    {
        var collection = new FileFormatCollection(new GltfFileFormat(), new ColladaFileFormat(ColladaUpAxis.Z));
        var original = ReadResource(collection, "samples.kronos.SimpleMeshes.gltf");

        var stream = new MemoryStream();
        Assert.True(collection.TryWrite(new StreamFileSystemEntry(() => stream, "out.dae"), original));
        Assert.True(collection.TryRead(new InMemoryFileSystemEntry("out.dae", stream.ToArray()), out var again));
        // Back in glTF space the positions are where they were.
        AssertSamePositions(WorldCornerPositions(original), WorldCornerPositions(again), 1e-3f);
    }
}
