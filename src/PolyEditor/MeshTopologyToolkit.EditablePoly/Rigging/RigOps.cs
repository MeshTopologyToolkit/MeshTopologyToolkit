using System.Numerics;
using MeshTopologyToolkit.Rigging.Fitting;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The outcome of an auto rig or a skinning run.</summary>
public sealed record RigResult(Rig Rig, IReadOnlyDictionary<int, ObjectSkin> Skins, IReadOnlyList<string> Warnings);

/// <summary>Rigging operations on poly meshes, built on the MeshTopologyToolkit.Rigging library (fitting, template skeletons, auto skinning).</summary>
public static class RigOps
{
    /// <summary>The template names the editor offers, in display order.</summary>
    public static readonly IReadOnlyList<SkeletonType> Templates = new[]
    {
        SkeletonType.Human, SkeletonType.Fox, SkeletonType.Bird, SkeletonType.Dragon, SkeletonType.Kaiju,
        SkeletonType.Spider, SkeletonType.Snake, SkeletonType.Fish, SkeletonType.Horse,
    };

    /// <summary>World space geometry of one object for the skinning solvers: its vertices and its triangulated polygons.</summary>
    public static SkinGeometry GeometryOf(SceneObject o)
    {
        var world = o.LocalToWorld;
        var positions = o.Mesh.Positions.Select(p => Vector3.Transform(p, world)).ToArray();
        return new SkinGeometry(positions, Triangles(o.Mesh));
    }

    /// <summary>The polygons of a mesh as a flat triangle list over its vertices.</summary>
    public static int[] Triangles(PolyMesh mesh)
    {
        var triangles = new List<int>();
        var corners = new List<Vector3>();
        var local = new List<int>();
        foreach (var face in mesh.Faces)
        {
            corners.Clear();
            local.Clear();
            foreach (var v in face.Vertices)
                corners.Add(mesh.Positions[v]);
            PolygonTriangulator.TriangulatePlanar(corners, local);
            foreach (var c in local)
                triangles.Add(face.Vertices[c]);
        }
        return triangles.ToArray();
    }

