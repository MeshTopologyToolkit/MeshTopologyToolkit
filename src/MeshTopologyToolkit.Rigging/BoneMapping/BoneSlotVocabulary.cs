namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// The synonym table that turns tokenized bone names into canonical joint slots. A declarative, ordered rule list:
/// first match wins, so compound forms ("fore" + "arm") sit above bare fallbacks (a lone "arm").
/// Genuinely ambiguous names ("shoulder", "leg") are best guesses that <see cref="BoneChainResolver"/> may override.
/// </summary>
public static class BoneSlotVocabulary
{
    private sealed class SlotRule
    {
        public BoneSlot Slot;
        public string[]? All;          // every one of these tokens must be present
        public string[]? Any;          // at least one of these tokens must be present
        public bool RequireSide;       // only matches when the bone has a known left/right side
        public bool ForbidSide;        // only matches when the bone has no left/right side
    }

    // A single rejected token disqualifies a bone: twist/IK/prop bones must never be mapped onto real joints.
    private static readonly HashSet<string> RejectedTokens = new HashSet<string>
    {
        "twist", "roll", "helper", "ik", "fk", "pole", "target", "ctrl", "control",
        "attach", "prop", "weapon", "socket", "camera", "ground", "marker", "tag",
        "adj", "corrective", "wrinkle", "root", "cog", "reference",
        "eye", "eyelid", "pupil", "jaw", "tongue", "teeth", "muzzle", "nose", "brow",
        "cheek", "lip", "chin", "ear", "horn", "breast", "belly",
        "cloth", "hair", "skirt", "cape", "coat", "tassel", "buckle",
    };

    private static SlotRule Rule(BoneSlot slot, string[]? all = null, string[]? any = null, bool requireSide = false, bool forbidSide = false)
        => new SlotRule { Slot = slot, All = all, Any = any, RequireSide = requireSide, ForbidSide = forbidSide };

    private static readonly SlotRule[] SlotRules =
    {
        // Fingers, before Hand: "LeftHandIndex1" carries both "hand" and "index". All finger rules require a side.
        Rule(BoneSlot.FingerThumb, any: new[] { "thumb" }, requireSide: true),
        Rule(BoneSlot.FingerIndex, any: new[] { "index", "pointer" }, requireSide: true),
        Rule(BoneSlot.FingerMiddle, any: new[] { "middle", "mid" }, requireSide: true),
        Rule(BoneSlot.FingerRing, any: new[] { "ring" }, requireSide: true),
        Rule(BoneSlot.FingerPinky, any: new[] { "pinky", "pink", "little", "small" }, requireSide: true),

        // Arm segments. Compound forms first so "upper arm" never falls through to the bare "arm" rule.
        Rule(BoneSlot.LowerArm, all: new[] { "fore", "arm" }),
        Rule(BoneSlot.LowerArm, all: new[] { "lower", "arm" }),
        Rule(BoneSlot.LowerArm, all: new[] { "lo", "arm" }),
        Rule(BoneSlot.LowerArm, any: new[] { "elbow", "ulna", "radius" }),
        Rule(BoneSlot.UpperArm, all: new[] { "upper", "arm" }),
        Rule(BoneSlot.UpperArm, all: new[] { "up", "arm" }),
        Rule(BoneSlot.UpperArm, any: new[] { "humerus", "shldr" }),

        // Leg segments
        Rule(BoneSlot.Thigh, all: new[] { "upper", "leg" }),
        Rule(BoneSlot.Thigh, all: new[] { "up", "leg" }),
        Rule(BoneSlot.Thigh, any: new[] { "thigh", "femur" }),
        Rule(BoneSlot.Thigh, any: new[] { "hip" }, requireSide: true), // "hip_l" is a thigh
        Rule(BoneSlot.Calf, all: new[] { "lower", "leg" }),
        Rule(BoneSlot.Calf, all: new[] { "lo", "leg" }),
        Rule(BoneSlot.Calf, any: new[] { "calf", "shin", "knee", "tibia", "fibula" }),

        // Limb terminals. Ball before Foot so "ToeBase" is not read as a foot.
        Rule(BoneSlot.Ball, all: new[] { "toe", "base" }),
        Rule(BoneSlot.Ball, any: new[] { "ball", "toe", "toes" }),
        Rule(BoneSlot.Foot, any: new[] { "foot", "feet", "ankle" }),
        Rule(BoneSlot.Hand, any: new[] { "hand", "wrist", "palm" }),

        // Shoulder girdle. "shoulder" defaults to the clavicle; DAZ's "shldr" is caught by the UpperArm rule above.
        Rule(BoneSlot.Clavicle, any: new[] { "clavicle", "collar", "scapula", "shoulder" }),

        // Torso and head
        Rule(BoneSlot.Head, any: new[] { "head", "skull" }),
        Rule(BoneSlot.Neck, any: new[] { "neck" }),
        Rule(BoneSlot.Spine, all: new[] { "upper", "chest" }),
        Rule(BoneSlot.Spine, any: new[] { "spine", "chest", "torso", "abdomen", "ribcage", "waist" }),
        Rule(BoneSlot.Pelvis, any: new[] { "pelvis", "hips" }),
        Rule(BoneSlot.Pelvis, any: new[] { "hip" }, forbidSide: true),

        // Non-humanoid chains
        Rule(BoneSlot.Tail, any: new[] { "tail" }),
        Rule(BoneSlot.Wing, any: new[] { "wing", "feather", "pinion" }),

        // Bare fallbacks, lowest priority. Mixamo names the upper arm "LeftArm" and the calf "LeftLeg";
        // the hierarchy pass corrects rigs that mean otherwise.
        Rule(BoneSlot.UpperArm, any: new[] { "arm" }),
        Rule(BoneSlot.Calf, any: new[] { "leg" }),
    };

