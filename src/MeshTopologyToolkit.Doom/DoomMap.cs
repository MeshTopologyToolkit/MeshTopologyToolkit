namespace MeshTopologyToolkit.Doom;

/// <summary>A thing of the map: a monster, an item, a player start, a decoration, a Hexen script spot.</summary>
public sealed class DoomThing
{
    internal DoomThing(int tid, int x, int y, int z, int angle, int type, int flags, int special, byte[] args)
    {
        Tid = tid;
        X = x;
        Y = y;
        Z = z;
        Angle = angle;
        Type = type;
        Flags = flags;
        Special = special;
        Args = args;
    }

    /// <summary>Hexen only: the id scripts use to find the thing. For polyobject spots this is the polyobject number in <see cref="Angle"/>.</summary>
    public int Tid { get; }

    public int X { get; }

    public int Y { get; }

    /// <summary>Hexen only: height above the floor.</summary>
    public int Z { get; }

    /// <summary>Degrees, counter-clockwise from east.</summary>
    public int Angle { get; }

    /// <summary>The doomednum of the thing, for example 1 for the player 1 start.</summary>
    public int Type { get; }

    public int Flags { get; }

    public int Special { get; }

    public IReadOnlyList<byte> Args { get; }

    /// <summary>The floor height of the sector that holds the thing, or 0 when it cannot be told.</summary>
    public int FloorHeight { get; internal set; }
}

/// <summary>A sector: the area that has a floor and a ceiling height, flats and a light level.</summary>
public sealed class DoomSectorInfo
{
    internal DoomSectorInfo(int index, DoomSectorData data)
    {
        Index = index;
        FloorHeight = data.FloorHeight;
        CeilingHeight = data.CeilingHeight;
        FloorFlat = data.FloorFlat;
        CeilingFlat = data.CeilingFlat;
        Light = data.Light;
        Special = data.Special;
        Tag = data.Tag;
    }

    public int Index { get; }

    public int FloorHeight { get; }

    public int CeilingHeight { get; }

    public string FloorFlat { get; }

    public string CeilingFlat { get; }

    /// <summary>0 (dark) to 255 (bright).</summary>
    public int Light { get; }

    public int Special { get; }

    public int Tag { get; }
}

/// <summary>A linedef: a wall, a window or a switch. Walls are built from them.</summary>
public sealed class DoomLineInfo
{
    internal DoomLineInfo(int index, DoomLineDef line, DoomVertex v1, DoomVertex v2, int frontSector, int backSector)
    {
        Index = index;
        X1 = (int)v1.X;
        Y1 = (int)v1.Y;
        X2 = (int)v2.X;
        Y2 = (int)v2.Y;
        Flags = line.Flags;
        Special = line.Special;
        Tag = line.Tag;
        Args = line.Args ?? Array.Empty<byte>();
        FrontSector = frontSector;
        BackSector = backSector;
    }

    public int Index { get; }

    public int X1 { get; }

    public int Y1 { get; }

    public int X2 { get; }

    public int Y2 { get; }

    public int Flags { get; }

    /// <summary>The line special: the Doom action number, or the Hexen action (arguments in <see cref="Args"/>).</summary>
    public int Special { get; }

    /// <summary>Doom only: the tag of the sectors the special acts on.</summary>
    public int Tag { get; }

    /// <summary>Hexen only.</summary>
    public IReadOnlyList<byte> Args { get; }

    /// <summary>The sector on the right of the line, or -1.</summary>
    public int FrontSector { get; }

    /// <summary>The sector on the left of the line, or -1 for a one sided line.</summary>
    public int BackSector { get; }
}

/// <summary>A map read with <see cref="DoomFileFormat.TryReadMap"/>: the scene and the data of the map that does not fit in a scene.</summary>
public sealed class DoomMap
{
    internal DoomMap(string name, Scene scene, FileContainer content, bool isHexen, IReadOnlyList<DoomThing> things,
        IReadOnlyList<DoomSectorInfo> sectors, IReadOnlyList<DoomLineInfo> lines, string skyName, SpaceTransform transform)
    {
        Name = name;
        Scene = scene;
        Content = content;
        IsHexen = isHexen;
        Things = things;
        Sectors = sectors;
        Lines = lines;
        SkyName = skyName;
        Transform = transform;
    }

    /// <summary>The map name: E1M1, MAP01, ...</summary>
    public string Name { get; }

    /// <summary>The scene of this map. It is also in <see cref="FileContainer.Scenes"/> of <see cref="Content"/>.</summary>
    public Scene Scene { get; }

    /// <summary>The container the scene belongs to: with several maps it holds all of their scenes, and the materials and textures they share. Geometry is in map units.</summary>
    public FileContainer Content { get; }

    /// <summary>True for the Hexen layout (also used by Heretic-derived games with scripts): things and linedefs carry arguments.</summary>
    public bool IsHexen { get; }

    public IReadOnlyList<DoomThing> Things { get; }

    public IReadOnlyList<DoomSectorInfo> Sectors { get; }

    public IReadOnlyList<DoomLineInfo> Lines { get; }

    /// <summary>The name of the sky texture of the map (SKY1, SKY2, ...); the texture is in the WAD, it is not part of the scene.</summary>
    public string SkyName { get; }

    /// <summary>The map units to glTF space transform, the one set on <see cref="FileContainer.FileToGltfTransform"/>.</summary>
    public SpaceTransform Transform { get; }
}
