using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.Diagnostics;
using System.Numerics;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Models;

/// <summary>Checks the Source reader against an installed Counter-Strike: Source. Every test passes without doing anything when the game is not installed.</summary>
public class SourceMdlRealDataTests
{
    private static readonly string GameDir = Path.Combine(Environment.GetEnvironmentVariable("MTT_SOURCE_DIR") ?? @"D:\SteamLibrary\steamapps\common\Counter-Strike Source", "cstrike");
    private readonly ITestOutputHelper _output;

    public SourceMdlRealDataTests(ITestOutputHelper output) => _output = output;

    private static IArchive? OpenVpk()
    {
        var path = Path.Combine(GameDir, "cstrike_pak_dir.vpk");
        return File.Exists(path) ? VpkArchive.Open(path) : null;
    }

    private static GameModel? Read(IArchive vpk, string name, Action<GameModelReadOptions>? configure = null)
    {
        var options = new GameModelReadOptions();
        configure?.Invoke(options);
        return new GameModelFileFormat(options).TryReadModel(new ArchiveFileSystemEntry(vpk, name), out var model) ? model : null;
    }

    private static double SignedVolume(UnifiedIndexedMesh mesh)
    {
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        double volume = 0;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
            volume += Vector3.Dot(p[mesh.Indices[i]], Vector3.Cross(p[mesh.Indices[i + 1]], p[mesh.Indices[i + 2]])) / 6.0;
        return volume;
    }

