using System.Numerics;
using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>Draws a <see cref="BackdropLayer"/> as a textured quad right after the clear: no depth test, alpha blended, with the color adjustments in the shader.</summary>
public sealed unsafe class BackdropRenderer : IDisposable
{
    private const string VertexBody = @"
attribute vec2 aPos;
attribute vec2 aUv;
varying vec2 vUv;
void main()
{
    vUv = aUv;
    gl_Position = vec4(aPos, 0.0, 1.0);
}";

    private const string FragmentBody = @"
varying vec2 vUv;
uniform sampler2D uTexture;
uniform vec4 uAdjust; // opacity, contrast, saturation, brightness
//DECLAREGLFRAG
void main()
{
    vec4 c = texture2D(uTexture, vUv);
    float luma = dot(c.rgb, vec3(0.299, 0.587, 0.114));
    vec3 rgb = vec3(luma) + (c.rgb - vec3(luma)) * uAdjust.z;
    rgb = (rgb - 0.5) * uAdjust.y + 0.5 + uAdjust.w;
    gl_FragColor = vec4(clamp(rgb, 0.0, 1.0), c.a * uAdjust.x);
}";

    private readonly GlContext _ctx;
    private readonly ShaderProgram _program;
    private readonly uint _vao;
    private readonly uint _vbo;
    private DecodedImage? _image;
    private GpuTexture? _texture;

    public BackdropRenderer(GlContext ctx)
    {
        _ctx = ctx;
        _program = new ShaderProgram(ctx, VertexBody, FragmentBody, string.Empty, (0, "aPos"), (1, "aUv"));
        var gl = ctx.Gl;
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        const uint stride = 4 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, stride, (void*)(2 * sizeof(float)));
        gl.BindVertexArray(0);
    }

    public void Draw(BackdropLayer layer, in Matrix4x4 view, in Matrix4x4 projection, int width, int height)
    {
        if (layer.Opacity <= 0f)
            return;
        if (!ReferenceEquals(_image, layer.Image))
        {
            _texture?.Dispose();
            _texture = new GpuTexture(_ctx, layer.Image, TextureWrap.Clamp, TextureWrap.Clamp);
            _image = layer.Image;
        }

        var (corners, uv) = BackdropGeometry.Build(layer, view, projection, width / (float)Math.Max(1, height));
        var data = new float[16];
        for (int i = 0; i < 4; ++i)
        {
            data[i * 4] = corners[i].X;
            data[i * 4 + 1] = corners[i].Y;
            data[i * 4 + 2] = uv[i].X;
            data[i * 4 + 3] = uv[i].Y;
        }

        var gl = _ctx.Gl;
        gl.Disable(EnableCap.DepthTest);
        gl.DepthMask(false);
        gl.Disable(EnableCap.CullFace);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _program.Use();
        _texture!.Bind(0);
        _program.Set("uTexture", 0);
        _program.Set("uAdjust", new Vector4(layer.Opacity, layer.Contrast, layer.Saturation, layer.Brightness));
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* p = data)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
        gl.BindVertexArray(0);

        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
        _ctx.CheckError("BackdropRenderer");
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _program.Dispose();
        _ctx.Gl.DeleteVertexArray(_vao);
        _ctx.Gl.DeleteBuffer(_vbo);
    }
}