    /// <summary>Resolve a parsed bone name to a canonical slot.</summary>
    /// <param name="parsed">Output of <see cref="BoneNameTokenizer.ParseBoneName"/>.</param>
    /// <param name="effectiveSide">The bone's side after hierarchy inheritance, which can be more informative than its own name.</param>
    public static BoneSlot ResolveSlot(ParsedBoneName parsed, BoneSide effectiveSide)
    {
        var tokens = new HashSet<string>(parsed.Tokens);

        foreach (var token in tokens)
            if (RejectedTokens.Contains(token))
                return BoneSlot.Unknown;

        bool hasSide = effectiveSide == BoneSide.Left || effectiveSide == BoneSide.Right;

        foreach (var rule in SlotRules)
        {
            if (rule.RequireSide && !hasSide) continue;
            if (rule.ForbidSide && hasSide) continue;
            if (rule.All != null && !rule.All.All(tokens.Contains)) continue;
            if (rule.Any != null && !rule.Any.Any(tokens.Contains)) continue;
            return rule.Slot;
        }

        return BoneSlot.Unknown;
    }

    /// <summary>Legacy <see cref="BoneCategory"/> for each slot.</summary>
    public static BoneCategory SlotToCategory(BoneSlot slot) => slot switch
    {
        BoneSlot.Pelvis or BoneSlot.Spine or BoneSlot.Neck or BoneSlot.Head => BoneCategory.Torso,
        BoneSlot.Clavicle or BoneSlot.UpperArm or BoneSlot.LowerArm or BoneSlot.Hand => BoneCategory.Arms,
        BoneSlot.Thigh or BoneSlot.Calf or BoneSlot.Foot or BoneSlot.Ball => BoneCategory.Legs,
        BoneSlot.FingerThumb or BoneSlot.FingerIndex or BoneSlot.FingerMiddle or BoneSlot.FingerRing or BoneSlot.FingerPinky => BoneCategory.Hands,
        BoneSlot.Tail => BoneCategory.Tail,
        BoneSlot.Wing => BoneCategory.Wings,
        _ => BoneCategory.Unknown,
    };

    /// <summary>Slots whose length varies a lot between rigs and should be paired proportionally.</summary>
    public static bool IsProportionalChainSlot(BoneSlot slot)
        => slot == BoneSlot.Spine || slot == BoneSlot.Tail || slot == BoneSlot.Wing;

    public static bool IsFingerSlot(BoneSlot slot)
        => slot == BoneSlot.FingerThumb || slot == BoneSlot.FingerIndex || slot == BoneSlot.FingerMiddle
        || slot == BoneSlot.FingerRing || slot == BoneSlot.FingerPinky;

    /// <summary>Slots the arm hierarchy pass is allowed to overwrite; anything else was named confidently enough to trust.</summary>
    public static bool IsArmAmbiguousSlot(BoneSlot slot)
        => slot == BoneSlot.Unknown || slot == BoneSlot.Clavicle || slot == BoneSlot.UpperArm || slot == BoneSlot.LowerArm;

    public static bool IsLegAmbiguousSlot(BoneSlot slot)
        => slot == BoneSlot.Unknown || slot == BoneSlot.Thigh || slot == BoneSlot.Calf;
}