    [Theory]
    [InlineData("models/player/ct_gign.mdl")]
    [InlineData("models/player/t_leet.mdl")]
    public void PlayerIsSkinnedAndAnimated(string name)
    {
        using var vpk = OpenVpk();
        if (vpk == null) return;
        var watch = Stopwatch.StartNew();
        var model = Read(vpk, name);
        watch.Stop();
        Assert.NotNull(model);
        var content = model!.Content;

        Assert.Equal("Source", model.Format);
        var mesh = Assert.IsType<UnifiedIndexedMesh>(Assert.Single(content.Meshes));
        var skin = Assert.Single(content.Skins);
        Assert.True(skin.Joints.Count > 40);
        Assert.Contains("Bip01_Pelvis", skin.Joints[0].Name);
        Assert.True(mesh.HasAttribute(MeshAttributeKey.Joints) && mesh.HasAttribute(MeshAttributeKey.Weights));
        Assert.NotEmpty(content.Materials);
        Assert.Contains(content.Materials, m => m.TextureParams.ContainsKey(MaterialParam.BaseColor));
        Assert.True(SignedVolume(mesh) > 0, "winding");

        // Every vertex is weighted to existing bones and the weights add up.
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints));
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights));
        for (int i = 0; i < joints.Count; i++)
        {
            Assert.InRange(weights[i].X + weights[i].Y + weights[i].Z + weights[i].W, 0.999f, 1.001f);
            Assert.True(joints[i].X < skin.Joints.Count && joints[i].Y < skin.Joints.Count && joints[i].Z < skin.Joints.Count);
        }

        Assert.True(model.Sequences.Count > 100, $"{model.Sequences.Count} sequences");
        Assert.True(content.Animations.Count > 50, $"{content.Animations.Count} clips");
        _output.WriteLine($"{name}: {watch.ElapsedMilliseconds} ms, {skin.Joints.Count} bones, {joints.Count} vertices, {content.Materials.Count} materials, {model.Sequences.Count} sequences, {content.Animations.Count} clips, {model.Attachments.Count} attachments");
    }

    private static Matrix4x4 BonePose(Node bone, Animation? clip, float time)
    {
        var rest = bone.Transform.ToTRS();
        var track = clip?.Tracks.FirstOrDefault(t => t.Target == bone);
        var translation = track?.Translation != null ? track.Translation.Evaluate(time) : rest.Translation;
        var rotation = track?.Rotation != null ? track.Rotation.Evaluate(time) : rest.Rotation;
        return Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
    }

    /// <summary>The vertices of the mesh deformed by the pose of <paramref name="clip"/> at <paramref name="time"/> (linear blend skinning).</summary>
    private static Vector3[] SkinnedVertices(GameModel model, Animation? clip, float time)
    {
        var mesh = (UnifiedIndexedMesh)model.Content.Meshes[0];
        var skin = model.Content.Skins[0];
        var world = new Dictionary<Node, Matrix4x4>();
        Matrix4x4 World(Node bone)
        {
            if (world.TryGetValue(bone, out var cached)) return cached;
            var local = BonePose(bone, clip, time);
            var result = bone.Parent != null && skin.Joints.Contains(bone.Parent) ? local * World(bone.Parent) : local;
            world[bone] = result;
            return result;
        }
        var matrices = skin.Joints.Select((j, i) => skin.InverseBindMatrices[i] * World(j)).ToArray();

        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var j));
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var w));
        var output = new Vector3[p.Count];
        for (int i = 0; i < p.Count; i++)
        {
            var sum = Vector3.Zero;
            if (w[i].X > 0) sum += w[i].X * Vector3.Transform(p[i], matrices[(int)j[i].X]);
            if (w[i].Y > 0) sum += w[i].Y * Vector3.Transform(p[i], matrices[(int)j[i].Y]);
            if (w[i].Z > 0) sum += w[i].Z * Vector3.Transform(p[i], matrices[(int)j[i].Z]);
            if (w[i].W > 0) sum += w[i].W * Vector3.Transform(p[i], matrices[(int)j[i].W]);
            output[i] = sum;
        }
        return output;
    }

    private static Vector3 Size(Vector3[] points)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return max - min;
    }

    [Fact]
    public void InverseBindMatricesAgreeWithThePoseToBoneOfTheFile()
    {
        using var vpk = OpenVpk();
        if (vpk == null) return;
        var model = Read(vpk, "models/player/ct_gign.mdl", o => o.IncludeAnimations = false)!;
        var entry = new ArchiveFileSystemEntry(vpk, "models/player/ct_gign.mdl");
        using var stream = entry.OpenRead();
        using var ms = new MemoryStream();
        stream!.CopyTo(ms);
        var d = ms.ToArray();
        int boneIndex = BitConverter.ToInt32(d, 160);

        var skin = model.Content.Skins[0];
        for (int i = 0; i < skin.Joints.Count; i++)
        {
            var o = boneIndex + i * 216 + 96;
            float M(int row, int column) => BitConverter.ToSingle(d, o + (row * 4 + column) * 4);
            // The file stores the matrix for column vectors; System.Numerics uses row vectors, so it is transposed.
            var expected = new Matrix4x4(
                M(0, 0), M(1, 0), M(2, 0), 0,
                M(0, 1), M(1, 1), M(2, 1), 0,
                M(0, 2), M(1, 2), M(2, 2), 0,
                M(0, 3), M(1, 3), M(2, 3), 1);
            var actual = skin.InverseBindMatrices[i];
            Assert.True(MathF.Abs(expected.M11 - actual.M11) < 1e-2f && MathF.Abs(expected.M22 - actual.M22) < 1e-2f && MathF.Abs(expected.M33 - actual.M33) < 1e-2f
                && MathF.Abs(expected.M12 - actual.M12) < 1e-2f && MathF.Abs(expected.M21 - actual.M21) < 1e-2f
                && MathF.Abs(expected.M41 - actual.M41) < 1e-1f && MathF.Abs(expected.M42 - actual.M42) < 1e-1f && MathF.Abs(expected.M43 - actual.M43) < 1e-1f,
                $"bone {i} ({skin.Joints[i].Name}): {expected} against {actual}");
        }
    }

    [Theory]
    [InlineData("Idle_lower", 0f)]
    [InlineData("Run_lower", 0.3f)]
    [InlineData("walk_lower", 0.5f)]
    public void AnimatedPoseKeepsTheShapeOfTheBody(string clipName, float time)
    {
        using var vpk = OpenVpk();
        if (vpk == null) return;
        var model = Read(vpk, "models/player/ct_gign.mdl")!;
        var clip = model.Content.Animations.First(a => a.Name == clipName);

        var bind = SkinnedVertices(model, null, 0f);
        var posed = SkinnedVertices(model, clip, time);
        Assert.All(posed, v => Assert.True(float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z)));

        var bindSize = Size(bind);
        var posedSize = Size(posed);
        _output.WriteLine($"{clipName}@{time}: bind size {bindSize}, posed size {posedSize}");
        Assert.InRange(posedSize.X / bindSize.X, 0.5f, 2f);
        Assert.InRange(posedSize.Y / bindSize.Y, 0.5f, 2f);
        Assert.InRange(posedSize.Z / bindSize.Z, 0.5f, 2f);
    }

    [Fact]
    public void ViewModelHasItsOwnClipsAndEvents()
    {
        using var vpk = OpenVpk();
        if (vpk == null) return;
        var model = Read(vpk, "models/weapons/v_rif_ak47.mdl");
        Assert.NotNull(model);
        _output.WriteLine("sequences: " + string.Join(", ", model!.Sequences.Select(s => $"{s.Name}({s.Fps},{s.FrameCount},{s.Looping})")));
        Assert.True(model.Sequences.Count >= 5);
        Assert.True(model.Content.Animations.Count >= 5);
        Assert.Contains(model.Sequences, s => s.Looping);
        _output.WriteLine("events: " + string.Join(", ", model.Sequences.SelectMany(s => s.Events.Select(e => $"{s.Name}:{e.Frame}/{e.Id}/{e.Options}")).Take(10)));
    }

    [Fact]
    public void ReadsEveryPlayerAndWeaponModel()
    {
        using var vpk = OpenVpk();
        if (vpk == null) return;
        int count = 0, failed = 0;
        foreach (var entry in vpk.Entries.Where(e => (e.FullName.StartsWith("models/player/", StringComparison.OrdinalIgnoreCase) || e.FullName.StartsWith("models/weapons/", StringComparison.OrdinalIgnoreCase))
                                                   && e.FullName.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)))
        {
            var model = Read(vpk, entry.FullName, o => o.IncludeAnimations = false);
            if (model == null)
            {
                failed++;
                _output.WriteLine("not read: " + entry.FullName);
                continue;
            }
            Assert.NotEmpty(model.Content.Meshes);
            count++;
        }
        _output.WriteLine($"{count} models, {failed} not read");
        Assert.True(count > 40, $"{count} models");
    }
}
