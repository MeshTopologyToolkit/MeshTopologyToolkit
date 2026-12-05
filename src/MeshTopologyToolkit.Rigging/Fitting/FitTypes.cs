using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>What to do with the finger bones of the template.</summary>
public enum FingerMode
{
    /// <summary>Keep the fingers when the hand mesh has separate fingers, else leave only the hand bone.</summary>
    Auto,

    /// <summary>Always fit the fingers of the template into the hand.</summary>
    Full,

    /// <summary>Remove the finger bones: one bone per hand.</summary>
    None,
}

/// <summary>Options of <see cref="SkeletonFitter"/>.</summary>
public sealed class FitOptions
{
    /// <summary>Fingers; default <see cref="FingerMode.Auto"/>.</summary>
    public FingerMode Fingers { get; set; } = FingerMode.Auto;

    /// <summary>
    /// The frame of the character in the mesh space. Null (default) finds it from the mesh: up is +Y, the character may face any horizontal direction.
    /// </summary>
    public BodyFrame? Frame { get; set; }
}

/// <summary>The result of <see cref="SkeletonFitter.Fit(System.Collections.Generic.IEnumerable{MeshTopologyToolkit.Node})"/>.</summary>
public sealed class FitResult
{
    internal FitResult(Node armature, Node root, BodyFrame frame, FingerMode fingers, IReadOnlyDictionary<string, Vector3> landmarks, IReadOnlyList<string> warnings)
    {
        Armature = armature;
        Root = root;
        Frame = frame;
        Fingers = fingers;
        Landmarks = landmarks;
        Warnings = warnings;
    }

    /// <summary>The "Armature" node of the template, carrying the rotation from the template frame to the mesh space. Add it to the scene of the mesh.</summary>
    public Node Armature { get; }

    /// <summary>The root bone ("root"), the one to give to <see cref="Skinning.AutoSkinner"/>.</summary>
    public Node Root { get; }

    /// <summary>The frame of the character that was found (or given) in the mesh space.</summary>
    public BodyFrame Frame { get; }

    /// <summary>Whether the fingers were kept: <see cref="FingerMode.Full"/> or <see cref="FingerMode.None"/>.</summary>
    public FingerMode Fingers { get; }

    /// <summary>The landmarks in the mesh space: the heights and joints the fit is built from (names of the bones they place, plus "crotch", "armpit" and so on).</summary>
    public IReadOnlyDictionary<string, Vector3> Landmarks { get; }

    /// <summary>Things that looked doubtful: a limb that was guessed, a pose that is not an A or T pose.</summary>
    public IReadOnlyList<string> Warnings { get; }
}
