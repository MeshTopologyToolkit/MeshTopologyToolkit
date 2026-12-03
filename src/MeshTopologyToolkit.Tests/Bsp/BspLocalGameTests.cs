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
        int triangles = 0, wrongWinding = 0, measured = 0, propWrong = 0, propMeasured = 0;
        foreach (var m in content.Meshes)
        {
            var mesh = Assert.IsType<UnifiedIndexedMesh>(m);
            // Source studio models ("models/...") keep the art's own normals: foliage shades with up-pointing normals and
            // some props are modelled mirrored, so they get a looser check than the map geometry.
            var isProp = mesh.Name != null && mesh.Name.StartsWith("models/", StringComparison.Ordinal);
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
            Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uvs));
            Assert.All(uvs, uv => Assert.True(float.IsFinite(uv.X) && float.IsFinite(uv.Y), $"{name}: non-finite UV"));

            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
            {
                var n = Vector3.Cross(positions[mesh.Indices[i + 1]] - positions[mesh.Indices[i]], positions[mesh.Indices[i + 2]] - positions[mesh.Indices[i]]);
                if (n.LengthSquared() < 1.0f) continue; // skip slivers
                var wrong = Vector3.Dot(n, normals[mesh.Indices[i]]) < 0;
                if (isProp) { ++propMeasured; if (wrong) ++propWrong; }
                else { ++measured; if (wrong) ++wrongWinding; }
            }
            triangles += mesh.Indices.Count / 3;
        }
        Assert.True(triangles > 0, $"{name}: no triangles");
        Assert.True(wrongWinding <= measured / 100, $"{name}: {wrongWinding}/{measured} triangles have the wrong winding");
        Assert.True(propWrong <= propMeasured / 10, $"{name}: {propWrong}/{propMeasured} prop triangles have the wrong winding");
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

    /// <summary>Finds an installed Steam game: MTT_CSS_DIR style override first, then the default Steam folder, then every library listed in libraryfolders.vdf.</summary>
    private static string? FindSteamGame(string environmentVariable, string folder, string requiredSubfolder)
    {
        var dir = Environment.GetEnvironmentVariable(environmentVariable);
        if (!string.IsNullOrEmpty(dir)) return Directory.Exists(dir) ? dir : null;

        var libraries = new List<string> { @"C:\Program Files (x86)\Steam" };
        var vdf = Path.Combine(libraries[0], "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            foreach (var line in File.ReadAllLines(vdf))
            {
                var match = System.Text.RegularExpressions.Regex.Match(line, "\"path\"\\s+\"([^\"]+)\"");
                if (match.Success) libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
            }
        }
        foreach (var library in libraries)
        {
            var candidate = Path.Combine(library, "steamapps", "common", folder);
            // A library can hold a leftover folder of an uninstalled game: look for real content.
            if (Directory.Exists(Path.Combine(candidate, requiredSubfolder))) return candidate;
        }
        return null;
    }

    [Fact]
    public void ReadsCounterStrikeSourceMaps()
    {
        var css = FindSteamGame("MTT_CSS_DIR", "Counter-Strike Source", Path.Combine("cstrike", "maps"));
        var maps = css == null ? null : Path.Combine(css, "cstrike", "maps");
        if (maps == null || !Directory.Exists(maps))
        {
            _output.WriteLine($"Counter-Strike: Source is not installed (looked at '{css}'); skipping.");
            return;
        }

        int count = 0;
        // test_hardware and test_speakers are hidden developer maps (see gameinfo.txt) that use unfinished placeholder materials.
        foreach (var file in Directory.EnumerateFiles(maps, "*.bsp").Where(f => !Path.GetFileName(f).StartsWith("test_", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f))
        {
            var format = new BspFileFormat();
            Assert.True(format.TryReadMap(new FileSystemEntry(file), out var map), file);
            var content = map.Content;
            AssertHealthy(file, content);

            var name = Path.GetFileName(file);
            Assert.Contains(content.Textures, t => t.FileSystemEntry?.Name.Contains("_lightmap") == true);

            var missing = content.Materials.Count(m => m.TextureParams.Values.Any(t => t.FileSystemEntry?.Name == "missing.png"));
            var propNodes = content.Scenes[0].Children.Count(n => n.Name.StartsWith("prop_static_"));
            _output.WriteLine($"{name}: {content.Meshes.Count} meshes, {content.Materials.Count} materials ({missing} missing), " +
                              $"{map.StaticProps.Count} static props ({propNodes} with geometry), {map.Entities.Count} entities");
            Assert.True(missing <= Math.Max(1, content.Materials.Count / 20), $"{name}: {missing}/{content.Materials.Count} materials are missing");
            if (map.StaticProps.Count > 0)
                Assert.True(propNodes >= map.StaticProps.Count * 9 / 10, $"{name}: only {propNodes}/{map.StaticProps.Count} static props have geometry");
            ++count;
        }
        Assert.True(count >= 15);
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
