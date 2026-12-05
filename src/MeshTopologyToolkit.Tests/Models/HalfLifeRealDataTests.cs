using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Bsp;
using System.Numerics;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Models;

/// <summary>Checks the Half-Life reader against an installed game. Every test passes without doing anything when the game is not installed.</summary>
public class HalfLifeRealDataTests
{
    private static readonly string ModelsDir = Path.Combine(Environment.GetEnvironmentVariable("MTT_HL_DIR") ?? @"C:\Program Files (x86)\Steam\steamapps\common\Half-Life", "valve", "models");
    private readonly ITestOutputHelper _output;

    public HalfLifeRealDataTests(ITestOutputHelper output) => _output = output;

    private static GameModel? Load(string name, Action<GameModelReadOptions>? configure = null)
    {
        var path = Path.Combine(ModelsDir, name);
        if (!File.Exists(path)) return null;
        var options = new GameModelReadOptions();
        configure?.Invoke(options);
        Assert.True(new GameModelFileFormat(options).TryReadModel(new FileSystemEntry(path), out var model), name);
        return model;
    }

    [Theory]
    [InlineData("barney.mdl")]
    [InlineData("scientist.mdl")]
    [InlineData("hgrunt.mdl")]
    [InlineData("headcrab.mdl")]
    [InlineData("gordon.mdl")]
    public void ReadsSkinnedModelWithAnimations(string name)
    {
        var model = Load(name);
        if (model == null) return;
        var content = model.Content;
        var mesh = Assert.IsType<UnifiedIndexedMesh>(Assert.Single(content.Meshes));
        Assert.Single(content.Skins);
        Assert.NotEmpty(content.Animations);
        Assert.NotEmpty(model.Sequences);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
        Assert.True(positions.Count > 100);
        Assert.True(mesh.Indices.Count > 0 && mesh.Indices.Count % 3 == 0);
        foreach (var material in content.Materials)
            Assert.NotEmpty(material.TextureParams);

        _output.WriteLine($"{name}: {positions.Count} vertices, {mesh.Indices.Count / 3} triangles, {content.Skins[0].Joints.Count} bones, {content.Animations.Count} animations, {content.Materials.Count} materials");
    }

