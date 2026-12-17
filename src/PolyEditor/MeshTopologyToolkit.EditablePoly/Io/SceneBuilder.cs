using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Converts between the editor's document and the toolkit's <see cref="FileContainer"/>, always in canonical (glTF) space.</summary>
public static class SceneBuilder
{
    /// <summary>One node per object, each with its mesh and the document's materials. <paramref name="onlyIds"/> limits it to some objects.</summary>
    public static FileContainer ToContainer(PolyDocument document, IReadOnlyCollection<int>? onlyIds = null, bool includeHidden = true, Texture? baseTexture = null, Texture? trimPlaceholder = null, IReadOnlyDictionary<int, Vector3[]>? deformed = null)
    {
        var container = new FileContainer();
        var materials = new List<Material>();
        foreach (var m in document.Materials)
        {
            var material = new Material(m.Name, m.Color);
            if (baseTexture != null)
                material.SetTexture(MaterialParam.BaseColor, baseTexture);
            else if (m.Texture != null && File.Exists(m.Texture))
                material.SetTexture(MaterialParam.BaseColor, new Texture(new FileSystemEntry(m.Texture)));
            else if (m.Texture == null && trimPlaceholder != null && m.Name == PolyDocument.TrimMaterialName)
                material.SetTexture(MaterialParam.BaseColor, trimPlaceholder);
            materials.Add(material);
            container.Add(material);
        }

        var scene = new Scene("Scene");
        foreach (var o in document.Objects)
        {
            if (onlyIds != null && !onlyIds.Contains(o.Id))
                continue;
            // A posed object shows its deformed vertices (display only: the document keeps the bind pose).
            var shown = deformed != null && deformed.TryGetValue(o.Id, out var posedPositions) && posedPositions.Length == o.Mesh.Positions.Count ? new PolyMesh(posedPositions, o.Mesh.Faces) : o.Mesh;
            var source = includeHidden || !shown.Faces.Any(f => f.Hidden) ? shown : MeshEdit.Compact(shown.Positions, shown.Faces.Where(f => !f.Hidden).ToList()).Mesh;
            if (source.Faces.Count == 0)
                continue;
            var mesh = PolyMeshConverter.ToMesh(source, o.Name);
            container.Add(mesh);
            var node = new Node(o.Name)
            {
                Transform = new TRSTransform(o.Position, o.Rotation, o.Scale),
                Mesh = new MeshReference(mesh, DrawMaterials(mesh, materials)),
            };
            scene.AddChild(node);
        }
        container.Add(scene);
        return container;
    }

    /// <summary>The container for an export: scope, hidden polygons, scale, merging and V flip as the options say.</summary>
    public static FileContainer ToExportContainer(PolyDocument document, ExportOptions options)
    {
        List<(string Name, PolyMesh Mesh, TRSTransform Transform)> items;
        var container = new FileContainer();
        var materials = new List<Material>();
        foreach (var m in document.Materials)
        {
            var material = new Material(m.Name, m.Color);
            if (m.Texture != null && File.Exists(m.Texture))
                material.SetTexture(MaterialParam.BaseColor, new Texture(new FileSystemEntry(m.Texture)));
            materials.Add(material);
            container.Add(material);
        }
        var scene = new Scene("Scene");
        var skinned = SkinnedObjects(document, options);
        items = ExportItems(document, options, skinned.Select(o => o.Id).ToHashSet());
        foreach (var (name, poly, transform) in items)
        {
            IMesh mesh = PolyMeshConverter.ToMesh(poly, name);
            if (options.Tangents)
                mesh = new Operators.EnsureTangentsOperator().Transform(mesh);
            container.Add(mesh);
            scene.AddChild(new Node(name) { Transform = transform, Mesh = new MeshReference(mesh, DrawMaterials(mesh, materials)) });
        }
        if (skinned.Count > 0 && document.Rig is { } rig)
            AddSkinned(container, scene, document, rig, skinned, options, materials);
        container.Add(scene);
        return container;
    }

    /// <summary>The objects that are exported with skin weights: they have a rig and a skin that still matches their topology, and objects are not merged.</summary>
    public static List<SceneObject> SkinnedObjects(PolyDocument document, ExportOptions options)
    {
        var result = new List<SceneObject>();
        if (!options.IncludeRig || options.MergeObjects || document.Rig == null)
            return result;
        var objects = options.SelectedOnly ? document.SelectedObjects.ToList() : document.Objects.ToList();
        foreach (var o in objects)
            if (o.Mesh.Faces.Count > 0 && document.ValidSkin(o.Id) != null)
                result.Add(o);
        return result;
    }

