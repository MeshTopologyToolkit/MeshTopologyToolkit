using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>Options that control how Doom 3 maps and models are converted into a <see cref="FileContainer"/>.</summary>
public sealed class Doom3ReadOptions
{
    /// <summary>
    /// Uniform scale from map units to metres. One unit of Doom 3 is an inch, so the default is 0.0254.
    /// The value is exposed through <see cref="FileContainer.FileToGltfTransform"/>; the geometry itself stays in map units.
    /// </summary>
    public float Scale { get; set; } = 0.0254f;

    /// <summary>
    /// Add the models of entities: brush entities such as func_static (their geometry is part of the map file) and entities that name a
    /// ".lwo" or ".ase" file in their "model" key. They are placed with the "origin", "rotation" and "angle" of the entity.
    /// Lights, monsters and items (which get their model from an entity definition) are not added; the entities are in <see cref="Doom3Map.Entities"/> either way.
    /// </summary>
    public bool IncludeEntityModels { get; set; } = true;

    /// <summary>
    /// Include surfaces whose material draws nothing (clip, caulk, nodraw, triggers, ...). They are skipped by default.
    /// Sky surfaces are always skipped.
    /// </summary>
    public bool IncludeInvisibleSurfaces { get; set; }

    /// <summary>
    /// Read the collision models of the map and of the models that entities place into <see cref="Doom3Map.CollisionModels"/>. They are what the game traces against
    /// (the render geometry is not used for that).
    /// </summary>
    public bool ReadCollision { get; set; } = true;

    /// <summary>
    /// Add the polygons of the collision models to the scene under a node called "collision", colored by contents (solid, player clip, monster clip, trigger, liquid),
    /// to look at them. Needs <see cref="ReadCollision"/>. Off by default.
    /// </summary>
    public bool IncludeCollisionGeometry { get; set; }

    /// <summary>
    /// Where to find the game files (".pk4" archives, ".resources" containers, loose files). When null a search path is built from the location of the map
    /// plus <see cref="GameDirectories"/> and the MTT_DOOM3_DIRS environment variable. The caller keeps ownership of a provided search path.
    /// </summary>
    public SearchPathFileSystem? SearchPath { get; set; }

    /// <summary>Extra game directories: the folder that holds "base" (or the "base" folder itself) of Doom 3 or Doom 3 BFG Edition.</summary>
    public IList<string> GameDirectories { get; } = new List<string>();
}
