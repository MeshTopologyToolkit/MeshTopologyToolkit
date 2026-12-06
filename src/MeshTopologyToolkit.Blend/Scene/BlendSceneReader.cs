using System.Numerics;

namespace MeshTopologyToolkit.Blend;

/// <summary>
/// Builds a <see cref="FileContainer"/> from a parsed <see cref="BlendFile"/>: the objects of the file's current scene become nodes,
/// mesh objects get their geometry and materials.
/// </summary>
internal sealed partial class BlendSceneReader
{
    private const int ObjectTypeEmpty = 0;
    private const int ObjectTypeMesh = 1;
    private const int ObjectTypeArmature = 25;
    private const int HideViewport = 1 << 0;
    private const int HideRender = 1 << 2;      // OB_HIDE_RENDER (bit 1 is OB_HIDE_SELECT)
    private const int TransflagCollectionInstance = 1 << 8; // OB_DUPLICOLLECTION
    private const int MaxInstanceDepth = 8;

    private readonly BlendFile _file;
    private readonly IFileSystemEntry _entry;
    private readonly FileContainer _content = new FileContainer();
    private readonly BlendMaterialReader _materials;
    private readonly Dictionary<ulong, BlendMeshBuildResult?> _meshes = new Dictionary<ulong, BlendMeshBuildResult?>();
    private Material? _defaultMaterial;

    public BlendSceneReader(BlendFile file, IFileSystemEntry entry)
    {
        _file = file;
        _entry = entry;
        _materials = new BlendMaterialReader(entry, _content);
    }

    public FileContainer Read(SpaceTransform fileToGltf)
    {
        var sceneStruct = FindScene();
        var root = new Scene(sceneStruct?.IdName ?? System.IO.Path.GetFileNameWithoutExtension(_entry.Name));
        if (sceneStruct.HasValue)
        {
            ReadSceneTiming(sceneStruct.Value);
            var objects = new List<BlendStruct>();
            CollectSceneObjects(sceneStruct.Value, objects);
            BuildObjects(objects, root, 0);
        }
        _content.Scenes.Add(root);
        var animation = FinishAnimation(root.Name ?? "Animation");
        if (animation != null) _content.Animations.Add(animation);
        _content.FileToGltfTransform = fileToGltf;
        return _content;
    }

    private BlendStruct? FindScene()
    {
        var global = _file.FirstBlock("GLOB");
        var current = global?.Deref("curscene");
        if (current.HasValue && current.Value.TypeName == "Scene") return current;
        foreach (var scene in _file.Ids("SC")) return scene;
        return null;
    }

    // ----- object collection -----

    private void CollectSceneObjects(BlendStruct scene, List<BlendStruct> result)
    {
        var seen = new HashSet<ulong>();
        var master = scene.Deref("master_collection");
        if (master.HasValue)
        {
            CollectCollection(master.Value, result, seen, new HashSet<ulong>());
            return;
        }
        // 2.7x style scenes keep a flat list of bases.
        foreach (var b in scene.List("base"))
        {
            var ob = b.Deref("object");
            if (ob.HasValue && seen.Add(ob.Value.Block.OldPointer)) result.Add(ob.Value);
        }
    }

    private static void CollectCollection(BlendStruct collection, List<BlendStruct> result, HashSet<ulong> seen, HashSet<ulong> visitedCollections)
    {
        if (!visitedCollections.Add(collection.Block.OldPointer)) return;
        foreach (var item in collection.List("gobject", "objects"))
        {
            var ob = item.Deref("ob");
            if (ob.HasValue && ob.Value.TypeName == "Object" && seen.Add(ob.Value.Block.OldPointer)) result.Add(ob.Value);
        }
        foreach (var child in collection.List("children"))
        {
            var c = child.Deref("collection");
            if (c.HasValue) CollectCollection(c.Value, result, seen, visitedCollections);
        }
    }

    // ----- nodes -----

