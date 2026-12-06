using System.Numerics;

namespace MeshTopologyToolkit.Blend;

internal sealed partial class BlendSceneReader
{
    private const int ParentTypeArmature = 4; // PARSKEL
    private const int ParentTypeBone = 7;     // PARBONE

    private sealed class BoneInfo
    {
        public string Name = "";
        public Node Node = null!;

        /// <summary>Rest pose in armature space (Bone.arm_mat), row vector convention.</summary>
        public Matrix4x4 RestArmature;

        /// <summary>Rest pose relative to the parent bone (or the armature for root bones).</summary>
        public Matrix4x4 RestLocal;

        public int Parent = -1;
        public float Length;

        /// <summary>The pose channel (bPoseChannel) holding the pose saved in the file, if any.</summary>
        public BlendStruct? Pose;
    }

    private sealed class ArmatureInfo
    {
        public Node Node = null!;
        public readonly List<BoneInfo> Bones = new List<BoneInfo>();
        public readonly Dictionary<string, int> ByName = new Dictionary<string, int>();
    }

    /// <summary>Everything that needs the whole hierarchy of a set of objects: armatures, skins, bone parenting.</summary>
    private void PostProcessObjects(Dictionary<ulong, BlendStruct> objects, Dictionary<ulong, Node> nodes)
    {
        var armatures = BuildArmatures(objects, nodes);
        if (armatures.Count > 0)
        {
            foreach (var kv in objects)
            {
                var ob = kv.Value;
                if (ob.GetInt("type") != ObjectTypeMesh) continue;
                var node = nodes[kv.Key];
                if (node.Mesh != null) BindSkin(ob, node, objects, nodes, armatures);
            }
            ParentToBones(objects, nodes, armatures);
        }
        ReadAnimations(objects, nodes, armatures);
    }

    // ----- armatures -----

    private Dictionary<ulong, ArmatureInfo> BuildArmatures(Dictionary<ulong, BlendStruct> objects, Dictionary<ulong, Node> nodes)
    {
        var result = new Dictionary<ulong, ArmatureInfo>();
        foreach (var kv in objects)
        {
            var ob = kv.Value;
            if (ob.GetInt("type") != ObjectTypeArmature) continue;
            var armature = ob.Deref("data");
            if (!armature.HasValue) continue;

            var info = new ArmatureInfo { Node = nodes[kv.Key] };
            foreach (var bone in armature.Value.List("bonebase"))
                AddBone(bone, -1, info.Node, Matrix4x4.Identity, info);
            if (info.Bones.Count == 0) continue;

            ApplyPose(ob, info);
            result.Add(kv.Key, info);
        }
        return result;
    }

    private static void AddBone(BlendStruct bone, int parent, Node parentNode, Matrix4x4 parentRest, ArmatureInfo info)
    {
        var rest = ToMatrix(bone.GetFloats("arm_mat"));
        var local = parent >= 0 && Matrix4x4.Invert(parentRest, out var inverse) ? rest * inverse : rest;
        var name = bone.GetString("name");
        var node = new Node(name) { Transform = new MatrixTransform(local).ToTRS() };
        parentNode.AddChild(node);

        var index = info.Bones.Count;
        info.Bones.Add(new BoneInfo { Name = name, Node = node, RestArmature = rest, RestLocal = local, Parent = parent, Length = bone.GetFloat("length") });
        if (!info.ByName.ContainsKey(name)) info.ByName.Add(name, index);
        foreach (var child in bone.List("childbase"))
            AddBone(child, index, node, rest, info);
    }

    /// <summary>The pose stored in the file: each channel's transform is applied in the bone's own rest space, so local = basis * rest local.</summary>
    private static void ApplyPose(BlendStruct armatureObject, ArmatureInfo info)
    {
        var pose = armatureObject.Deref("pose");
        if (!pose.HasValue) return;
        foreach (var channel in pose.Value.List("chanbase"))
        {
            if (!info.ByName.TryGetValue(channel.GetString("name"), out var index)) continue;
            var bone = info.Bones[index];
            bone.Pose = channel;
            var basis = PoseBasis(
                Vec3(channel.GetFloats("loc")),
                ReadRotation(channel, "eul"),
                Vec3(channel.GetFloats("size"), Vector3.One));
            bone.Node.Transform = new MatrixTransform(basis * bone.RestLocal).ToTRS();
        }
    }

    internal static Matrix4x4 PoseBasis(Vector3 location, Quaternion rotation, Vector3 scale) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(location);

