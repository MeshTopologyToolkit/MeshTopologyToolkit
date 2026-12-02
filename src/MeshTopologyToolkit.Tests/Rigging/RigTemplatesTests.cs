using MeshTopologyToolkit.Rigging.Templates;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Rigging;

public class RigTemplatesTests
{
    private readonly ITestOutputHelper _output;
    public RigTemplatesTests(ITestOutputHelper output) => _output = output;

    public static IEnumerable<object[]> AllTypes() => Enum.GetValues<SkeletonType>().Select(_ => new object[] { _ });

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void TemplateLoads(SkeletonType type)
    {
        var scene = RigTemplates.LoadSkeleton(type);
        var nodes = scene.VisitAllChildren().ToList();
        Assert.NotEmpty(nodes);
        var tracking = RigConfig.For(type).PositionTrackingBoneName;
        Assert.Contains(nodes, n => n.Name == tracking);
    }

    [Fact]
    public void DumpHuman()
    {
        var scene = RigTemplates.LoadSkeleton(SkeletonType.Human);
        void Dump(Node n, int d)
        {
            var t = n.Transform.ToTRS();
            _output.WriteLine($"{new string(' ', d * 2)}{n.Name} T={t.Translation} S={t.Scale} R={t.Rotation}");
            foreach (var c in n.Children) Dump(c, d + 1);
        }
        Dump(scene, 0);
    }
}
