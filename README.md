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

`GameModelFileFormat` in the same library reads Half-Life `.mdl` models (version 10): the skeleton as a skin, the mesh of the selected body (`GameModelReadOptions.Body`) and skin family, masked and additive textures, `nameT.mdl` texture files, `nameNN.mdl` sequence files, and every sequence as an animation clip; `GameModel` also gives the sequence list (frame rate, looping, events, movement), attachments and body parts. It also reads Quake `.mdl` models (version 6): the first frame is the mesh and every other frame a morph target, consecutive frames with the same name (`stand1`, `stand2`, ...) form an animation clip that drives the target weights, and the skin is decoded with `gfx/palette.lmp` (optionally with an emissive texture for the fullbright colours, `GameModelReadOptions.ExtractFullbright`). It also reads Quake II `.md2` models the same way, with PCX skins (the skin the model names, or `GameModelReadOptions.SkinFile` for player models), and a run of frames is split into separate clips when the frame number does not count up (`death101`, `death201`). It reads Quake III `.md3` models too: every surface is a mesh with morph targets, tags become animated child nodes, `lower.md3` of a player is assembled with `upper.md3` and `head.md3`, `animation.cfg` gives the clips (`BOTH_`, `TORSO_`, `LEGS_`) and `GameModelReadOptions.SkinName` picks the `.skin` files (`.shader` scripts are not interpreted). It reads Source `.mdl` models (versions 44 to 49, with the `.vvd` and `.vtx` files next to it or in the game's VPK archives found through `gameinfo.txt`): a skinned mesh with up to three bone weights per vertex, the skeleton as a skin, body and skin family selection, materials from the `.vmt` files, attachments, and every sequence as a clip (compressed and raw bone data, sections, `.ani` files and the shared animations of included models; additive and frame-by-frame animations, flexes, IK and pose parameters are not read).

`MeshTopologyToolkit.Doom3` reads Doom 3 and Doom 3 BFG Edition maps and models. A map is opened from its proc file (`.proc`, or `.bproc` inside the BFG `maps/<map>.resources` container) or from its `.map` file; the world becomes one node per area (`_area0`, `_area1`, …), `func_static` and brush-model entities and placed `.lwo`/`.ase` models are positioned under an `entities` node, and `Doom3Map` exposes the entities, the areas, the portals between them and the BSP node tree (`FindArea` locates a point). Each area also gets its room volume: the convex cells of the node tree that belong to it (`Doom3Area.Cells`, `VolumeMin`/`VolumeMax`, `Contains`), since Doom 3 stores no room mesh, and portals carry their bounds (`Doom3Map.FindPortal` finds the portal a door closes). The physics is read from the map's collision file (`.bcm` in the BFG Edition, `.cm` in Doom 3) and from the `.bcmodel`/`.cm` files of placed models: `Doom3Map.CollisionModels`, `WorldCollision` and `GetCollisionModel(entity)` give polygons, brushes, contents flags (solid, player clip, monster clip, trigger, water, ...) and the axial BSP of each model, and `Doom3ReadOptions.IncludeCollisionGeometry` adds them to the scene colored by contents. No culling is built on top of the portal data. Materials (`.mtr`) and textures (`.bimage`, `.tga`, `.dds`) come from the game's `base` folder (`.pk4` archives or `.resources` containers), found around the map or through `Doom3ReadOptions.GameDirectories`. Single `.md5mesh` and BFG `.blwo`, `.base`, `.bmd5mesh` files open too (skinned meshes in bind pose, without animation), and so do `.lwo` and `.ase` files that lie in a Doom 3 game, with the materials of the game. The `.lwo`, `.ase` and `.dds` files are decoded by `MeshTopologyToolkit.Lwo`, `MeshTopologyToolkit.Ase` and `MeshTopologyToolkit.Dds`, which read such files outside a game as well. The original Doom 3 text formats are covered by synthetic tests only; the BFG formats were checked against the real game.

### COLLADA and OFF
`MeshTopologyToolkit.Collada` reads and writes COLLADA `.dae` files: geometry of every primitive kind (triangles, polylist, polygons, strips, fans, lines) with normals, texture coordinates and colours, materials with textures and transparency, full node transform stacks and node instances, skins, morph targets, and animations (transform channels, morph weights; Bezier curves are resampled). Tangents are not supported, polygon holes are dropped, and Hermite curves are treated as linear. `MeshTopologyToolkit.Off` reads Object File Format `.off` files (all ASCII variants — `OFF`, `COFF`, `NOFF`, `STOFF`, `4OFF`, `nOFF` — and binary) and writes ASCII OFF.

### Lightweight and modular
Built with clean, dependency-minimal C# design — ideal for integration into rendering engines, game tools, or CAD pipelines.

### Extensible architecture
Plug in custom attribute types, codecs, or topology converters without modifying the core.

## Viewer

`MeshTopologyToolkit.Viewer` is a cross-platform model viewer, published as a dotnet tool:

```
dotnet tool install -g MeshTopologyToolkit.Viewer
mtt-viewer --input path/to/model.glb
```

It opens every format the toolkit reads (glTF, FBX, OBJ, game models and maps, files inside archives such as `pak`, `pk3` and `vpk`).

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
