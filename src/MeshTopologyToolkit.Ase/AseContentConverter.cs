using System.Numerics;

namespace MeshTopologyToolkit.Ase;

/// <summary>Converts between an <see cref="AseScene"/> and the toolkit's <see cref="FileContainer"/>.</summary>
internal static class AseContentConverter
{
    // ---- AseScene -> FileContainer ----

    public static FileContainer ToContainer(AseScene ase, IFileSystemEntry entry, SpaceTransform transform)
    {
        var content = new FileContainer { FileToGltfTransform = transform };

        // One material per ASE material, and one per sub-material of a multi/sub-object material.
        var sets = new List<List<Material>>();
        foreach (var aseMaterial in ase.Materials)
        {
            var set = new List<Material>();
            if (aseMaterial.SubMaterials.Count > 0)
            {
                foreach (var sub in aseMaterial.SubMaterials)
                    set.Add(ConvertMaterial(sub, entry));
            }
            else
            {
                set.Add(ConvertMaterial(aseMaterial, entry));
            }
            foreach (var material in set) content.Materials.Add(material);
            sets.Add(set);
        }
        Material? fallback = null;

        var scene = new Scene { Name = System.IO.Path.GetFileNameWithoutExtension(entry.Name) };
        content.Scenes.Add(scene);

        // World transforms by node name, to express every node relative to its parent.
        var worlds = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
        foreach (var geom in ase.GeomObjects) worlds[geom.NodeName] = geom.Transform;

        var nodes = new List<(AseGeomObject geom, Node node)>();
        var byName = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var geom in ase.GeomObjects)
        {
            var node = new Node(geom.NodeName);
            nodes.Add((geom, node));
            byName[geom.NodeName] = node;

            // The mesh holds world positions; bring them into the space of the node.
            var hasInverse = Matrix4x4.Invert(geom.Transform, out var inverse);
            if (!hasInverse) inverse = Matrix4x4.Identity;

            List<Material> materials;
            if (geom.MaterialRef >= 0 && geom.MaterialRef < sets.Count)
            {
                materials = sets[geom.MaterialRef];
            }
            else
            {
                if (fallback == null)
                {
                    fallback = new Material("default");
                    content.Materials.Add(fallback);
                }
                materials = new List<Material> { fallback };
            }

            var mesh = BuildMesh(geom, inverse, materials.Count);
            if (mesh != null)
            {
                content.Meshes.Add(mesh);
                node.Mesh = new MeshReference(mesh, materials);
            }
        }

