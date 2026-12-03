using System.Numerics;
using System.Text;
using MeshTopologyToolkit.Ase;

namespace MeshTopologyToolkit.Tests;

public class AseReaderTests
{
    /// <summary>
    /// Two objects: "base" at x = 10 (a quad of two faces with a multi/sub-object material) and its child "arm" at x = 10, y = 5 with a single material.
    /// Vertices are in world space as 3ds Max exports them.
    /// </summary>
    private const string Sample = @"*3DSMAX_ASCIIEXPORT	200
*COMMENT ""test""
*SCENE {
	*SCENE_FILENAME ""sample.max""
	*SCENE_FIRSTFRAME 0
	*SCENE_LASTFRAME 100
	*SCENE_FRAMESPEED 30
	*SCENE_TICKSPERFRAME 160
}
*MATERIAL_LIST {
	*MATERIAL_COUNT 2
	*MATERIAL 0 {
		*MATERIAL_NAME ""multi""
		*MATERIAL_CLASS ""Multi/Sub-Object""
		*NUMSUBMTLS 2
		*SUBMATERIAL 0 {
			*MATERIAL_NAME ""red""
			*MATERIAL_DIFFUSE 1.0 0.0 0.0
			*MAP_DIFFUSE {
				*MAP_NAME ""wall""
				*BITMAP ""C:\art\textures\wall.tga""
				*UVW_U_TILING 2.0
			}
		}
		*SUBMATERIAL 1 {
			*MATERIAL_NAME ""glass""
			*MATERIAL_DIFFUSE 0.0 0.0 1.0
			*MATERIAL_TRANSPARENCY 0.5
		}
	}
	*MATERIAL 1 {
		*MATERIAL_NAME ""plain""
		*MATERIAL_DIFFUSE 0.0 1.0 0.0
	}
}
*GEOMOBJECT {
	*NODE_NAME ""base""
	*NODE_TM {
		*NODE_NAME ""base""
		*TM_ROW0 1.0 0.0 0.0
		*TM_ROW1 0.0 1.0 0.0
		*TM_ROW2 0.0 0.0 1.0
		*TM_ROW3 10.0 0.0 0.0
	}
	*MESH {
		*MESH_NUMVERTEX 4
		*MESH_NUMFACES 2
		*MESH_VERTEX_LIST {
			*MESH_VERTEX 0 10.0 0.0 0.0
			*MESH_VERTEX 1 12.0 0.0 0.0
			*MESH_VERTEX 2 12.0 2.0 0.0
			*MESH_VERTEX 3 10.0 2.0 0.0
		}
		*MESH_FACE_LIST {
			*MESH_FACE    0:    A:    0 B:    1 C:    2 AB:    1 BC:    1 CA:    0	 *MESH_SMOOTHING 1 	*MESH_MTLID 0
			*MESH_FACE    1:    A:    0 B:    2 C:    3 AB:    0 BC:    1 CA:    1	 *MESH_SMOOTHING 2,3 	*MESH_MTLID 1
		}
		*MESH_NUMTVERTEX 4
		*MESH_TVERTLIST {
			*MESH_TVERT 0 0.0 0.0 0.0
			*MESH_TVERT 1 1.0 0.0 0.0
			*MESH_TVERT 2 1.0 1.0 0.0
			*MESH_TVERT 3 0.0 1.0 0.0
		}
		*MESH_NUMTVFACES 2
		*MESH_TFACELIST {
			*MESH_TFACE 0 0 1 2
			*MESH_TFACE 1 0 2 3
		}
		*MESH_NORMALS {
			*MESH_FACENORMAL 0 0.0 0.0 1.0
				*MESH_VERTEXNORMAL 0 0.0 0.0 1.0
				*MESH_VERTEXNORMAL 1 0.0 0.0 1.0
				*MESH_VERTEXNORMAL 2 0.0 0.0 1.0
			*MESH_FACENORMAL 1 0.0 0.0 1.0
				*MESH_VERTEXNORMAL 0 0.0 0.0 1.0
				*MESH_VERTEXNORMAL 2 0.0 0.0 1.0
				*MESH_VERTEXNORMAL 3 0.0 0.0 1.0
		}
	}
	*MATERIAL_REF 0
}
*GEOMOBJECT {
	*NODE_NAME ""arm""
	*NODE_PARENT ""base""
	*NODE_TM {
		*NODE_NAME ""arm""
		*TM_ROW0 1.0 0.0 0.0
		*TM_ROW1 0.0 1.0 0.0
		*TM_ROW2 0.0 0.0 1.0
		*TM_ROW3 10.0 5.0 0.0
	}
	*MESH {
		*MESH_NUMVERTEX 3
		*MESH_NUMFACES 1
		*MESH_VERTEX_LIST {
			*MESH_VERTEX 0 10.0 5.0 0.0
			*MESH_VERTEX 1 11.0 5.0 0.0
			*MESH_VERTEX 2 10.0 6.0 0.0
		}
		*MESH_FACE_LIST {
			*MESH_FACE    0:    A:    0 B:    1 C:    2 AB:    1 BC:    1 CA:    1	 *MESH_SMOOTHING 0 	*MESH_MTLID 0
		}
	}
	*MATERIAL_REF 1
}";

