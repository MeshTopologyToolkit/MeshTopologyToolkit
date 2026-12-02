using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>A 2D RGBA8 texture with a full mip chain, trilinear and anisotropic filtering and the wrap modes of a core <see cref="Texture"/>.</summary>
public sealed unsafe class GpuTexture : IDisposable
{
    private const GLEnum TextureMaxAnisotropy = (GLEnum)0x84FE;
    private readonly GlContext _ctx;

    public GpuTexture(GlContext ctx, DecodedImage image, TextureWrap wrapU, TextureWrap wrapV, TextureFilter filter = TextureFilter.Linear)
    {
        _ctx = ctx;
        var gl = ctx.Gl;
        Width = image.Width;
        Height = image.Height;

        Id = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, Id);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        fixed (byte* p = image.Rgba)
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba, (uint)image.Width, (uint)image.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        gl.GenerateMipmap(TextureTarget.Texture2D);

        var nearest = filter == TextureFilter.Nearest;
        // Nearest keeps texels crisp when magnified (pixel-art style textures) but still blends mip levels when minified.
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)(nearest ? TextureMinFilter.NearestMipmapLinear : TextureMinFilter.LinearMipmapLinear));
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)(nearest ? TextureMagFilter.Nearest : TextureMagFilter.Linear));
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)ToWrap(wrapU));
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)ToWrap(wrapV));
        if (ctx.MaxAnisotropy > 1f && !nearest)
            gl.TexParameter(TextureTarget.Texture2D, (TextureParameterName)TextureMaxAnisotropy, MathF.Min(8f, ctx.MaxAnisotropy));
        ctx.CheckError("GpuTexture upload");
    }

    public uint Id { get; private set; }
    public int Width { get; }
    public int Height { get; }

    public void Bind(int unit)
    {
        _ctx.Gl.ActiveTexture(TextureUnit.Texture0 + unit);
        _ctx.Gl.BindTexture(TextureTarget.Texture2D, Id);
    }

    private static TextureWrapMode ToWrap(TextureWrap wrap) => wrap switch
    {
        TextureWrap.Mirror => TextureWrapMode.MirroredRepeat,
        TextureWrap.Clamp => TextureWrapMode.ClampToEdge,
        _ => TextureWrapMode.Repeat,
    };

    public void Dispose()
    {
        if (Id != 0)
            _ctx.Gl.DeleteTexture(Id);
        Id = 0;
    }
}

/// <summary>Decodes and uploads core textures on first use; a texture that fails to decode is remembered as missing.</summary>
public sealed class TextureCache : IDisposable
{
    private readonly GlContext _ctx;
    private readonly Dictionary<Texture, GpuTexture?> _cache = new();

    public TextureCache(GlContext ctx) => _ctx = ctx;

    public GpuTexture? Get(Texture texture)
    {
        if (_cache.TryGetValue(texture, out var existing))
            return existing;

        GpuTexture? gpu = null;
        var decoded = TextureDecoder.Decode(texture, _ctx.Log);
        if (decoded != null && decoded.Width > 0 && decoded.Height > 0)
        {
            try
            {
                gpu = new GpuTexture(_ctx, decoded, texture.WrapU, texture.WrapV, texture.Filter);
            }
            catch (Exception e)
            {
                _ctx.Log($"Texture upload failed: {e.Message}");
            }
        }
        else
        {
            _ctx.Log($"Texture {texture.FileSystemEntry?.Name ?? "<none>"} could not be decoded; drawing without it.");
        }
        _cache[texture] = gpu;
        return gpu;
    }

    public void Dispose()
    {
        foreach (var t in _cache.Values)
            t?.Dispose();
        _cache.Clear();
    }
}
