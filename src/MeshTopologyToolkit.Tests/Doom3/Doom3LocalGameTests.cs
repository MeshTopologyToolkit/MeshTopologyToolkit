using System.Numerics;
using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Doom3;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Doom3;

/// <summary>
/// Opt-in integration tests against Doom 3 BFG Edition, which is not part of the repository. They return immediately when the game is not installed.
/// Override the location with MTT_DOOM3BFG_DIR (the folder that holds "base").
/// </summary>
public class Doom3LocalGameTests
{
    private readonly ITestOutputHelper _output;

    public Doom3LocalGameTests(ITestOutputHelper output) => _output = output;

    private static string? BaseDir()
    {
        var env = Environment.GetEnvironmentVariable("MTT_DOOM3BFG_DIR");
        var candidates = string.IsNullOrEmpty(env)
            ? new[] { @"D:\SteamLibrary\steamapps\common\DOOM 3 BFG Edition", @"C:\Program Files (x86)\Steam\steamapps\common\DOOM 3 BFG Edition" }
            : new[] { env };
        foreach (var candidate in candidates)
        {
            var dir = Path.Combine(candidate, "base");
            if (File.Exists(Path.Combine(dir, "_common.resources"))) return dir;
        }
        return null;
    }

    private static Doom3Map Load(string baseDir, string map)
    {
        ResourcesArchive.Register();
        var path = Path.Combine(baseDir, "maps", map + ".resources") + $"\\generated\\maps\\game\\{map}.bproc";
        var entry = ArchivePath.Resolve(path, out var archive);
        using (archive)
        {
            Assert.True(new Doom3FileFormat().TryReadMap(entry, out var result), map);
            return result;
        }
    }

