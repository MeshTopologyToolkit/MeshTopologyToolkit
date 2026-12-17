using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>
/// A picture drawn behind the scene, for tracing. In an orthographic view it is a rectangle of <see cref="Size"/> world units centered
/// <see cref="Offset"/> units from the origin along the view's right and up axes; with <see cref="ScreenFit"/> it is fitted to the viewport instead.
/// </summary>
public sealed class BackdropLayer
{
    public BackdropLayer(DecodedImage image) => Image = image;

    public DecodedImage Image { get; }

    /// <summary>Fit the picture inside the viewport (aspect kept) and ignore <see cref="Size"/> and <see cref="Offset"/>.</summary>
    public bool ScreenFit { get; set; }

    /// <summary>Width and height in world units.</summary>
    public Vector2 Size { get; set; } = Vector2.One;

    /// <summary>Center of the picture along the right and up axes of the view, in world units.</summary>
    public Vector2 Offset { get; set; }

    public float Opacity { get; set; } = 1f;
    public float Contrast { get; set; } = 1f;
    public float Saturation { get; set; } = 1f;
    public float Brightness { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
}

/// <summary>The pure parts of drawing a <see cref="BackdropLayer"/>: where its corners are and how its colors are adjusted.</summary>
public static class BackdropGeometry
{
    /// <summary>
    /// The four corners in normalized device coordinates, in the order bottom-left, bottom-right, top-left, top-right, with the
    /// texture coordinates of each (row 0 of the image is at v = 0, the top).
    /// </summary>
    public static (Vector2[] Corners, Vector2[] Uv) Build(BackdropLayer layer, in Matrix4x4 view, in Matrix4x4 projection, float viewportAspect)
    {
        var corners = new Vector2[4];
        if (layer.ScreenFit)
        {
            float imageAspect = layer.Image.Width / (float)Math.Max(1, layer.Image.Height);
            float aspect = Math.Max(viewportAspect, 1e-4f);
            float halfW = imageAspect > aspect ? 1f : imageAspect / aspect;
            float halfH = imageAspect > aspect ? aspect / imageAspect : 1f;
            corners[0] = new Vector2(-halfW, -halfH);
            corners[1] = new Vector2(halfW, -halfH);
            corners[2] = new Vector2(-halfW, halfH);
            corners[3] = new Vector2(halfW, halfH);
        }
        else
        {
            // The camera's right and up axes in the world (the columns of the rotation part of the row-vector view matrix).
            var right = new Vector3(view.M11, view.M21, view.M31);
            var up = new Vector3(view.M12, view.M22, view.M32);
            var center = right * layer.Offset.X + up * layer.Offset.Y;
            var hr = right * (layer.Size.X * 0.5f);
            var hu = up * (layer.Size.Y * 0.5f);
            var viewProjection = view * projection;
            corners[0] = Project(center - hr - hu, viewProjection);
            corners[1] = Project(center + hr - hu, viewProjection);
            corners[2] = Project(center - hr + hu, viewProjection);
            corners[3] = Project(center + hr + hu, viewProjection);
        }

        float u0 = layer.FlipX ? 1f : 0f, u1 = layer.FlipX ? 0f : 1f;
        float v0 = layer.FlipY ? 0f : 1f, v1 = layer.FlipY ? 1f : 0f;
        var uv = new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u0, v1), new Vector2(u1, v1) };
        return (corners, uv);
    }

    private static Vector2 Project(Vector3 world, in Matrix4x4 viewProjection)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);
        float w = Math.Abs(clip.W) < 1e-8f ? 1f : clip.W;
        return new Vector2(clip.X / w, clip.Y / w);
    }

    /// <summary>The same color adjustment the shader does: saturation about the luma, then contrast about mid grey, then brightness.</summary>
    public static Vector3 Adjust(Vector3 rgb, float contrast, float saturation, float brightness)
    {
        float luma = Vector3.Dot(rgb, new Vector3(0.299f, 0.587f, 0.114f));
        var saturated = new Vector3(luma) + (rgb - new Vector3(luma)) * saturation;
        var result = (saturated - new Vector3(0.5f)) * contrast + new Vector3(0.5f + brightness);
        return Vector3.Clamp(result, Vector3.Zero, Vector3.One);
    }

    /// <summary>World size of the picture for a width or a height in units, from the aspect ratio of the image.</summary>
    public static Vector2 SizeFor(int imageWidth, int imageHeight, bool byWidth, float units)
    {
        float aspect = imageWidth / (float)Math.Max(1, imageHeight);
        return byWidth ? new Vector2(units, units / aspect) : new Vector2(units * aspect, units);
    }
}