    /// <summary>Notes about the rig for the export (stale skins that are written without weights, a rig that cannot be combined with merging).</summary>
    public static List<string> RigExportWarnings(PolyDocument document, ExportOptions options)
    {
        var warnings = new List<string>();
        if (!options.IncludeRig || document.Rig == null)
            return warnings;
        if (options.MergeObjects)
            warnings.Add("The rig is not exported when objects are merged.");
        var objects = options.SelectedOnly ? document.SelectedObjects.ToList() : document.Objects.ToList();
        foreach (var o in objects)
            if (document.Skins.TryGetValue(o.Id, out var skin) && skin.IsStale(o.Mesh))
                warnings.Add($"The skin of \"{o.Name}\" is stale (its topology changed) and was exported without weights.");
        return warnings;
    }

    private static void AddSkinned(FileContainer container, Scene scene, PolyDocument document, Rig rig, List<SceneObject> skinnedObjects, ExportOptions options, List<Material> materials)
    {
        float scale = options.Scale > 0 ? options.Scale : 1f;
        var (roots, byId) = RigOps.ToNodes(rig, scale);
        foreach (var r in roots)
            scene.AddChild(r);
        var joints = rig.Bones.Select(b => byId[b.Id]).ToList();
        var inverseBind = new List<System.Numerics.Matrix4x4>();
        foreach (var j in joints)
        {
            System.Numerics.Matrix4x4.Invert(j.GetWorldSpaceTransform().ToMatrix(), out var inverse);
            inverseBind.Add(inverse);
        }
        foreach (var o in skinnedObjects)
        {
            var skin = document.ValidSkin(o.Id)!;
            var mesh = o.Mesh;
            if (options.FlipV)
                mesh = new PolyMesh(mesh.Positions, mesh.Faces.Select(f => f.WithUv(f.Uv.Select(u => new System.Numerics.Vector2(u.X, 1f - u.Y)).ToList())).ToList());
            var world = o.LocalToWorld * System.Numerics.Matrix4x4.CreateScale(scale);
            bool flip = world.GetDeterminant() < 0;
            var baked = MeshMerge.Attach(PolyMesh.Empty, mesh, world);
            if (flip)
                baked = new PolyMesh(baked.Positions, baked.Faces.Select(f => f.Flipped()).ToList());
            var unified = PolyMeshConverter.ToMesh(baked, o.Name, out var sources);
            var jointAttr = new ListMeshVertexAttribute<System.Numerics.Vector4>(sources.Length);
            var weightAttr = new ListMeshVertexAttribute<System.Numerics.Vector4>(sources.Length);
            foreach (var v in sources)
            {
                var index = new float[4];
                var weight = new float[4];
                for (int k = 0; k < 4; ++k)
                {
                    int bone = rig.IndexOf(skin.Joints[v * 4 + k]);
                    weight[k] = bone >= 0 ? skin.Weights[v * 4 + k] : 0f;
                    index[k] = Math.Max(bone, 0);
                }
                jointAttr.Add(new System.Numerics.Vector4(index[0], index[1], index[2], index[3]));
                weightAttr.Add(new System.Numerics.Vector4(weight[0], weight[1], weight[2], weight[3]));
            }
            unified.SetAttribute(MeshAttributeKey.Joints, jointAttr);
            unified.SetAttribute(MeshAttributeKey.Weights, weightAttr);
            container.Add(unified);
            var reference = new MeshReference(unified, DrawMaterials(unified, materials));
            var exportSkin = new Skin(o.Name + " Skin") { Skeleton = roots.Count == 1 ? roots[0] : null };
            for (int i = 0; i < joints.Count; ++i)
            {
                exportSkin.Joints.Add(joints[i]);
                exportSkin.InverseBindMatrices.Add(inverseBind[i]);
            }
            reference.Skin = exportSkin;
            scene.AddChild(new Node(o.Name) { Mesh = reference });
        }
    }

