using System.Text;

namespace MeshTopologyToolkit.Tests.Doom;

/// <summary>The lumps of one synthetic map.</summary>
internal sealed class DoomMapSpec
{
    public bool Hexen;
    public readonly List<(short x, short y)> Vertices = new();
    public readonly List<(int v1, int v2, int flags, int special, int tag, int right, int left, byte[]? args)> Lines = new();
    public readonly List<(int xoff, int yoff, string upper, string lower, string middle, int sector)> Sides = new();
    public readonly List<(int floor, int ceiling, string floorFlat, string ceilingFlat, int light)> Sectors = new();
    public readonly List<(int x, int y, int angle, int type, int flags)> Things = new();
    public readonly List<(int v1, int v2, int line, int side)> Segs = new();
    public readonly List<(int count, int first)> Subsectors = new();

    /// <summary>x, y, dx, dy, right child, left child; a child that is a subsector has the flag 0x8000.</summary>
    public readonly List<(int x, int y, int dx, int dy, int right, int left)> Nodes = new();
}

/// <summary>Writes small WAD files in memory: palette, flats, patches, textures and maps.</summary>
internal sealed class DoomWadTestBuilder
{
    public const int WallIndex = 10;

    private readonly List<(string name, byte[] data)> _lumps = new();
    private readonly List<(string name, int w, int h, (string patch, int x, int y)[] patches)> _textures = new();
    private readonly List<string> _patchNames = new();

    /// <summary>The color the palette gives an index.</summary>
    public static (byte r, byte g, byte b) PaletteColor(int index) => ((byte)index, (byte)(255 - index), 7);

    public DoomWadTestBuilder Lump(string name, byte[] data)
    {
        _lumps.Add((name, data));
        return this;
    }

    /// <summary>Replaces the data of the last lump with the name.</summary>
    public DoomWadTestBuilder ReplaceLump(string name, byte[] data)
    {
        var index = _lumps.FindLastIndex(l => l.name == name);
        _lumps[index] = (name, data);
        return this;
    }

    public DoomWadTestBuilder Palette()
    {
        var data = new byte[768];
        for (int i = 0; i < 256; ++i)
            (data[i * 3], data[i * 3 + 1], data[i * 3 + 2]) = PaletteColor(i);
        return Lump("PLAYPAL", data);
    }

    public DoomWadTestBuilder Flat(string name, byte index)
    {
        _lumps.Add(("F_START", Array.Empty<byte>()));
        _lumps.Add((name, Enumerable.Repeat(index, 4096).ToArray()));
        _lumps.Add(("F_END", Array.Empty<byte>()));
        return this;
    }

