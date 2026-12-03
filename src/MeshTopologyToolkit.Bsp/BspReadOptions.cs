using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Options that control how BSP maps are converted into a <see cref="FileContainer"/>.</summary>
public sealed class BspReadOptions
{
    /// <summary>
    /// Uniform scale from map units to metres. Quake units are roughly inches, so the default is 0.0254.
    /// The value is exposed through <see cref="FileContainer.FileToGltfTransform"/>; the geometry itself stays in map units.
    /// </summary>
    public float Scale { get; set; } = 0.0254f;

    /// <summary>Include sky faces (textures named "sky*"). They are skipped by default.</summary>
    public bool IncludeSky { get; set; }

    /// <summary>Include brush entities (doors, platforms, ...) referenced as "*N" models. Triggers are skipped unless <see cref="IncludeTriggers"/> is set.</summary>
    public bool IncludeBrushEntities { get; set; } = true;

    /// <summary>
    /// Also include the brush models of "trigger*" entities, as nodes named "{classname}_{N}". Off by default because triggers are not meant to be seen;
    /// a game wants them as volumes. Needs <see cref="IncludeBrushEntities"/>.
    /// </summary>
    public bool IncludeTriggers { get; set; }

    /// <summary>
    /// Source engine: add the static props ("prop_static_N" nodes) and the model entities ("prop_dynamic", "prop_physics", ...) with their .mdl geometry
    /// (level of detail 0, first skin family unless the prop selects one). The placements are in <see cref="BspMap.StaticProps"/> either way.
    /// </summary>
    public bool IncludeStaticProps { get; set; } = true;

    /// <summary>
    /// Quake 1: give materials an <see cref="MaterialParam.Emissive"/> texture for the palette entries 224 to 254, which the engine draws at full brightness
    /// regardless of the lightmap. Off by default, so the materials stay as they were.
    /// </summary>
    public bool ExtractFullbright { get; set; }

    /// <summary>Bake lightmaps into atlas textures and expose them as <see cref="MaterialParam.Lightmap"/> on UV channel 1.</summary>
    public bool IncludeLightmaps { get; set; } = true;

    /// <summary>
    /// Multiplier applied to lightmap texels. Quake lightmaps treat 128 as neutral, so 2 matches the usual "overbright" look.
    /// </summary>
    public float LightmapOverbright { get; set; } = 2.0f;

    /// <summary>Quake III bezier patches: number of quads along each side of every 3x3 control patch.</summary>
    public int PatchSubdivisions { get; set; } = 8;

    /// <summary>Width and height of lightmap atlas pages in pixels.</summary>
    public int LightmapPageSize { get; set; } = 1024;

    /// <summary>
    /// Where to find palettes and WAD files. When null a search path is built from the location of the map
    /// plus <see cref="GameDirectories"/> and the MTT_BSP_GAME_DIRS environment variable.
    /// The caller keeps ownership of a provided search path.
    /// </summary>
    public SearchPathFileSystem? SearchPath { get; set; }

    /// <summary>
    /// Extra game directories (for example the id1 folder) searched for gfx/palette.lmp and WAD files.
    /// For Source maps the game directories (cstrike, hl2) are found through gameinfo.txt above the map; directories listed here are mounted in addition (their *_dir.vpk files too).
    /// </summary>
    public IList<string> GameDirectories { get; } = new List<string>();
}
