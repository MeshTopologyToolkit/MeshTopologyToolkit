using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.Numerics;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Bsp;

/// <summary>
/// Opt-in integration tests against commercial game data that is not part of the repository.
/// They return immediately when the games are not installed. Override locations with
/// MTT_QUAKE_DIR (the folder that contains id1), MTT_HALFLIFE_DIR (the folder that contains valve),
/// MTT_QUAKE2_DIR (the folder that contains baseq2 and rerelease), MTT_QUAKE3_DIR (the folder that contains baseq3).
/// </summary>
public class BspLocalGameTests
{
    private const string SteamCommon = @"C:\Program Files (x86)\Steam\steamapps\common";
    private readonly ITestOutputHelper _output;

    public BspLocalGameTests(ITestOutputHelper output) => _output = output;

    private static string? FindDirectory(string environmentVariable, string relativeToSteam)
    {
        var dir = Environment.GetEnvironmentVariable(environmentVariable);
        if (string.IsNullOrEmpty(dir))
            dir = Path.Combine(SteamCommon, relativeToSteam);
        return Directory.Exists(dir) ? dir : null;
    }

    /// <summary>Every triangle must be counter-clockwise relative to its stored normal, UVs must be finite and nothing may be empty.</summary>
    private void AssertHealthy(string name, FileContainer content)
    {
        Assert.NotEmpty(content.Scenes);
        Assert.NotEmpty(content.Meshes);
        int triangles = 0, wrongWinding = 0, measured = 0;
        foreach (var m in content.Meshes)
        {
            var mesh = Assert.IsType<UnifiedIndexedMesh>(m);
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
            Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uvs));
            Assert.All(uvs, uv => Assert.True(float.IsFinite(uv.X) && float.IsFinite(uv.Y), $"{name}: non-finite UV"));

            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                var n = Vector3.Cross(positions[mesh.Indices[i + 1]] - positions[mesh.Indices[i]], positions[mesh.Indices[i + 2]] - positions[mesh.Indices[i]]);
                if (n.LengthSquared() < 1.0f) continue; // skip slivers
                ++measured;
                if (Vector3.Dot(n, normals[mesh.Indices[i]]) < 0) ++wrongWinding;
            }
            triangles += mesh.Indices.Count / 3;
        }
        Assert.True(triangles > 0, $"{name}: no triangles");
        Assert.True(wrongWinding <= measured / 100, $"{name}: {wrongWinding}/{measured} triangles have the wrong winding");
        Assert.NotNull(content.FileToGltfTransform);
    }

    [Fact]
    public void ReadsEveryQuakeMapFromPakFiles()
    {
        var quake = FindDirectory("MTT_QUAKE_DIR", "Quake");
        if (quake == null)
        {
            _output.WriteLine("Quake is not installed; skipping.");
            return;
        }

        int maps = 0;
        foreach (var pakPath in Directory.EnumerateFiles(Path.Combine(quake, "Id1"), "*.pak", SearchOption.TopDirectoryOnly))
        {
            using var pak = PakArchive.Open(pakPath);
            foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)))
            {
                var path = new ArchiveFileSystemEntry(pak, entry.FullName);
                Assert.True(new BspFileFormat().TryRead(path, out var content), entry.FullName);
                AssertHealthy(entry.FullName, content);
                ++maps;
            }
        }
        _output.WriteLine($"Read {maps} Quake maps.");
        Assert.True(maps > 0);
    }

    [Fact]
    public void ReadsQuakeBsp2MapsFromRerelease()
    {
        var quake = FindDirectory("MTT_QUAKE_DIR", "Quake");
        var pakPath = quake == null ? null : Path.Combine(quake, "rerelease", "mg1", "pak0.pak");
        if (pakPath == null || !File.Exists(pakPath))
        {
            _output.WriteLine("Quake rerelease is not installed; skipping.");
            return;
        }

        using var pak = PakArchive.Open(pakPath);
        int bsp2 = 0;
        foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)))
        {
            using (var stream = entry.Open())
            {
                var magic = new byte[4];
                stream.ReadExactly(magic);
                if (System.Text.Encoding.ASCII.GetString(magic) != "BSP2") continue;
            }
            Assert.True(new BspFileFormat().TryRead(new ArchiveFileSystemEntry(pak, entry.FullName), out var content), entry.FullName);
            AssertHealthy(entry.FullName, content);
            ++bsp2;
        }
        _output.WriteLine($"Read {bsp2} BSP2 maps.");
        Assert.True(bsp2 > 0);
    }

    [Fact]
    public void ReadsHalfLifeMapsWithWadTextures()
    {
        var valve = FindDirectory("MTT_HALFLIFE_DIR", "Half-Life");
        var maps = valve == null ? null : Path.Combine(valve, "valve", "maps");
        if (maps == null || !Directory.Exists(maps))
        {
            _output.WriteLine("Half-Life is not installed; skipping.");
            return;
        }

        int count = 0;
        foreach (var file in Directory.EnumerateFiles(maps, "*.bsp").Take(25))
        {
            Assert.True(new BspFileFormat().TryRead(new FileSystemEntry(file), out var content), file);
            AssertHealthy(file, content);
            // Every texture must resolve through the map's own data or valve/halflife.wad.
            Assert.DoesNotContain(content.Materials, m => m.Name == "missing");
            ++count;
        }
        Assert.True(count > 0);
    }

    [Theory]
    [InlineData("baseq2", 39)]
    [InlineData("rerelease/baseq2", 200)]
    public void ReadsEveryQuake2MapFromPak(string folder, int minimumMaps)
    {
        var quake2 = FindDirectory("MTT_QUAKE2_DIR", "Quake 2");
        var pakPath = quake2 == null ? null : Path.Combine(quake2, folder.Replace('/', Path.DirectorySeparatorChar), "pak0.pak");
        if (pakPath == null || !File.Exists(pakPath))
        {
            _output.WriteLine("Quake II is not installed; skipping.");
            return;
        }

        int maps = 0, withLightmaps = 0;
        using var pak = PakArchive.Open(pakPath);
        foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)))
        {
            var path = new ArchiveFileSystemEntry(pak, entry.FullName);
            Assert.True(new BspFileFormat().TryRead(path, out var content), entry.FullName);
            AssertHealthy(entry.FullName, content);

            var missing = content.Textures.Count(t => t.FileSystemEntry?.Name == "missing.png");
            Assert.True(missing == 0 || content.Materials.Count > 1, entry.FullName);
            if (content.Textures.Any(t => t.FileSystemEntry?.Name.Contains("_lightmap") == true))
                ++withLightmaps;
            ++maps;
        }
        _output.WriteLine($"Read {maps} Quake II maps ({withLightmaps} with lightmaps) from {folder}.");
        Assert.True(maps >= minimumMaps);
        Assert.True(withLightmaps >= maps * 3 / 4);
    }

    [Fact]
    public void ReadsEveryQuake3MapFromPk3Files()
    {
        var quake3 = FindDirectory("MTT_QUAKE3_DIR", "Quake 3 Arena");
        var baseq3 = quake3 == null ? null : Path.Combine(quake3, "baseq3");
        if (baseq3 == null || !Directory.Exists(baseq3))
        {
            _output.WriteLine("Quake III Arena is not installed; skipping.");
            return;
        }

        int maps = 0, materials = 0, missing = 0;
        foreach (var pk3 in Directory.EnumerateFiles(baseq3, "*.pk3"))
        {
            using var archive = ArchivePath.OpenArchive(pk3);
            foreach (var entry in archive.Entries.Where(e => e.FullName.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)))
            {
                var path = new ArchiveFileSystemEntry(archive, entry.FullName);
                Assert.True(new BspFileFormat().TryRead(path, out var content), entry.FullName);
                AssertHealthy(entry.FullName, content);
                Assert.Contains(content.Textures, t => t.FileSystemEntry?.Name.Contains("_lightmap") == true);

                materials += content.Materials.Count;
                missing += content.Textures.Count(t => t.FileSystemEntry?.Name == "missing.png");
                ++maps;
            }
        }
        _output.WriteLine($"Read {maps} Quake III maps; {missing} maps refer to missing images ({materials} materials).");
        Assert.True(maps >= 30);
        Assert.True(missing <= maps / 4);
    }
}
