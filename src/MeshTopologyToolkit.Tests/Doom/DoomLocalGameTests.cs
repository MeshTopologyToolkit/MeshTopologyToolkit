using MeshTopologyToolkit.Doom;
using System.Numerics;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Doom;

/// <summary>
/// Opt-in integration tests against commercial game data that is not part of the repository.
/// They return immediately when the games are not installed. Override locations with MTT_DOOM2_DIR (the folder that holds DOOM2.WAD, PLUTONIA.WAD or TNT.WAD)
/// and MTT_HEXEN_DIR (the folder that holds HEXEN.WAD).
/// </summary>
public class DoomLocalGameTests
{
    private readonly ITestOutputHelper _output;

    public DoomLocalGameTests(ITestOutputHelper output) => _output = output;

    private static string? FindWad(string environmentVariable, string wadName, params string[] defaults)
    {
        var dir = Environment.GetEnvironmentVariable(environmentVariable);
        var candidates = string.IsNullOrEmpty(dir) ? defaults : new[] { dir };
        foreach (var candidate in candidates)
        {
            var path = Path.Combine(candidate, wadName);
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static string? Doom2(string name = "DOOM2.WAD")
        => FindWad("MTT_DOOM2_DIR", name,
            @"C:\Program Files (x86)\Steam\steamapps\common\Doom 2\base",
            @"C:\Program Files (x86)\Steam\steamapps\common\Doom 2\finaldoombase");

    private static string? Hexen()
        => FindWad("MTT_HEXEN_DIR", "HEXEN.WAD", @"D:\SteamLibrary\steamapps\common\Hexen\base", @"C:\Program Files (x86)\Steam\steamapps\common\Hexen\base");

    /// <summary>Every triangle must be counter-clockwise relative to its normal, UVs must be finite and nothing may be empty.</summary>
    private static (int triangles, int wrong) CheckGeometry(string name, FileContainer content)
    {
        int triangles = 0, wrong = 0;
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
                if (n.LengthSquared() < 1f) continue; // slivers
                ++triangles;
                if (Vector3.Dot(n, normals[mesh.Indices[i]]) < 0) ++wrong;
            }
        }
        return (triangles, wrong);
    }

    private void ReadAll(string path, int expectedMaps)
    {
        var format = new DoomFileFormat();
        Assert.True(format.TryReadMaps(new FileSystemEntry(path), out var maps));
        Assert.Equal(expectedMaps, maps.Count);
        Assert.Equal(expectedMaps, maps[0].Content.Scenes.Count);

        foreach (var map in maps)
        {
            Assert.NotEmpty(map.Scene.Children);
            Assert.NotEmpty(map.Things);
            Assert.NotEmpty(map.Sectors);
        }

        var (triangles, wrong) = CheckGeometry(Path.GetFileName(path), maps[0].Content);
        _output.WriteLine($"{Path.GetFileName(path)}: {maps.Count} maps, {triangles} triangles, {wrong} wrongly wound, {maps[0].Content.Materials.Count} materials, {maps[0].Content.Textures.Count} textures");
        Assert.True(wrong <= triangles / 100, $"{wrong}/{triangles} triangles have the wrong winding");
        // The textures all come from the game: nothing may have fallen back to the missing texture.
        Assert.DoesNotContain(maps[0].Content.Textures, t => t.FileSystemEntry!.Name == "missing.png");
    }

    [Fact]
    public void ReadsEveryDoom2Map()
    {
        var path = Doom2();
        if (path == null) return;
        ReadAll(path, 32);
    }

    [Fact]
    public void ReadsEveryFinalDoomMap()
    {
        foreach (var name in new[] { "PLUTONIA.WAD", "TNT.WAD" })
        {
            var path = Doom2(name);
            if (path == null) continue;
            ReadAll(path, 32);
        }
    }