    private static SkinGeometry Merge(IReadOnlyList<SceneObject> objects)
    {
        var positions = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var o in objects)
        {
            var g = GeometryOf(o);
            int offset = positions.Count;
            positions.AddRange(g.Positions);
            triangles.AddRange(g.TriangleIndices.Select(t => t + offset));
        }
        return new SkinGeometry(positions.ToArray(), triangles.ToArray());
    }

    /// <summary>The skeleton type the solver should assume: the human rules need a pelvis bone, everything else is treated generically.</summary>
    private static SkeletonType SolverType(Rig rig) =>
        Enum.TryParse<SkeletonType>(rig.Template, out var type) && (type != SkeletonType.Human || rig.Bones.Any(b => b.Name.Contains("pelvis", StringComparison.OrdinalIgnoreCase)))
            ? type
            : SkeletonType.Fox;

    /// <summary>
    /// Fits the human template to the objects (an upright humanoid in an A or T pose) and skins every object to it.
    /// Throws <see cref="ArgumentException"/> when there is nothing to rig.
    /// </summary>
    public static RigResult AutoRigHuman(IReadOnlyList<SceneObject> objects, FitOptions? fit = null, SkinningOptions? skinning = null)
    {
        if (objects.Count == 0 || objects.All(o => o.Mesh.Faces.Count == 0))
            throw new ArgumentException("Select the meshes of the character to rig.", nameof(objects));
        var result = new SkeletonFitter(fit).Fit(Merge(objects));
        var rig = FromNodes(result.Root, SkeletonType.Human.ToString());
        var skins = Skin(objects, rig, skinning);
        return new RigResult(rig, skins, result.Warnings);
    }

    /// <summary>A template skeleton scaled and moved to fit the bounds of the objects (feet on the bottom, centered); it still has to be adjusted by hand and skinned.</summary>
    public static Rig PlaceTemplate(SkeletonType type, BoundingBox3 bounds)
    {
        var scene = Rigging.Templates.RigTemplates.LoadSkeleton(type);
        var root = scene.VisitAllChildren().First(n => n.Name == "root");
        var bones = BoneUtilities.BoneListFromHierarchy(root);
        var worldPositions = bones.Select(BoneUtilities.WorldPosition).ToArray();
        var min = worldPositions.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = worldPositions.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        var size = max - min;
        var target = bounds.IsEmpty ? new Vector3(1f) : bounds.Max - bounds.Min;
        float templateExtent = Math.Max(size.X, Math.Max(size.Y, size.Z));
        float targetExtent = Math.Max(target.X, Math.Max(target.Y, target.Z));
        float scale = templateExtent > 1e-6f && targetExtent > 1e-6f ? targetExtent / templateExtent : 1f;
        var templateCenter = new Vector3((min.X + max.X) * 0.5f, min.Y, (min.Z + max.Z) * 0.5f);
        var targetCenter = bounds.IsEmpty ? Vector3.Zero : new Vector3((bounds.Min.X + bounds.Max.X) * 0.5f, bounds.Min.Y, (bounds.Min.Z + bounds.Max.Z) * 0.5f);

        var index = bones.Select((b, i) => (b, i)).ToDictionary(p => p.b, p => p.i);
        var result = new List<RigBone>();
        var worldRotations = bones.Select(BoneUtilities.WorldRotation).ToArray();
        for (int i = 0; i < bones.Count; ++i)
        {
            var parent = bones[i].Parent;
            int parentIndex = parent != null && index.TryGetValue(parent, out var pi) ? pi : -1;
            var worldPosition = (worldPositions[i] - templateCenter) * scale + targetCenter;
            if (parentIndex < 0)
            {
                result.Add(new RigBone(i, bones[i].Name ?? $"bone{i}", -1, worldPosition, worldRotations[i]));
                continue;
            }
            var parentWorld = (worldPositions[parentIndex] - templateCenter) * scale + targetCenter;
            var inverseParent = Quaternion.Inverse(worldRotations[parentIndex]);
            result.Add(new RigBone(i, bones[i].Name ?? $"bone{i}", parentIndex, Vector3.Transform(worldPosition - parentWorld, inverseParent), Quaternion.Normalize(inverseParent * worldRotations[i])));
        }
        return new Rig(result, type.ToString());
    }

    /// <summary>The other bone with the same side-less name (left/right counterpart), or -1 for a bone on the center line.</summary>
    public static int MirrorOf(Rig rig, int id)
    {
        var bone = rig.Find(id);
        if (bone == null)
            return -1;
        var baseName = BoneUtilities.BoneBaseName(bone.Name);
        return rig.Bones.FirstOrDefault(b => b.Id != id && b.Name != bone.Name && BoneUtilities.BoneBaseName(b.Name) == baseName)?.Id ?? -1;
    }

    /// <summary>Moves the counterpart of a bone to the mirror image (across the YZ plane) of its joint. Returns the rig unchanged when it has no counterpart.</summary>
    public static Rig MirrorBone(Rig rig, int id)
    {
        int other = MirrorOf(rig, id);
        if (other < 0)
            return rig;
        var p = rig.WorldRestPosition(id);
        return rig.MoveJoint(other, new Vector3(-p.X, p.Y, p.Z));
    }

    /// <summary>Converts a bone hierarchy (root bone and below) to a rig, folding the transform above the root (the armature) into it.</summary>
    public static Rig FromNodes(Node root, string? template)
    {
        var bones = BoneUtilities.BoneListFromHierarchy(root);
        var index = bones.Select((b, i) => (b, i)).ToDictionary(p => p.b, p => p.i);
        var result = new List<RigBone>();
        for (int i = 0; i < bones.Count; ++i)
        {
            var node = bones[i];
            bool isRoot = i == 0;
            var trs = (isRoot ? node.GetWorldSpaceTransform() : node.Transform).ToTRS();
            int parent = !isRoot && node.Parent != null && index.TryGetValue(node.Parent, out var p) ? p : -1;
            result.Add(new RigBone(i, node.Name ?? $"bone{i}", parent, trs.Translation, Quaternion.Normalize(trs.Rotation)));
        }
        return new Rig(result, template);
    }

    /// <summary>The rig as a node hierarchy with bone IDs mapped to the nodes (positions scaled by <paramref name="scale"/>).</summary>
    public static (List<Node> Roots, Dictionary<int, Node> ById) ToNodes(Rig rig, float scale = 1f)
    {
        var byId = new Dictionary<int, Node>();
        var roots = new List<Node>();
        foreach (var b in rig.Bones)
        {
            var node = new Node(b.Name) { Transform = new TRSTransform(b.Position * scale, b.Rotation, Vector3.One) };
            byId[b.Id] = node;
            if (b.Parent >= 0 && byId.TryGetValue(b.Parent, out var parent))
                parent.AddChild(node);
            else
                roots.Add(node);
        }
        return (roots, byId);
    }

    /// <summary>Skins every object to the rig with the solver of the library: four bone IDs and weights per vertex.</summary>
    public static Dictionary<int, ObjectSkin> Skin(IReadOnlyList<SceneObject> objects, Rig rig, SkinningOptions? options = null)
    {
        var skins = new Dictionary<int, ObjectSkin>();
        if (rig.Bones.Count == 0)
            return skins;
        var (roots, byId) = ToNodes(rig);
        // The skinner takes one root bone: several roots hang under a temporary parent so they are all in its joint list.
        Node root = roots[0];
        if (roots.Count > 1)
        {
            root = new Node("rig_root");
            foreach (var r in roots)
                root.AddChild(r);
        }
        var skinner = new AutoSkinner(root, SolverType(rig));
        var boneIds = skinner.Bones.Select(n => byId.FirstOrDefault(p => ReferenceEquals(p.Value, n)).Key).ToArray();
        bool hasTemp = roots.Count > 1;
        foreach (var o in objects)
        {
            if (o.Mesh.Positions.Count == 0 || o.Mesh.Faces.Count == 0)
                continue;
            var raw = skinner.CalculateIndexesAndWeights(GeometryOf(o), options);
            var joints = new int[raw.Indices.Length];
            for (int i = 0; i < joints.Length; ++i)
            {
                int bone = raw.Indices[i];
                // Index 0 of a temporary root is not a real bone: weight zero entries point at the first real bone.
                joints[i] = bone >= 0 && bone < boneIds.Length && !(hasTemp && bone == 0) ? boneIds[bone] : rig.Bones[0].Id;
            }
            skins[o.Id] = new ObjectSkin(joints, (float[])raw.Weights.Clone(), ObjectSkin.HashOf(o.Mesh));
        }
        return skins;
    }

    /// <summary>
    /// The object space vertex positions of a skinned mesh with the pose of the rig (linear blend skinning). With no pose they equal the
    /// original positions.
    /// </summary>
    public static Vector3[] Deform(PolyMesh mesh, Matrix4x4 objectToWorld, ObjectSkin skin, Rig rig)
    {
        var rest = rig.WorldRestAll();
        var posed = rig.WorldPose();
        var skinning = new Matrix4x4[rest.Length];
        for (int i = 0; i < rest.Length; ++i)
        {
            Matrix4x4.Invert(rest[i], out var inverse);
            skinning[i] = inverse * posed[i];
        }
        Matrix4x4.Invert(objectToWorld, out var worldToObject);
        var result = new Vector3[mesh.Positions.Count];
        int count = Math.Min(result.Length, skin.VertexCount);
        for (int v = 0; v < result.Length; ++v)
        {
            if (v >= count)
            {
                result[v] = mesh.Positions[v];
                continue;
            }
            var world = Vector3.Transform(mesh.Positions[v], objectToWorld);
            var sum = Vector3.Zero;
            float total = 0f;
            for (int k = 0; k < ObjectSkin.Influences; ++k)
            {
                float w = skin.Weights[v * 4 + k];
                if (w <= 0f)
                    continue;
                int bone = rig.IndexOf(skin.Joints[v * 4 + k]);
                if (bone < 0)
                    continue;
                sum += Vector3.Transform(world, skinning[bone]) * w;
                total += w;
            }
            result[v] = total > 1e-6f ? Vector3.Transform(sum / total, worldToObject) : mesh.Positions[v];
        }
        return result;
    }
}
