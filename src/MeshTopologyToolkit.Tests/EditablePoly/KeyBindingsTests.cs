using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.EditablePoly.Input;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class KeyBindingsTests
{
    [Fact]
    public void DefaultsHaveNoConflicts()
    {
        Assert.Empty(KeyBindings.CreateDefault().FindConflicts());
    }

    [Theory]
    [InlineData(CommandIds.ToolMove, "W")]
    [InlineData(CommandIds.ViewTop, "T")]
    [InlineData(CommandIds.ViewFront, "F")]
    [InlineData(CommandIds.ViewLeft, "L")]
    [InlineData(CommandIds.ViewPerspective, "P")]
    [InlineData(CommandIds.ViewWireframe, "F3")]
    [InlineData(CommandIds.EditUndo, "Ctrl+Z")]
    public void DefaultsMatchThe3dsMaxKeys(string command, string gesture)
    {
        Assert.Equal(gesture, KeyBindings.CreateDefault().Primary(command));
    }

    [Fact]
    public void MergeReplacesAndUnbinds()
    {
        var overrides = new KeyBindings();
        overrides.Set(CommandIds.ToolMove, "M");
        overrides.Set(CommandIds.ViewGrid);
        var merged = KeyBindings.CreateDefault().Merge(overrides);
        Assert.Equal("M", merged.Primary(CommandIds.ToolMove));
        Assert.Empty(merged.Get(CommandIds.ViewGrid));
        Assert.Equal("Q", merged.Primary(CommandIds.ToolSelect));
    }

    [Fact]
    public void MergeDoesNotChangeTheOriginal()
    {
        var original = KeyBindings.CreateDefault();
        var overrides = new KeyBindings();
        overrides.Set(CommandIds.ToolMove, "M");
        original.Merge(overrides);
        Assert.Equal("W", original.Primary(CommandIds.ToolMove));
    }

    [Fact]
    public void ConflictsIgnoreCaseAndModifierOrder()
    {
        var b = new KeyBindings();
        b.Set("a", "Shift+Ctrl+P");
        b.Set("b", "ctrl+shift+p");
        b.Set("c", "Ctrl+P");
        var conflicts = b.FindConflicts();
        var conflict = Assert.Single(conflicts);
        Assert.Equal("Ctrl+Shift+P", conflict.Gesture);
        Assert.Equal(new[] { "a", "b" }, conflict.Commands);
    }

    [Fact]
    public void JsonRoundTrips()
    {
        var original = KeyBindings.CreateDefault();
        original.Set(CommandIds.ToolMove, "W", "Ctrl+M");
        var back = KeyBindings.FromJson(original.ToJson());
        foreach (var command in original.Commands)
            Assert.Equal(original.Get(command), back.Get(command));
    }

    [Fact]
    public void JsonAcceptsASingleTextOrAList()
    {
        var b = KeyBindings.FromJson("{ \"tool.move\": \"M\", \"tool.rotate\": [\"E\", \"Shift+E\"], \"view.grid\": [] }");
        Assert.Equal(new[] { "M" }, b.Get(CommandIds.ToolMove));
        Assert.Equal(new[] { "E", "Shift+E" }, b.Get(CommandIds.ToolRotate));
        Assert.Empty(b.Get(CommandIds.ViewGrid));
    }

    [Fact]
    public void JsonRejectsNonsense()
    {
        Assert.Throws<FormatException>(() => KeyBindings.FromJson("[1, 2]"));
        Assert.Throws<FormatException>(() => KeyBindings.FromJson("{ \"tool.move\": 5 }"));
    }

    [Fact]
    public void ConventionRejectsAnUpAxisThatIsNotCanonicalY()
    {
        Assert.Throws<ArgumentException>(() => new CoordinateConvention("bad", System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ, EulerOrder.XYZ, 1f, upAxis: 2));
    }

    [Fact]
    public void AllPresetsUseCanonicalYAsUp()
    {
        foreach (var preset in CoordinateConvention.Presets)
            Assert.Equal(System.Numerics.Vector3.UnitY, preset.AxisDirection(preset.UpAxis));
    }
}
