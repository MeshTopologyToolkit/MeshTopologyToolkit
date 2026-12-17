using System.Numerics;
using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>Draws <see cref="OverlayLayer"/>s: blended lines, triangles and screen-sized point markers, optionally depth tested.</summary>
public sealed unsafe class OverlayRenderer : IDisposable
{
    private const string VertexBody = @"
attribute vec3 aPos;
attribute vec4 aColor;
attribute vec2 aOffset;
uniform mat4 uViewProj;
uniform vec2 uPixelToClip;
uniform float uDepthBias;
uniform vec3 uCameraPos;
varying vec4 vColor;
void main()
{
    vColor = aColor;
    // The depth bias moves the point toward the camera by a fraction of its distance, so it is the same size on screen at any range
    // (a bias in depth buffer units grows with the square of the distance and let hidden edges show through far objects).
    vec3 pos = aPos + (uCameraPos - aPos) * (uDepthBias * 20.0);
    vec4 clip = uViewProj * vec4(pos, 1.0);
    clip.xy += aOffset * uPixelToClip * clip.w;
    clip.z -= uDepthBias * clip.w;
    gl_Position = clip;
}";

    private const string FragmentBody = @"
varying vec4 vColor;
//DECLAREGLFRAG
void main()
{
    gl_FragColor = vColor;
}";

    private readonly GlContext _ctx;
    private readonly ShaderProgram _program;
    private readonly uint _vao;
    private readonly uint _vbo;

    public OverlayRenderer(GlContext ctx)
    {
        _ctx = ctx;
        _program = new ShaderProgram(ctx, VertexBody, FragmentBody, string.Empty, (0, "aPos"), (1, "aColor"), (2, "aOffset"));
        var gl = ctx.Gl;
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        const uint stride = OverlayGeometry.FloatsPerVertex * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)(7 * sizeof(float)));
        gl.BindVertexArray(0);
    }

    /// <param name="pixelScale">Device pixels per logical pixel; marker sizes are in logical pixels.</param>
    public void Draw(OverlayLayer layer, in Matrix4x4 viewProjection, Vector3 cameraPosition, int viewportWidth, int viewportHeight, float pixelScale)
    {
        if (layer.IsEmpty)
            return;
        var geometry = OverlayGeometry.BuildCached(layer);
        var gl = _ctx.Gl;

        if (layer.DepthTest)
        {
            gl.Enable(EnableCap.DepthTest);
            gl.DepthFunc(DepthFunction.Lequal);
        }
        else
        {
            gl.Disable(EnableCap.DepthTest);
        }
        gl.Disable(EnableCap.CullFace);
        gl.DepthMask(false);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _program.Use();
        _program.Set("uViewProj", viewProjection);
        _program.Set("uPixelToClip", new Vector2(2f * pixelScale / Math.Max(1, viewportWidth), 2f * pixelScale / Math.Max(1, viewportHeight)));
        _program.Set("uCameraPos", cameraPosition);
        _program.Set("uDepthBias", layer.DepthTest ? layer.DepthBias : 0f);
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        Upload(geometry.TriangleVertices, PrimitiveType.Triangles, geometry.TriangleVertexCount);
        Upload(geometry.LineVertices, PrimitiveType.Lines, geometry.LineVertexCount);
        gl.BindVertexArray(0);

        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
        _ctx.CheckError("OverlayRenderer");
    }

    private void Upload(float[] data, PrimitiveType primitive, int vertexCount)
    {
        if (vertexCount == 0)
            return;
        var gl = _ctx.Gl;
        fixed (float* p = data)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        gl.DrawArrays(primitive, 0, (uint)vertexCount);
    }

    public void Dispose()
    {
        _program.Dispose();
        _ctx.Gl.DeleteVertexArray(_vao);
        _ctx.Gl.DeleteBuffer(_vbo);
    }
}
