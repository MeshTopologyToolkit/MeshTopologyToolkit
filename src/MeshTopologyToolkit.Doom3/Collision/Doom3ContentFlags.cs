namespace MeshTopologyToolkit.Doom3;

/// <summary>What a volume or surface is made of for collision (the CONTENTS_* bits of the Doom 3 material code).</summary>
[Flags]
public enum Doom3ContentFlags
{
    None = 0,
    Solid = 0x1,
    Opaque = 0x2,
    Water = 0x4,
    PlayerClip = 0x8,
    MonsterClip = 0x10,
    MoveableClip = 0x20,
    IkClip = 0x40,
    Blood = 0x80,
    Body = 0x100,
    Projectile = 0x200,
    Corpse = 0x400,
    RenderModel = 0x800,
    Trigger = 0x1000,
    AasSolid = 0x2000,
    AasObstacle = 0x4000,
    FlashlightTrigger = 0x8000,
    Slime = 0x10000,
    Fog = 0x20000,
    Lava = 0x40000,
    AreaPortal = 0x100000,
    NoCsg = 0x200000,
    Origin = 0x400000,
}

/// <summary>Properties of a surface that matter for gameplay (the SURF_* bits of the Doom 3 material code). The low four bits hold the <see cref="Doom3SurfaceType"/>.</summary>
[Flags]
public enum Doom3SurfaceFlags
{
    None = 0,
    TypeMask = 0xF,
    NoDamage = 0x10,
    Slick = 0x20,
    Collision = 0x40,
    Ladder = 0x80,
    NoImpact = 0x100,
    NoSteps = 0x200,
    Discrete = 0x400,
    NoFragment = 0x800,
    NullNormal = 0x1000,
    Occlusion = 0x2000,
}

/// <summary>The material of a surface for footsteps and impacts (the low bits of <see cref="Doom3SurfaceFlags"/>).</summary>
public enum Doom3SurfaceType
{
    None = 0,
    Metal = 1,
    Stone = 2,
    Flesh = 3,
    Wood = 4,
    Cardboard = 5,
    Liquid = 6,
    Glass = 7,
    Plastic = 8,
    Ricochet = 9,
    Type10 = 10,
    Type11 = 11,
    Type12 = 12,
    Type13 = 13,
    Type14 = 14,
    Type15 = 15,
}
