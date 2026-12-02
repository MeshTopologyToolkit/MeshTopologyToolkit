namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>Bone categories for grouping bones by anatomical area.</summary>
public enum BoneCategory { Torso, Arms, Hands, Legs, Wings, Tail, Unknown }

/// <summary>
/// Side of the body a bone belongs to. Unknown means the name carried no side information, which differs from
/// Center (deliberately on the midline). Side inheritance only fills in Unknown, never overwrites Center.
/// </summary>
public enum BoneSide { Left, Right, Center, Unknown }

/// <summary>Canonical humanoid joint slots. Every bone is resolved to one, so mapping is a lookup on (slot, side, ordinal).</summary>
public enum BoneSlot
{
    Pelvis, Spine, Neck, Head, Clavicle, UpperArm, LowerArm, Hand, Thigh, Calf, Foot, Ball,
    FingerThumb, FingerIndex, FingerMiddle, FingerRing, FingerPinky, Tail, Wing, Unknown
}

public static class BoneTypeExtensions
{
    /// <summary>The string form used by the TypeScript original (also used in "slot|side" group keys).</summary>
    public static string ToValue(this BoneSlot slot) => slot switch
    {
        BoneSlot.Pelvis => "pelvis",
        BoneSlot.Spine => "spine",
        BoneSlot.Neck => "neck",
        BoneSlot.Head => "head",
        BoneSlot.Clavicle => "clavicle",
        BoneSlot.UpperArm => "upperarm",
        BoneSlot.LowerArm => "lowerarm",
        BoneSlot.Hand => "hand",
        BoneSlot.Thigh => "thigh",
        BoneSlot.Calf => "calf",
        BoneSlot.Foot => "foot",
        BoneSlot.Ball => "ball",
        BoneSlot.FingerThumb => "finger.thumb",
        BoneSlot.FingerIndex => "finger.index",
        BoneSlot.FingerMiddle => "finger.middle",
        BoneSlot.FingerRing => "finger.ring",
        BoneSlot.FingerPinky => "finger.pinky",
        BoneSlot.Tail => "tail",
        BoneSlot.Wing => "wing",
        _ => "unknown",
    };

    public static string ToValue(this BoneSide side) => side switch
    {
        BoneSide.Left => "left",
        BoneSide.Right => "right",
        BoneSide.Center => "center",
        _ => "unknown",
    };

    public static string ToValue(this BoneCategory category) => category switch
    {
        BoneCategory.Torso => "torso",
        BoneCategory.Arms => "arms",
        BoneCategory.Hands => "hands",
        BoneCategory.Legs => "legs",
        BoneCategory.Wings => "wings",
        BoneCategory.Tail => "tail",
        _ => "unknown",
    };
}

/// <summary>Metadata extracted from a bone name plus its place in the skeleton hierarchy.</summary>
public sealed class BoneMetadata
{
    public string Name { get; set; } = string.Empty;
    /// <summary>Loose lookup key for matching against template tables.</summary>
    public string NormalizedName { get; set; } = string.Empty;
    public BoneSide Side { get; set; }
    public BoneCategory Category { get; set; }
    /// <summary>Name of the parent bone, null if this bone has no bone parent.</summary>
    public string? ParentName { get; set; }
    /// <summary>Distance from the root bone (root = 0).</summary>
    public int Depth { get; set; }
    public List<string> ChildrenNames { get; set; } = new List<string>();
    public BoneSlot Slot { get; set; }
    /// <summary>1-based position within its (slot, side) chain; 0 until resolved.</summary>
    public int SlotOrdinal { get; set; }
    /// <summary>Name carried an end/tip/leaf/nub marker.</summary>
    public bool IsLeafName { get; set; }
}

/// <summary>A bone name and its parent's name (null when it has none), the plain input of <see cref="BoneChainResolver"/>.</summary>
public sealed record RawBoneRecord(string Name, string? ParentName);

/// <summary>Result of <see cref="BoneNameTokenizer.ParseBoneName"/>.</summary>
public sealed class ParsedBoneName
{
    public ParsedBoneName(List<string> tokens, BoneSide side, int? index, bool isLeaf)
    {
        Tokens = tokens; Side = side; Index = index; IsLeaf = isLeaf;
    }

    /// <summary>Canonical lowercase word tokens, prefixes and side/index removed.</summary>
    public List<string> Tokens { get; }
    /// <summary>Unknown when the name carried no side marker.</summary>
    public BoneSide Side { get; }
    /// <summary>Numeric segment index found in the name, null if absent.</summary>
    public int? Index { get; }
    /// <summary>Name carried an end/tip/leaf/nub marker.</summary>
    public bool IsLeaf { get; }
}

/// <summary>Which known rig template a target skeleton follows.</summary>
public enum TargetBoneMappingType { Mixamo, Rigify, Mesh2Motion, Custom, None }
