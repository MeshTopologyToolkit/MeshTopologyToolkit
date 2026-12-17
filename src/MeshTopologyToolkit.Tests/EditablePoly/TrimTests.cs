using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class TrimTests
{
    private static TrimSheet Sheet() => new(new[] { 8, 16, 32, 64, 128, 256, 448 }, 1024, 8, 5.0f);

    private static PolyMesh Strip(float width, float height)
    {
        var positions = new[] { new Vector3(0, 0, 0), new Vector3(width, 0, 0), new Vector3(width, height, 0), new Vector3(0, height, 0) };
        return new PolyMesh(positions, new[] { new PolyFace(new[] { 0, 1, 2, 3 }) });
    }

    private static PolyMesh Box() => PrimitiveBuilder.Build(new BoxParams());
    private static readonly SubSelection None = SubSelection.Empty;

    private static bool Finite(PolyMesh m) => m.Faces.All(f => f.Uv.All(u => float.IsFinite(u.X) && float.IsFinite(u.Y)));

    [Fact]
    public void AssignPutsVInsideTheRowAndUSpansTheWidthInUnits()
    {
        var sheet = Sheet();
        var args = sheet.ToArguments();
        var result = TrimOps.Assign(Strip(2f, 0.3f), null, new TrimAssignment(0, 4), sheet, None);
        Assert.True(result.Success);
        var row = args.TrimRecepies[4];
        foreach (var uv in result.Mesh.Faces[0].Uv)
        {
            Assert.InRange(uv.Y, row.TexCoord.Y - 1e-5f, row.TexCoord.Y + row.TexCoordSize.Y + 1e-5f);
        }
        var us = result.Mesh.Faces[0].Uv.Select(u => u.X).ToList();
        Assert.Equal(2f * args.UnitsToUV.X, us.Max() - us.Min(), 1e-4f);
    }

    [Fact]
    public void AutoRowMatchesTheChartHeight()
    {
        var sheet = Sheet();
        var args = sheet.ToArguments();
        var result = TrimOps.Auto(Strip(2f, 0.3f), null, sheet, null, None);
        Assert.True(result.Success);
        var expected = args.FindMatchingRecepie(0.3f);
        var vs = result.Mesh.Faces[0].Uv.Select(u => u.Y).ToList();
        Assert.True(vs.Min() >= expected.TexCoord.Y - 1e-5f && vs.Max() <= expected.TexCoord.Y + expected.TexCoordSize.Y + 1e-5f);
    }

    [Fact]
    public void TallChartRunsAlongTheLongSide()
    {
        var sheet = Sheet();
        var a = TrimOps.Auto(Strip(0.3f, 2f), null, sheet, null, None).Mesh.Faces[0].Uv;
        var args = sheet.ToArguments();
        float spanU = a.Max(u => u.X) - a.Min(u => u.X);
        Assert.Equal(2f * args.UnitsToUV.X, spanU, 1e-4f);
    }

    [Fact]
    public void RotationAndFlipChangeTheUvs()
    {
        var sheet = Sheet();
        var assigned = TrimOps.Assign(Strip(2f, 0.3f), null, new TrimAssignment(0, 4), sheet, None);
        var flipped = TrimOps.Modify(assigned.Mesh, null, t => t with { FlipU = true }, sheet, None).Mesh;
        Assert.NotEqual(assigned.Mesh.Faces[0].Uv, flipped.Faces[0].Uv);
        Assert.Equal(assigned.Mesh.Faces[0].Uv.Select(u => u.Y).OrderBy(v => v), flipped.Faces[0].Uv.Select(u => u.Y).OrderBy(v => v));
        var rotated = TrimOps.Modify(assigned.Mesh, null, t => t with { Rotation = 1 }, sheet, None).Mesh;
        Assert.True(Finite(rotated));
        Assert.NotEqual(assigned.Mesh.Faces[0].Uv, rotated.Faces[0].Uv);
    }

    [Fact]
    public void ModifyNeedsAnAssignment()
    {
        Assert.False(TrimOps.Modify(Strip(1, 1), null, t => t, Sheet(), None).Success);
        Assert.False(TrimOps.Refit(Strip(1, 1), null, Sheet(), None).Success);
    }

    [Fact]
    public void AdjacentAssignmentsStayTwoCharts()
    {
        var box = Box();
        var sheet = Sheet();
        var one = TrimOps.Assign(box, new[] { 0 }, new TrimAssignment(0, 3), sheet, None).Mesh;
        var two = TrimOps.Assign(one, new[] { 1 }, new TrimAssignment(0, 3), sheet, None).Mesh;
        Assert.Equal(2, TrimCharts.Charts(two).Count);
        Assert.NotEqual(two.Faces[0].Trim!.Value.Group, two.Faces[1].Trim!.Value.Group);
    }

    [Fact]
    public void AutoOnBoxMakesSixFlatCharts()
    {
        var result = TrimOps.Auto(Box(), null, Sheet(), null, None);
        Assert.True(result.Success);
        Assert.Equal(6, TrimCharts.Charts(result.Mesh).Count);
        Assert.True(Finite(result.Mesh));
        Assert.Empty(result.Mesh.Validate());
    }

    [Fact]
    public void CylinderSideBecomesOneBandOfCircumferenceLength()
    {
        var cyl = PrimitiveBuilder.Build(new CylinderParams { Radius = 0.5f, Height = 1f, Sides = 12 });
        var sheet = Sheet();
        var args = sheet.ToArguments();
        var result = TrimOps.Auto(cyl, null, sheet, null, None);
        var sides = TrimCharts.Charts(result.Mesh).OrderByDescending(c => c.Faces.Count).First();
        Assert.True(sides.Faces.Count >= 12);
        var us = sides.Faces.SelectMany(f => result.Mesh.Faces[f].Uv).Select(u => u.X).ToList();
        float expected = 12 * 2f * 0.5f * MathF.Sin(MathF.PI / 12f); // polygon perimeter
        Assert.Equal(expected * args.UnitsToUV.X, us.Max() - us.Min(), 2e-3f);
    }

    [Fact]
    public void AssignmentsSurviveSlicingAndRefitIsFinite()
    {
        var sheet = Sheet();
        var assigned = TrimOps.Assign(Strip(2f, 0.5f), null, new TrimAssignment(0, 3), sheet, None).Mesh;
        var sliced = SliceOps.Slice(assigned, Vector3.UnitX, 1f);
        Assert.True(sliced.Success);
        Assert.Equal(2, sliced.Mesh.Faces.Count);
        Assert.All(sliced.Mesh.Faces, f => Assert.NotNull(f.Trim));
        Assert.Single(TrimCharts.Charts(sliced.Mesh));
        var refit = TrimOps.Refit(sliced.Mesh, null, sheet, None).Mesh;
        Assert.True(Finite(refit));
        var row = sheet.ToArguments().TrimRecepies[3];
        Assert.All(refit.Faces.SelectMany(f => f.Uv), u => Assert.InRange(u.Y, row.TexCoord.Y - 1e-5f, row.TexCoord.Y + row.TexCoordSize.Y + 1e-5f));
    }

    [Fact]
    public void CutBevelsSplitsASmallPanelAtTheBevelLine()
    {
        var sheet = Sheet();
        var args = sheet.ToArguments();
        var row = args.TrimRecepies[3]; // 64 px, about 0.31 m: a 0.1 m panel is much smaller than its row
        var assigned = TrimOps.Assign(Strip(3f, 0.1f), null, new TrimAssignment(0, 3), sheet, None).Mesh;
        var cut = TrimOps.CutBevels(assigned, null, sheet, None);
        Assert.True(cut.Success);
        Assert.Equal(2, cut.Mesh.Faces.Count);
        Assert.Empty(cut.Mesh.Validate());
        Assert.All(cut.Mesh.Faces, f => Assert.True(f.Trim!.Value.CutBevels));
        Assert.True(Finite(cut.Mesh));
        Assert.Equal(assigned.Bounds.Min, cut.Mesh.Bounds.Min);
        Assert.Equal(assigned.Bounds.Max, cut.Mesh.Bounds.Max);
        Assert.Contains(cut.Mesh.Positions, p => MathF.Abs(p.Y - 0.05f) < 1e-4f);
        var vs = cut.Mesh.Faces.SelectMany(f => f.Uv).Select(u => u.Y).ToList();
        Assert.True(vs.Min() >= row.TexCoord.Y - 1e-5f && vs.Max() <= row.TexCoord.Y + row.TexCoordSize.Y + 1e-5f);
    }

    [Fact]
    public void CutBevelsLeavesAPanelBiggerThanItsRowUncut()
    {
        var sheet = Sheet();
        var assigned = TrimOps.Assign(Strip(3f, 0.9f), null, new TrimAssignment(0, 3), sheet, None).Mesh;
        var cut = TrimOps.CutBevels(assigned, null, sheet, None);
        Assert.True(cut.Success);
        Assert.Single(cut.Mesh.Faces);
        Assert.True(cut.Mesh.Faces[0].Trim!.Value.CutBevels);
    }

    [Fact]
    public void ClearRemovesAssignmentsOnly()
    {
        var sheet = Sheet();
        var assigned = TrimOps.Auto(Box(), null, sheet, null, None).Mesh;
        var cleared = TrimOps.Clear(assigned, null, None).Mesh;
        Assert.All(cleared.Faces, f => Assert.Null(f.Trim));
        Assert.Equal(assigned.Positions, cleared.Positions);
    }

    [Fact]
    public void SceneFileKeepsTrimSettingsSheetAndMaterialTexture()
    {
        var doc = new PolyDocument();
        var obj = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        doc.SetTrimSheet(Sheet());
        Assert.Equal(2, doc.TrimMaterialId);
        var mapped = TrimOps.Auto(doc.Objects.First().Mesh, null, doc.TrimSheet!, null, None).Mesh;
        doc.ReplaceMesh(obj.Id, mapped, None, "Trim");
        string path = Path.Combine(Path.GetTempPath(), "trimtest-" + Guid.NewGuid().ToString("N") + PolySceneSerializer.Extension);
        try
        {
            PolySceneSerializer.Save(doc, path);
            var loaded = PolySceneSerializer.Load(path);
            Assert.NotNull(loaded.TrimSheet);
            Assert.True(loaded.TrimSheet!.SameLayout(Sheet()));
            Assert.Equal(doc.Objects.First().Mesh.Faces.Select(f => f.Trim), loaded.Objects.First().Mesh.Faces.Select(f => f.Trim));
            Assert.Equal(doc.Objects.First().Mesh.Faces[0].Uv, loaded.Objects.First().Mesh.Faces[0].Uv);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void OldSceneFilesWithoutTrimStillLoad()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var json = PolySceneSerializer.Serialize(doc);
        Assert.DoesNotContain("trim", json);
        var loaded = PolySceneSerializer.Deserialize(json);
        Assert.Null(loaded.TrimSheet);
        Assert.All(loaded.Objects[0].Mesh.Faces, f => Assert.Null(f.Trim));
    }

    [Fact]
    public void SetTrimSheetCreatesTheMaterialAndIsUndoable()
    {
        var doc = new PolyDocument();
        doc.SetTrimSheet(Sheet());
        Assert.NotNull(doc.TrimSheet);
        Assert.Equal(PolyDocument.TrimMaterialName, doc.Materials[doc.TrimMaterialId - 1].Name);
        Assert.True(doc.Undo());
        Assert.Null(doc.TrimSheet);
        Assert.Single(doc.Materials);
        Assert.Equal(0, doc.TrimMaterialId);
    }
}