    /// <summary>The objects an export writes, as (name, mesh, transform), after the options were applied.</summary>
    public static List<(string Name, PolyMesh Mesh, TRSTransform Transform)> ExportItems(PolyDocument document, ExportOptions options, IReadOnlySet<int>? skipIds = null)
    {
        var objects = (options.SelectedOnly ? document.SelectedObjects.ToList() : document.Objects.ToList()).Where(o => skipIds == null || !skipIds.Contains(o.Id)).ToList();
        float scale = options.Scale > 0 ? options.Scale : 1f;
        PolyMesh Prepare(PolyMesh mesh)
        {
            var source = options.IncludeHidden || !mesh.Faces.Any(f => f.Hidden) ? mesh : MeshEdit.Compact(mesh.Positions, mesh.Faces.Where(f => !f.Hidden).ToList()).Mesh;
            if (options.FlipV)
                source = new PolyMesh(source.Positions, source.Faces.Select(f => f.WithUv(f.Uv.Select(u => new System.Numerics.Vector2(u.X, 1f - u.Y)).ToList())).ToList());
            return source;
        }
        var items = new List<(string, PolyMesh, TRSTransform)>();
        if (options.MergeObjects)
        {
            var merged = PolyMesh.Empty;
            foreach (var o in objects)
            {
                var mesh = Prepare(o.Mesh);
                var world = o.LocalToWorld * System.Numerics.Matrix4x4.CreateScale(scale);
                var part = MeshMerge.Attach(PolyMesh.Empty, mesh, world);
                if (world.GetDeterminant() < 0)
                    part = new PolyMesh(part.Positions, part.Faces.Select(f => f.Flipped()).ToList());
                merged = MeshMerge.Attach(merged, part, System.Numerics.Matrix4x4.Identity);
            }
            if (merged.Faces.Count > 0)
                items.Add(("Merged", merged, new TRSTransform(System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, System.Numerics.Vector3.One)));
            return items;
        }
        foreach (var o in objects)
        {
            var mesh = Prepare(o.Mesh);
            if (mesh.Faces.Count == 0)
                continue;
            if (options.PivotAtOrigin)
            {
                var world = o.LocalToWorld * System.Numerics.Matrix4x4.CreateScale(scale);
                var baked = MeshMerge.Attach(PolyMesh.Empty, mesh, world);
                if (world.GetDeterminant() < 0)
                    baked = new PolyMesh(baked.Positions, baked.Faces.Select(f => f.Flipped()).ToList());
                items.Add((o.Name, baked, new TRSTransform(System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, System.Numerics.Vector3.One)));
                continue;
            }
            var scaled = MeshMerge.Attach(PolyMesh.Empty, mesh, System.Numerics.Matrix4x4.CreateScale(scale));
            items.Add((o.Name, scaled, new TRSTransform(o.Position * scale, o.Rotation, o.Scale)));
        }
        return items;
    }

    /// <summary>The material list of a mesh reference: one entry per material index its draw calls use.</summary>
    private static IEnumerable<Material> DrawMaterials(IMesh mesh, List<Material> materials)
    {
        int count = 0;
        foreach (var d in mesh.DrawCalls)
            count = Math.Max(count, d.MaterialIndex + 1);
        for (int i = 0; i < count; ++i)
            yield return materials[Math.Min(i, materials.Count - 1)];
    }

    /// <summary>The meshes of the container first scene (already in glTF space, as <see cref="ModelFiles.TryRead"/> returns it) (or of all its meshes when it has no scene) as editable objects.</summary>
    public static ImportedScene FromContainer(FileContainer container, bool mergePolygons = false)
    {
        var materials = new List<DocMaterial>();
        var materialIndex = new Dictionary<Material, int>();
        int MaterialOf(Material? material)
        {
            if (material == null)
                return 0;
            if (!materialIndex.TryGetValue(material, out var index))
            {
                var color = material.Vector4Params.TryGetValue(MaterialParam.BaseColor, out var c) ? c : new Vector4(0.72f, 0.72f, 0.74f, 1f);
                index = materials.Count;
                materials.Add(new DocMaterial(material.Name ?? $"Material {materials.Count + 1}", color));
                materialIndex[material] = index;
            }
            return index;
        }

        var objects = new List<ImportedObject>();
        void Add(string name, IMesh mesh, IList<Material>? meshMaterials, Matrix4x4 world)
        {
            var poly = PolyMeshConverter.FromMesh(mesh);
            if (poly == null)
                return;
            if (mergePolygons)
                poly = MergeCoplanarOps.Merge(poly);
            // Face material IDs are 1 based positions in the mesh reference's list; map them to the document's.
            var map = new Dictionary<int, int>();
            var builder = poly.ToBuilder();
            for (int i = 0; i < builder.Faces.Count; ++i)
            {
                int local = builder.Faces[i].MaterialId - 1;
                if (!map.TryGetValue(local, out var id))
                {
                    var material = meshMaterials != null && local >= 0 && local < meshMaterials.Count ? meshMaterials[local] : null;
                    id = MaterialOf(material) + 1;
                    map[local] = id;
                }
                builder.Faces[i] = builder.Faces[i].WithMaterial(id);
            }
            if (!Matrix4x4.Decompose(world, out var scale, out var rotation, out var position))
            {
                scale = Vector3.One;
                rotation = Quaternion.Identity;
                position = world.Translation;
            }
            objects.Add(new ImportedObject(name, builder.ToMesh(), position, rotation, scale));
        }

        bool any = false;
        foreach (var scene in container.Scenes.Take(1))
        {
            foreach (var node in scene.VisitAllChildren())
            {
                if (node.Mesh?.Mesh == null)
                    continue;
                any = true;
                Add(node.Name ?? node.Mesh.Mesh.Name ?? "Object", node.Mesh.Mesh, node.Mesh.Materials, node.GetWorldSpaceTransform().ToMatrix());
            }
        }
        if (!any)
        {
            foreach (var mesh in container.Meshes)
                Add(mesh.Name ?? "Object", mesh, container.Materials, Matrix4x4.Identity);
        }

        if (materials.Count == 0)
            materials.Add(new DocMaterial("Default", new Vector4(0.72f, 0.72f, 0.74f, 1f)));
        return new ImportedScene(objects, materials);
    }
}