    [Theory]
    [InlineData("barney.mdl")]
    [InlineData("scientist.mdl")]
    [InlineData("headcrab.mdl")]
    public void WindingAgreesWithStoredNormals(string name)
    {
        var model = Load(name);
        if (model == null) return;
        var mesh = (UnifiedIndexedMesh)model.Content.Meshes[0];
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var n));
        int agree = 0, total = 0;
        for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
        {
            int a = (int)mesh.Indices[i], b = (int)mesh.Indices[i + 1], c = (int)mesh.Indices[i + 2];
            var face = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
            if (face.LengthSquared() < 1e-6f) continue;
            ++total;
            if (Vector3.Dot(face, n[a] + n[b] + n[c]) > 0) ++agree;
        }
        _output.WriteLine($"{name}: {agree}/{total} triangles face the same way as their normals");
        Assert.True(agree > total * 0.9, $"{agree}/{total}");
    }

    [Fact]
    public void BindPoseIsAStandingCharacter()
    {
        var model = Load("barney.mdl");
        if (model == null) return;
        Assert.True(model.Content.Meshes[0].TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int i = 0; i < p.Count; ++i) { min = Vector3.Min(min, p[i]); max = Vector3.Max(max, p[i]); }
        _output.WriteLine($"bounds {min} .. {max}");
        // Half-Life humans are about 72 units tall along Z.
        Assert.InRange(max.Z - min.Z, 50f, 90f);
    }

    [Fact]
    public void ReadsSequenceGroupFilesAndBodyParts()
    {
        var model = Load("hgrunt.mdl");
        if (model == null) return;
        foreach (var sequence in model.Sequences.Take(5))
            _output.WriteLine($"{sequence.Name} {sequence.FrameCount}f @ {sequence.Fps} loop={sequence.Looping} anim={sequence.AnimationName}");
        foreach (var part in model.BodyParts)
            _output.WriteLine($"body part {part.Name}: {string.Join(", ", part.Models)}");
        Assert.True(model.Content.Animations.Count == model.Sequences.Count(s => s.AnimationName != null));
        Assert.True(model.BodyParts.Count > 0);
    }

    [Fact]
    public void BodySelectionChangesTheMesh()
    {
        var first = Load("hgrunt.mdl");
        var other = Load("hgrunt.mdl", o => o.Body = 1);
        if (first == null || other == null) return;
        Assert.NotEqual(((UnifiedIndexedMesh)first.Content.Meshes[0]).Indices.Count, ((UnifiedIndexedMesh)other.Content.Meshes[0]).Indices.Count);
    }

    [Fact]
    public void TextureFileIsReadForModelsWithoutTextures()
    {
        // The player models keep their textures in nameT.mdl.
        var model = Load("scientist.mdl");
        if (model == null) return;
        Assert.NotEmpty(model.Content.Textures);
    }

    [Fact]
    public void ReadsEveryModelOfTheGame()
    {
        if (!Directory.Exists(ModelsDir)) return;
        int read = 0, failed = 0;
        foreach (var file in Directory.EnumerateFiles(ModelsDir, "*.mdl"))
        {
            using var s = File.OpenRead(file);
            var head = new byte[8];
            s.ReadExactly(head, 0, 8);
            if (head[0] != 'I' || head[1] != 'D' || head[2] != 'S' || head[3] != 'T') continue; // IDSQ files hold sequences only
            if (BitConverter.ToInt32(head, 4) != 10) continue; // the alpha version 9 models are not supported
            var name = Path.GetFileNameWithoutExtension(file);
            if (name.EndsWith("t", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(ModelsDir, name.Substring(0, name.Length - 1) + ".mdl"))) continue; // texture file
            if (new GameModelFileFormat().TryReadModel(new FileSystemEntry(file), out _)) ++read;
            else { ++failed; _output.WriteLine("failed: " + name); }
        }
        _output.WriteLine($"{read} models read, {failed} failed");
        Assert.Equal(0, failed);
    }

    [Theory]
    [InlineData("barney.mdl")]
    [InlineData("headcrab.mdl")]
    [InlineData("scientist.mdl")]
    public void SkinnedPoseStaysCharacterSizedInEveryAnimation(string name)
    {
        var model = Load(name);
        if (model == null) return;
        var content = model.Content;
        var mesh = (UnifiedIndexedMesh)content.Meshes[0];
        var skin = content.Skins[0];
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var joints = mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);

        // The bind pose itself reproduces the vertices.
        float Height(Func<Node, Matrix4x4> local)
        {
            var world = new Dictionary<Node, Matrix4x4>();
            Matrix4x4 World(Node n)
            {
                if (world.TryGetValue(n, out var w)) return w;
                var m = local(n);
                if (n.Parent != null && skin.Joints.Contains(n.Parent)) m *= World(n.Parent);
                return world[n] = m;
            }
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int v = 0; v < positions.Count; ++v)
            {
                var j = skin.Joints[(int)joints[v].X];
                var p = Vector3.Transform(positions[v], skin.InverseBindMatrices[(int)joints[v].X] * World(j));
                Assert.False(float.IsNaN(p.X + p.Y + p.Z));
                minZ = Math.Min(minZ, p.Z); maxZ = Math.Max(maxZ, p.Z);
            }
            return maxZ - minZ;
        }

        Matrix4x4 Bind(Node n) => Matrix4x4.CreateFromQuaternion(((TRSTransform)n.Transform).Rotation) * Matrix4x4.CreateTranslation(((TRSTransform)n.Transform).Translation);
        var bindHeight = Height(Bind);

        foreach (var animation in content.Animations)
        {
            var tracks = animation.Tracks.ToDictionary(t => t.Target!);
            foreach (var time in new[] { animation.StartTime, animation.EndTime })
            {
                Matrix4x4 Pose(Node n)
                {
                    if (!tracks.TryGetValue(n, out var t)) return Bind(n);
                    return Matrix4x4.CreateFromQuaternion(t.Rotation!.Evaluate(time)) * Matrix4x4.CreateTranslation(t.Translation!.Evaluate(time));
                }
                var height = Height(Pose);
                Assert.True(height > bindHeight * 0.1f && height < bindHeight * 3f, $"{animation.Name} at {time}: {height} against bind pose {bindHeight}");
            }
        }
    }

    [Fact]
    public void ExportsToGltfAndBack()
    {
        var model = Load("barney.mdl");
        if (model == null) return;
        var content = model.Content.ToGltfSpace();
        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "barney.glb"), content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("barney.glb", stream!.ToArray()), out var restored));
        _output.WriteLine($"{restored.Animations.Count} animations restored");
        Assert.Single(restored.Skins);
        Assert.Equal(content.Skins[0].Joints.Count, restored.Skins[0].Joints.Count);
        Assert.Equal(content.Animations.Count, restored.Animations.Count);
    }
}
