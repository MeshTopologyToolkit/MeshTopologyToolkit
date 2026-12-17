using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Which side of the picture the size in <see cref="ViewBackdrop"/> sets; the other follows the aspect ratio.</summary>
public enum BackdropSizeBy { Width, Height }

/// <summary>
/// A reference picture shown behind the geometry of one named view (Top, Front, Perspective...). In the orthographic views it is a
/// rectangle of a real size on the view plane; in the perspective views it is fitted to the viewport.
/// </summary>
public sealed record ViewBackdrop(
    string Path,
    BackdropSizeBy By = BackdropSizeBy.Height,
    float Size = 1f,
    Vector2 Offset = default,
    float Opacity = 1f,
    float Contrast = 1f,
    float Saturation = 1f,
    float Brightness = 0f,
    bool FlipX = false,
    bool FlipY = false,
    bool Visible = true)
{
    /// <summary>The keys of the views that can have a backdrop; the perspective and user views share one.</summary>
    public static readonly IReadOnlyList<string> Views = new[] { "Perspective", "Top", "Bottom", "Front", "Back", "Left", "Right" };

    /// <summary>The key for a named view: User counts as Perspective.</summary>
    public static string KeyOf(string viewName) => viewName == "User" ? "Perspective" : viewName;
}
