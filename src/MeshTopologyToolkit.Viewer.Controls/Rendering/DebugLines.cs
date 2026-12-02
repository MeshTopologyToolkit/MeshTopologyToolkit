using System.Numerics;
using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>Immediate-mode colored line renderer (bone overlay, gizmos). Lines are drawn on top of the scene, without depth testing.</summary>
public sealed unsafe class DebugLines : IDisposable
{
    private const string VertexBody = @"
attribute vec3 aPos;
attribute vec4 aColor;
uniform mat4 uViewProj;
varying vec4 vColor;
void main()
{
    vColor = aColor;
    gl_Position = uViewProj * vec4(aPos, 1.0);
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
    private readonly List<float> _vertices = new();

    public DebugLines(GlContext ctx)
    {
        _ctx = ctx;
        _program = new ShaderProgram(ctx, VertexBody, FragmentBody, string.Empty, (0, "aPos"), (1, "aColor"));
        var gl = ctx.Gl;
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        const uint stride = 7 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 4, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.BindVertexArray(0);
    }

    public int LineCount => _vertices.Count / 14;

    public void Clear() => _vertices.Clear();

    public void Add(Vector3 from, Vector3 to, Vector4 color)
    {
        _vertices.Add(from.X); _vertices.Add(from.Y); _vertices.Add(from.Z);
        _vertices.Add(color.X); _vertices.Add(color.Y); _vertices.Add(color.Z); _vertices.Add(color.W);
        _vertices.Add(to.X); _vertices.Add(to.Y); _vertices.Add(to.Z);
        _vertices.Add(color.X); _vertices.Add(color.Y); _vertices.Add(color.Z); _vertices.Add(color.W);
    }

    /// <summary>Draws and clears the accumulated lines.</summary>
    public void Flush(in Matrix4x4 viewProjection)
    {
        if (_vertices.Count == 0)
            return;

        var gl = _ctx.Gl;
        var data = _vertices.ToArray();
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        _program.Use();
        _program.Set("uViewProj", viewProjection);
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* p = data)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.DynamicDraw);
        gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(data.Length / 7));
        gl.BindVertexArray(0);
        gl.Enable(EnableCap.DepthTest);
        _vertices.Clear();
        _ctx.CheckError("DebugLines");
    }

    public void Dispose()
    {
        _program.Dispose();
        _ctx.Gl.DeleteVertexArray(_vao);
        _ctx.Gl.DeleteBuffer(_vbo);
    }
}
