using MeshTopologyToolkit.Rigging.Maths;

namespace MeshTopologyToolkit.Rigging.Skeletons;

/// <summary>
/// A working copy of a skeleton's local transforms. It plays the role three.js bones play in the original code:
/// an animation is sampled into it and world transforms are read back, but the <see cref="Node"/>s are never mutated.
/// Joints must be ordered parents first (as <see cref="BoneUtilities.BoneListFromHierarchy"/> and glTF skins do).
/// </summary>
public sealed class SkeletonPose
{
    private readonly Node[] _nodes;
    private readonly int[] _parents;
    private readonly RigTransform[] _rest;
    private readonly RigTransform[] _local;
    private readonly RigTransform[] _world;
    private Animation? _boundAnimation;
    private AnimationTrack?[] _tracks = Array.Empty<AnimationTrack?>();

    /// <summary>Builds a pose from a root bone and all bones below it (depth first).</summary>
    public SkeletonPose(Node root)
        : this(BoneUtilities.BoneListFromHierarchy(root))
    {
    }

    /// <summary>Builds a pose from an explicit joint list (for example <c>Skin.Joints</c>).</summary>
    /// <param name="joints">Joint nodes, parents before children.</param>
    /// <param name="rest">Rest local transforms to use instead of the nodes' current transforms.</param>
    /// <param name="rootOffset">
    /// World transform of whatever sits above the first joint (the armature). Defaults to the world transform of
    /// <c>joints[0].Parent</c>, or identity when it has none.
    /// </param>
    public SkeletonPose(IReadOnlyList<Node> joints, IReadOnlyList<BoneRestTransform>? rest = null, RigTransform? rootOffset = null)
    {
        if (rest != null && rest.Count != joints.Count)
            throw new ArgumentException($"Rest transform count ({rest.Count}) does not match joint count ({joints.Count}).", nameof(rest));

        int n = joints.Count;
        _nodes = new Node[n];
        _parents = new int[n];
        _rest = new RigTransform[n];
        _local = new RigTransform[n];
        _world = new RigTransform[n];

        var indexOf = new Dictionary<Node, int>(n);
        for (int i = 0; i < n; ++i)
        {
            _nodes[i] = joints[i];
            indexOf[joints[i]] = i;
        }

        for (int i = 0; i < n; ++i)
        {
            var parent = _nodes[i].Parent;
            int p = parent != null && indexOf.TryGetValue(parent, out var pi) ? pi : -1;
            if (p >= i)
                throw new ArgumentException($"Joint '{_nodes[i].Name}' comes before its parent; joints must be ordered parents first.", nameof(joints));
            _parents[i] = p;

            _rest[i] = rest != null ? rest[i].ToRigTransform() : BoneRestTransform.FromNode(_nodes[i]).ToRigTransform();
            _local[i] = _rest[i];
        }

        if (rootOffset.HasValue)
            RootOffset = rootOffset.Value;
        else if (n > 0 && _nodes[0].Parent != null)
            RootOffset = FromWorld(_nodes[0].Parent!);
        else
            RootOffset = RigTransform.Identity;

        UpdateWorld();
    }

    private static RigTransform FromWorld(Node node)
    {
        var trs = node.GetWorldSpaceTransform().ToTRS();
        return new RigTransform(trs.Rotation, trs.Translation, trs.Scale);
    }

    /// <summary>World transform of whatever sits above the first joint (the "Armature").</summary>
    public RigTransform RootOffset { get; }

    public int Count => _nodes.Length;

    public IReadOnlyList<Node> Nodes => _nodes;

    public string Name(int joint) => _nodes[joint].Name ?? string.Empty;

    /// <summary>Index of the parent joint, or -1 for top-level joints.</summary>
    public int ParentIndex(int joint) => _parents[joint];

    public RigTransform Rest(int joint) => _rest[joint];

    public RigTransform Local(int joint) => _local[joint];

    /// <summary>World transform as of the last <see cref="UpdateWorld"/> / <see cref="Sample"/>.</summary>
    public RigTransform World(int joint) => _world[joint];

    public void SetLocal(int joint, RigTransform local) => _local[joint] = local;

    /// <summary>Index of the first joint with the given name, or -1.</summary>
    public int IndexOf(string name)
    {
        for (int i = 0; i < _nodes.Length; ++i)
            if (_nodes[i].Name == name)
                return i;
        return -1;
    }

    /// <summary>Restores every joint to its rest transform.</summary>
    public void ResetToRest()
    {
        Array.Copy(_rest, _local, _rest.Length);
        UpdateWorld();
    }

    /// <summary>
    /// Evaluates <paramref name="animation"/> at <paramref name="time"/> (clamped to the animation's key range, no looping)
    /// and updates world transforms. Properties the animation does not animate keep their rest value.
    /// </summary>
    public void Sample(Animation animation, float time)
    {
        Bind(animation);
        for (int i = 0; i < _tracks.Length; ++i)
        {
            var local = _rest[i];
            var track = _tracks[i];
            if (track != null)
            {
                var rotation = local.Rotation;
                var position = local.Position;
                var scale = local.Scale;
                if (track.Rotation != null && track.Rotation.Keys.Count > 0)
                    rotation = track.Rotation.Evaluate(time);
                if (track.Translation != null && track.Translation.Keys.Count > 0)
                    position = track.Translation.Evaluate(time);
                if (track.Scale != null && track.Scale.Keys.Count > 0)
                    scale = track.Scale.Evaluate(time);
                local = new RigTransform(rotation, position, scale);
            }
            _local[i] = local;
        }
        UpdateWorld();
    }

    private void Bind(Animation animation)
    {
        if (ReferenceEquals(animation, _boundAnimation))
            return;
        _boundAnimation = animation;
        _tracks = new AnimationTrack?[_nodes.Length];

        var byNode = new Dictionary<Node, AnimationTrack>();
        var byName = new Dictionary<string, AnimationTrack>();
        foreach (var track in animation.Tracks)
        {
            if (track.Target != null)
                byNode.TryAdd(track.Target, track);
            var name = track.NodeName;
            if (name != null)
                byName.TryAdd(name, track);
        }

        for (int i = 0; i < _nodes.Length; ++i)
        {
            if (byNode.TryGetValue(_nodes[i], out var track))
                _tracks[i] = track;
            else if (_nodes[i].Name != null && byName.TryGetValue(_nodes[i].Name!, out track))
                _tracks[i] = track;
        }
    }

    /// <summary>Recomputes world transforms from the local transforms.</summary>
    public void UpdateWorld()
    {
        for (int i = 0; i < _nodes.Length; ++i)
        {
            var parent = _parents[i] >= 0 ? _world[_parents[i]] : RootOffset;
            _world[i] = RigTransform.Combine(parent, _local[i]);
        }
    }
}