    [Fact]
    public void ReadsEveryHexenMap()
    {
        var path = Hexen();
        if (path == null) return;
        var format = new DoomFileFormat();
        Assert.True(format.TryReadMaps(new FileSystemEntry(path), out var maps));
        Assert.All(maps, m => Assert.True(m.IsHexen));
        Assert.True(maps.Count >= 30);
        var (triangles, wrong) = CheckGeometry("HEXEN", maps[0].Content);
        _output.WriteLine($"HEXEN.WAD: {maps.Count} maps, {triangles} triangles, {wrong} wrongly wound");
        Assert.True(wrong <= triangles / 100);
        Assert.Contains(maps.SelectMany(m => m.Scene.Children), n => n.Name!.StartsWith("polyobj_"));
        Assert.All(maps, m => Assert.StartsWith("SKY", m.SkyName));
    }

    /// <summary>The floors of the BSP polygons must cover the sector as it is outlined by its linedefs.</summary>
    private void CheckFloorCoverage(string path)
    {
        Assert.True(DoomWad.TryOpen(new FileSystemEntry(path), out var wad));
        var sectors = 0;
        var mismatched = 0;
        foreach (var name in wad.MapNames)
        {
            Assert.True(DoomMapData.TryParse(wad, name, out var data, out var error), error);
            var outline = new double[data.Sectors.Length];
            void AddSide(int side, DoomVertex a, DoomVertex b)
            {
                if (side < 0 || side >= data.SideDefs.Length) return;
                var sector = data.SideDefs[side].Sector;
                if (sector >= 0 && sector < outline.Length) outline[sector] -= 0.5 * (a.X * b.Y - b.X * a.Y); // the front is on the right: clockwise
            }
            foreach (var line in data.LineDefs)
            {
                AddSide(line.Right, data.Vertices[line.V1], data.Vertices[line.V2]);
                AddSide(line.Left, data.Vertices[line.V2], data.Vertices[line.V1]);
            }

            var covered = new double[data.Sectors.Length];
            foreach (var polygon in DoomBspPolygons.Build(data))
            {
                var sector = data.SectorOfSubsector(polygon.Subsector);
                if (sector < 0) continue;
                double sum = 0;
                for (int i = 0; i < polygon.Points.Length; ++i)
                {
                    var a = polygon.Points[i];
                    var b = polygon.Points[(i + 1) % polygon.Points.Length];
                    sum += a.X * b.Y - b.X * a.Y;
                }
                Assert.True(sum > 0, $"{name}: subsector polygon is not counter-clockwise");
                covered[sector] += sum * 0.5;
            }

            for (int s = 0; s < outline.Length; ++s)
            {
                if (outline[s] < 1) continue; // no outline, or a sector that is used for scripting only
                ++sectors;
                if (Math.Abs(covered[s] - outline[s]) > Math.Max(2.0, outline[s] * 0.02))
                {
                    ++mismatched;
                    _output.WriteLine($"{name} sector {s}: outline {outline[s]:F0}, floor {covered[s]:F0}");
                }
            }
        }
        _output.WriteLine($"{Path.GetFileName(path)}: {sectors} sectors, {mismatched} differ from their outline");
        Assert.True(mismatched <= sectors / 50, $"{mismatched} of {sectors} sectors differ from their outline");
    }

    [Fact]
    public void Doom2FloorsMatchTheSectorOutlines()
    {
        var path = Doom2();
        if (path != null) CheckFloorCoverage(path);
    }

    [Fact]
    public void HexenFloorsMatchTheSectorOutlines()
    {
        var path = Hexen();
        if (path != null) CheckFloorCoverage(path);
    }

    [Fact]
    public void OpensASingleMapOfAWadFile()
    {
        var path = Doom2();
        if (path == null) return;

        DoomWadArchive.Register();
        var entry = MeshTopologyToolkit.Archives.ArchivePath.Resolve(Path.Combine(path, "maps", "MAP01.wad"), out var archive);
        using (archive)
        {
            Assert.True(new DoomFileFormat().TryRead(entry, out var content));
            Assert.Equal("MAP01", Assert.Single(content.Scenes).Name);
            Assert.DoesNotContain(content.Textures, t => t.FileSystemEntry!.Name == "missing.png");
        }
    }
}