    [Fact]
    public void ReadsScenesMaterialsAndMeshes()
    {
        var scene = AseReader.Read(Sample);

        Assert.Equal("sample.max", scene.FileName);
        Assert.Equal(100, scene.LastFrame);
        Assert.Equal(2, scene.Materials.Count);

        var multi = scene.Materials[0];
        Assert.Equal("Multi/Sub-Object", multi.Class);
        Assert.Equal(2, multi.SubMaterials.Count);
        Assert.Equal("red", multi.SubMaterials[0].Name);
        Assert.Equal(new Vector3(1, 0, 0), multi.SubMaterials[0].Diffuse);
        Assert.Equal(@"C:\art\textures\wall.tga", multi.SubMaterials[0].DiffuseBitmap);
        Assert.Equal(2f, multi.SubMaterials[0].UTiling);
        Assert.Equal(0.5f, multi.SubMaterials[1].Transparency);
        Assert.Null(multi.SubMaterials[1].DiffuseBitmap);
        Assert.Equal("plain", scene.Materials[1].Name);

        Assert.Equal(2, scene.GeomObjects.Count);
        var baseObject = scene.GeomObjects[0];
        Assert.Equal("base", baseObject.NodeName);
        Assert.Null(baseObject.ParentName);
        Assert.Equal(0, baseObject.MaterialRef);
        Assert.Equal(new Vector3(10, 0, 0), baseObject.Transform.Translation);

        var mesh = baseObject.Mesh;
        Assert.Equal(4, mesh.Vertices.Count);
        Assert.Equal(new Vector3(12, 2, 0), mesh.Vertices[2]);
        Assert.Equal(2, mesh.Faces.Count);
        Assert.Equal(0, mesh.Faces[0].MaterialId);
        Assert.Equal(1, mesh.Faces[1].MaterialId);
        Assert.Equal(1, mesh.Faces[0].Smoothing);
        Assert.Equal(2, mesh.Faces[1].Smoothing); // "2,3": the first group is kept
        Assert.Equal((0, 2, 3), (mesh.Faces[1].A, mesh.Faces[1].B, mesh.Faces[1].C));
        Assert.Equal(4, mesh.TVertices.Count);
        Assert.Equal((0, 2, 3), (mesh.TFaces[1].A, mesh.TFaces[1].B, mesh.TFaces[1].C));
        Assert.Equal(2, mesh.FaceNormals.Count);
        Assert.Equal(6, mesh.VertexNormals.Count);

        var arm = scene.GeomObjects[1];
        Assert.Equal("base", arm.ParentName);
        Assert.Equal(1, arm.MaterialRef);
        Assert.Empty(arm.Mesh.TFaces);
    }

    [Fact]
    public void RejectsFilesThatAreNotAse()
    {
        Assert.False(AseReader.HasMagic(Encoding.ASCII.GetBytes("solid cube\nendsolid")));
        Assert.Throws<InvalidDataException>(() => AseReader.Read(Encoding.ASCII.GetBytes("solid cube\nendsolid")));
        Assert.False(new AseFileFormat().TryRead(new InMemoryFileSystemEntry("cube.ase", Encoding.ASCII.GetBytes("solid cube")), out _));
    }

