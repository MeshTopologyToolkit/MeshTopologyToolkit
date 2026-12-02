using System.Numerics;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>
/// A standard definition of what a humanoid is (Rig.ts). Maps differently named skeletons onto the same set of named chains
/// (pelvis, spine, head, armL, ...) with canonical swing/twist directions, so the retargeter can speak one language.
/// Build it while the skeleton is at its rest (T) pose.
/// </summary>
public sealed class HumanRig
{
    private readonly Dictionary<string, List<RigItem>> _chains = new Dictionary<string, List<RigItem>>();
    private readonly List<string> _chainOrder = new List<string>();

    public HumanRig(SkeletonPose skeleton)
    {
        Skeleton = skeleton;
        TPose = new RetargetPose(skeleton);
    }

    /// <summary>The live skeleton state that animations are sampled into (source) or that mirrors the result (target).</summary>
    public SkeletonPose Skeleton { get; }

    /// <summary>Default pose of the rig, captured when the rig was created.</summary>
    public RetargetPose TPose { get; }

    /// <summary>Chains in the order they were configured; retargeting processes them in this order (parents before children).</summary>
    public IReadOnlyList<string> ChainNames => _chainOrder;

    public bool TryGetChain(string name, out IReadOnlyList<RigItem> chain)
    {
        if (_chains.TryGetValue(name, out var list))
        {
            chain = list;
            return true;
        }
        chain = Array.Empty<RigItem>();
        return false;
    }

    public IReadOnlyList<RigItem> GetChain(string name) => _chains.TryGetValue(name, out var list) ? list : Array.Empty<RigItem>();

    /// <summary>Hip height of the rest pose; used to scale root motion between rigs of different sizes.</summary>
    public float Scalar { get; private set; } = 1.0f;

    /// <summary>
    /// Builds the chains from a config of chain name to ordered joint names. An empty name is a placeholder for an unmapped bone;
    /// names that do not exist in the skeleton are skipped (so chains of two rigs can end up with different lengths).
    /// </summary>
    public HumanRig FromConfig(IReadOnlyDictionary<string, string[]> config)
    {
        foreach (var pair in config)
        {
            var key = pair.Key;
            var names = pair.Value;
            if (names.Length == 0 || names.All(string.IsNullOrEmpty))
                continue;

            switch (key)
            {
                case "pelvis":
                    BuildItem(key, names, new Vector3(0, 0, 1), new Vector3(0, 1, 0));
                    BuildRigScalar(key);
                    break;
                case "spine":
                    // Swing: points up (Y+), Twist: forward (Z+)
                    BuildItem(key, names, new Vector3(0, 1, 0), new Vector3(0, 0, 1));
                    break;
                case "head":
                    BuildItem(key, names, new Vector3(0, 0, 1), new Vector3(0, 1, 0));
                    break;
                case "armL":
                    // Swing: points left (X+), Twist: back (Z-)
                    BuildItem(key, names, new Vector3(1, 0, 0), new Vector3(0, 0, -1));
                    break;
                case "armR":
                    // Swing: points right (X-), Twist: back (Z-)
                    BuildItem(key, names, new Vector3(-1, 0, 0), new Vector3(0, 0, -1));
                    break;
                case "legL":
                case "legR":
                    // Both legs point down and twist the same way. Swing: forward (Z+), Twist: down (Y-)
                    BuildItem(key, names, new Vector3(0, 0, 1), new Vector3(0, -1, 0));
                    break;
                case "fingersThumbL":
                    BuildItem(key, names, new Vector3(0.5f, 0, 0.866f), new Vector3(0, -1, 0));
                    break;
                case "fingersIndexL":
                case "fingersMiddleL":
                case "fingersRingL":
                case "fingersPinkyL":
                    BuildItem(key, names, new Vector3(1, 0, 0), new Vector3(0, 0, -1));
                    break;
                case "fingersThumbR":
                    BuildItem(key, names, new Vector3(-0.5f, 0, 0.866f), new Vector3(0, -1, 0));
                    break;
                case "fingersIndexR":
                case "fingersMiddleR":
                case "fingersRingR":
                case "fingersPinkyR":
                    BuildItem(key, names, new Vector3(-1, 0, 0), new Vector3(0, 0, -1));
                    break;
            }
        }
        return this;
    }

    /// <summary>Builds one chain: the joints named in <paramref name="names"/> (unknown names skipped) with the given canonical directions.</summary>
    public HumanRig BuildItem(string key, IEnumerable<string> names, Vector3 swing, Vector3 twist)
    {
        var items = new List<RigItem>();
        foreach (var name in names)
        {
            var joint = TPose.GetJoint(name);
            if (joint == null)
                continue; // unmapped bones are placeholders
            items.Add(new RigItem().FromJoint(joint, swing, twist));
        }
        if (!_chains.ContainsKey(key))
            _chainOrder.Add(key);
        _chains[key] = items;
        return this;
    }

    // Only used for the pelvis chain: helps with hips on characters of different heights.
    private void BuildRigScalar(string chainKey)
    {
        // The chain can be empty when none of its joint names exist in this skeleton: keep the default scalar.
        if (!_chains.TryGetValue(chainKey, out var chain) || chain.Count == 0)
            return;
        Scalar = TPose.Joints[chain[0].Index].World.Position.Y;
    }
}
