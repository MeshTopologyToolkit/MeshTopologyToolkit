using MeshTopologyToolkit.Rigging.Retargeting;

namespace MeshTopologyToolkit.Tests.Rigging.BoneMapping;

public class HumanChainConfigTests
{
    [Fact]
    public void BuildsBothSidesOfAMappingAndLeavesUnmappedBonesEmpty()
    {
        // other rig -> Mesh2Motion. head_leaf is mapped but head is not
        var mapping = new List<KeyValuePair<string, string>>
        {
            new("Hips", "pelvis"),
            new("HeadTop_End", "head_leaf"),
            new("Neck", "neck_01"),
        };

        var (mesh2Motion, other) = HumanChainConfig.BuildMappedChainConfigs(mapping);

        Assert.Equal(new[] { "pelvis" }, mesh2Motion["pelvis"]);
        Assert.Equal(new[] { "Hips" }, other["pelvis"]);

        // 'head' must not count as mapped just because 'head_leaf' is
        Assert.Equal(new[] { "neck_01", "" }, mesh2Motion["head"]);
        Assert.Equal(new[] { "Neck", "" }, other["head"]);

        Assert.Equal(new[] { "", "", "" }, mesh2Motion["armL"]);
    }

    [Fact]
    public void DoesNotMutateTheMasterTables()
    {
        HumanChainConfig.BuildMappedChainConfigs(new[] { new KeyValuePair<string, string>("Hips", "pelvis") });
        Assert.Equal(new[] { "upperarm_l", "lowerarm_l", "hand_l" }, HumanChainConfig.Mesh2MotionConfig["armL"]);
    }

    [Fact]
    public void FirstMappingWinsWhenTwoRigBonesShareASource()
    {
        var mapping = new[]
        {
            new KeyValuePair<string, string>("First", "pelvis"),
            new KeyValuePair<string, string>("Second", "pelvis"),
        };
        var (_, other) = HumanChainConfig.BuildMappedChainConfigs(mapping);
        Assert.Equal(new[] { "First" }, other["pelvis"]);
    }
}
