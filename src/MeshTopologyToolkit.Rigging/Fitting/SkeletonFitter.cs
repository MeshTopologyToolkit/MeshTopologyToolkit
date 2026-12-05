using System.Numerics;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>
/// Fits the human template skeleton to the mesh of an unrigged standing humanoid, in an A pose or a T pose, with no help from the caller:
/// it finds which way the character faces, the landmarks of its body from planar cuts of the mesh (soles, crotch, armpits, neck, head top,
/// the axes and ends of the arms), and moves the joints of the template there. The result is a bind pose in the mesh's own space, ready for
/// <see cref="AutoSkinner"/> (see <see cref="AutoRig"/> for the whole pipeline). Only the human template is supported.
/// </summary>
/// <remarks>
/// The mesh may be in any horizontal orientation but must be upright (Y up) and have a gap between the legs and between the arms and the torso
/// (the cuts must tell them apart); it does not need to be watertight. A character with loose parts (a cape, a long skirt) will not fit well.
/// </remarks>
public sealed class SkeletonFitter
{
    private static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "pinky" };

    private readonly FitOptions _options;

    /// <summary>Receives diagnostic lines about what the fit measured (null by default).</summary>
    public static Action<string>? Log { get; set; }

    public SkeletonFitter(FitOptions? options = null)
    {
        _options = options ?? new FitOptions();
    }

    /// <summary>Fits the skeleton to the meshes of the given nodes together (one character in several meshes), in their world space.</summary>
    public FitResult Fit(IEnumerable<Node> meshNodes)
    {
        var positions = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var node in meshNodes)
        {
            if (node.Mesh == null)
                throw new ArgumentException($"The node '{node.Name}' has no mesh", nameof(meshNodes));
            var geometry = SkinGeometry.FromMesh(node.Mesh.Mesh, node.GetWorldSpaceTransform().ToMatrix());
            int offset = positions.Count;
            positions.AddRange(geometry.Positions);
            triangles.AddRange(geometry.TriangleIndices.Select(_ => _ + offset));
        }
        return Fit(new SkinGeometry(positions.ToArray(), triangles.ToArray()));
    }

    /// <summary>Fits the skeleton to world-space geometry.</summary>
    public FitResult Fit(SkinGeometry geometry)
    {
        var warnings = new List<string>();
        var frame = _options.Frame ?? BodyFrame.Detect(new MeshSlicer(geometry), warnings);
        var canonical = geometry.Positions.Select(frame.ToCanonical).ToArray();

        var scene = RigTemplates.LoadSkeleton(SkeletonType.Human);
        var root = scene.VisitAllChildren().First(_ => _.Name == "root");
        var armature = root.Parent!;

        var hand = BoneByName(root, "hand_l");
        var tip = BoneByName(root, "middle_04_leaf_l");
        var handVector = BoneUtilities.WorldPosition(tip) - BoneUtilities.WorldPosition(hand);

        var fit = new HumanFit(new MeshSlicer(canonical, geometry.TriangleIndices), warnings, _options.Fingers, handVector.Length(), Vector3.Normalize(handVector));
        fit.Run();

        bool keepFingers = _options.Fingers == FingerMode.Full || (_options.Fingers == FingerMode.Auto && fit.KeepFingers);
        if (!keepFingers)
            RemoveFingers(root);
        TemplatePoser.Pose(root, fit.Targets, fit.Hands);

        armature.Detach();
        armature.Transform = new TRSTransform(Vector3.Zero, Quaternion.CreateFromRotationMatrix(frame.CanonicalToMesh), Vector3.One);

        var landmarks = fit.Landmarks.ToDictionary(_ => _.Key, _ => frame.ToMesh(_.Value));
        return new FitResult(armature, root, frame, keepFingers ? FingerMode.Full : FingerMode.None, landmarks, warnings);
    }

    private static Node BoneByName(Node root, string name)
        => BoneUtilities.BoneListFromHierarchy(root).First(_ => _.Name == name);

    /// <summary>Detaches the finger bones, leaving the hand bones.</summary>
    private static void RemoveFingers(Node root)
    {
        foreach (var bone in BoneUtilities.BoneListFromHierarchy(root))
        {
            if (bone.Name == "hand_l" || bone.Name == "hand_r")
            {
                foreach (var child in bone.Children.ToList())
                {
                    var name = (child.Name ?? string.Empty).ToLowerInvariant();
                    if (FingerNames.Any(name.StartsWith))
                        child.Detach();
                }
            }
        }
    }
}
