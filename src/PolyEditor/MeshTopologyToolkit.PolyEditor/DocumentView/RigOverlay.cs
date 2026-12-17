using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.DocumentView;

/// <summary>Draws the bones of a rig as octahedra (a joint at each end, a waist near the start) and lets the viewport pick them.</summary>
internal static class RigOverlay
{
    private static readonly Vector4 BoneColor = new(0.45f, 0.75f, 1f, 1f);
    private static readonly Vector4 SelectedColor = new(1f, 0.65f, 0.1f, 1f);
    private static readonly Vector4 JointColor = new(1f, 1f, 1f, 1f);

    /// <summary>A bone as a segment: from the joint of <see cref="Bone"/> to the joint of one of its children (or to a stub for a leaf).</summary>
    public readonly record struct Segment(int Bone, Vector3 Start, Vector3 End);

    /// <summary>The world positions of every joint (rest, or posed when <paramref name="posed"/>).</summary>
    public static Dictionary<int, Matrix4x4> Joints(Rig rig, bool posed)
    {
        var world = posed ? rig.WorldPose() : rig.WorldRestAll();
        var map = new Dictionary<int, Matrix4x4>();
        for (int i = 0; i < rig.Bones.Count; ++i)
            map[rig.Bones[i].Id] = world[i];
        return map;
    }

    public static List<Segment> Segments(Rig rig, bool posed)
    {
        var joints = Joints(rig, posed);
        var segments = new List<Segment>();
        foreach (var bone in rig.Bones)
        {
            var start = joints[bone.Id].Translation;
            var children = rig.Children(bone.Id).ToList();
            if (children.Count == 0)
            {
                // A leaf has no child joint: a short stub along its own up axis, as long as a fraction of its parent bone.
                float length = 0.05f;
                if (bone.Parent >= 0 && joints.TryGetValue(bone.Parent, out var parent))
                    length = Math.Max(0.02f, Vector3.Distance(parent.Translation, start) * 0.5f);
                var direction = Vector3.TransformNormal(Vector3.UnitY, joints[bone.Id]);
                direction = direction.LengthSquared() > 1e-8f ? Vector3.Normalize(direction) : Vector3.UnitY;
                segments.Add(new Segment(bone.Id, start, start + direction * length));
                continue;
            }
            foreach (var child in children)
                segments.Add(new Segment(bone.Id, start, joints[child.Id].Translation));
        }
        return segments;
    }

    public static OverlayLayer Build(Rig rig, int selected, bool posed)
    {
        var layer = new OverlayLayer { DepthTest = false };
        foreach (var s in Segments(rig, posed))
        {
            var color = s.Bone == selected ? SelectedColor : BoneColor;
            var axis = s.End - s.Start;
            float length = axis.Length();
            if (length < 1e-6f)
                continue;
            var direction = axis / length;
            var side = Vector3.Cross(direction, Math.Abs(direction.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
            side = Vector3.Normalize(side);
            var up = Vector3.Cross(direction, side);
            float radius = length * 0.12f;
            var waist = s.Start + direction * (length * 0.2f);
            var ring = new[] { waist + side * radius, waist + up * radius, waist - side * radius, waist - up * radius };
            for (int i = 0; i < 4; ++i)
            {
                layer.Lines.Add(new OverlayLine(s.Start, ring[i], color));
                layer.Lines.Add(new OverlayLine(s.End, ring[i], color));
                layer.Lines.Add(new OverlayLine(ring[i], ring[(i + 1) % 4], color));
            }
            layer.Points.Add(new OverlayPoint(s.Start, s.Bone == selected ? SelectedColor : JointColor, 7f));
        }
        return layer;
    }
}
