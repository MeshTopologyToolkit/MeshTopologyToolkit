using System.Numerics;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>Helpers to look at a fit in a viewer: the skeleton drawn as small boxes (a cube at every joint, a thin box along every bone) next to the mesh.</summary>
public static class FitDebug
{
    /// <summary>
    /// Adds box shapes as children of the bones of <paramref name="root"/> (the nodes of the shapes have meshes, so the skeleton stays valid:
    /// mesh nodes are not bones). Call it after skinning, when only a picture is wanted.
    /// </summary>
    /// <param name="size">Thickness of a bone in the units of the mesh.</param>
    public static void AddBoneShapes(FileContainer content, Node root, float size)
    {
        var box = Shapes.BuildBox();
        content.Add(box);
        foreach (var bone in BoneUtilities.BoneListFromHierarchy(root))
        {
            var joint = new Node(bone.Name + "_joint")
            {
                Mesh = new MeshReference(box),
                Transform = new TRSTransform(Vector3.Zero, Quaternion.Identity, new Vector3(size * 1.6f)),
            };
            bone.AddChild(joint);

            var child = BoneUtilities.PrimaryChildBone(bone);
            if (child == null)
                continue;
            var offset = child.Transform.ToTRS().Translation;
            float length = offset.Length();
            if (length < 1e-6f)
                continue;
            var rotation = Quaternion.CreateFromRotationMatrix(TemplatePoser.Arc(Vector3.UnitY, offset));
            var line = new Node(bone.Name + "_bone")
            {
                Mesh = new MeshReference(box),
                Transform = new TRSTransform(offset * 0.5f, rotation, new Vector3(size, length, size)),
            };
            bone.AddChild(line);
        }
    }

    /// <summary>
    /// Writes the content (the mesh with the armature the rig added) with the skeleton drawn into a glTF file. The content is changed:
    /// the shapes stay in it.
    /// </summary>
    public static void WriteGlb(string path, FileContainer content, FitResult fit, float? size = null)
    {
        float thickness = size ?? 0.006f * (fit.Landmarks["head_leaf"] - fit.Landmarks["root"]).Length();
        AddBoneShapes(content, fit.Root, thickness);
        if (!new GltfFileFormat().TryWrite(new FileSystemEntry(path), content))
            throw new IOException($"Could not write {path}");
    }
}
