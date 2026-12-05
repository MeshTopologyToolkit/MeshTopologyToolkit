using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using MeshTopologyToolkit.Gltf;
using System.Numerics;
using System.Text;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Models;

/// <summary>
/// Writes a small MD3: 3 frames, two surfaces of one triangle each (the vertices rise by one unit per frame), and tags whose origin moves by one unit along X per frame.
/// The second tag turns by 90 degrees about Z in the last frame.
/// </summary>
internal static class Md3TestBuilder
{
    public const int Frames = 3;

    public static byte[] Build(string[] surfaces, string[] tags, int version = 15, string shader = "models/test/a.tga")
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        int numTags = tags.Length;
        int ofsFrames = 108, ofsTags = ofsFrames + Frames * 56, ofsSurfaces = ofsTags + Frames * numTags * 112;
        const int surfaceSize = 108 + 12 + 68 + 3 * 8 + Frames * 3 * 8;
        int ofsEof = ofsSurfaces + surfaces.Length * surfaceSize;

        w.Write(Encoding.ASCII.GetBytes("IDP3"));
        w.Write(version);
        w.Write(Name("test"));
        foreach (var i in new[] { 0, Frames, numTags, surfaces.Length, 0, ofsFrames, ofsTags, ofsSurfaces, ofsEof }) w.Write(i);

        for (int f = 0; f < Frames; ++f)
        {
            foreach (var x in new float[9]) w.Write(x);
            w.Write(0f);
            w.Write(Name("frame" + f, 16));
        }

        for (int f = 0; f < Frames; ++f)
        {
            for (int t = 0; t < numTags; ++t)
            {
                w.Write(Name(tags[t]));
                foreach (var x in new float[] { f, t, 0 }) w.Write(x); // origin
                var turn = t == 1 && f == Frames - 1;
                foreach (var x in turn ? new float[] { 0, 1, 0, -1, 0, 0, 0, 0, 1 } : new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) w.Write(x);
            }
        }

        foreach (var name in surfaces)
        {
            w.Write(Encoding.ASCII.GetBytes("IDP3"));
            w.Write(Name(name));
            foreach (var i in new[] { 0, Frames, 1, 3, 1, 108, 108 + 12, 108 + 12 + 68, 108 + 12 + 68 + 3 * 8, surfaceSize }) w.Write(i);
            foreach (var i in new[] { 0, 1, 2 }) w.Write(i);
            w.Write(Name(shader));
            w.Write(0);
            foreach (var (s, t) in new[] { (0f, 0f), (1f, 0f), (0f, 1f) }) { w.Write(s); w.Write(t); }
            for (int f = 0; f < Frames; ++f)
            {
                // The normal of the last frame is tilted: longitude 64 is a quarter turn.
                short normal = f == Frames - 1 ? (short)64 : (short)0;
                foreach (var (x, y) in new[] { (0, 0), (64, 0), (0, 64) })
                {
                    w.Write((short)x); w.Write((short)y); w.Write((short)(f * 64)); w.Write(normal);
                }
            }
        }
        return ms.ToArray();
    }

    private static byte[] Name(string name, int size = 64)
    {
        var bytes = new byte[size];
        Encoding.ASCII.GetBytes(name).CopyTo(bytes, 0);
        return bytes;
    }

    public const string Cfg = @"sex m
headoffset 0 0 0
footsteps normal

0 3 0 15 // BOTH_DEATH1
1 1 0 15 // TORSO_GESTURE
2 1 0 15 // LEGS_WALKCR
3 2 1 10 // LEGS_RUN
";
}