    /// <summary>Creates a node per object (parents first) under <paramref name="root"/> and fills in mesh data.</summary>
    private Dictionary<ulong, Node> BuildObjects(List<BlendStruct> objects, Node root, int instanceDepth)
    {
        var nodes = new Dictionary<ulong, Node>();
        var structs = new Dictionary<ulong, BlendStruct>();
        var creating = new HashSet<ulong>();

        Node GetNode(BlendStruct ob)
        {
            var key = ob.Block.OldPointer;
            if (nodes.TryGetValue(key, out var existing)) return existing;
            var node = new Node(ob.IdName);
            nodes.Add(key, node);
            structs.Add(key, ob);
            creating.Add(key);

            var parent = ob.Deref("parent");
            if (parent.HasValue && parent.Value.TypeName == "Object" && !creating.Contains(parent.Value.Block.OldPointer))
            {
                node.Transform = ReadLocalTransform(ob, hasParent: true);
                GetNode(parent.Value).AddChild(node);
            }
            else
            {
                node.Transform = ReadLocalTransform(ob, hasParent: false);
                root.AddChild(node);
            }
            creating.Remove(key);
            return node;
        }

        foreach (var ob in objects) GetNode(ob);

        // Object data. Done after the hierarchy exists because skins refer to other objects' nodes.
        foreach (var kv in structs.ToList())
        {
            var ob = kv.Value;
            var node = nodes[kv.Key];
            var type = ob.GetInt("type");
            var hidden = (ob.GetInt("visibility_flag") & (HideViewport | HideRender)) != 0;
            if (type == ObjectTypeMesh && !hidden) AttachMesh(ob, node);
            else if (type == ObjectTypeEmpty && !hidden && instanceDepth < MaxInstanceDepth) AttachCollectionInstance(ob, node, instanceDepth);
        }

        PostProcessObjects(structs, nodes);
        return nodes;
    }

    private void AttachCollectionInstance(BlendStruct ob, Node node, int instanceDepth)
    {
        // Blender keeps the collection pointer after the instancing is switched off.
        if ((ob.GetInt("transflag") & TransflagCollectionInstance) == 0) return;
        var collection = ob.Deref("instance_collection", "dup_group");
        if (!collection.HasValue) return;
        var objects = new List<BlendStruct>();
        CollectCollection(collection.Value, objects, new HashSet<ulong>(), new HashSet<ulong>());
        if (objects.Count == 0) return;

        var offset = collection.Value.GetFloats("instance_offset");
        var holder = new Node(collection.Value.IdName);
        if (offset.Length == 3 && (offset[0] != 0 || offset[1] != 0 || offset[2] != 0))
            holder.Transform = new TRSTransform(new Vector3(-offset[0], -offset[1], -offset[2]));
        node.AddChild(holder);
        BuildObjects(objects, holder, instanceDepth + 1);
    }

    // ----- transforms -----

    private static ITransform ReadLocalTransform(BlendStruct ob, bool hasParent)
    {
        var loc = Vec3(ob.GetFloats("loc"));
        var dloc = Vec3(ob.GetFloats("dloc"));
        var scale = ob.Has("scale") ? Vec3(ob.GetFloats("scale"), Vector3.One) : Vec3(ob.GetFloats("size"), Vector3.One);
        var dscale = Vec3(ob.GetFloats("dscale"), Vector3.One);
        var rotation = ReadRotation(ob);

        var translation = loc + dloc;
        var finalScale = scale * dscale;

        var parentInverse = Matrix4x4.Identity;
        if (hasParent)
        {
            var m = ob.GetFloats("parentinv");
            if (m.Length == 16)
                parentInverse = new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);
        }

        if (IsIdentity(parentInverse)) return new TRSTransform(translation, rotation, finalScale);

        var local = Matrix4x4.CreateScale(finalScale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
        return new MatrixTransform(local * parentInverse);
    }

