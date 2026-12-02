using MeshTopologyToolkit.Rigging.BoneMapping;

namespace MeshTopologyToolkit.Tests.Rigging.BoneMapping;

public class BoneNameTokenizerTests
{
    private static string[] Tokens(string name) => BoneNameTokenizer.ParseBoneName(name).Tokens.ToArray();

    [Fact]
    public void SplitsCamelCaseSeparatorsAndLetterDigitBoundaries()
    {
        Assert.Equal(new[] { "hand", "index" }, Tokens("LeftHandIndex1"));
        Assert.Equal(new[] { "upper", "arm" }, Tokens("upperarm_l"));
        Assert.Equal(new[] { "upper", "arm" }, Tokens("DEF-upper_arm.L"));
        Assert.Equal(new[] { "shldr" }, Tokens("lShldr"));
    }

    [Fact]
    public void StripsRigNamespacesAndPrefixes()
    {
        Assert.Equal(new[] { "hips" }, Tokens("mixamorig:Hips"));
        Assert.Equal(new[] { "hips" }, Tokens("mixamorigHips"));
        Assert.Equal(new[] { "foot" }, Tokens("Armature|mixamorig:LeftFoot"));
        Assert.Equal(new[] { "upper", "arm" }, Tokens("CC_Base_L_Upperarm"));
        Assert.Equal(new[] { "upper", "arm" }, Tokens("Bip01 L UpperArm"));
    }

    [Fact]
    public void NeverMistakesATrailingLetterForASideMarker()
    {
        var shoulder = BoneNameTokenizer.ParseBoneName("shoulder");
        Assert.Equal(new[] { "shoulder" }, shoulder.Tokens);
        Assert.Equal(BoneSide.Unknown, shoulder.Side);

        var tail = BoneNameTokenizer.ParseBoneName("tail_01");
        Assert.Equal(new[] { "tail" }, tail.Tokens);
        Assert.Equal(BoneSide.Unknown, tail.Side);
        Assert.Equal(1, tail.Index);
    }

    [Fact]
    public void ReadsTheSideOnlyFromAStandaloneToken()
    {
        Assert.Equal(BoneSide.Left, BoneNameTokenizer.ParseBoneName("LeftArm").Side);
        Assert.Equal(BoneSide.Right, BoneNameTokenizer.ParseBoneName("hand_r").Side);
        Assert.Equal(BoneSide.Right, BoneNameTokenizer.ParseBoneName("DEF-f_index.01.R").Side);
        Assert.Equal(BoneSide.Left, BoneNameTokenizer.ParseBoneName("lCollar").Side);
        Assert.Equal(BoneSide.Unknown, BoneNameTokenizer.ParseBoneName("spine_02").Side);
    }

    [Fact]
    public void ExtractsSegmentIndicesAndLeafMarkers()
    {
        Assert.Equal(2, BoneNameTokenizer.ParseBoneName("spine_02").Index);
        Assert.Equal(3, BoneNameTokenizer.ParseBoneName("LeftHandThumb3").Index);

        var leaf = BoneNameTokenizer.ParseBoneName("thumb_04_leaf_l");
        Assert.Equal(4, leaf.Index);
        Assert.True(leaf.IsLeaf);
        Assert.Equal(new[] { "thumb" }, leaf.Tokens);

        Assert.True(BoneNameTokenizer.ParseBoneName("HeadTop_End").IsLeaf);
        Assert.True(BoneNameTokenizer.ParseBoneName("LeftToe_End").IsLeaf);
        Assert.False(BoneNameTokenizer.ParseBoneName("head").IsLeaf);
    }

    [Fact]
    public void KeepsANameThatIsNothingButAPrefix()
    {
        Assert.NotEmpty(BoneNameTokenizer.ParseBoneName("mixamorig").Tokens);
    }

    [Fact]
    public void LookupKeyCollapsesMixamoPrefixVariations()
    {
        Assert.Equal("leftforearm", BoneNameTokenizer.NormalizedLookupKey("mixamorig:LeftForeArm"));
        Assert.Equal("leftforearm", BoneNameTokenizer.NormalizedLookupKey("mixamorigLeftForeArm"));
        Assert.Equal("leftforearm", BoneNameTokenizer.NormalizedLookupKey("LeftForeArm"));
    }

    [Fact]
    public void LookupKeyCollapsesRigifySeparatorAndLeadingZeroVariations()
    {
        Assert.Equal("upperarml", BoneNameTokenizer.NormalizedLookupKey("DEF-upper_arm.L"));
        Assert.Equal("upperarml", BoneNameTokenizer.NormalizedLookupKey("DEF-upper_armL"));
        Assert.Equal("thumb1l", BoneNameTokenizer.NormalizedLookupKey("DEF-thumb.01.L"));
        Assert.Equal("thumb1l", BoneNameTokenizer.NormalizedLookupKey("DEF-thumb01L"));
        Assert.Equal("spine1", BoneNameTokenizer.NormalizedLookupKey("DEF-spine.001"));
        Assert.Equal("spine1", BoneNameTokenizer.NormalizedLookupKey("DEF-spine001"));
    }

    [Fact]
    public void LookupKeyKeepsSideAndIndex()
    {
        Assert.Equal("leftupleg", BoneNameTokenizer.NormalizedLookupKey("LeftUpLeg"));
        Assert.Equal("uplegl", BoneNameTokenizer.NormalizedLookupKey("upleg_l"));
    }
}