public class Md3Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mtt-md3-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private string Write(string file, byte[] data)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_folder, file))!);
        var path = Path.Combine(_folder, file);
        File.WriteAllBytes(path, data);
        return path;
    }

    private string WritePlayer(bool cfg = true)
    {
        Write("models/players/test/upper.md3", Md3TestBuilder.Build(new[] { "u_torso" }, new[] { "tag_head", "tag_weapon" }));
        Write("models/players/test/head.md3", Md3TestBuilder.Build(new[] { "h_head" }, Array.Empty<string>()));
        if (cfg) Write("models/players/test/animation.cfg", Encoding.ASCII.GetBytes(Md3TestBuilder.Cfg));
        return Write("models/players/test/lower.md3", Md3TestBuilder.Build(new[] { "l_legs" }, new[] { "tag_torso" }));
    }

    private static GameModel Read(string path, Action<GameModelReadOptions>? configure = null)
    {
        var options = new GameModelReadOptions();
        configure?.Invoke(options);
        Assert.True(new GameModelFileFormat(options).TryReadModel(new FileSystemEntry(path), out var model));
        return model;
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{expected} against {actual}");

    private static IEnumerable<Node> NodesOf(GameModel model) => model.Content.Scenes.SelectMany(s => s.VisitAllChildren());
    private static Node Find(GameModel model, string name) => NodesOf(model).First(n => n.Name == name);

    [Fact]
    public void SurfacesBecomeMeshesWithMorphTargets()
    {
        var path = Write("weapon/weapon.md3", Md3TestBuilder.Build(new[] { "s_a", "s_b" }, new[] { "tag_flash" }));
        var model = Read(path);
        Assert.Equal("Quake3", model.Format);
        Assert.Equal(new[] { "s_a", "s_b" }, model.Content.Meshes.Select(m => m.Name).ToArray());

        var mesh = (UnifiedIndexedMesh)model.Content.Meshes[0];
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var n));
        AssertNear(new Vector3(1, 0, 0), p[1]);
        AssertNear(new Vector3(0, 1, 0), p[2]);
        AssertNear(Vector3.UnitZ, n[0]);
        Assert.Equal(new[] { "frame1", "frame2" }, mesh.MorphTargets.Select(t => t.Name).ToArray());
        AssertNear(new Vector3(0, 0, 1), mesh.MorphTargets[0].PositionDeltas![0]);
        AssertNear(new Vector3(0, 0, 2), mesh.MorphTargets[1].PositionDeltas![0]);
        // The encoded normal of the last frame points along +X (quarter turn of the longitude).
        Assert.True(mesh.MorphTargets[1].NormalDeltas![0].X > 0.9f);
        Assert.Equal(new[] { 0, 2, 1 }, mesh.Indices.ToArray());
    }

    [Fact]
    public void TagsBecomeAttachmentsAndNodes()
    {
        var model = Read(Write("weapon/weapon.md3", Md3TestBuilder.Build(new[] { "s_a" }, new[] { "tag_flash", "tag_barrel" })));
        Assert.Equal(new[] { "tag_flash", "tag_barrel" }, model.Attachments.Select(a => a.Name).ToArray());
        AssertNear(new Vector3(0, 1, 0), model.Attachments[1].Origin);
        var node = Find(model, "tag_barrel");
        AssertNear(new Vector3(0, 1, 0), node.Transform.ToTRS().Translation);
        Assert.Equal("weapon", node.Parent!.Name);
    }

    [Fact]
    public void ModelWithoutConfigGetsOneClipWithAllFrames()
    {
        var model = Read(Write("weapon/weapon.md3", Md3TestBuilder.Build(new[] { "s_a", "s_b" }, new[] { "tag_flash", "tag_barrel" })));
        var sequence = Assert.Single(model.Sequences);
        Assert.Equal("frames", sequence.Name);
        Assert.Equal(3, sequence.FrameCount);
        var animation = Assert.Single(model.Content.Animations);
        Assert.Equal(4, animation.Tracks.Count); // two surfaces and two tags

        var weights = animation.Tracks.First(t => t.MorphWeights != null).MorphWeights!;
        Assert.Equal(new[] { 0f, 0.1f, 0.2f }, weights.Keys.Select(k => k.Time).ToArray());
        Assert.Equal(new[] { 0f, 1f }, weights.Keys[2].Weights);

        // The second tag turns by 90 degrees about Z in the last frame and moves along X.
        var tag = animation.Tracks.First(t => t.Target!.Name == "tag_barrel");
        var end = tag.Rotation!.Evaluate(0.2f);
        var rotated = Vector3.Transform(Vector3.UnitX, end);
        AssertNear(Vector3.UnitY, rotated);
        AssertNear(new Vector3(2, 1, 0), tag.Translation!.Evaluate(0.2f));
    }

    [Fact]
    public void FramesWithoutAnimationAreOnlyAMeshWhenThereIsOneFrame()
    {
        var data = Md3TestBuilder.Build(new[] { "s_a" }, Array.Empty<string>());
        var model = Read(Write("weapon/weapon.md3", data), o => o.IncludeAnimations = false);
        Assert.Empty(model.Content.Animations);
        Assert.Single(model.Sequences);
        Assert.Null(model.Sequences[0].AnimationName);
    }

    [Fact]
    public void PlayerIsAssembledFromThreeFiles()
    {
        var model = Read(WritePlayer());
        Assert.Equal(new[] { "l_legs", "u_torso", "h_head" }, model.Content.Meshes.Select(m => m.Name).ToArray());
        Assert.Equal("tag_torso", Find(model, "upper").Parent!.Name);
        Assert.Equal("tag_head", Find(model, "head").Parent!.Name);
        Assert.Equal("lower", Find(model, "tag_torso").Parent!.Name);
    }

    [Fact]
    public void PartsAreNotAssembledWhenAskedNotTo()
    {
        var model = Read(WritePlayer(), o => o.AssembleParts = false);
        Assert.Equal(new[] { "l_legs" }, model.Content.Meshes.Select(m => m.Name).ToArray());
    }

    [Fact]
    public void OpeningTheUpperBodyAloneReadsOnlyIt()
    {
        WritePlayer();
        var model = Read(Path.Combine(_folder, "models/players/test/upper.md3"));
        Assert.Equal(new[] { "u_torso" }, model.Content.Meshes.Select(m => m.Name).ToArray());
    }

    [Fact]
    public void AnimationConfigSelectsTheFramesAndTheParts()
    {
        var model = Read(WritePlayer());
        Assert.Equal(new[] { "BOTH_DEATH1", "TORSO_GESTURE", "LEGS_WALKCR", "LEGS_RUN" }, model.Sequences.Select(s => s.Name).ToArray());
        Assert.Equal(new[] { false, false, false, true }, model.Sequences.Select(s => s.Looping).ToArray());
        Assert.Equal(15f, model.Sequences[0].Fps);

        IEnumerable<string> Driven(string clip) => model.Content.Animations.First(a => a.Name == clip).Tracks
            .Where(t => t.MorphWeights != null).Select(t => t.Target!.Name!).ToArray();
        Assert.Equal(new[] { "l_legs", "u_torso", "h_head" }, Driven("BOTH_DEATH1").ToArray());
        Assert.Equal(new[] { "u_torso" }, Driven("TORSO_GESTURE").ToArray());
        Assert.Equal(new[] { "l_legs" }, Driven("LEGS_WALKCR").ToArray());

        // The leg frames are numbered after the torso frames: skip = WALKCR(2) - GESTURE(1) = 1, so LEGS_RUN starts at frame 2 and has one frame left.
        var run = model.Content.Animations.First(a => a.Name == "LEGS_RUN").Tracks.First(t => t.MorphWeights != null).MorphWeights!;
        Assert.Single(run.Keys);
        Assert.Equal(new[] { 0f, 1f }, run.Keys[0].Weights);
        var walk = model.Content.Animations.First(a => a.Name == "LEGS_WALKCR").Tracks.First(t => t.MorphWeights != null).MorphWeights!;
        Assert.Equal(new[] { 1f, 0f }, walk.Keys[0].Weights); // frame 2 - 1 = 1
    }

    private static byte[] Png(byte[] indices)
    {
        var palette = QuakeMdlTestBuilder.Palette();
        return MiptexDecoder.EncodePng(2, 2, indices.Select(i => new Color32(palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2], 255)).ToArray());
    }

    private static byte[] BaseColor(GameModel model, string surface)
    {
        var material = model.Content.Materials.First(m => m.Name == surface);
        using var stream = material.TextureParams[MaterialParam.BaseColor].FileSystemEntry!.OpenRead()!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    [Fact]
    public void SkinFilesPickTheImagesAndTheShaderIsTheFallback()
    {
        WritePlayer();
        Write("models/players/test/lower_default.skin", Encoding.ASCII.GetBytes("l_legs,models/players/test/default.png\r\ntag_torso,\r\n"));
        Write("models/players/test/lower_red.skin", Encoding.ASCII.GetBytes("l_legs,models/players/test/red.png\n"));
        Write("models/players/test/default.png", Png(new byte[] { 1, 2, 3, 4 }));
        Write("models/players/test/red.png", Png(new byte[] { 5, 6, 7, 8 }));
        // The shader of the upper body is "models/test/a.tga": only a .png of that name exists.
        Write("models/test/a.png", Png(new byte[] { 9, 9, 9, 9 }));

        var model = Read(Path.Combine(_folder, "models/players/test/lower.md3"));
        Assert.Equal(Png(new byte[] { 1, 2, 3, 4 }), BaseColor(model, "l_legs"));
        Assert.Equal(Png(new byte[] { 9, 9, 9, 9 }), BaseColor(model, "u_torso"));

        var red = Read(Path.Combine(_folder, "models/players/test/lower.md3"), o => o.SkinName = "red");
        Assert.Equal(Png(new byte[] { 5, 6, 7, 8 }), BaseColor(red, "l_legs"));
    }

    [Fact]
    public void MissingImageLeavesTheMaterialUntextured()
    {
        var model = Read(Write("weapon/weapon.md3", Md3TestBuilder.Build(new[] { "s_a" }, Array.Empty<string>())));
        Assert.DoesNotContain(MaterialParam.BaseColor, Assert.Single(model.Content.Materials).TextureParams.Keys);
    }

    [Fact]
    public void OtherVersionsAndBrokenFilesAreRejected()
    {
        var format = new GameModelFileFormat();
        var path = Write("weapon/weapon.md3", Md3TestBuilder.Build(new[] { "s_a" }, Array.Empty<string>(), version: 14));
        Assert.False(format.TryRead(new FileSystemEntry(path), out _));

        var good = Md3TestBuilder.Build(new[] { "s_a" }, new[] { "tag_flash" });
        foreach (var length in new[] { 0, 3, 107, 108, 300, good.Length - 1 })
        {
            File.WriteAllBytes(path, good.Take(length).ToArray());
            Assert.False(format.TryRead(new FileSystemEntry(path), out _), $"length {length}");
        }

        var bad = (byte[])good.Clone();
        var surface = 108 + 3 * 56 + 3 * 112;
        BitConverter.GetBytes(77).CopyTo(bad, surface + 108); // first triangle index
        File.WriteAllBytes(path, bad);
        Assert.False(format.TryRead(new FileSystemEntry(path), out _));
    }

    [Fact]
    public void GltfRoundTripKeepsMeshesTargetsAndTagTracks()
    {
        var model = Read(WritePlayer());
        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "player.glb"), model.Content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("player.glb", stream!.ToArray()), out var restored));

        Assert.Equal(3, restored.Meshes.Count);
        Assert.All(restored.Meshes, m => Assert.Equal(2, m.AsUnified().MorphTargets.Count));
        Assert.Equal(model.Content.Animations.Count, restored.Animations.Count);
        var death = restored.Animations.First(a => a.Name == "BOTH_DEATH1");
        Assert.Contains(death.Tracks, t => t.MorphWeights != null);
        Assert.Contains(death.Tracks, t => t.Translation != null);
    }
}

