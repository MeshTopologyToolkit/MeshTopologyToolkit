using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class BackdropTests
{
    private static readonly Matrix4x4 FrontView = Matrix4x4.CreateLookAt(new Vector3(0, 0, 5), Vector3.Zero, Vector3.UnitY);
    private static readonly Matrix4x4 Ortho = Matrix4x4.CreateOrthographic(8f, 8f, 0.1f, 100f);

    private static BackdropLayer Layer(int w, int h) => new(new DecodedImage(w, h, new byte[w * h * 4]));

    [Fact]
    public void SizeByWidthKeepsTheAspectRatio()
    {
        var size = BackdropGeometry.SizeFor(200, 100, byWidth: true, 4f);
        Assert.Equal(4f, size.X, 4);
        Assert.Equal(2f, size.Y, 4);
        var byHeight = BackdropGeometry.SizeFor(200, 100, byWidth: false, 3f);
        Assert.Equal(6f, byHeight.X, 4);
        Assert.Equal(3f, byHeight.Y, 4);
    }

    [Fact]
    public void WorldCornersFollowSizeAndOffset()
    {
        var layer = Layer(200, 100);
        layer.Size = new Vector2(2f, 1f);
        var (corners, _) = BackdropGeometry.Build(layer, FrontView, Ortho, 1f);
        // The view spans 8 units over 2 NDC units: 1 unit is 0.25 NDC.
        Assert.Equal(-0.25f, corners[0].X, 4);
        Assert.Equal(-0.125f, corners[0].Y, 4);
        Assert.Equal(0.25f, corners[3].X, 4);
        Assert.Equal(0.125f, corners[3].Y, 4);

        layer.Offset = new Vector2(2f, 4f);
        var (moved, _) = BackdropGeometry.Build(layer, FrontView, Ortho, 1f);
        Assert.Equal(0.5f - 0.25f, moved[0].X, 4);
        Assert.Equal(1f - 0.125f, moved[0].Y, 4);
    }

    [Fact]
    public void ScreenFitKeepsTheImageAspectInsideTheViewport()
    {
        var layer = Layer(200, 100);
        layer.ScreenFit = true;
        // A 1:1 viewport: the 2:1 image fills the width and half the height.
        var (square, _) = BackdropGeometry.Build(layer, Matrix4x4.Identity, Matrix4x4.Identity, 1f);
        Assert.Equal(1f, square[3].X, 4);
        Assert.Equal(0.5f, square[3].Y, 4);
        // A wide 4:1 viewport: the image fills the height and half the width.
        var (wide, _) = BackdropGeometry.Build(layer, Matrix4x4.Identity, Matrix4x4.Identity, 4f);
        Assert.Equal(1f, wide[3].Y, 4);
        Assert.Equal(0.5f, wide[3].X, 4);
    }

    [Fact]
    public void FlipsSwapTheTextureCorners()
    {
        var layer = Layer(10, 10);
        var (_, plain) = BackdropGeometry.Build(layer, FrontView, Ortho, 1f);
        Assert.Equal(new Vector2(0, 1), plain[0]);
        Assert.Equal(new Vector2(1, 0), plain[3]);
        layer.FlipX = true;
        var (_, flippedX) = BackdropGeometry.Build(layer, FrontView, Ortho, 1f);
        Assert.Equal(new Vector2(1, 1), flippedX[0]);
        layer.FlipY = true;
        var (_, both) = BackdropGeometry.Build(layer, FrontView, Ortho, 1f);
        Assert.Equal(new Vector2(1, 0), both[0]);
    }

    [Fact]
    public void NeutralAdjustmentsChangeNothing()
    {
        var c = new Vector3(0.2f, 0.5f, 0.9f);
        var r = BackdropGeometry.Adjust(c, 1f, 1f, 0f);
        Assert.True(Vector3.Distance(c, r) < 1e-5f);
    }

    [Fact]
    public void ZeroSaturationGivesGreyAndContrastPushesAwayFromMidGrey()
    {
        var grey = BackdropGeometry.Adjust(new Vector3(1f, 0f, 0f), 1f, 0f, 0f);
        Assert.Equal(grey.X, grey.Y, 5);
        Assert.Equal(grey.Y, grey.Z, 5);
        var stronger = BackdropGeometry.Adjust(new Vector3(0.6f), 2f, 1f, 0f);
        Assert.True(stronger.X > 0.6f);
        var brighter = BackdropGeometry.Adjust(new Vector3(0.3f), 1f, 1f, 0.2f);
        Assert.Equal(0.5f, brighter.X, 5);
    }

    [Fact]
    public void BackdropsRoundTripThroughTheSceneFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "backdrop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var image = Path.Combine(dir, "ref", "front.png");
            var doc = new PolyDocument();
            var front = new ViewBackdrop(image, BackdropSizeBy.Width, 3.5f, new Vector2(0.5f, -1f), 0.6f, 1.4f, 0.3f, 0.1f, true, false, false);
            doc.SetBackdrop("Front", front);
            var elsewhere = Path.Combine(Path.GetTempPath(), "backdrop-elsewhere-" + Guid.NewGuid().ToString("N"), "else.jpg");
            doc.SetBackdrop("User", new ViewBackdrop(elsewhere));
            var file = Path.Combine(dir, "scene.polyscene.json");
            PolySceneSerializer.Save(doc, file);

            var json = File.ReadAllText(file);
            Assert.Contains("\"ref/front.png\"", json);

            var loaded = PolySceneSerializer.Load(file);
            Assert.NotNull(loaded.Backdrops);
            Assert.Equal(front, loaded.Backdrops!["Front"]);
            Assert.Equal(Path.GetFullPath(elsewhere), Path.GetFullPath(loaded.Backdrops["Perspective"].Path));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void FilesWithoutBackdropsStillLoad()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var loaded = PolySceneSerializer.Deserialize(PolySceneSerializer.Serialize(doc));
        Assert.True(loaded.Backdrops == null || loaded.Backdrops.Count == 0);
    }

    [Fact]
    public void SettingABackdropMarksTheDocumentModifiedWithoutAnUndoStep()
    {
        var doc = new PolyDocument();
        doc.MarkSaved();
        int raised = 0;
        doc.BackdropsChanged += () => raised++;
        Assert.False(doc.IsDirty);
        doc.SetBackdrop("Top", new ViewBackdrop("a.png"));
        Assert.True(doc.IsDirty);
        Assert.False(doc.CanUndo);
        Assert.Equal(1, raised);
        // The same value again is no change.
        doc.SetBackdrop("Top", new ViewBackdrop("a.png"));
        Assert.Equal(1, raised);
        doc.MarkSaved();
        Assert.False(doc.IsDirty);
        doc.SetBackdrop("Top", null);
        Assert.Empty(doc.Backdrops);
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void LoadingAndResettingReplaceTheBackdrops()
    {
        var doc = new PolyDocument();
        doc.SetBackdrop("Top", new ViewBackdrop("a.png"));
        doc.Reset();
        Assert.Empty(doc.Backdrops);
        Assert.False(doc.IsDirty);
        doc.Load(Array.Empty<SceneObject>(), Array.Empty<DocMaterial>(), doc.Convention, null, null, new Dictionary<string, ViewBackdrop> { ["Front"] = new ViewBackdrop("b.png") });
        Assert.Single(doc.Backdrops);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void ViewKeysMapUserToPerspective()
    {
        Assert.Equal("Perspective", ViewBackdrop.KeyOf("User"));
        Assert.Equal("Front", ViewBackdrop.KeyOf("Front"));
    }
}
