using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>What a texture is used for, taken from its name (Quake, Half-Life) or its surface flags (Quake II).</summary>
[Flags]
public enum BspSurfaceFlags
{
    None = 0,

    /// <summary>The sky ("sky*"). With <see cref="BspReadOptions.IncludeSky"/> the faces are in the mesh and can be used as collision.</summary>
    Sky = 1,

    /// <summary>Water, lava, slime and portals: names starting with '*' or '!' (Quake II: warped surfaces).</summary>
    Liquid = 2,

    /// <summary>The "*teleport" portal texture.</summary>
    Teleport = 4,

    /// <summary>The "trigger" texture painted on the brushes of trigger entities.</summary>
    Trigger = 8,

    /// <summary>The material has an emissive texture for the palette entries that Quake draws at full brightness (needs <see cref="BspReadOptions.ExtractFullbright"/>).</summary>
    Fullbright = 16,

    /// <summary>The texture is a frame of an animation ("+0name", "+1name", ... or the alternate "+aname", ...): see <see cref="BspMap.TextureAnimations"/>.</summary>
    Animated = 32,
}

/// <summary>A brush model of the BSP: model 0 is the world, the others belong to brush entities ("model" "*N").</summary>
public sealed class BspModelInfo
{
    internal BspModelInfo(int index, Vector3 min, Vector3 max, Vector3 origin, int firstFace, int faceCount)
    {
        Index = index;
        Min = min;
        Max = max;
        Origin = origin;
        FirstFace = firstFace;
        FaceCount = faceCount;
    }

    public int Index { get; }

    /// <summary>Bounds in map units.</summary>
    public Vector3 Min { get; }

    public Vector3 Max { get; }

    /// <summary>The origin stored in the model (usually zero; the entity's "origin" is separate).</summary>
    public Vector3 Origin { get; }

    public int FirstFace { get; }

    public int FaceCount { get; }
}

/// <summary>The frames of an animated texture: Quake names them "+0name" to "+9name", with the alternate set "+aname" to "+jname".</summary>
public sealed class BspTextureAnimation
{
    internal BspTextureAnimation(string baseName, IReadOnlyList<string> frames, IReadOnlyList<string> alternateFrames)
    {
        BaseName = baseName;
        Frames = frames;
        AlternateFrames = alternateFrames;
    }

    /// <summary>The name without the "+0" prefix.</summary>
    public string BaseName { get; }

    /// <summary>Texture (and material) names of the frames that exist in the map, in order.</summary>
    public IReadOnlyList<string> Frames { get; }

    /// <summary>The frames of the alternate set, which a button or a trigger switches to. Empty when there is none.</summary>
    public IReadOnlyList<string> AlternateFrames { get; }
}

/// <summary>A static prop of a Source engine map: a model placed in the world (crates, barrels, vehicles, trees).</summary>
public sealed class BspStaticProp
{
    internal BspStaticProp(string modelPath, Vector3 origin, Vector3 angles, int skin, int solid)
    {
        ModelPath = modelPath;
        Origin = origin;
        Angles = angles;
        Skin = skin;
        Solid = solid;
    }

    /// <summary>The model file, for example "models/props/cs_assault/crate.mdl".</summary>
    public string ModelPath { get; }

    /// <summary>Position in map units.</summary>
    public Vector3 Origin { get; }

    /// <summary>Pitch, yaw and roll in degrees (Source engine convention).</summary>
    public Vector3 Angles { get; }

    public int Skin { get; }

    /// <summary>The collision type: 0 none, 2 bounding box, 6 vphysics.</summary>
    public int Solid { get; }
}

/// <summary>A BSP map read with <see cref="BspFileFormat.TryReadMap"/>: the scene and the data of the map that does not fit in a scene.</summary>
public sealed class BspMap
{
    internal BspMap(FileContainer content, IReadOnlyList<BspEntity> entities, IReadOnlyList<BspModelInfo> models,
        IReadOnlyDictionary<string, BspSurfaceFlags> materialFlags, IReadOnlyList<BspTextureAnimation> textureAnimations,
        string? skyName, SpaceTransform transform, IReadOnlyList<BspStaticProp> staticProps)
    {
        StaticProps = staticProps;
        Content = content;
        Entities = entities;
        Models = models;
        MaterialFlags = materialFlags;
        TextureAnimations = textureAnimations;
        SkyName = skyName;
        Transform = transform;
    }

    /// <summary>The scene, meshes, materials and textures, the same as <see cref="BspFileFormat.TryRead"/> gives. Geometry is in map units.</summary>
    public FileContainer Content { get; }

    /// <summary>Every entity of the entity lump in file order; the first is the worldspawn.</summary>
    public IReadOnlyList<BspEntity> Entities { get; }

    /// <summary>The brush models in index order. Empty for Quake III maps.</summary>
    public IReadOnlyList<BspModelInfo> Models { get; }

    /// <summary>The flags of each material, by material name. Materials without flags are not listed.</summary>
    public IReadOnlyDictionary<string, BspSurfaceFlags> MaterialFlags { get; }

    public IReadOnlyList<BspTextureAnimation> TextureAnimations { get; }

    /// <summary>The static props of a Source engine map, in file order (they are also in the scene as "prop_static_N" nodes when <see cref="BspReadOptions.IncludeStaticProps"/> is set). Empty for the other games.</summary>
    public IReadOnlyList<BspStaticProp> StaticProps { get; }

    /// <summary>The sky box name of the worldspawn ("sky" key; Quake looks for gfx/env/&lt;name&gt;rt.tga and its five siblings), or null.</summary>
    public string? SkyName { get; }

    /// <summary>The map units to glTF space transform, the one set on <see cref="FileContainer.FileToGltfTransform"/>.</summary>
    public SpaceTransform Transform { get; }

    /// <summary>The flags of a material, or <see cref="BspSurfaceFlags.None"/>.</summary>
    public BspSurfaceFlags GetFlags(string materialName)
        => MaterialFlags.TryGetValue(materialName, out var flags) ? flags : BspSurfaceFlags.None;
}
