using System.Globalization;

namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Builds <see cref="BoneMetadata"/> from a flat list of (bone, parent) records and resolves each bone to a canonical slot.
/// Names alone cannot settle every joint (Mixamo's "LeftShoulder" is the clavicle while DAZ's "lShldr" is the upper arm;
/// "LeftLeg" is the calf in Mixamo but the thigh in many hand-rolled rigs), so the arm and leg chains are settled by
/// walking up the hierarchy from the hand and the foot.
/// </summary>
public static class BoneChainResolver
{
    /// <summary>Build fully resolved metadata for a skeleton, in the caller's bone order.</summary>
    public static List<BoneMetadata> BuildMetadata(IReadOnlyList<RawBoneRecord> bones)
    {
        var boneNames = new HashSet<string>(bones.Select(b => b.Name));

        // A bone's recorded parent can be the armature/scene node rather than another bone: treat anything
        // outside the bone set as "no parent".
        var parentOf = new Dictionary<string, string?>();
        var childrenOf = new Dictionary<string, List<string>>();
        foreach (var bone in bones)
        {
            var parent = (bone.ParentName != null && boneNames.Contains(bone.ParentName)) ? bone.ParentName : null;
            parentOf[bone.Name] = parent;
            if (!childrenOf.ContainsKey(bone.Name))
                childrenOf[bone.Name] = new List<string>();
            if (parent != null)
            {
                if (!childrenOf.TryGetValue(parent, out var siblings))
                    childrenOf[parent] = siblings = new List<string>();
                siblings.Add(bone.Name);
            }
        }

        var depthOf = ComputeDepths(bones, parentOf);
        var parsedOf = new Dictionary<string, ParsedBoneName>();
        foreach (var bone in bones)
            parsedOf[bone.Name] = BoneNameTokenizer.ParseBoneName(bone.Name);

        // Side first: slot rules need it, and a finger named "Middle1" only becomes mappable once it inherits Left/Right.
        var sideOf = ResolveSides(bones, parentOf, depthOf, parsedOf);

        var metadataOf = new OrderedMap<string, BoneMetadata>();
        var rejected = new HashSet<string>();
        foreach (var bone in bones)
        {
            var parsed = parsedOf[bone.Name];
            var side = sideOf[bone.Name];
            var slot = BoneSlotVocabulary.ResolveSlot(parsed, side);

            // Unknown means the vocabulary rejected it (twist/IK/prop) or does not know the word: either way the
            // hierarchy pass must not promote it into a real joint.
            if (slot == BoneSlot.Unknown)
                rejected.Add(bone.Name);

            metadataOf[bone.Name] = new BoneMetadata
            {
                Name = bone.Name,
                NormalizedName = BoneNameTokenizer.NormalizedLookupKey(bone.Name),
                Side = side,
                Category = BoneSlotVocabulary.SlotToCategory(slot),
                ParentName = parentOf.TryGetValue(bone.Name, out var p) ? p : null,
                Depth = depthOf.TryGetValue(bone.Name, out var d) ? d : 0,
                ChildrenNames = childrenOf.TryGetValue(bone.Name, out var c) ? c : new List<string>(),
                Slot = slot,
                SlotOrdinal = 0,
                IsLeafName = parsed.IsLeaf,
            };
        }

        InferMissingHands(metadataOf);
        ResolveLimbChains(metadataOf, rejected);
        AssignOrdinals(metadataOf);

        return bones.Select(b => metadataOf[b.Name]).ToList();
    }

    /// <summary>Distance from the root. Iterative with a visited guard so a parent cycle cannot hang the mapper.</summary>
    private static Dictionary<string, int> ComputeDepths(IReadOnlyList<RawBoneRecord> bones, Dictionary<string, string?> parentOf)
    {
        var depthOf = new Dictionary<string, int>();

        foreach (var bone in bones)
        {
            if (depthOf.ContainsKey(bone.Name))
                continue;

            var path = new List<string>();
            var seen = new HashSet<string>();
            string? current = bone.Name;

            while (current != null && !depthOf.ContainsKey(current) && !seen.Contains(current))
            {
                seen.Add(current);
                path.Add(current);
                current = parentOf.TryGetValue(current, out var next) ? next : null;
            }

            int depth = (current != null && depthOf.TryGetValue(current, out var known)) ? known + 1 : 0;

            // path was built child-first, so walk it back down
            for (int i = path.Count - 1; i >= 0; i--)
            {
                depthOf[path[i]] = depth;
                depth++;
            }
        }

        return depthOf;
    }

    /// <summary>
    /// A bone with no side marker in its own name inherits the nearest ancestor that has one. Only Left/Right is
    /// inherited, never Center.
    /// </summary>
    private static Dictionary<string, BoneSide> ResolveSides(
        IReadOnlyList<RawBoneRecord> bones,
        Dictionary<string, string?> parentOf,
        Dictionary<string, int> depthOf,
        Dictionary<string, ParsedBoneName> parsedOf)
    {
        var sideOf = new Dictionary<string, BoneSide>();

        // shallowest first (stable), so an ancestor is always resolved before its children
        var ordered = bones.OrderBy(b => depthOf.TryGetValue(b.Name, out var d) ? d : 0).ToList();

        foreach (var bone in ordered)
        {
            var ownSide = parsedOf[bone.Name].Side;
            if (ownSide == BoneSide.Left || ownSide == BoneSide.Right)
            {
                sideOf[bone.Name] = ownSide;
                continue;
            }

            var parent = parentOf.TryGetValue(bone.Name, out var p) ? p : null;
            BoneSide? inherited = (parent != null && sideOf.TryGetValue(parent, out var ps)) ? ps : (BoneSide?)null;

            sideOf[bone.Name] = (inherited == BoneSide.Left || inherited == BoneSide.Right) ? inherited.Value : BoneSide.Center;
        }

        return sideOf;
    }

