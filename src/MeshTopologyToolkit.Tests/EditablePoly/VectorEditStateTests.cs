using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using Xunit;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class VectorEditStateTests
{
    [Fact]
    public void UntouchedFieldsNeverCommit()
    {
        var s = new VectorEditState();
        var texts = s.Show(new Vector3(1.23456f, 2, 3));
        Assert.False(s.TryCommit(texts, out _));
    }

    [Fact]
    public void RoundingOnlyDifferenceIsNotAnEdit()
    {
        var s = new VectorEditState();
        s.Show(new Vector3(1.23456f, 0, 0));
        Assert.False(s.TryCommit(new[] { "1.235", "0", "0" }, out _));
        Assert.False(s.TryCommit(new[] { "1.2346", "0", "0" }, out _));
        Assert.True(s.TryCommit(new[] { "1.24", "0", "0" }, out _));
    }

    [Fact]
    public void RealEditCommitsAndKeepsPrecisionOfUntouchedFields()
    {
        var s = new VectorEditState();
        var texts = s.Show(new Vector3(1.23456f, 2, 3));
        texts[1] = "5";
        Assert.True(s.TryCommit(texts, out var v));
        Assert.Equal(new Vector3(1.23456f, 5, 3), v);
    }

    [Fact]
    public void InvalidTextRejectsTheWholeCommit()
    {
        var s = new VectorEditState();
        s.Show(new Vector3(1, 2, 3));
        Assert.False(s.TryCommit(new[] { "9", "abc", "3" }, out _));
        Assert.False(s.TryCommit(new[] { "NaN", "2", "3" }, out _));
    }

    [Fact]
    public void DecimalCommaIsAccepted()
    {
        var s = new VectorEditState();
        s.Show(Vector3.Zero);
        Assert.True(s.TryCommit(new[] { "1,5", "0", "0" }, out var v));
        Assert.Equal(1.5f, v.X);
    }

    [Fact]
    public void RevertTextsAreTheShownOnes()
    {
        var s = new VectorEditState();
        s.Show(new Vector3(1, 2, 3));
        Assert.Equal(new[] { "1", "2", "3" }, s.Shown);
        Assert.True(s.IsEdited(0, "7"));
        Assert.False(s.IsEdited(0, " 1 "));
    }
}