    internal static Matrix4x4 ToMatrix(float[] m) =>
        m.Length == 16
            ? new Matrix4x4(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15])
            : Matrix4x4.Identity;

    // ----- skinning -----

    private void BindSkin(BlendStruct ob, Node node, Dictionary<ulong, BlendStruct> objects, Dictionary<ulong, Node> nodes, Dictionary<ulong, ArmatureInfo> armatures)
    {
        var armatureObject = FindDeformingArmature(ob);
        if (!armatureObject.HasValue || !armatures.TryGetValue(armatureObject.Value.Block.OldPointer, out var armature)) return;
        var meshStruct = ob.Deref("data");
        if (!meshStruct.HasValue || !_meshes.TryGetValue(meshStruct.Value.Block.OldPointer, out var built) || built == null) return;

        // Vertex group index -> joint index, by name (vertex groups are bound to the bones with the same name).
        var groupNames = meshStruct.Value.List("vertex_group_names").Select(g => g.GetString("name")).ToList();
        if (groupNames.Count == 0) groupNames = ob.List("defbase").Select(g => g.GetString("name")).ToList();
        var groupToJoint = groupNames.Select(n => armature.ByName.TryGetValue(n, out var j) ? j : -1).ToArray();

        if (!built.Mesh.HasAttribute(MeshAttributeKey.Joints))
        {
            var weights = BlendMeshData.ReadVertexWeights(meshStruct.Value, built.Source.VertexCount);
            if (weights == null) return;
            AddSkinAttributes(built, weights, groupToJoint);
        }

        var skin = new Skin(ob.IdName) { Skeleton = armature.Node };
        var meshWorld = node.GetWorldSpaceTransform().ToMatrix();
        var armatureWorld = armature.Node.GetWorldSpaceTransform().ToMatrix();
        foreach (var bone in armature.Bones)
        {
            skin.Joints.Add(bone.Node);
            // Mesh space -> bone space at the rest pose, in the row vector convention: meshWorld * inverse(boneWorld).
            var boneWorld = bone.RestArmature * armatureWorld;
            skin.InverseBindMatrices.Add(Matrix4x4.Invert(boneWorld, out var inverse) ? meshWorld * inverse : Matrix4x4.Identity);
        }
        _content.Skins.Add(skin);
        node.Mesh!.Skin = skin;
    }

    private static BlendStruct? FindDeformingArmature(BlendStruct ob)
    {
        foreach (var modifier in ob.List("modifiers"))
        {
            if (modifier.TypeName != "ArmatureModifierData") continue;
            var target = modifier.Deref("object");
            if (target.HasValue) return target;
        }
        // Parenting with "Armature Deform" does the same without a modifier.
        if (ob.GetInt("partype") == ParentTypeArmature) return ob.Deref("parent");
        return null;
    }

    /// <summary>Joints and weights per Blender vertex (the 4 strongest influences, normalized).</summary>
    private static void AddSkinAttributes(BlendMeshBuildResult built, (int Group, float Weight)[][] weights, int[] groupToJoint)
    {
        var joints = new ListMeshVertexAttribute<Vector4>(weights.Length);
        var skinWeights = new ListMeshVertexAttribute<Vector4>(weights.Length);
        var influences = new List<(int Joint, float Weight)>();
        foreach (var vertex in weights)
        {
            influences.Clear();
            foreach (var (group, weight) in vertex)
            {
                if (group < 0 || group >= groupToJoint.Length || groupToJoint[group] < 0 || weight <= 0f) continue;
                influences.Add((groupToJoint[group], weight));
            }
            influences.Sort((a, b) => b.Weight.CompareTo(a.Weight));

            var j = new float[4];
            var w = new float[4];
            var n = Math.Min(4, influences.Count);
            var sum = 0f;
            for (int k = 0; k < n; ++k) sum += influences[k].Weight;
            for (int k = 0; k < n; ++k)
            {
                j[k] = influences[k].Joint;
                w[k] = influences[k].Weight / sum;
            }
            if (n == 0) w[0] = 1f; // vertices without weights stay with the first bone
            joints.Add(new Vector4(j[0], j[1], j[2], j[3]));
            skinWeights.Add(new Vector4(w[0], w[1], w[2], w[3]));
        }
        built.Mesh.SetAttribute(MeshAttributeKey.Joints, joints, built.CornerVertex);
        built.Mesh.SetAttribute(MeshAttributeKey.Weights, skinWeights, built.CornerVertex);
    }

    // ----- bone parenting -----

    /// <summary>Objects parented to a bone follow that bone. Blender attaches them at the bone's tail, which is one bone length along its Y axis.</summary>
    private static void ParentToBones(Dictionary<ulong, BlendStruct> objects, Dictionary<ulong, Node> nodes, Dictionary<ulong, ArmatureInfo> armatures)
    {
        foreach (var kv in objects)
        {
            var ob = kv.Value;
            if (ob.GetInt("partype") != ParentTypeBone) continue;
            var parent = ob.Deref("parent");
            if (!parent.HasValue || !armatures.TryGetValue(parent.Value.Block.OldPointer, out var armature)) continue;
            if (!armature.ByName.TryGetValue(ob.GetString("parsubstr"), out var index)) continue;

            var bone = armature.Bones[index];
            var node = nodes[kv.Key];
            node.Transform = new MatrixTransform(node.Transform.ToMatrix() * Matrix4x4.CreateTranslation(0f, bone.Length, 0f)).ToTRS();
            bone.Node.AddChild(node);
        }
    }
}