/// <summary>Checks the MD3 reader against an installed Quake III. Every test passes without doing anything when the game is not installed.</summary>
public class Md3RealDataTests
{
    private static readonly string BaseDir = Path.Combine(Environment.GetEnvironmentVariable("MTT_Q3_DIR") ?? @"D:\SteamLibrary\steamapps\common\Quake 3 Arena", "baseq3");
    private readonly ITestOutputHelper _output;

    public Md3RealDataTests(ITestOutputHelper output) => _output = output;

    private static IArchive? OpenPak()
    {
        var path = Path.Combine(BaseDir, "pak0.pk3");
        return File.Exists(path) ? ZipArchiveAdapter.Open(path) : null;
    }

    private static GameModel Read(IArchive pak, string name, Action<GameModelReadOptions>? configure = null)
    {
        var options = new GameModelReadOptions();
        configure?.Invoke(options);
        Assert.True(new GameModelFileFormat(options).TryReadModel(new ArchiveFileSystemEntry(pak, name), out var model), name);
        return model;
    }

    private static double SignedVolume(IEnumerable<IMesh> meshes)
    {
        double volume = 0;
        foreach (var mesh in meshes.Select(m => m.AsUnified()))
        {
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
            for (int i = 0; i < mesh.Indices.Count; i += 3)
                volume += Vector3.Dot(p[mesh.Indices[i]], Vector3.Cross(p[mesh.Indices[i + 1]], p[mesh.Indices[i + 2]])) / 6.0;
        }
        return volume;
    }