    /// <summary>Rotation of an object (Euler angles in <c>rot</c>) or pose channel (Euler angles in <c>eul</c>).</summary>
    internal static Quaternion ReadRotation(BlendStruct ob, string eulerField = "rot")
    {
        var mode = ob.GetInt("rotmode");
        if (mode == 0)
        {
            var q = ob.GetFloats("quat");
            var dq = ob.GetFloats("dquat");
            var rotation = q.Length == 4 ? new Quaternion(q[1], q[2], q[3], q[0]) : Quaternion.Identity;
            if (dq.Length == 4) rotation = rotation * new Quaternion(dq[1], dq[2], dq[3], dq[0]);
            return NormalizeOrIdentity(rotation);
        }
        if (mode < 0)
        {
            var axis = Vec3(ob.GetFloats("rotAxis"), Vector3.UnitY);
            var angle = ob.GetFloat("rotAngle");
            if (axis.LengthSquared() < 1e-12f) return Quaternion.Identity;
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle);
        }
        var euler = Vec3(ob.GetFloats(eulerField)) + Vec3(ob.GetFloats("drot"));
        return EulerToQuaternion(euler, mode);
    }

    /// <summary>
    /// Blender's Euler orders are named by the order the axes are applied: XYZ rotates about X first, then Y, then Z.
    /// <paramref name="mode"/> is Blender's rotation mode: 1 XYZ, 2 XZY, 3 YXZ, 4 YZX, 5 ZXY, 6 ZYX.
    /// </summary>
    internal static Quaternion EulerToQuaternion(Vector3 euler, int mode)
    {
        var qx = Quaternion.CreateFromAxisAngle(Vector3.UnitX, euler.X);
        var qy = Quaternion.CreateFromAxisAngle(Vector3.UnitY, euler.Y);
        var qz = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, euler.Z);
        Quaternion q;
        switch (mode)
        {
            case 2: q = qy * qz * qx; break; // XZY: X, then Z, then Y
            case 3: q = qz * qx * qy; break; // YXZ
            case 4: q = qx * qz * qy; break; // YZX
            case 5: q = qy * qx * qz; break; // ZXY
            case 6: q = qx * qy * qz; break; // ZYX
            default: q = qz * qy * qx; break; // XYZ
        }
        return NormalizeOrIdentity(q);
    }

    private static Quaternion NormalizeOrIdentity(Quaternion q) => q.LengthSquared() > 1e-12f ? Quaternion.Normalize(q) : Quaternion.Identity;

    internal static Vector3 Vec3(float[] v, Vector3 fallback = default) => v.Length >= 3 ? new Vector3(v[0], v[1], v[2]) : fallback;

    private static bool IsIdentity(Matrix4x4 m)
    {
        const float e = 1e-6f;
        return Math.Abs(m.M11 - 1) < e && Math.Abs(m.M22 - 1) < e && Math.Abs(m.M33 - 1) < e && Math.Abs(m.M44 - 1) < e &&
               Math.Abs(m.M12) < e && Math.Abs(m.M13) < e && Math.Abs(m.M14) < e &&
               Math.Abs(m.M21) < e && Math.Abs(m.M23) < e && Math.Abs(m.M24) < e &&
               Math.Abs(m.M31) < e && Math.Abs(m.M32) < e && Math.Abs(m.M34) < e &&
               Math.Abs(m.M41) < e && Math.Abs(m.M42) < e && Math.Abs(m.M43) < e;
    }

    // ----- meshes -----

    private void AttachMesh(BlendStruct ob, Node node)
    {
        var meshStruct = ob.Deref("data");
        if (!meshStruct.HasValue || meshStruct.Value.TypeName != "Mesh") return;
        var built = GetMesh(meshStruct.Value);
        if (built == null) return;

        node.Mesh = new MeshReference(built.Mesh, BuildMaterialSlots(ob, meshStruct.Value, built));
        OnMeshAttached(ob, meshStruct.Value, node, built);
    }

    private BlendMeshBuildResult? GetMesh(BlendStruct meshStruct)
    {
        var key = meshStruct.Block.OldPointer;
        if (_meshes.TryGetValue(key, out var cached)) return cached;
        var data = BlendMeshData.Read(meshStruct);
        var built = BlendMeshBuilder.Build(data, data.Name);
        _meshes.Add(key, built);
        if (built != null)
        {
            _content.Meshes.Add(built.Mesh);
            OnMeshBuilt(meshStruct, built);
        }
        return built;
    }

    private List<Material> BuildMaterialSlots(BlendStruct ob, BlendStruct mesh, BlendMeshBuildResult built)
    {
        var slotCount = Math.Max(Math.Max(ob.GetInt("totcol"), mesh.GetInt("totcol")), built.MaterialSlots.Count == 0 ? 0 : built.MaterialSlots.Max() + 1);
        var result = new List<Material>(slotCount);
        for (int i = 0; i < slotCount; ++i)
        {
            // matbits says whether the slot is linked to the object (1) or to the mesh data (0).
            var linkedToObject = ob.DerefByteAt(i, "matbits") != 0;
            var material = linkedToObject ? ob.DerefPointerAt(i, "mat") : mesh.DerefPointerAt(i, "mat");
            result.Add(material.HasValue ? _materials.Read(material.Value) : GetDefaultMaterial());
        }
        if (result.Count == 0) result.Add(GetDefaultMaterial());
        return result;
    }

    private Material GetDefaultMaterial()
    {
        if (_defaultMaterial == null)
        {
            _defaultMaterial = new Material("default", new Vector4(0.8f, 0.8f, 0.8f, 1f));
            _content.Materials.Add(_defaultMaterial);
        }
        return _defaultMaterial;
    }

    // Extension points for shape keys, skins and animation (see the partial class files).
    partial void OnMeshBuilt(BlendStruct mesh, BlendMeshBuildResult built);
    partial void OnMeshAttached(BlendStruct ob, BlendStruct mesh, Node node, BlendMeshBuildResult built);
}
