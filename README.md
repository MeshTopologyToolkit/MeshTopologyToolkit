# MeshTopologyToolkit

MeshTopologyToolkit is a lightweight, extensible C# library designed for developers working with 3D mesh data.
It provides utilities for loading, saving, and processing meshes that use either single (unified) or multi-index topologies — enabling seamless conversion, optimization, and manipulation of complex 3D geometry.

✨ Key Features

### Dual topology support
Handle both single-index meshes (shared indices for positions, normals, UVs, etc.) and multi-index meshes (dedicated index sets per attribute).

### Flexible import/export
Read and write common mesh formats (planned extensibility for others).

### Mesh editing utilities
Recalculate normals, merge vertices, remap attributes, and convert between topology types.

### Convex hulls
Build convex hull meshes from point sets with `Shapes.BuildConvexHull` or `ConvexHull` (a port of John E. Lloyd's QuickHull3D, via the C# port by BioFluidiX, MIT).

### Rigging and retargeting
`MeshTopologyToolkit.Rigging` adds automatic skinning of a mesh to a template skeleton (`AutoSkinner`), bone-name auto-mapping (Mixamo, Rigify, custom rigs), humanoid swing-twist animation retargeting (`AnimationRetargeter`), clip utilities (mirroring, composing upper/lower body clips) and built-in CC0 rig templates (`RigTemplates`). Ported from [Mesh2Motion](https://github.com/scottpetrovic/mesh2motion-app) (MIT); not affiliated with that project.

### Game maps
`MeshTopologyToolkit.Bsp` reads Quake, Half-Life, Quake II, Quake III and Source engine (VBSP 19/20, Counter-Strike: Source) `.bsp` maps. Source maps get their materials and textures (VMT/VTF) from the game's VPK archives, found through `gameinfo.txt` above the map, and from the pakfile embedded in the map; brushes, displacement terrain, lightmaps and static props (`.mdl` models, `BspMap.StaticProps`) are read. HDR lighting, overlays and detail props are not. `MeshTopologyToolkit.Doom` reads Doom, Doom II, Final Doom, Heretic and Hexen `.wad` files: a WAD with several maps becomes one container with one scene per map (`DoomFileFormat`), `DoomWad.ExtractMap` writes a single map as a stand-alone PWAD, and `DoomWadArchive` shows the maps of a WAD as archive entries (`DOOM2.WAD\maps\MAP01.wad`). Walls are built from the linedefs, floors and ceilings from the BSP subsectors, and wall textures are composed from the WAD's patches. A PWAD takes its textures from the IWAD found next to it. Game data is not part of the repository.

`MeshTopologyToolkit.Doom3` reads Doom 3 and Doom 3 BFG Edition maps and models. A map is opened from its proc file (`.proc`, or `.bproc` inside the BFG `maps/<map>.resources` container) or from its `.map` file; the world becomes one node per area (`_area0`, `_area1`, …), `func_static` and brush-model entities and placed `.lwo`/`.ase` models are positioned under an `entities` node, and `Doom3Map` exposes the entities, the areas, the portals between them and the BSP node tree (`FindArea` locates a point). Each area also gets its room volume: the convex cells of the node tree that belong to it (`Doom3Area.Cells`, `VolumeMin`/`VolumeMax`, `Contains`), since Doom 3 stores no room mesh, and portals carry their bounds (`Doom3Map.FindPortal` finds the portal a door closes). The physics is read from the map's collision file (`.bcm` in the BFG Edition, `.cm` in Doom 3) and from the `.bcmodel`/`.cm` files of placed models: `Doom3Map.CollisionModels`, `WorldCollision` and `GetCollisionModel(entity)` give polygons, brushes, contents flags (solid, player clip, monster clip, trigger, water, ...) and the axial BSP of each model, and `Doom3ReadOptions.IncludeCollisionGeometry` adds them to the scene colored by contents. No culling is built on top of the portal data. Materials (`.mtr`) and textures (`.bimage`, `.tga`, `.dds`) come from the game's `base` folder (`.pk4` archives or `.resources` containers), found around the map or through `Doom3ReadOptions.GameDirectories`. Single `.md5mesh` and BFG `.blwo`, `.base`, `.bmd5mesh` files open too (skinned meshes in bind pose, without animation), and so do `.lwo` and `.ase` files that lie in a Doom 3 game, with the materials of the game. The `.lwo`, `.ase` and `.dds` files are decoded by `MeshTopologyToolkit.Lwo`, `MeshTopologyToolkit.Ase` and `MeshTopologyToolkit.Dds`, which read such files outside a game as well. The original Doom 3 text formats are covered by synthetic tests only; the BFG formats were checked against the real game.

### Lightweight and modular
Built with clean, dependency-minimal C# design — ideal for integration into rendering engines, game tools, or CAD pipelines.

### Extensible architecture
Plug in custom attribute types, codecs, or topology converters without modifying the core.

## How to create a mesh from code

```csharp
// Create a new unified mesh object that will store vertex data and indices.
var mesh = new UnifiedIndexedMesh();

// Create a vertex attribute to hold 3D positions for the mesh’s vertices.
// DictionaryMeshVertexAttribute<Vector3> is a simple container that only stores unique vertex positions.
IMeshVertexAttribute<Vector3> positions = new DictionaryMeshVertexAttribute<Vector3>();

// Register the position attribute in the mesh using the predefined key for "Position".
mesh.AddAttribute(MeshAttributeKey.Position, positions);

// Access the mesh’s index list. This defines how vertices are connected into triangles.
var indices = mesh.Indices;

// Add three vertices to the position attribute, each representing a point in 3D space.
// The Add() method returns the index of the newly added vertex,
// which we then add to the mesh’s index buffer.
indices.Add(positions.Add(new Vector3(0, 0, 0)));
indices.Add(positions.Add(new Vector3(1, 0, 0)));
indices.Add(positions.Add(new Vector3(0, 1, 0)));

// Add a draw call defining how to interpret the indices above.
// Here, MeshTopology.TriangleList means every three indices form a triangle.
// The parameters (0, 3) mean: start at index 0, use 3 indices → one triangle.
mesh.DrawCalls.Add(new MeshDrawCall(MeshTopology.TriangleList, 0, 3));

// Create a new file container to hold scene assets (e.g. meshes, textures, materials).
var content = new FileContainer();

// Store the mesh we just built in the container.
content.Meshes.Add(mesh);

// Create a simple scene object named "My Scene".
var scene = new Scene() { Name = "My Scene" };

// Create a node in the scene. The node holds a transform and references the mesh.
// Here, TRSTransform applies a translation of +10 units along the X axis.
var node = new Node()
{
    Transform = new TRSTransform(new Vector3(10, 0, 0)),
    Mesh = new MeshReference(mesh)
};
// Add node the scene.
scene.AddChild(node);
// Add scene to the file content.
content.Scenes.Add(scene);

// Create an STL file format writer.
var fileFormat = new StlFileFormat();

// Attempt to export the content (which includes the mesh and scene) as an STL file.
// The STL format stores only the mesh geometry, not scene hierarchy or transforms.
// Because of that all meshes in scene going to be merged into a single triangle soup.
fileFormat.TryWrite(new FileSystemEntry("triangle.stl"), content);
```
