using MeshTopologyToolkit.Archives;
using System.IO.Compression;
using System.Text;

namespace MeshTopologyToolkit.Tests.Archives;

public class ArchiveTests
{
    /// <summary>Builds a PAK ("PACK") file in memory.</summary>
    internal static byte[] BuildPak(params (string name, byte[] data)[] files)
    {
        using var ms = new MemoryStream();
        var writer = new BinaryWriter(ms);
        writer.Write(Encoding.ASCII.GetBytes("PACK"));
        writer.Write(0); // dirofs, patched below
        writer.Write(0); // dirlen
        var offsets = new List<int>();
        foreach (var (_, data) in files)
        {
            offsets.Add((int)ms.Position);
            writer.Write(data);
        }
        var dirOfs = (int)ms.Position;
        for (int i = 0; i < files.Length; ++i)
        {
            var name = new byte[56];
            Encoding.ASCII.GetBytes(files[i].name, 0, files[i].name.Length, name, 0);
            writer.Write(name);
            writer.Write(offsets[i]);
            writer.Write(files[i].data.Length);
        }
        ms.Position = 4;
        writer.Write(dirOfs);
        writer.Write(files.Length * 64);
        return ms.ToArray();
    }

    [Fact]
    public void PakArchive_ReadsEntries_CaseInsensitiveWithBackslashes()
    {
        var pak = BuildPak(("maps/e1m1.bsp", new byte[] { 1, 2, 3, 4 }), ("gfx/palette.lmp", new byte[] { 9, 8 }));
        using var archive = new PakArchive(new MemoryStream(pak));

        Assert.Equal(2, archive.Entries.Count);
        var entry = archive.GetEntry("MAPS\\E1M1.BSP");
        Assert.NotNull(entry);
        Assert.Equal("maps/e1m1.bsp", entry!.FullName);
        Assert.Equal("e1m1.bsp", entry.Name);
        Assert.Equal(4, entry.Length);
        using var stream = entry.Open();
        var read = new byte[4];
        Assert.Equal(4, stream.Read(read, 0, 4));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, read);
        Assert.Equal(0, stream.Read(read, 0, 4)); // window ends at the entry boundary
        Assert.Null(archive.GetEntry("missing.txt"));
    }

    [Fact]
    public void PakArchive_ConcurrentWindowsDoNotInterfere()
    {
        var pak = BuildPak(("a.bin", new byte[] { 1, 1, 1 }), ("b.bin", new byte[] { 2, 2, 2 }));
        using var archive = new PakArchive(new MemoryStream(pak));
        using var a = archive.GetEntry("a.bin")!.Open();
        using var b = archive.GetEntry("b.bin")!.Open();

        Assert.Equal(1, a.ReadByte());
        Assert.Equal(2, b.ReadByte());
        Assert.Equal(1, a.ReadByte());
        Assert.Equal(2, b.ReadByte());
    }

    [Fact]
    public void PakArchive_RejectsNonPak()
    {
        Assert.Throws<InvalidDataException>(() => new PakArchive(new MemoryStream(new byte[64])));
    }

    [Fact]
    public void ArchiveFileSystemEntry_ResolvesNeighboursRelativeToDirectory()
    {
        var pak = BuildPak(("maps/e1m1.bsp", new byte[] { 1 }), ("maps/e1m1.lit", new byte[] { 2 }), ("gfx/palette.lmp", new byte[] { 3 }));
        using var archive = new PakArchive(new MemoryStream(pak));
        var map = new ArchiveFileSystemEntry(archive, "maps/e1m1.bsp");

        Assert.True(map.Exists);
        Assert.True(map.GetNeigbourEntry("e1m1.lit").Exists);
        Assert.True(map.GetNeigbourEntry("../gfx/palette.lmp").Exists);
        Assert.False(map.GetNeigbourEntry("nothing.lit").Exists);
        Assert.Null(map.GetNeigbourEntry("nothing.lit").OpenRead());
        Assert.Throws<NotSupportedException>(() => map.OpenWrite());
    }

    [Fact]
    public void ZipArchiveAdapter_ReadsPk3()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("Maps/Q3DM1.bsp").Open()))
                writer.Write("hello");
            zip.CreateEntry("textures/"); // directory entries are ignored
        }
        ms.Position = 0;
        using var archive = new ZipArchiveAdapter(ms);

        Assert.Single(archive.Entries);
        using var reader = new StreamReader(archive.GetEntry("maps/q3dm1.bsp")!.Open());
        Assert.Equal("hello", reader.ReadToEnd());
    }

    [Fact]
    public void SearchPath_LaterMountsOverrideEarlierOnes()
    {
        using var first = new PakArchive(new MemoryStream(BuildPak(("a.txt", new byte[] { 1 }), ("only_first.txt", new byte[] { 7 }))));
        using var second = new PakArchive(new MemoryStream(BuildPak(("a.txt", new byte[] { 2 }))));
        using var search = new SearchPathFileSystem();
        search.MountArchive(first);
        search.MountArchive(second);

        using var stream = search.Find("A.TXT")!.OpenRead()!;
        Assert.Equal(2, stream.ReadByte());
        Assert.NotNull(search.Find("only_first.txt"));
        Assert.Null(search.Find("nope.txt"));
        Assert.Equal(new[] { "a.txt" }, search.FindAllByExtension(".txt").Take(1).Select(e => e.Name));
    }

    [Fact]
    public void SearchPath_GameDirectoryMountsPaksInNumericOrderThenLooseFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mtt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "pak2.pak"), BuildPak(("v.txt", new byte[] { 2 })));
            File.WriteAllBytes(Path.Combine(dir, "pak10.pak"), BuildPak(("v.txt", new byte[] { 10 })));
            File.WriteAllBytes(Path.Combine(dir, "pak0.pak"), BuildPak(("v.txt", new byte[] { 0 }), ("p0.txt", new byte[] { 5 })));

            using (var search = SearchPathFileSystem.ForGameDirectory(dir))
            {
                using var stream = search.Find("v.txt")!.OpenRead()!;
                Assert.Equal(10, stream.ReadByte()); // pak10 mounts after pak2
                Assert.NotNull(search.Find("p0.txt"));
            }

            File.WriteAllBytes(Path.Combine(dir, "v.txt"), new byte[] { 99 });
            using (var search = SearchPathFileSystem.ForGameDirectory(dir))
            {
                using var stream = search.Find("v.txt")!.OpenRead()!;
                Assert.Equal(99, stream.ReadByte()); // loose files win over archives
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ArchivePath_SplitsPathInsideArchive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mtt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var pakPath = Path.Combine(dir, "pak0.pak");
            File.WriteAllBytes(pakPath, BuildPak(("maps/e1m1.bsp", new byte[] { 42 })));

            Assert.True(ArchivePath.TrySplit(Path.Combine(pakPath, "maps", "e1m1.bsp"), out var archivePath, out var inner));
            Assert.Equal(pakPath, archivePath);
            Assert.Equal("maps/e1m1.bsp", inner);

            Assert.True(ArchivePath.TrySplit(pakPath, out _, out var emptyInner));
            Assert.Equal("", emptyInner);

            Assert.False(ArchivePath.TrySplit(Path.Combine(dir, "loose.bsp"), out _, out _));

            var entry = ArchivePath.Resolve(Path.Combine(pakPath, "maps", "e1m1.bsp"), out var archive);
            using (archive)
            {
                Assert.NotNull(archive);
                using var stream = entry.OpenRead()!;
                Assert.Equal(42, stream.ReadByte());
            }

            var plain = ArchivePath.Resolve(Path.Combine(dir, "loose.bsp"), out var none);
            Assert.Null(none);
            Assert.IsType<FileSystemEntry>(plain);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