    /// <summary>A bone with three or more finger children is a hand no matter what it is called; the arm walk anchors on Hand.</summary>
    private static void InferMissingHands(OrderedMap<string, BoneMetadata> metadataOf)
    {
        foreach (var bone in metadataOf.Values)
        {
            if (bone.Slot == BoneSlot.Hand)
                continue;

            int fingerChildren = 0;
            foreach (var childName in bone.ChildrenNames)
                if (metadataOf.TryGetValue(childName, out var child) && BoneSlotVocabulary.IsFingerSlot(child.Slot))
                    fingerChildren++;

            if (fingerChildren >= 3)
            {
                bone.Slot = BoneSlot.Hand;
                bone.Category = BoneSlotVocabulary.SlotToCategory(BoneSlot.Hand);
            }
        }
    }

    /// <summary>Walk up from each hand and each foot, assigning the joints above them by position rather than by name.</summary>
    private static void ResolveLimbChains(OrderedMap<string, BoneMetadata> metadataOf, HashSet<string> rejected)
    {
        foreach (var bone in metadataOf.Values)
        {
            if (bone.Slot == BoneSlot.Hand)
            {
                WalkLimb(bone, metadataOf, rejected,
                    new[] { BoneSlot.LowerArm, BoneSlot.UpperArm, BoneSlot.Clavicle },
                    new[] { BoneSlot.Hand },
                    BoneSlotVocabulary.IsArmAmbiguousSlot);
            }

            if (bone.Slot == BoneSlot.Foot)
            {
                WalkLimb(bone, metadataOf, rejected,
                    new[] { BoneSlot.Calf, BoneSlot.Thigh },
                    new[] { BoneSlot.Foot, BoneSlot.Ball },
                    BoneSlotVocabulary.IsLegAmbiguousSlot);
            }
        }
    }

    /// <summary>Assign <paramref name="targets"/> to successive ancestors of <paramref name="terminal"/>.</summary>
    /// <param name="passthroughSlots">Slots belonging to the terminal cluster (a wrist above a hand): stepped over without consuming a target.</param>
    /// <param name="isAmbiguous">Whether a slot is weakly enough named to be overwritten; a confidently named joint (Spine, Neck) ends the walk.</param>
    private static void WalkLimb(
        BoneMetadata terminal,
        OrderedMap<string, BoneMetadata> metadataOf,
        HashSet<string> rejected,
        BoneSlot[] targets,
        BoneSlot[] passthroughSlots,
        Func<BoneSlot, bool> isAmbiguous)
    {
        int targetIndex = 0;
        BoneMetadata? current = Parent(terminal, metadataOf);

        while (current != null && targetIndex < targets.Length)
        {
            // stepping outside the limb (into the spine, or across the midline) ends the walk
            if (current.Side != terminal.Side)
                break;

            // twist / IK / prop bones sit in the chain but are never real joints
            if (rejected.Contains(current.Name))
            {
                current = Parent(current, metadataOf);
                continue;
            }

            if (passthroughSlots.Contains(current.Slot))
            {
                current = Parent(current, metadataOf);
                continue;
            }

            if (!isAmbiguous(current.Slot))
                break;

            current.Slot = targets[targetIndex];
            current.Category = BoneSlotVocabulary.SlotToCategory(current.Slot);
            targetIndex++;

            current = Parent(current, metadataOf);
        }
    }

    private static BoneMetadata? Parent(BoneMetadata bone, OrderedMap<string, BoneMetadata> metadataOf)
        => bone.ParentName != null && metadataOf.TryGetValue(bone.ParentName, out var p) ? p : null;

    /// <summary>
    /// Number each (slot, side) group 1..N from the root outward. Doing this from the hierarchy rather than from the
    /// digits in the name is what makes chains line up across rigs that number differently.
    /// </summary>
    private static void AssignOrdinals(OrderedMap<string, BoneMetadata> metadataOf)
    {
        var groups = new OrderedMap<string, List<BoneMetadata>>();

        foreach (var bone in metadataOf.Values)
        {
            if (bone.Slot == BoneSlot.Unknown)
                continue;
            var key = bone.Slot.ToValue() + "|" + bone.Side.ToValue();
            if (!groups.TryGetValue(key, out var group))
                groups[key] = group = new List<BoneMetadata>();
            group.Add(bone);
        }

        foreach (var group in groups.Values)
        {
            group.StableSort((a, b) =>
            {
                if (a.Depth != b.Depth) return a.Depth.CompareTo(b.Depth);
                // flat hierarchies tie on depth, so fall back to the leaf marker, the number in the name, then the name
                if (a.IsLeafName != b.IsLeafName) return a.IsLeafName ? 1 : -1;
                int aIndex = BoneNameTokenizer.ParseBoneName(a.Name).Index ?? 0;
                int bIndex = BoneNameTokenizer.ParseBoneName(b.Name).Index ?? 0;
                if (aIndex != bIndex) return aIndex.CompareTo(bIndex);
                return CultureInfo.InvariantCulture.CompareInfo.Compare(a.Name, b.Name, CompareOptions.None);
            });

            for (int i = 0; i < group.Count; i++)
                group[i].SlotOrdinal = i + 1;
        }
    }
}
