namespace MeshTopologyToolkit.Doom;

/// <summary>Options that control how Doom and Hexen maps are converted into a <see cref="FileContainer"/>.</summary>
public sealed class DoomReadOptions
{
    /// <summary>
    /// Uniform scale from map units to metres. The default of 1/32 makes the 56 unit tall player about 1.75 m.
    /// The value is exposed through <see cref="FileContainer.FileToGltfTransform"/>; the geometry itself stays in map units.
    /// </summary>
    public float Scale { get; set; } = 1f / 32f;

    /// <summary>Include the floors and ceilings that show the sky (F_SKY1). They are skipped by default.</summary>
    public bool IncludeSky { get; set; }

    /// <summary>Add an empty node per thing (monsters, items, spawn points), named "thing_{type}_{index}", placed on the floor. See also <see cref="DoomMap.Things"/>.</summary>
    public bool IncludeThings { get; set; }

    /// <summary>Store the light level of the sector (0 to 255) as the vertex color, so a viewer can shade the map the way the game does.</summary>
    public bool SectorLightAsVertexColor { get; set; } = true;

    /// <summary>Make one node (and mesh) per sector, named "sector_{index}", instead of one mesh for the whole map. Useful when doors and lifts need to move.</summary>
    public bool SplitSectors { get; set; }

    /// <summary>
    /// IWAD files (DOOM.WAD, DOOM2.WAD, HEXEN.WAD, ...) that hold the textures, flats and palette used by a PWAD.
    /// When empty the game directories, the MTT_DOOM_IWAD_DIRS environment variable and the folders around the map are searched.
    /// </summary>
    public IList<string> IwadPaths { get; } = new List<string>();

    /// <summary>Extra folders that are searched for IWAD files.</summary>
    public IList<string> GameDirectories { get; } = new List<string>();
}