    [Theory]
    [InlineData("alphalabs1")]
    [InlineData("mars_city1")]
    public void ReadsBfgMaps(string name)
    {
        var baseDir = BaseDir();
        if (baseDir == null) { _output.WriteLine("Doom 3 BFG is not installed: skipped"); return; }

        var map = Load(baseDir, name);
        Assert.True(map.Areas.Count > 1);
        Assert.NotEmpty(map.Portals);
        Assert.All(map.Portals, p =>
        {
            Assert.InRange(p.PositiveArea, 0, map.Areas.Count - 1);
            Assert.InRange(p.NegativeArea, -1, map.Areas.Count - 1);
            Assert.True(p.Points.Count >= 3);
        });
        Assert.NotEmpty(map.Entities);

        int triangles = 0, wrong = 0;
        foreach (var m in map.Content.Meshes.Cast<UnifiedIndexedMesh>())
        {
            Assert.True(m.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
            Assert.True(m.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
            for (int i = 0; i + 2 < m.Indices.Count; i += 3)
            {
                var n = Vector3.Cross(positions[m.Indices[i + 1]] - positions[m.Indices[i]], positions[m.Indices[i + 2]] - positions[m.Indices[i]]);
                if (n.LengthSquared() < 1f) continue;
                ++triangles;
                if (Vector3.Dot(n, normals[m.Indices[i]]) < 0) ++wrong;
            }
        }
        _output.WriteLine($"{name}: {map.Areas.Count} areas, {map.Portals.Count} portals, {map.Content.Materials.Count} materials, {triangles} triangles, {wrong} against their normals");
        Assert.True(triangles > 1000);
        Assert.True(wrong < triangles * 0.05, $"{wrong} of {triangles} triangles are wound the wrong way");

        var missing = map.Content.Textures.Count(t => t.FileSystemEntry!.Name.StartsWith("missing"));
        Assert.True(missing < map.Content.Materials.Count * 0.1 + 1, $"{missing} missing textures");

        // Every area's centre is found in that area (or a neighbour for concave areas).
        var inside = map.Areas.Where(a => a.Node != null).Count(a => map.FindArea((a.BoundsMin + a.BoundsMax) / 2) == a.Index);
        Assert.True(inside > map.Areas.Count / 2);
    }

    [Fact]
    public void ReadsStandaloneBfgModels()
    {
        var baseDir = BaseDir();
        if (baseDir == null) { _output.WriteLine("Doom 3 BFG is not installed: skipped"); return; }

        ResourcesArchive.Register();
        var common = ResourcesArchive.TryOpenFile(Path.Combine(baseDir, "_common.resources"));
        Assert.NotNull(common);
        var format = new Doom3FileFormat();
        int read = 0;
        foreach (var ext in new[] { ".blwo", ".bmd5mesh" })
        {
            var entry = common!.Entries.Where(e => e.FullName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)).Take(5).ToList();
            foreach (var e in entry)
            {
                var file = ArchivePath.Resolve(Path.Combine(baseDir, "_common.resources") + "\\" + e.FullName.Replace('/', '\\'), out var archive);
                using (archive)
                {
                    if (format.TryRead(file, out var content)) { Assert.NotEmpty(content.Meshes); ++read; }
                }
            }
        }
        Assert.True(read > 0);
    }

    [Theory]
    [InlineData("alphalabs1")]
    [InlineData("mars_city1")]
    public void ReadsRoomVolumesAndPortalsOfBfgMaps(string name)
    {
        var baseDir = BaseDir();
        if (baseDir == null) { _output.WriteLine("Doom 3 BFG is not installed: skipped"); return; }

        var map = Load(baseDir, name);
        Assert.All(map.Areas, a => Assert.NotEmpty(a.Cells));

        // Every cell is a piece of the room that FindArea reports for its inside.
        int inside = 0, agree = 0;
        foreach (var area in map.Areas)
        {
            foreach (var cell in area.Cells)
            {
                var c = (cell.BoundsMin + cell.BoundsMax) / 2;
                if (!cell.Planes.All(p => p.X * c.X + p.Y * c.Y + p.Z * c.Z + p.W > 0.01f)) continue;
                ++inside;
                if (map.FindArea(c) == area.Index) ++agree;
            }
        }
        Assert.True(inside > map.Areas.Count);
        Assert.Equal(inside, agree);

        // The geometry of a room lies within its volume.
        foreach (var area in map.Areas.Where(a => a.Node != null))
        {
            Assert.True(area.VolumeMin.X - 2 <= area.BoundsMin.X && area.VolumeMin.Y - 2 <= area.BoundsMin.Y && area.VolumeMin.Z - 2 <= area.BoundsMin.Z, $"area {area.Index}");
            Assert.True(area.VolumeMax.X + 2 >= area.BoundsMax.X && area.VolumeMax.Y + 2 >= area.BoundsMax.Y && area.VolumeMax.Z + 2 >= area.BoundsMax.Z, $"area {area.Index}");
        }

        // The positive area of a portal is in front of its plane, the negative area behind it.
        int front = 0, back = 0, probes = 0;
        foreach (var portal in map.Portals)
        {
            var plane = portal.Plane;
            var normal = new Vector3(plane.X, plane.Y, plane.Z);
            ++probes;
            if (map.FindArea(portal.Center + normal * 4) == portal.PositiveArea) ++front;
            if (map.FindArea(portal.Center - normal * 4) == portal.NegativeArea) ++back;
            // A door finds the portal it closes: its own bounds overlap that portal.
            Assert.True(map.FindPortal(portal.BoundsMin, portal.BoundsMax) >= 0);
        }
        _output.WriteLine($"{name}: {map.Areas.Sum(a => a.Cells.Count)} cells, portals facing the right way: front {front}/{probes}, back {back}/{probes}");
        Assert.True(front >= probes * 0.9 && back >= probes * 0.9);
    }

    [Theory]
    [InlineData("alphalabs1")]
    [InlineData("mars_city1")]
    public void ReadsCollisionOfBfgMaps(string name)
    {
        var baseDir = BaseDir();
        if (baseDir == null) { _output.WriteLine("Doom 3 BFG is not installed: skipped"); return; }

        var map = Load(baseDir, name);
        var world = map.WorldCollision;
        Assert.NotNull(world);
        Assert.True(map.CollisionModels.Count > 100);
        Assert.True(world!.Polygons.Count > 1000 && world.Brushes.Count > 100 && world.Nodes.Count > 100);
        Assert.True((world.Contents & Doom3ContentFlags.Solid) != 0);

        // Polygons lie on their planes and brushes are closed by at least four planes; all indices of the tree are valid.
        int polygons = 0, flat = 0;
        foreach (var model in map.CollisionModels.Values)
        {
            foreach (var polygon in model.Polygons)
            {
                ++polygons;
                Assert.True(polygon.Points.Count >= 3);
                var normal = new Vector3(polygon.Plane.X, polygon.Plane.Y, polygon.Plane.Z);
                if (MathF.Abs(normal.Length() - 1) < 0.01f && polygon.Points.All(p => MathF.Abs(Vector3.Dot(normal, p) + polygon.Plane.W) < 0.5f)) ++flat;
            }
            Assert.All(model.Brushes, b => Assert.True(b.Planes.Count >= 4));
            foreach (var node in model.Nodes)
            {
                Assert.All(node.Polygons, i => Assert.InRange(i, 0, model.Polygons.Count - 1));
                Assert.All(node.Brushes, i => Assert.InRange(i, 0, model.Brushes.Count - 1));
                if (node.Axis != -1)
                {
                    Assert.InRange(node.FrontChild, 1, model.Nodes.Count - 1);
                    Assert.InRange(node.BackChild, 1, model.Nodes.Count - 1);
                }
            }
        }
        _output.WriteLine($"{name}: {map.CollisionModels.Count} models, {polygons} polygons ({flat} flat), world {world.Polygons.Count} polygons, {world.Brushes.Count} brushes, {world.Nodes.Count} nodes; {map.ModelCollisionModels.Count} model files");
        Assert.True(flat >= polygons * 0.99, $"{polygons - flat} of {polygons} polygons are off their plane");

        // The doors, triggers and clip volumes are the models named by their entities; models placed by file come from "generated/collision".
        var named = map.Entities.Where(e => e.Name.Length > 0 && map.CollisionModels.ContainsKey(e.Name)).ToList();
        Assert.True(named.Count > 50);
        Assert.All(named, e => Assert.NotNull(map.GetCollisionModel(e)));
        Assert.NotEmpty(map.ModelCollisionModels);
        // A few models have no collision at all (nothing solid), most have polygons.
        Assert.True(map.ModelCollisionModels.Values.Count(m => m.Polygons.Count > 0) >= map.ModelCollisionModels.Count * 0.9);
    }

    [Fact]
    public void ShowsTheCollisionOfABfgMapAsGeometry()
    {
        var baseDir = BaseDir();
        if (baseDir == null) { _output.WriteLine("Doom 3 BFG is not installed: skipped"); return; }

        ResourcesArchive.Register();
        var entry = ArchivePath.Resolve(Path.Combine(baseDir, "maps", "alphalabs1.resources") + @"\generated\maps\game\alphalabs1.bproc", out var archive);
        using (archive)
        {
            var options = new Doom3ReadOptions { IncludeCollisionGeometry = true };
            Assert.True(new Doom3FileFormat(options).TryReadMap(entry, out var map));
            var collision = Assert.Single(map.Scene.Children, c => c.Name == "collision");
            Assert.Equal("worldMap", collision.Children[0].Name);
            Assert.True(collision.Children.Count > 100);
            var kinds = collision.Children.SelectMany(c => c.Mesh!.Materials.Select(m => m.Name)).Distinct().ToList();
            _output.WriteLine("collision kinds: " + string.Join(", ", kinds));
            Assert.Contains("collision_solid", kinds);
            Assert.Contains("collision_playerclip", kinds);
        }
    }
}