    [Theory]
    [InlineData("sarge")]
    [InlineData("visor")]
    [InlineData("xaero")]
    public void PlayersAreAssembledAndAnimated(string player)
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, $"models/players/{player}/lower.md3");

        Assert.True(model.Content.Meshes.Count >= 3, $"{model.Content.Meshes.Count} meshes");
        Assert.True(model.Sequences.Count >= 25, $"{model.Sequences.Count} clips");
        Assert.Equal(model.Sequences.Count, model.Content.Animations.Count);
        Assert.Contains(model.Sequences, s => s.Name == "LEGS_RUN");
        Assert.Contains(model.Attachments, a => a.Name == "tag_torso");
        Assert.Contains(model.Attachments, a => a.Name == "tag_head");
        Assert.Contains(model.Content.Materials, m => m.TextureParams.ContainsKey(MaterialParam.BaseColor));
        Assert.True(SignedVolume(model.Content.Meshes) > 0, player);

        _output.WriteLine($"{player}: {model.Content.Meshes.Count} meshes, {model.Content.Materials.Count(m => m.TextureParams.ContainsKey(MaterialParam.BaseColor))} textured, clips: {string.Join(", ", model.Sequences.Select(s => s.Name + "(" + s.FrameCount + ")"))}");
    }

    [Fact]
    public void SkinNameChangesTheTextures()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        byte[] Bytes(GameModel m) => m.Content.Materials.Where(x => x.Name == "l_legs").Select(x =>
        {
            using var s = x.TextureParams[MaterialParam.BaseColor].FileSystemEntry!.OpenRead()!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }).First();
        var normal = Read(pak, "models/players/sarge/lower.md3");
        var red = Read(pak, "models/players/sarge/lower.md3", o => o.SkinName = "red");
        Assert.NotEqual(Bytes(normal), Bytes(red));
    }

    [Fact]
    public void WeaponHasItsTags()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, "models/weapons2/rocketl/rocketl.md3");
        Assert.Contains(model.Attachments, a => a.Name == "tag_flash");
        Assert.True(SignedVolume(model.Content.Meshes) > 0);
    }

    [Fact]
    public void ReadsEveryModelOfThePak()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        int count = 0;
        foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".md3", StringComparison.OrdinalIgnoreCase)))
        {
            Read(pak, entry.FullName);
            count++;
        }
        Assert.True(count > 300, $"{count} models");
    }

    [Fact]
    public void ExportedGltfKeepsTheFrames()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, "models/players/sarge/lower.md3");
        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "sarge.glb"), model.Content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("sarge.glb", stream!.ToArray()), out var restored));
        Assert.Equal(model.Content.Meshes.Count, restored.Meshes.Count);
        Assert.Equal(model.Content.Animations.Count, restored.Animations.Count);
    }
}
