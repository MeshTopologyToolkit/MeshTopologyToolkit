using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Turns a raw bone name from any rig into structured tokens. Purely mechanical: splits and cleans names,
/// knows nothing about anatomy (that lives in <see cref="BoneSlotVocabulary"/>).
/// </summary>
public static class BoneNameTokenizer
{
    private const RegexOptions Opts = RegexOptions.CultureInvariant;

    // Rig namespace prefixes that appear as one glued-on chunk; stripped before tokenizing.
    private static readonly Regex GluedPrefixes = new Regex(@"^(mixamorig|valvebiped|bip001|bip01|ccbase|cc_base)[-_.\s]?", Opts | RegexOptions.IgnoreCase);

    // Shorter prefixes that only count when followed by a separator.
    private static readonly Regex SeparatedPrefixes = new Regex(@"^(def|org|mch|ctrl|bn|jnt|bone|armature|b|j)[-_.]", Opts | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> NoiseTokens = new HashSet<string>
    {
        "bone", "bones", "jnt", "joint", "joints", "def", "deform", "org", "mch",
        "f", "skin", "rig", "proximal", "intermediate", "distal",
    };

    private static readonly HashSet<string> LeftTokens = new HashSet<string> { "l", "lf", "lft", "left" };
    private static readonly HashSet<string> RightTokens = new HashSet<string> { "r", "rt", "rgt", "right" };
    private static readonly HashSet<string> LeafTokens = new HashSet<string> { "end", "tip", "leaf", "nub", "top" };

    private static readonly Dictionary<string, string[]> CompoundTokens = new Dictionary<string, string[]>
    {
        ["upperarm"] = new[] { "upper", "arm" },
        ["uparm"] = new[] { "up", "arm" },
        ["lowerarm"] = new[] { "lower", "arm" },
        ["loarm"] = new[] { "lo", "arm" },
        ["forearm"] = new[] { "fore", "arm" },
        ["upperleg"] = new[] { "upper", "leg" },
        ["upleg"] = new[] { "up", "leg" },
        ["lowerleg"] = new[] { "lower", "leg" },
        ["loleg"] = new[] { "lo", "leg" },
        ["upperchest"] = new[] { "upper", "chest" },
        ["toebase"] = new[] { "toe", "base" },
        ["collarbone"] = new[] { "collar", "bone" },
        ["headtop"] = new[] { "head", "top" },
        ["handthumb"] = new[] { "hand", "thumb" },
        ["handindex"] = new[] { "hand", "index" },
        ["handmiddle"] = new[] { "hand", "middle" },
        ["handring"] = new[] { "hand", "ring" },
        ["handpinky"] = new[] { "hand", "pinky" },
        ["indexfinger"] = new[] { "index", "finger" },
        ["middlefinger"] = new[] { "middle", "finger" },
        ["ringfinger"] = new[] { "ring", "finger" },
        ["pinkyfinger"] = new[] { "pinky", "finger" },
        ["thumbfinger"] = new[] { "thumb", "finger" },
    };

    private static readonly Regex CamelCase = new Regex("([a-z])([A-Z])", Opts);
    private static readonly Regex AcronymRun = new Regex("([A-Z]+)([A-Z][a-z])", Opts);
    private static readonly Regex LetterDigit = new Regex("([A-Za-z])([0-9])", Opts);
    private static readonly Regex DigitLetter = new Regex("([0-9])([A-Za-z])", Opts);
    private static readonly Regex NonAlnum = new Regex("[^a-z0-9]+", Opts);
    private static readonly Regex AllDigits = new Regex("^[0-9]+$", Opts);

    /// <summary>
    /// Split a raw bone name into lowercase word tokens. Handles separators, camelCase boundaries,
    /// acronym boundaries (LArm -> l arm) and letter/digit boundaries (Index1 -> index 1).
    /// </summary>
    private static List<string> SplitIntoTokens(string name)
    {
        var spaced = name;
        spaced = CamelCase.Replace(spaced, "$1 $2");
        spaced = AcronymRun.Replace(spaced, "$1 $2");
        spaced = LetterDigit.Replace(spaced, "$1 $2");
        spaced = DigitLetter.Replace(spaced, "$1 $2");
        spaced = spaced.ToLowerInvariant();

        var expanded = new List<string>();
        foreach (var token in NonAlnum.Split(spaced))
        {
            if (token.Length == 0)
                continue;
            if (CompoundTokens.TryGetValue(token, out var compound))
                expanded.AddRange(compound);
            else
                expanded.Add(token);
        }
        return expanded;
    }

    /// <summary>Strip rig namespaces and known prefixes. Maya/glTF namespaces ("Armature|mixamorig:Hips") keep only the last segment.</summary>
    private static string StripPrefixes(string boneName)
    {
        var segments = boneName.Split('|', ':');
        var lastSegment = segments[segments.Length - 1];

        var name = lastSegment.Length > 0 ? lastSegment : boneName;
        name = GluedPrefixes.Replace(name, string.Empty, 1);
        name = SeparatedPrefixes.Replace(name, string.Empty, 1);

        // if stripping left nothing behind, the "prefix" was the entire name - keep it
        if (name.Trim().Length == 0)
            return lastSegment.Length > 0 ? lastSegment : boneName;

        return name;
    }

    private static int ParseIndex(string digits)
        => long.TryParse(digits, out var v) ? (int)System.Math.Min(v, int.MaxValue) : int.MaxValue;

    /// <summary>Parse a bone name into tokens, side, numeric index and leaf marker.</summary>
    public static ParsedBoneName ParseBoneName(string boneName)
    {
        var tokens = SplitIntoTokens(StripPrefixes(boneName));

        var side = BoneSide.Unknown;
        int? index = null;
        bool isLeaf = false;
        var remaining = new List<string>();

        foreach (var token in tokens)
        {
            if (LeftTokens.Contains(token)) { side = BoneSide.Left; continue; }
            if (RightTokens.Contains(token)) { side = BoneSide.Right; continue; }
            if (LeafTokens.Contains(token)) { isLeaf = true; continue; }
            if (AllDigits.IsMatch(token))
            {
                // last numeric token wins: "f_index.01" -> 1, "Spine2" -> 2
                index = ParseIndex(token);
                continue;
            }
            if (NoiseTokens.Contains(token)) continue;
            remaining.Add(token);
        }

        return new ParsedBoneName(remaining, side, index, isLeaf);
    }

    /// <summary>
    /// Loose lookup key for comparing a bone name against a template table (MixamoMapper / RigifyMapper).
    /// "mixamorig:LeftForeArm" / "LeftForeArm" -> "leftforearm"; "DEF-thumb.01.L" / "DEF-thumb01L" -> "thumb1l".
    /// Unlike <see cref="ParseBoneName"/> this keeps side and index tokens.
    /// </summary>
    public static string NormalizedLookupKey(string boneName)
    {
        var tokens = SplitIntoTokens(StripPrefixes(boneName));
        var parts = new List<string>();
        foreach (var token in tokens)
        {
            if (NoiseTokens.Contains(token))
                continue;
            if (AllDigits.IsMatch(token))
            {
                // normalise numeric segments so "01" and "1" compare equal
                var trimmed = token.TrimStart('0');
                parts.Add(trimmed.Length == 0 ? "0" : trimmed);
            }
            else
            {
                parts.Add(token);
            }
        }
        return string.Concat(parts);
    }
}
