using MeshTopologyToolkit.Rigging.BoneMapping;

namespace MeshTopologyToolkit.Tests.Rigging.BoneMapping;

/// <summary>
/// BoneCategoryMapper is the exact-name safety net around the canonical slot pass. Input is built through
/// BoneChainResolver so the tests use the metadata the real pipeline produces.
/// </summary>
public class BoneCategoryMapperTests
{
    private static List<BoneMetadata> Metadata(params string[] names)
    {
        var bones = names.Select((name, i) => new RawBoneRecord(name, i == 0 ? null : names[i - 1])).ToList();
        return BoneChainResolver.BuildMetadata(bones);
    }

    [Fact]
    public void MatchesBonesTheTwoRigsNameIdentically()
    {
        var source = Metadata("spine_01", "spine_02", "custom_prop_a");
        var target = Metadata("spine_01", "custom_prop_a");

        var mappings = BoneCategoryMapper.MatchLooseNames(source, target, new OrderedMap<string, string>());

        Assert.Equal("spine_01", mappings["spine_01"]);
        Assert.Equal("custom_prop_a", mappings["custom_prop_a"]);
    }

    [Fact]
    public void MatchesAcrossSeparatorAndCaseDifferences()
    {
        var source = Metadata("tail_01", "tail_02");
        var target = Metadata("Tail.001", "Tail.002");

        var mappings = BoneCategoryMapper.MatchLooseNames(source, target, new OrderedMap<string, string>());

        Assert.Equal("tail_01", mappings["Tail.001"]);
        Assert.Equal("tail_02", mappings["Tail.002"]);
    }

    [Fact]
    public void WillNotPairALeftBoneWithARightOne()
    {
        var mappings = BoneCategoryMapper.MatchLooseNames(Metadata("wing_01_l"), Metadata("wing_01_r"), new OrderedMap<string, string>());
        Assert.Equal(0, mappings.Count);
    }

    [Fact]
    public void LeavesExistingMappingsAloneAndNeverHandsOutTheirSourceBonesTwice()
    {
        var source = Metadata("spine_01", "spine_02");
        var target = Metadata("spine_01", "spine_02");

        // the canonical slot pass already gave spine_01 away to a different target
        var existing = new OrderedMap<string, string> { ["spine_02"] = "spine_01" };
        var mappings = BoneCategoryMapper.MatchLooseNames(source, target, existing);

        Assert.Equal("spine_01", mappings["spine_02"]);
        // target spine_01 is left unmapped rather than taking spine_01 a second time
        Assert.False(mappings.ContainsKey("spine_01"));
        Assert.Equal(mappings.Count, new HashSet<string>(mappings.Values).Count);
    }

    [Fact]
    public void ExactPassMatchesOnlyLiteralNameAgreement()
    {
        var source = Metadata("tail_01", "tail_02");
        var target = Metadata("tail_01", "Tail.002");

        var mappings = BoneCategoryMapper.MatchExactNames(source, target, new OrderedMap<string, string>());

        Assert.Equal("tail_01", mappings["tail_01"]);
        Assert.False(mappings.ContainsKey("Tail.002"));
    }

    [Fact]
    public void HandlesEmptySkeletons()
    {
        var empty = new List<BoneMetadata>();
        Assert.Equal(0, BoneCategoryMapper.MatchExactNames(empty, empty, new OrderedMap<string, string>()).Count);
        Assert.Equal(0, BoneCategoryMapper.MatchLooseNames(empty, empty, new OrderedMap<string, string>()).Count);
    }
}
