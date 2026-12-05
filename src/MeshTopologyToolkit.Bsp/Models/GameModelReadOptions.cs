using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Options that control how game models (.mdl, .md2, .md3) are converted into a <see cref="FileContainer"/>.</summary>
public sealed class GameModelReadOptions
{
    /// <summary>Uniform scale from model units to metres (Quake units are roughly inches). Exposed through <see cref="FileContainer.FileToGltfTransform"/>.</summary>
    public float Scale { get; set; } = 0.0254f;

    /// <summary>Skin family (Half-Life, Source) or skin number (Quake, Quake II).</summary>
    public int Skin { get; set; }

    /// <summary>
    /// Quake II: the skin image to use instead of the skins the model names, a game path ("players/male/grunt.pcx") or a file name that is looked up
    /// next to the model. The models of the players do not name a skin.
    /// </summary>
    public string? SkinFile { get; set; }

    /// <summary>Quake III: the skin of a player model ("default", "red", "blue", ...): the files part_skin.skin name the images of the surfaces.</summary>
    public string SkinName { get; set; } = "default";

    /// <summary>Quake III: opening lower.md3 also loads upper.md3 and head.md3 from the same folder and hangs them on the tags of the legs and the upper body.</summary>
    public bool AssembleParts { get; set; } = true;

    /// <summary>Half-Life body selection, encoded like the "body" value of an entity: body part n uses submodel (Body / base_n) % count_n.</summary>
    public int Body { get; set; }

    /// <summary>Source: also read the sequences of the models a model includes (the shared animations of the player models, which are most of their clips).</summary>
    public bool IncludeSharedAnimations { get; set; } = true;

    /// <summary>Read the animation sequences. Without it the model is in its bind pose.</summary>
    public bool IncludeAnimations { get; set; } = true;

    /// <summary>Playback rate of the frames of vertex-animated models (Quake MDL). Quake runs its model frames at 10 frames per second.</summary>
    public float QuakeFrameRate { get; set; } = 10f;

    /// <summary>Quake MDL: add an emissive texture for the palette entries (224 to 254) that Quake draws at full brightness.</summary>
    public bool ExtractFullbright { get; set; }

    /// <summary>Where to find companion files and palettes. When null a search path is built around the model plus <see cref="GameDirectories"/> and MTT_BSP_GAME_DIRS.</summary>
    public SearchPathFileSystem? SearchPath { get; set; }

    public IList<string> GameDirectories { get; } = new List<string>();
}
