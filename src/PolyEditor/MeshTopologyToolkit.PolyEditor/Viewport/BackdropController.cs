using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Viewport;

/// <summary>
/// Gives every viewport the reference picture of the view it shows (Top, Front, Perspective...). It decodes the image files once
/// (again when the file changes) and rebuilds the layers when the document's backdrops, the show toggle or a viewport's view change.
/// </summary>
internal sealed class BackdropController
{
    private readonly PolyDocument _document;
    private readonly EditorState _state;
    private readonly Action<string> _prompt;
    private readonly List<ViewportCell> _cells = new();
    private readonly Dictionary<string, (DateTime Stamp, DecodedImage? Image)> _images = new();
    private readonly HashSet<string> _reported = new();

    public BackdropController(PolyDocument document, EditorState state, Action<string> prompt)
    {
        _document = document;
        _state = state;
        _prompt = prompt;
        document.BackdropsChanged += Apply;
        state.Changed += Apply;
    }

    /// <summary>Raised after the layers were rebuilt (the background window follows the view of the active viewport).</summary>
    public event Action? Applied;

    public void Attach(ViewportCell cell)
    {
        _cells.Add(cell);
        cell.Panel.Viewer.CameraViewChanged += Apply;
        Apply();
    }

    /// <summary>The backdrop key of the view a cell shows.</summary>
    public static string KeyOf(ViewportCell cell) => ViewBackdrop.KeyOf(cell.Panel.Viewer.Camera.CurrentView.ToString());

    /// <summary>The size of the picture in meters; null when the file cannot be read.</summary>
    public Vector2? ImageSize(string path) => Load(path) is { } image ? new Vector2(image.Width, image.Height) : null;

    public void Apply()
    {
        foreach (var cell in _cells)
            cell.Panel.Viewer.Backdrop = Build(cell);
        Applied?.Invoke();
    }

    private BackdropLayer? Build(ViewportCell cell)
    {
        if (!_state.ShowBackgrounds)
            return null;
        string key = KeyOf(cell);
        if (!_document.Backdrops.TryGetValue(key, out var backdrop) || !backdrop.Visible || Load(backdrop.Path) is not { } image)
            return null;
        return new BackdropLayer(image)
        {
            ScreenFit = key == "Perspective",
            Size = BackdropGeometry.SizeFor(image.Width, image.Height, backdrop.By == BackdropSizeBy.Width, Math.Max(backdrop.Size, 1e-4f)),
            Offset = backdrop.Offset,
            Opacity = backdrop.Opacity,
            Contrast = backdrop.Contrast,
            Saturation = backdrop.Saturation,
            Brightness = backdrop.Brightness,
            FlipX = backdrop.FlipX,
            FlipY = backdrop.FlipY,
        };
    }

    private DecodedImage? Load(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        if (_images.TryGetValue(path, out var cached) && cached.Stamp == stamp)
            return cached.Image;
        var image = TextureDecoder.DecodeFile(path);
        _images[path] = (stamp, image);
        if (image == null && _reported.Add(path))
            _prompt($"Cannot read the background image {path}.");
        return image;
    }
}