        foreach (var (geom, node) in nodes)
        {
            Node? parent = null;
            if (geom.ParentName != null && byName.TryGetValue(geom.ParentName, out var p) && p != node && !IsAncestor(node, p, ase, byName))
                parent = p;

            var local = geom.Transform;
            if (Matrix4x4.Invert(geom.Transform, out _))
            {
                if (parent != null && worlds.TryGetValue(geom.ParentName!, out var parentWorld) && Matrix4x4.Invert(parentWorld, out var parentInverse))
                    local = geom.Transform * parentInverse;
            }
            else
            {
                local = Matrix4x4.Identity;
            }
            node.Transform = local.IsIdentity ? TRSTransform.Identity : new MatrixTransform(local);
            (parent ?? scene).AddChild(node);
        }
        return content;
    }

    /// <summary>True when <paramref name="candidate"/> is a descendant of <paramref name="node"/> (so making it the parent would form a cycle).</summary>
    private static bool IsAncestor(Node node, Node candidate, AseScene ase, Dictionary<string, Node> byName)
    {
        var parents = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var geom in ase.GeomObjects) parents[geom.NodeName] = geom.ParentName;
        var current = candidate.Name;
        for (int guard = 0; current != null && guard <= parents.Count; ++guard)
        {
            if (byName.TryGetValue(current, out var n) && n == node) return true;
            current = parents.TryGetValue(current, out var next) ? next : null;
        }
        return false;
    }

    private static Material ConvertMaterial(AseMaterial source, IFileSystemEntry entry)
    {
        var alpha = Math.Clamp(1f - source.Transparency, 0f, 1f);
        var material = new Material(source.Name, new Vector4(source.Diffuse, alpha));
        if (alpha < 0.999f) material.AlphaMode = AlphaMode.Blend;
        if (source.DiffuseBitmap != null)
        {
            // The path is the one of the artist's machine; the image is looked up next to the file by its name.
            var name = source.DiffuseBitmap.Replace('\\', '/');
            name = name.Substring(name.LastIndexOf('/') + 1);
            if (name.Length > 0)
            {
                var neighbour = entry.GetNeigbourEntry(name);
                if (neighbour.Exists) material.SetTexture(MaterialParam.BaseColor, new Texture(neighbour));
            }
        }
        return material;
    }

    private static UnifiedIndexedMesh? BuildMesh(AseGeomObject geom, Matrix4x4 inverse, int materialCount)
    {
        var source = geom.Mesh;
        if (source.Faces.Count == 0) return null;

        var hasUv = source.TFaces.Count == source.Faces.Count;
        var hasColor = source.CFaces.Count == source.Faces.Count;
        var hasNormals = source.VertexNormals.Count == source.Faces.Count * 3;
        // A world normal becomes a node normal by the transpose of the node's world matrix.
        var normalMatrix = Matrix4x4.Invert(inverse, out var world) ? Matrix4x4.Transpose(world) : Matrix4x4.Identity;

        var mesh = new UnifiedIndexedMesh(geom.NodeName);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var colors = new ListMeshVertexAttribute<Vector4>();
        var lookup = new Dictionary<(int v, int t, int c, Vector3 n), int>();

        // Faces are grouped by sub-material so every group is one draw call.
        var order = Enumerable.Range(0, source.Faces.Count)
            .OrderBy(i => LocalMaterial(source.Faces[i].MaterialId, materialCount))
            .ToList();
        var groupStart = 0;
        var currentGroup = -1;
        foreach (var f in order)
        {
            var face = source.Faces[f];
            var group = LocalMaterial(face.MaterialId, materialCount);
            if (group != currentGroup)
            {
                if (currentGroup >= 0)
                    mesh.DrawCalls.Add(new MeshDrawCall(currentGroup, MeshTopology.TriangleList, groupStart, mesh.Indices.Count - groupStart));
                currentGroup = group;
                groupStart = mesh.Indices.Count;
            }

            for (int corner = 0; corner < 3; ++corner)
            {
                var vertex = corner == 0 ? face.A : corner == 1 ? face.B : face.C;
                var t = hasUv ? (corner == 0 ? source.TFaces[f].A : corner == 1 ? source.TFaces[f].B : source.TFaces[f].C) : -1;
                var c = hasColor ? (corner == 0 ? source.CFaces[f].A : corner == 1 ? source.CFaces[f].B : source.CFaces[f].C) : -1;
                var normal = Vector3.Zero;
                if (hasNormals)
                {
                    normal = Vector3.TransformNormal(source.VertexNormals[f * 3 + corner], normalMatrix);
                    var l = normal.Length();
                    normal = l > 1e-9f ? normal / l : Vector3.UnitZ;
                }

                var key = (vertex, t, c, normal);
                if (!lookup.TryGetValue(key, out var index))
                {
                    index = positions.Count;
                    lookup[key] = index;
                    positions.Add(Vector3.Transform(source.Vertices[vertex], inverse));
                    if (hasNormals) normals.Add(normal);
                    if (hasUv)
                    {
                        var uv = source.TVertices[t];
                        uvs.Add(new Vector2(uv.X, uv.Y));
                    }
                    if (hasColor)
                    {
                        var col = source.CVertices[c];
                        colors.Add(new Vector4(col, 1f));
                    }
                }
                mesh.Indices.Add(index);
            }
        }
        mesh.DrawCalls.Add(new MeshDrawCall(currentGroup, MeshTopology.TriangleList, groupStart, mesh.Indices.Count - groupStart));

        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        if (hasNormals) mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        if (hasUv) mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        if (hasColor) mesh.AddAttribute(MeshAttributeKey.Color, colors);
        return mesh;
    }

    private static int LocalMaterial(int materialId, int count) => count <= 1 ? 0 : ((materialId % count) + count) % count;

    // ---- FileContainer -> AseScene ----

    public static AseScene FromContainer(FileContainer content, string fileName)
    {
        var ase = new AseScene { FileName = fileName };
        var materialIndices = new Dictionary<Material, int>();
        var multiIndices = new Dictionary<string, int>();
        var written = new Dictionary<Node, string>();

        foreach (var scene in content.Scenes)
        {
            foreach (var node in scene.VisitAllChildren())
            {
                var mesh = node.Mesh?.Mesh;
                if (mesh == null || !mesh.HasAttribute(MeshAttributeKey.Position)) continue;

                var geom = new AseGeomObject(node.Name ?? $"node{ase.GeomObjects.Count}");
                var world = node.GetWorldSpaceTransform().ToMatrix();
                geom.Transform = world;
                // The nearest ancestor that is written as an object of its own.
                var parent = node.Parent;
                while (parent != null && !written.ContainsKey(parent)) parent = parent.Parent;
                geom.ParentName = parent == null ? null : written[parent];

                var materials = node.Mesh!.Materials;
                if (materials.Count == 1)
                {
                    geom.MaterialRef = MaterialIndex(ase, materialIndices, materials[0]);
                }
                else if (materials.Count > 1)
                {
                    var ids = materials.Select(m => MaterialIndex(ase, materialIndices, m)).ToList();
                    var key = string.Join(",", ids);
                    if (!multiIndices.TryGetValue(key, out var multi))
                    {
                        var multiMaterial = new AseMaterial { Name = geom.NodeName + "_materials", Class = "Multi/Sub-Object" };
                        foreach (var id in ids) multiMaterial.SubMaterials.Add(ase.Materials[id]);
                        ase.Materials.Add(multiMaterial);
                        multi = ase.Materials.Count - 1;
                        multiIndices[key] = multi;
                    }
                    geom.MaterialRef = multi;
                }

                FillMesh(geom.Mesh, mesh, world, materials.Count > 1);
                ase.GeomObjects.Add(geom);
                written[node] = geom.NodeName;
            }
        }
        return ase;
    }

    private static int MaterialIndex(AseScene ase, Dictionary<Material, int> indices, Material material)
    {
        if (indices.TryGetValue(material, out var index)) return index;

        var source = new AseMaterial { Name = material.Name ?? $"material{ase.Materials.Count}" };
        if (material.Vector4Params.TryGetValue(MaterialParam.BaseColor, out var color))
        {
            source.Diffuse = new Vector3(color.X, color.Y, color.Z);
            source.Ambient = source.Diffuse;
            source.Transparency = Math.Clamp(1f - color.W, 0f, 1f);
        }
        if (material.TextureParams.TryGetValue(MaterialParam.BaseColor, out var texture) && texture.FileSystemEntry != null)
            source.DiffuseBitmap = texture.FileSystemEntry.Name;

        ase.Materials.Add(source);
        index = ase.Materials.Count - 1;
        indices[material] = index;
        return index;
    }

    private static void FillMesh(AseMesh target, IMesh mesh, Matrix4x4 world, bool multiMaterial)
    {
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        foreach (var p in positions) target.Vertices.Add(Vector3.Transform(p, world));

        if (!Matrix4x4.Invert(world, out var inverse)) inverse = Matrix4x4.Identity;
        var normalMatrix = Matrix4x4.Transpose(inverse);
        var hasNormals = mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals);
        var normalIndices = hasNormals ? mesh.GetAttributeIndices(MeshAttributeKey.Normal) : null;
        var hasUv = mesh.TryGetAttribute<Vector3>(MeshAttributeKey.TexCoord, out var uvs);
        var uvIndices = hasUv ? mesh.GetAttributeIndices(MeshAttributeKey.TexCoord) : null;
        var hasColors = mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Color, out var colors);
        var colorIndices = hasColors ? mesh.GetAttributeIndices(MeshAttributeKey.Color) : null;

        if (hasUv) for (int i = 0; i < uvs!.Count; i++) target.TVertices.Add(uvs[i]);
        if (hasColors) for (int i = 0; i < colors!.Count; i++) target.CVertices.Add(colors[i]);

        foreach (var drawCall in mesh.DrawCalls)
        {
            if (drawCall.Type != MeshTopology.TriangleList && drawCall.Type != MeshTopology.TriangleStrip && drawCall.Type != MeshTopology.TriangleFan) continue;
            foreach (var face in drawCall.GetFaces())
            {
                target.Faces.Add(new AseFace(positionIndices[face.A], positionIndices[face.B], positionIndices[face.C], 0, multiMaterial ? drawCall.MaterialIndex : 0));
                if (hasUv) target.TFaces.Add(new AseTriangle(uvIndices![face.A], uvIndices[face.B], uvIndices[face.C]));
                if (hasColors) target.CFaces.Add(new AseTriangle(colorIndices![face.A], colorIndices[face.B], colorIndices[face.C]));
                if (hasNormals)
                {
                    var a = WorldNormal(normals![normalIndices![face.A]], normalMatrix);
                    var b = WorldNormal(normals[normalIndices[face.B]], normalMatrix);
                    var c = WorldNormal(normals[normalIndices[face.C]], normalMatrix);
                    var sum = a + b + c;
                    target.FaceNormals.Add(sum.LengthSquared() > 1e-12f ? Vector3.Normalize(sum) : a);
                    target.VertexNormals.Add(a);
                    target.VertexNormals.Add(b);
                    target.VertexNormals.Add(c);
                }
            }
        }
    }

    private static Vector3 WorldNormal(Vector3 normal, Matrix4x4 normalMatrix)
    {
        var n = Vector3.TransformNormal(normal, normalMatrix);
        var l = n.Length();
        return l > 1e-9f ? n / l : normal;
    }
}
