using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Doom;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.Doom;

public class DoomSyntheticTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mtt_doom_" + Guid.NewGuid().ToString("N"));

    public DoomSyntheticTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static DoomWadTestBuilder BaseWad()
        => new DoomWadTestBuilder()
            .Palette()
            .Flat("FLAT1", 30)
            .Patch("WALLP", 64, 128, DoomWadTestBuilder.WallIndex)
            .Patch("HALFP", 32, 128, 20)
            .Texture("WALL", 64, 128, ("WALLP", 0, 0))
            .Texture("HALF", 64, 128, ("HALFP", 0, 0));

    private static DoomMap ReadMap(byte[] wad, string map, DoomReadOptions? options = null)
    {
        var format = new DoomFileFormat(options ?? new DoomReadOptions());
        Assert.True(format.TryReadMap(new InMemoryFileSystemEntry("test.wad", wad), map, out var result));
        return result;
    }

    private static IEnumerable<(Vector3 a, Vector3 b, Vector3 c, Vector3 normal)> Triangles(FileContainer content)
    {
        foreach (var m in content.Meshes)
        {
            var mesh = Assert.IsType<UnifiedIndexedMesh>(m);
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
            for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
                yield return (positions[mesh.Indices[i]], positions[mesh.Indices[i + 1]], positions[mesh.Indices[i + 2]], normals[mesh.Indices[i]]);
        }
    }

    private static float Area((Vector3 a, Vector3 b, Vector3 c, Vector3 normal) t) => Vector3.Cross(t.b - t.a, t.c - t.a).Length() * 0.5f;

    private static float AreaFacing(FileContainer content, Vector3 direction, Func<Vector3, bool>? where = null)
        => Triangles(content).Where(t => Vector3.Dot(t.normal, direction) > 0.99f && (where == null || where(t.a))).Sum(Area);

    private static Color32[] DecodePng(Texture texture)
    {
        Assert.True(new StbImageFormat().TryRead(texture.FileSystemEntry!, out var image));
        return image[0].GetPixels().ToArray();
    }

    [Fact]
    public void WadDirectoryIsParsedAndMapsAreFound()
    {
        var bytes = BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Map("MAP02", DoomWadTestBuilder.SquareRoom()).Build();
        Assert.True(DoomWad.TryLoad(bytes, "test.wad", out var wad));
        Assert.True(wad.IsIwad);
        Assert.Equal(new[] { "MAP01", "MAP02" }, wad.MapNames);
        var lumps = wad.GetMapLumps("map02")!;
        Assert.False(lumps.IsHexen);
        Assert.NotNull(lumps.Find("SECTORS"));
        Assert.Equal(26, wad.ReadLump(lumps.Find("SECTORS")!).Length);
    }

    [Fact]
    public void ExtractedMapIsAStandAloneWad()
    {
        var bytes = BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Map("MAP02", DoomWadTestBuilder.TwoRooms(16, 96, "WALL", "WALL", "-")).Build();
        Assert.True(DoomWad.TryLoad(bytes, "test.wad", out var wad));

        var extracted = wad.ExtractMap("MAP02")!;
        Assert.True(DoomWad.TryLoad(extracted, "map02.wad", out var single));
        Assert.False(single.IsIwad);
        Assert.Equal(new[] { "MAP02" }, single.MapNames);
        Assert.Null(wad.ExtractMap("MAP99"));

        var original = wad.GetMapLumps("MAP02")!;
        var copy = single.GetMapLumps("MAP02")!;
        Assert.Equal(original.Lumps.Select(l => l.Name), copy.Lumps.Select(l => l.Name));
        foreach (var lump in original.Lumps)
            Assert.Equal(wad.ReadLump(lump), single.ReadLump(copy.Find(lump.Name)!));
    }

    [Fact]
    public void SquareRoomHasFloorCeilingAndFourWalls()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Build(), "MAP01");
        var content = map.Content;

        Assert.Single(content.Scenes);
        Assert.Equal("MAP01", content.Scenes[0].Name);
        Assert.Equal(128f * 128f, AreaFacing(content, Vector3.UnitZ), 1);
        Assert.Equal(128f * 128f, AreaFacing(content, -Vector3.UnitZ), 1);
        // Four walls of 128 x 128, facing the inside of the room.
        var walls = Triangles(content).Where(t => Math.Abs(t.normal.Z) < 0.01f).ToList();
        Assert.Equal(4 * 128f * 128f, walls.Sum(Area), 1);
        Assert.Contains(walls, t => t.normal == new Vector3(1, 0, 0) && t.a.X == 0); // the wall at x = 0 faces +x
        Assert.Contains(walls, t => t.normal == new Vector3(0, -1, 0) && t.a.Y == 128);
    }

    [Fact]
    public void TrianglesAreCounterClockwiseSeenFromTheirNormal()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Build(), "MAP01");
        foreach (var t in Triangles(map.Content))
            Assert.True(Vector3.Dot(Vector3.Cross(t.b - t.a, t.c - t.a), t.normal) > 0);
    }

    [Fact]
    public void TextureCoordinatesFollowTheTextureSize()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Build(), "MAP01");
        var mesh = Assert.IsType<UnifiedIndexedMesh>(map.Content.Meshes[0]);
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uv));
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));

        // The wall at x = 0 runs from (0,0) to (0,128): 128 units of a 64 wide texture are two repeats; 128 tall texture over 128 units is one.
        var wall = Enumerable.Range(0, positions.Count).Where(i => positions[i].X == 0 && positions[i].Y == 0 && positions[i].Z == 0).First(i => uv[i].Y == 1);
        Assert.Equal(0f, uv[wall].X);
        var end = Enumerable.Range(0, positions.Count).First(i => positions[i] == new Vector3(0, 128, 0));
        Assert.Equal(2f, uv[end].X);
        Assert.Equal(1f, uv[end].Y);
        var top = Enumerable.Range(0, positions.Count).First(i => positions[i] == new Vector3(0, 128, 128) && uv[i].X == 2f);
        Assert.Equal(0f, uv[top].Y);

        // Flats are aligned to the world: 64 units per repeat, and the image runs towards -y.
        var floorVertex = Enumerable.Range(0, positions.Count).First(i => positions[i] == new Vector3(128, 128, 0) && Math.Abs(uv[i].X - 2f) < 1e-4 && Math.Abs(uv[i].Y + 2f) < 1e-4);
        Assert.True(floorVertex >= 0);
    }

    [Fact]
    public void StepBetweenTwoSectorsMakesLowerAndUpperWalls()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.TwoRooms(16, 96, "WALL", "WALL", "-")).Build(), "MAP01");
        var content = map.Content;

        Assert.Equal(64f * 128f, AreaFacing(content, Vector3.UnitZ, p => p.Z == 0), 1);
        Assert.Equal(64f * 128f, AreaFacing(content, Vector3.UnitZ, p => p.Z == 16), 1);
        Assert.Equal(64f * 128f, AreaFacing(content, -Vector3.UnitZ, p => p.Z == 128), 1);
        Assert.Equal(64f * 128f, AreaFacing(content, -Vector3.UnitZ, p => p.Z == 96), 1);

        // On the line at x = 64 the right side (the first sector) sees the step: a lower wall from 0 to 16 and an upper wall from 96 to 128.
        var onLine = Triangles(content).Where(t => t.normal.X < -0.99f && t.a.X == 64).SelectMany(t => new[] { t.a.Z, t.b.Z, t.c.Z }).Distinct().OrderBy(z => z).ToArray();
        Assert.Equal(new[] { 0f, 16f, 96f, 128f }, onLine);
        // The other side sees no step: its floor is higher and its ceiling lower.
        Assert.DoesNotContain(Triangles(content), t => t.normal.X > 0.99f && t.a.X == 64);
    }

    [Fact]
    public void LowerTexturePegging()
    {
        float VAt(int flags, float z)
        {
            var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.TwoRooms(16, 128, "-", "WALL", "-", flags)).Build(), "MAP01");
            var mesh = Assert.IsType<UnifiedIndexedMesh>(map.Content.Meshes[0]);
            Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uv));
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
            var i = Enumerable.Range(0, positions.Count).First(i => positions[i].X == 64 && positions[i].Z == z && normals[i].X < -0.99f);
            return uv[i].Y;
        }

        // Not pegged: the texture hangs from the top of the step (z = 16). The texture is 128 tall.
        Assert.Equal(0f, VAt(4, 16), 4);
        Assert.Equal(16f / 128f, VAt(4, 0), 4);
        // Lower unpegged: the texture starts at the ceiling of the room (z = 128), like a door frame.
        Assert.Equal((128f - 16f) / 128f, VAt(4 | 0x10, 16), 4);
        Assert.Equal(1f, VAt(4 | 0x10, 0), 4);
    }

    [Fact]
    public void MiddleTextureOfATwoSidedLineIsAlphaTested()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.TwoRooms(0, 128, "-", "-", "WALL")).Build(), "MAP01");
        // The opening is 128 tall and so is the texture: one quad of 128 x 128 on the first sector's side of the line.
        var onLine = Triangles(map.Content).Where(t => t.normal.X < -0.99f && t.a.X == 64).ToList();
        Assert.Equal(128f * 128f, onLine.Sum(Area), 1);

        var scene = map.Scene;
        var node = scene.Children.Single(n => n.Name == "world");
        Assert.Contains(node.Mesh!.Materials, m => m.AlphaMode == AlphaMode.Mask && m.DoubleSided);
    }

    [Fact]
    public void SkyCeilingIsSkippedUnlessRequested()
    {
        var bytes = BaseWad().Flat("F_SKY1", 1).Map("MAP01", DoomWadTestBuilder.SquareRoom(ceilingFlat: "F_SKY1")).Build();
        Assert.Equal(0f, AreaFacing(ReadMap(bytes, "MAP01").Content, -Vector3.UnitZ));
        Assert.Equal(128f * 128f, AreaFacing(ReadMap(bytes, "MAP01", new DoomReadOptions { IncludeSky = true }).Content, -Vector3.UnitZ), 1);
        Assert.Equal("SKY1", ReadMap(bytes, "MAP01").SkyName);
    }

    [Fact]
    public void CompositeTexturesAreTransparentWherePatchesDoNotReach()
    {
        Assert.True(DoomWad.TryLoad(BaseWad().Build(), "test.wad", out var wad));
        var resources = new DoomResources(new[] { wad });

        Assert.True(resources.TryRenderTexture("HALF", out var w, out var h, out var pixels));
        Assert.Equal((64, 128), (w, h));
        var (r, g, b) = DoomWadTestBuilder.PaletteColor(20);
        Assert.Equal(new Color32(r, g, b, 255), pixels[10]);
        Assert.Equal(0, pixels[40].A);
        Assert.Equal(255, pixels[(h - 1) * w + 31].A);
        Assert.Equal(0, pixels[(h - 1) * w + 32].A);
        Assert.False(resources.TryRenderTexture("NOPE", out _, out _, out _));
    }

    [Fact]
    public void FlatsAreDecodedWithThePalette()
    {
        Assert.True(DoomWad.TryLoad(BaseWad().Build(), "test.wad", out var wad));
        Assert.True(new DoomResources(new[] { wad }).TryRenderFlat("FLAT1", out var w, out var h, out var pixels));
        Assert.Equal((64, 64), (w, h));
        var (r, g, b) = DoomWadTestBuilder.PaletteColor(30);
        Assert.All(pixels, p => Assert.Equal(new Color32(r, g, b, 255), p));
    }

    [Fact]
    public void HexenLayoutIsDetected()
    {
        var spec = DoomWadTestBuilder.SquareRoom(hexen: true);
        spec.Lines[1] = (1, 2, 1, 80, 0, 1, -1, new byte[] { 7, 0, 0, 0, 0 });
        var map = ReadMap(BaseWad().Map("MAP01", spec).Build(), "MAP01");

        Assert.True(map.IsHexen);
        var thing = Assert.Single(map.Things);
        Assert.Equal((64, 64, 90, 1), (thing.X, thing.Y, thing.Angle, thing.Type));
        Assert.Equal(7, map.Lines[1].Args[0]);
        Assert.Equal(80, map.Lines[1].Special);
        Assert.Equal(128f * 128f, AreaFacing(map.Content, Vector3.UnitZ), 1);
    }

    [Fact]
    public void MapDataIsReported()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.TwoRooms(16, 96, "-", "-", "-")).Build(), "MAP01");
        Assert.Equal(2, map.Sectors.Count);
        Assert.Equal((16, 96, 100), (map.Sectors[1].FloorHeight, map.Sectors[1].CeilingHeight, map.Sectors[1].Light));
        Assert.Equal(7, map.Lines.Count);
        Assert.Equal((0, 1), (map.Lines[2].FrontSector, map.Lines[2].BackSector));
        Assert.Equal(-1, map.Lines[0].BackSector);
        Assert.Equal(new SpaceTransform(SpaceTransform.X_ZY, 1f / 32f).ToString(), map.Transform.ToString());
    }

    [Fact]
    public void ThingsBecomeNodesOnTheFloor()
    {
        var spec = DoomWadTestBuilder.TwoRooms(16, 96, "-", "-", "-");
        spec.Things.Add((100, 64, 0, 2001, 7)); // in the second sector, whose floor is at 16
        var options = new DoomReadOptions { IncludeThings = true };
        var map = ReadMap(BaseWad().Map("MAP01", spec).Build(), "MAP01", options);

        Assert.Equal(16, map.Things.Single().FloorHeight);
        var node = map.Scene.Children.Single(n => n.Name == "things").Children.Single();
        Assert.Equal("thing_2001_0", node.Name);
        Assert.Equal(new Vector3(100, 64, 16), ((TRSTransform)node.Transform).Translation);
    }

    [Fact]
    public void SectorsCanBeSplitIntoNodes()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.TwoRooms(16, 96, "WALL", "WALL", "-")).Build(), "MAP01", new DoomReadOptions { SplitSectors = true });
        Assert.Equal(new[] { "sector_0", "sector_1" }, map.Scene.Children.Select(n => n.Name).OrderBy(n => n).ToArray());
        // The floor of the second sector is in its own mesh.
        var second = map.Scene.Children.Single(n => n.Name == "sector_1");
        var mesh = Assert.IsType<UnifiedIndexedMesh>(second.Mesh!.Mesh);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
        Assert.All(positions, p => Assert.True(p.X >= 64));
    }

    [Fact]
    public void LightLevelBecomesVertexColor()
    {
        var map = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Build(), "MAP01");
        var mesh = Assert.IsType<UnifiedIndexedMesh>(map.Content.Meshes[0]);
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Color, out var colors));
        Assert.All(colors, c => Assert.Equal(new Vector4(160 / 255f, 160 / 255f, 160 / 255f, 1f), c));

        var plain = ReadMap(BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Build(), "MAP01", new DoomReadOptions { SectorLightAsVertexColor = false });
        Assert.False(Assert.IsType<UnifiedIndexedMesh>(plain.Content.Meshes[0]).TryGetAttribute<Vector4>(MeshAttributeKey.Color, out _));
    }

    [Fact]
    public void ManyMapsBecomeManyScenesThatShareMaterials()
    {
        var bytes = BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Map("MAP02", DoomWadTestBuilder.TwoRooms(16, 96, "WALL", "WALL", "-")).Build();
        var format = new DoomFileFormat();
        Assert.True(format.TryRead(new InMemoryFileSystemEntry("test.wad", bytes), out var content));

        Assert.Equal(new[] { "MAP01", "MAP02" }, content.Scenes.Select(s => s.Name).ToArray());
        Assert.Equal(2, content.Meshes.Count);
        Assert.Equal(content.Materials.Count, content.Materials.Distinct().Count());
        Assert.Single(content.Materials, m => m.Name == "WALL");
        Assert.NotNull(content.FileToGltfTransform);
    }

    [Fact]
    public void FilesThatAreNotDoomWadsAreRejected()
    {
        var wad3 = new byte[64];
        System.Text.Encoding.ASCII.GetBytes("WAD3").CopyTo(wad3, 0);
        Assert.False(new DoomFileFormat().TryRead(new InMemoryFileSystemEntry("halflife.wad", wad3), out _));
        Assert.False(new DoomFileFormat().TryRead(new InMemoryFileSystemEntry("empty.wad", BaseWad().Build()), out _)); // no maps
    }

    [Fact]
    public void PwadBorrowsTexturesFromTheIwadNextToIt()
    {
        var map = DoomWadTestBuilder.SquareRoom();
        File.WriteAllBytes(Path.Combine(_dir, "DOOM2.WAD"), BaseWad().Build());
        var pwadPath = Path.Combine(_dir, "mymap.wad");
        File.WriteAllBytes(pwadPath, new DoomWadTestBuilder().Map("MAP01", map).Build(iwad: false));

        Assert.True(new DoomFileFormat().TryReadMap(new FileSystemEntry(pwadPath), "MAP01", out var found));
        var wall = found.Content.Materials.Single(m => m.Name == "WALL");
        var pixels = DecodePng(wall.TextureParams[MaterialParam.BaseColor]);
        var (r, g, b) = DoomWadTestBuilder.PaletteColor(DoomWadTestBuilder.WallIndex);
        Assert.Equal(new Color32(r, g, b, 255), pixels[0]);

        // Without the IWAD the wall gets the missing texture, but the map still loads.
        var alone = Path.Combine(_dir, "a", "b", "c", "alone"); // the search covers the folder and two parents
        Directory.CreateDirectory(alone);
        File.WriteAllBytes(Path.Combine(alone, "mymap.wad"), new DoomWadTestBuilder().Map("MAP01", map).Build(iwad: false));
        Assert.True(new DoomFileFormat().TryReadMap(new FileSystemEntry(Path.Combine(alone, "mymap.wad")), "MAP01", out var lonely));
        Assert.NotEqual(new Color32(r, g, b, 255), DecodePng(lonely.Content.Materials.Single(m => m.Name == "WALL").TextureParams[MaterialParam.BaseColor])[0]);
    }

    [Fact]
    public void IwadPathsOptionOverridesTheSearch()
    {
        var iwad = Path.Combine(_dir, "elsewhere", "custom.wad");
        Directory.CreateDirectory(Path.GetDirectoryName(iwad)!);
        File.WriteAllBytes(iwad, BaseWad().Build());
        var options = new DoomReadOptions();
        options.IwadPaths.Add(iwad);
        var map = ReadMap(new DoomWadTestBuilder().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Build(iwad: false), "MAP01", options);
        var (r, _, _) = DoomWadTestBuilder.PaletteColor(DoomWadTestBuilder.WallIndex);
        Assert.Equal(r, DecodePng(map.Content.Materials.Single(m => m.Name == "WALL").TextureParams[MaterialParam.BaseColor])[0].R);
    }

    [Fact]
    public void WadActsAsAnArchiveOfMaps()
    {
        var bytes = BaseWad().Map("MAP01", DoomWadTestBuilder.SquareRoom()).Map("MAP02", DoomWadTestBuilder.TwoRooms(16, 96, "WALL", "WALL", "-")).Build();
        var path = Path.Combine(_dir, "game.wad");
        File.WriteAllBytes(path, bytes);

        DoomWadArchive.Register();
        Assert.True(ArchivePath.IsArchiveFile(path));
        using var archive = ArchivePath.OpenArchive(path);
        Assert.Equal(new[] { "maps/MAP01.wad", "maps/MAP02.wad" }, archive.Entries.Select(e => e.FullName).ToArray());

        var entry = archive.GetEntry("maps/MAP02.wad")!;
        using (var stream = entry.Open())
        using (var ms = new MemoryStream())
        {
            stream.CopyTo(ms);
            Assert.Equal(entry.Length, ms.Length);
        }

        // "game.wad\maps\MAP02.wad" is read with the data of game.wad.
        var resolved = ArchivePath.Resolve(Path.Combine(path, "maps", "MAP02.wad"), out var opened);
        using (opened)
        {
            Assert.True(new DoomFileFormat().TryRead(resolved, out var content));
            Assert.Equal(new[] { "MAP02" }, content.Scenes.Select(s => s.Name).ToArray());
            Assert.Contains(content.Materials, m => m.Name == "WALL");
        }
    }

    [Fact]
    public void OtherWadFilesAreNotArchives()
    {
        DoomWadArchive.Register();
        var path = Path.Combine(_dir, "textures.wad");
        var wad3 = new byte[64];
        System.Text.Encoding.ASCII.GetBytes("WAD3").CopyTo(wad3, 0);
        File.WriteAllBytes(path, wad3);
        Assert.False(ArchivePath.IsArchiveFile(path));
    }

    [Fact]
    public void ExtendedNodesAreRead()
    {
        // The two rooms again, with the BSP stored as XNOD.
        var spec = DoomWadTestBuilder.TwoRooms(16, 96, "WALL", "WALL", "-");
        var nodes = new MemoryStream();
        using (var w = new BinaryWriter(nodes))
        {
            w.Write(System.Text.Encoding.ASCII.GetBytes("XNOD"));
            w.Write(6); // original vertices
            w.Write(0); // new vertices
            w.Write(2); // subsectors: 4 segs each
            w.Write(4);
            w.Write(4);
            w.Write(8); // segs: v1, v2 (uint32), linedef (uint16), side (byte)
            foreach (var s in spec.Segs)
            {
                w.Write(s.v1);
                w.Write(s.v2);
                w.Write((ushort)s.line);
                w.Write((byte)s.side);
            }
            w.Write(1); // nodes
            w.Write((short)64);
            w.Write((short)0);
            w.Write((short)0);
            w.Write((short)128);
            w.Write(new byte[16]);
            w.Write(0x80000001u);
            w.Write(0x80000000u);
        }

        var wad = BaseWad().Map("MAP01", spec).ReplaceLump("NODES", nodes.ToArray()).Build();
        var map = ReadMap(wad, "MAP01");
        Assert.Equal(64f * 128f, AreaFacing(map.Content, Vector3.UnitZ, p => p.Z == 0), 1);
        Assert.Equal(64f * 128f, AreaFacing(map.Content, Vector3.UnitZ, p => p.Z == 16), 1);
    }
}