    /// <summary>A patch of one solid color: every column is one post of the full height.</summary>
    public DoomWadTestBuilder Patch(string name, int width, int height, byte index)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((short)width);
        w.Write((short)height);
        w.Write((short)0);
        w.Write((short)0);
        for (int c = 0; c < width; ++c)
            w.Write(8 + 4 * width + c * (height + 5));
        for (int c = 0; c < width; ++c)
        {
            w.Write((byte)0);
            w.Write((byte)height);
            w.Write((byte)0);
            for (int y = 0; y < height; ++y) w.Write(index);
            w.Write((byte)0);
            w.Write((byte)0xFF);
        }
        w.Flush();
        _patchNames.Add(name);
        return Lump(name, ms.ToArray());
    }

    public DoomWadTestBuilder Texture(string name, int width, int height, params (string patch, int x, int y)[] patches)
    {
        _textures.Add((name, width, height, patches));
        return this;
    }

    public DoomWadTestBuilder Map(string name, DoomMapSpec spec)
    {
        Lump(name, Array.Empty<byte>());
        using (var things = new MemoryStream())
        using (var w = new BinaryWriter(things))
        {
            foreach (var t in spec.Things)
            {
                if (spec.Hexen)
                {
                    w.Write((short)0);
                    w.Write((short)t.x);
                    w.Write((short)t.y);
                    w.Write((short)0);
                    w.Write((short)t.angle);
                    w.Write((short)t.type);
                    w.Write((short)t.flags);
                    w.Write(new byte[6]);
                }
                else
                {
                    w.Write((short)t.x);
                    w.Write((short)t.y);
                    w.Write((short)t.angle);
                    w.Write((short)t.type);
                    w.Write((short)t.flags);
                }
            }
            w.Flush();
            Lump("THINGS", things.ToArray());
        }

        using (var lines = new MemoryStream())
        using (var w = new BinaryWriter(lines))
        {
            foreach (var l in spec.Lines)
            {
                w.Write((short)l.v1);
                w.Write((short)l.v2);
                w.Write((short)l.flags);
                if (spec.Hexen)
                {
                    w.Write((byte)l.special);
                    var args = l.args ?? new byte[5];
                    w.Write(args, 0, 5);
                }
                else
                {
                    w.Write((short)l.special);
                    w.Write((short)l.tag);
                }
                w.Write((short)l.right);
                w.Write((short)l.left);
            }
            w.Flush();
            Lump("LINEDEFS", lines.ToArray());
        }

        using (var sides = new MemoryStream())
        using (var w = new BinaryWriter(sides))
        {
            foreach (var s in spec.Sides)
            {
                w.Write((short)s.xoff);
                w.Write((short)s.yoff);
                w.Write(Name8(s.upper));
                w.Write(Name8(s.lower));
                w.Write(Name8(s.middle));
                w.Write((short)s.sector);
            }
            w.Flush();
            Lump("SIDEDEFS", sides.ToArray());
        }

        using (var vertices = new MemoryStream())
        using (var w = new BinaryWriter(vertices))
        {
            foreach (var v in spec.Vertices)
            {
                w.Write(v.x);
                w.Write(v.y);
            }
            w.Flush();
            Lump("VERTEXES", vertices.ToArray());
        }

        using (var segs = new MemoryStream())
        using (var w = new BinaryWriter(segs))
        {
            foreach (var s in spec.Segs)
            {
                w.Write((short)s.v1);
                w.Write((short)s.v2);
                w.Write((short)0);
                w.Write((short)s.line);
                w.Write((short)s.side);
                w.Write((short)0);
            }
            w.Flush();
            Lump("SEGS", segs.ToArray());
        }

        using (var subsectors = new MemoryStream())
        using (var w = new BinaryWriter(subsectors))
        {
            foreach (var s in spec.Subsectors)
            {
                w.Write((short)s.count);
                w.Write((short)s.first);
            }
            w.Flush();
            Lump("SSECTORS", subsectors.ToArray());
        }

        using (var nodes = new MemoryStream())
        using (var w = new BinaryWriter(nodes))
        {
            foreach (var n in spec.Nodes)
            {
                w.Write((short)n.x);
                w.Write((short)n.y);
                w.Write((short)n.dx);
                w.Write((short)n.dy);
                w.Write(new byte[16]); // bounding boxes
                w.Write((ushort)n.right);
                w.Write((ushort)n.left);
            }
            w.Flush();
            Lump("NODES", nodes.ToArray());
        }

        using (var sectors = new MemoryStream())
        using (var w = new BinaryWriter(sectors))
        {
            foreach (var s in spec.Sectors)
            {
                w.Write((short)s.floor);
                w.Write((short)s.ceiling);
                w.Write(Name8(s.floorFlat));
                w.Write(Name8(s.ceilingFlat));
                w.Write((short)s.light);
                w.Write((short)0);
                w.Write((short)0);
            }
            w.Flush();
            Lump("SECTORS", sectors.ToArray());
        }

        Lump("REJECT", Array.Empty<byte>());
        Lump("BLOCKMAP", Array.Empty<byte>());
        if (spec.Hexen)
            Lump("BEHAVIOR", new byte[16]);
        return this;
    }

    public byte[] Build(bool iwad = true)
    {
        var lumps = new List<(string name, byte[] data)>(_lumps);
        if (_textures.Count > 0)
        {
            using var pnames = new MemoryStream();
            using (var w = new BinaryWriter(pnames, Encoding.ASCII, true))
            {
                w.Write(_patchNames.Count);
                foreach (var n in _patchNames) w.Write(Name8(n));
            }
            lumps.Add(("PNAMES", pnames.ToArray()));

            using var tex = new MemoryStream();
            using (var w = new BinaryWriter(tex, Encoding.ASCII, true))
            {
                w.Write(_textures.Count);
                var offset = 4 + 4 * _textures.Count;
                foreach (var t in _textures)
                {
                    w.Write(offset);
                    offset += 22 + 10 * t.patches.Length;
                }
                foreach (var t in _textures)
                {
                    w.Write(Name8(t.name));
                    w.Write(0);
                    w.Write((short)t.w);
                    w.Write((short)t.h);
                    w.Write(0);
                    w.Write((short)t.patches.Length);
                    foreach (var p in t.patches)
                    {
                        w.Write((short)p.x);
                        w.Write((short)p.y);
                        w.Write((short)_patchNames.IndexOf(p.patch));
                        w.Write((short)1);
                        w.Write((short)0);
                    }
                }
            }
            lumps.Add(("TEXTURE1", tex.ToArray()));
        }

        using var file = new MemoryStream();
        using (var w = new BinaryWriter(file, Encoding.ASCII, true))
        {
            w.Write(Encoding.ASCII.GetBytes(iwad ? "IWAD" : "PWAD"));
            w.Write(lumps.Count);
            var dirOfs = 12 + lumps.Sum(l => l.data.Length);
            w.Write(dirOfs);
            foreach (var l in lumps) w.Write(l.data);
            var pos = 12;
            foreach (var l in lumps)
            {
                w.Write(l.data.Length == 0 ? 0 : pos);
                w.Write(l.data.Length);
                w.Write(Name8(l.name));
                pos += l.data.Length;
            }
        }
        return file.ToArray();
    }

    public static byte[] Name8(string name)
    {
        var bytes = new byte[8];
        Encoding.ASCII.GetBytes(name, 0, Math.Min(8, name.Length), bytes, 0);
        return bytes;
    }

    /// <summary>A square room 128 x 128 with the walls clockwise (the interior is on the right of every line), one sector, no nodes.</summary>
    public static DoomMapSpec SquareRoom(string wall = "WALL", string floorFlat = "FLAT1", string ceilingFlat = "FLAT1", bool hexen = false)
    {
        var spec = new DoomMapSpec { Hexen = hexen };
        spec.Vertices.AddRange(new (short, short)[] { (0, 0), (0, 128), (128, 128), (128, 0) });
        for (int i = 0; i < 4; ++i)
        {
            spec.Lines.Add((i, (i + 1) % 4, 1, 0, 0, i, -1, null));
            spec.Sides.Add((0, 0, "-", "-", wall, 0));
            spec.Segs.Add((i, (i + 1) % 4, i, 0));
        }
        spec.Sectors.Add((0, 128, floorFlat, ceilingFlat, 160));
        spec.Subsectors.Add((4, 0));
        spec.Things.Add((64, 64, 90, 1, 7));
        return spec;
    }

    /// <summary>
    /// Two sectors side by side, 64 x 128 each, split by a node at x = 64. The first has floor 0 and ceiling 128, the second the given heights.
    /// Line 2 is the two sided line between them; its right side belongs to the first sector.
    /// </summary>
    public static DoomMapSpec TwoRooms(int floor, int ceiling, string upper, string lower, string middle, int flags = 4, string ceilingFlat = "FLAT1")
    {
        var spec = new DoomMapSpec();
        spec.Vertices.AddRange(new (short, short)[] { (0, 0), (0, 128), (64, 128), (128, 128), (128, 0), (64, 0) });
        void OneSided(int v1, int v2, int sector, int line)
        {
            spec.Lines.Add((v1, v2, 1, 0, 0, spec.Sides.Count, -1, null));
            spec.Sides.Add((0, 0, "-", "-", "WALL", sector));
            spec.Segs.Add((v1, v2, line, 0));
        }

        OneSided(0, 1, 0, 0);
        OneSided(1, 2, 0, 1);
        spec.Lines.Add((2, 5, flags, 0, 0, 2, 3, null));
        spec.Sides.Add((0, 0, upper, lower, middle, 0));
        spec.Sides.Add((0, 0, upper, lower, middle, 1));
        OneSided(5, 0, 0, 3);
        OneSided(2, 3, 1, 4);
        OneSided(3, 4, 1, 5);
        OneSided(4, 5, 1, 6);
        // Sector 0: segs 0, 1, the line between (side 0) and 3. Sector 1: segs 4, 5, 6 and the line between again (side 1).
        // The segs were added in line order; rebuild them per subsector instead.
        spec.Segs.Clear();
        spec.Segs.AddRange(new[] { (0, 1, 0, 0), (1, 2, 1, 0), (2, 5, 2, 0), (5, 0, 3, 0), (2, 3, 4, 0), (3, 4, 5, 0), (4, 5, 6, 0), (5, 2, 2, 1) });
        spec.Subsectors.Add((4, 0));
        spec.Subsectors.Add((4, 4));
        spec.Sectors.Add((0, 128, "FLAT1", ceilingFlat, 200));
        spec.Sectors.Add((floor, ceiling, "FLAT1", ceilingFlat, 100));
        // Right of the upward node line (x = 64) is x > 64: the second sector.
        spec.Nodes.Add((64, 0, 0, 128, 0x8000 | 1, 0x8000 | 0));
        return spec;
    }
}