    [Fact]
    public void DropsObjectsWhoseFacesPointOutsideTheirVertices()
    {
        const string text = @"*3DSMAX_ASCIIEXPORT 200
*GEOMOBJECT {
	*NODE_NAME ""bad""
	*MESH {
		*MESH_VERTEX_LIST {
			*MESH_VERTEX 0 0 0 0
		}
		*MESH_FACE_LIST {
			*MESH_FACE 0: A: 0 B: 1 C: 2 AB: 1 BC: 1 CA: 1 *MESH_SMOOTHING 0 *MESH_MTLID 0
		}
	}
}";
        Assert.Empty(AseReader.Read(text).GeomObjects);
    }

    [Fact]
    public void BuildsNodesRelativeToTheirParentsWithLocalGeometry()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["sample.ase"] = Encoding.GetEncoding(28591).GetBytes(Sample),
            ["wall.tga"] = new byte[] { 0 },
        };
        Assert.True(new AseFileFormat().TryRead(new InMemoryFileSystemEntry("sample.ase", files), out var content));

        var format = new AseFileFormat();
        Assert.Equal(format.FormatToGltfTransform, content.FileToGltfTransform);

        var scene = Assert.Single(content.Scenes);
        var baseNode = Assert.Single(scene.Children);
        Assert.Equal("base", baseNode.Name);
        var armNode = Assert.Single(baseNode.Children);
        Assert.Equal("arm", armNode.Name);

        // The node sits where the file puts it; its vertices are relative to it.
        Assert.Equal(new Vector3(10, 0, 0), baseNode.Transform.TransformPosition(Vector3.Zero));
        Assert.Equal(new Vector3(0, 5, 0), armNode.Transform.TransformPosition(Vector3.Zero));
        Assert.Equal(new Vector3(10, 5, 0), armNode.GetWorldSpaceTransform().TransformPosition(Vector3.Zero));

        var mesh = baseNode.Mesh!.Mesh;
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var indices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        // The vertex (10, 0, 0) of the file is the origin of the node "base", and (12, 2, 0) is (2, 2, 0) from it.
        var used = mesh.DrawCalls.SelectMany(d => d.GetFaces()).SelectMany(f => new[] { f.A, f.B, f.C }).Select(i => positions[indices[i]]).Distinct().ToList();
        Assert.Contains(Vector3.Zero, used);
        Assert.Contains(new Vector3(2, 2, 0), used);
        Assert.Equal(4, used.Count);

        // One draw call per sub-material, each with its own material.
        Assert.Equal(2, mesh.DrawCalls.Count);
        Assert.Equal(new[] { 0, 1 }, mesh.DrawCalls.Select(d => d.MaterialIndex).OrderBy(i => i));
        var materials = baseNode.Mesh.Materials;
        Assert.Equal(new[] { "red", "glass" }, materials.Select(m => m.Name));
        Assert.Equal(new Vector4(1, 0, 0, 1), materials[0].Vector4Params[MaterialParam.BaseColor]);
        Assert.Equal(AlphaMode.Blend, materials[1].AlphaMode);
        Assert.Equal(0.5f, materials[1].Vector4Params[MaterialParam.BaseColor].W);
        // The bitmap is looked up next to the file by its name; the second material has none.
        Assert.Equal("wall.tga", materials[0].TextureParams[MaterialParam.BaseColor].FileSystemEntry!.Name);
        Assert.Empty(materials[1].TextureParams);

        Assert.True(mesh.HasAttribute(MeshAttributeKey.Normal));
        Assert.True(mesh.HasAttribute(MeshAttributeKey.TexCoord));
        Assert.Equal("plain", armNode.Mesh!.Materials.Single().Name);
        Assert.False(armNode.Mesh.Mesh.HasAttribute(MeshAttributeKey.TexCoord));
    }

    [Fact]
    public void WritesWhatItReadsBack()
    {
        var mesh = new UnifiedIndexedMesh("quad");
        var positions = new ListMeshVertexAttribute<Vector3> { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0) };
        var normals = new ListMeshVertexAttribute<Vector3> { Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ };
        var uvs = new ListMeshVertexAttribute<Vector2> { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        foreach (var i in new[] { 0, 1, 2, 0, 2, 3 }) mesh.Indices.Add(i);
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleList, 0, 3));
        mesh.DrawCalls.Add(new MeshDrawCall(1, MeshTopology.TriangleList, 3, 3));

        var content = new FileContainer();
        content.Meshes.Add(mesh);
        var scene = new Scene("scene");
        var parent = new Node("parent") { Transform = new TRSTransform(new Vector3(0, 0, 4)) };
        var child = new Node("child")
        {
            Transform = new TRSTransform(new Vector3(10, 0, 0)),
            Mesh = new MeshReference(mesh, new Material("a", new Vector4(1, 0, 0, 1)), new Material("b", new Vector4(0, 1, 0, 0.5f))),
        };
        parent.AddChild(child);
        scene.AddChild(parent);
        content.Scenes.Add(scene);

        var entry = new InMemoryFileSystemEntry("out.ase", new Dictionary<string, byte[]>());
        Assert.True(new AseFileFormat().TryWrite(entry, content));

        var text = Encoding.UTF8.GetString(ReadAll(entry));
        Assert.Contains("*3DSMAX_ASCIIEXPORT", text);
        // Only the child has a mesh; its parent has none and is not written, so no parent is named.
        Assert.DoesNotContain("*NODE_PARENT", text);

        var ase = AseReader.Read(text);
        var geom = Assert.Single(ase.GeomObjects);
        Assert.Equal("child", geom.NodeName);
        // World placement: parent (0, 0, 4) then child (10, 0, 0).
        Assert.Equal(new Vector3(10, 0, 4), geom.Transform.Translation);
        Assert.Equal(new Vector3(10, 0, 4), geom.Mesh.Vertices[0]);
        Assert.Equal(2, geom.Mesh.Faces.Count);
        Assert.Equal(new[] { 0, 1 }, geom.Mesh.Faces.Select(f => f.MaterialId));
        Assert.Equal(4, geom.Mesh.TVertices.Count);
        Assert.Equal(6, geom.Mesh.VertexNormals.Count);
        Assert.Equal(Vector3.UnitZ, geom.Mesh.VertexNormals[0]);

        // The multi material has both materials as sub-materials; the colors and the transparency survive.
        var multi = ase.Materials[geom.MaterialRef];
        Assert.Equal("Multi/Sub-Object", multi.Class);
        Assert.Equal(new[] { "a", "b" }, multi.SubMaterials.Select(m => m.Name));
        Assert.Equal(new Vector3(1, 0, 0), multi.SubMaterials[0].Diffuse);
        Assert.Equal(0.5f, multi.SubMaterials[1].Transparency);

        // And it reads into a container again, with the quad where it was.
        Assert.True(new AseFileFormat().TryRead(new InMemoryFileSystemEntry("out.ase", ReadAll(entry)), out var again));
        var node = Assert.Single(Assert.Single(again.Scenes).Children);
        var again0 = node.Mesh!.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        Assert.Equal(new Vector3(10, 0, 4), node.Transform.TransformPosition(again0[0]));
        Assert.Equal(2, node.Mesh.Mesh.DrawCalls.Count);
    }

    [Fact]
    public void WrittenNumbersDoNotDependOnTheCulture()
    {
        var scene = new AseScene();
        var geom = new AseGeomObject("n");
        geom.Mesh.Vertices.Add(new Vector3(1.5f, 0, 0));
        geom.Mesh.Vertices.Add(new Vector3(0, 1, 0));
        geom.Mesh.Vertices.Add(new Vector3(0, 0, 1));
        geom.Mesh.Faces.Add(new AseFace(0, 1, 2));
        scene.GeomObjects.Add(geom);

        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            var writer = new StringWriter();
            AseWriter.Write(writer, scene);
            Assert.Contains("*MESH_VERTEX 0 1.5 0 0", writer.ToString());
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    private static byte[] ReadAll(IFileSystemEntry entry)
    {
        using var stream = entry.OpenRead()!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
