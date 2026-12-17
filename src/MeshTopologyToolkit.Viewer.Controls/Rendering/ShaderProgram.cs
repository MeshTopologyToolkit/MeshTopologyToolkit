using System.Numerics;
using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>Fixed vertex attribute locations shared by every mesh and shader.</summary>
public static class AttributeLocation
{
    public const uint Position = 0;
    public const uint Normal = 1;
    public const uint Uv0 = 2;
    public const uint Uv1 = 3;
    public const uint Tangent = 4;
    public const uint Color = 5;
    public const uint Joints = 6;
    public const uint Weights = 7;

    /// <summary>Attribute names of the mesh shaders, bound before linking.</summary>
    public static readonly (uint Location, string Name)[] MeshAttributes =
    {
        (Position, "aPos"), (Normal, "aNormal"), (Uv0, "aUv0"), (Uv1, "aUv1"),
        (Tangent, "aTangent"), (Color, "aColor"), (Joints, "aJoints"), (Weights, "aWeights"),
    };
}

/// <summary>A linked GL program with cached uniform locations.</summary>
public sealed class ShaderProgram : IDisposable
{
    private readonly GlContext _ctx;
    private readonly Dictionary<string, int> _uniforms = new();

    public ShaderProgram(GlContext ctx, string vertexBody, string fragmentBody, string defines,
        params (uint Location, string Name)[] attributes)
    {
        _ctx = ctx;
        var gl = ctx.Gl;
        uint vs = Compile(ShaderType.VertexShader, ShaderSource.Compose(ShaderStage.Vertex, vertexBody, defines, ctx.Dialect));
        uint fs = Compile(ShaderType.FragmentShader, ShaderSource.Compose(ShaderStage.Fragment, fragmentBody, defines, ctx.Dialect));

        Id = gl.CreateProgram();
        gl.AttachShader(Id, vs);
        gl.AttachShader(Id, fs);
        foreach (var (location, name) in attributes)
            gl.BindAttribLocation(Id, location, name);
        gl.LinkProgram(Id);
        gl.GetProgram(Id, ProgramPropertyARB.LinkStatus, out int linked);
        var log = gl.GetProgramInfoLog(Id);
        gl.DeleteShader(vs);
        gl.DeleteShader(fs);
        if (linked == 0)
        {
            gl.DeleteProgram(Id);
            throw new InvalidOperationException("Shader link error: " + log);
        }
    }

    public uint Id { get; private set; }

    private uint Compile(ShaderType type, string source)
    {
        var gl = _ctx.Gl;
        uint shader = gl.CreateShader(type);
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        gl.GetShader(shader, ShaderParameterName.CompileStatus, out int ok);
        if (ok == 0)
        {
            var log = gl.GetShaderInfoLog(shader);
            gl.DeleteShader(shader);
            throw new InvalidOperationException($"{type} compile error: {log}\n--- source ---\n{source}");
        }
        return shader;
    }

    public void Use() => _ctx.Gl.UseProgram(Id);

    public int Location(string name)
    {
        if (!_uniforms.TryGetValue(name, out var loc))
        {
            loc = _ctx.Gl.GetUniformLocation(Id, name);
            _uniforms[name] = loc;
        }
        return loc;
    }

    public unsafe void Set(string name, in Matrix4x4 value)
    {
        int loc = Location(name);
        if (loc < 0) return;
        fixed (Matrix4x4* p = &value)
            _ctx.Gl.UniformMatrix4(loc, 1, false, (float*)p);
    }

    public void Set(string name, float value) { int l = Location(name); if (l >= 0) _ctx.Gl.Uniform1(l, value); }
    public void Set(string name, int value) { int l = Location(name); if (l >= 0) _ctx.Gl.Uniform1(l, value); }
    public void Set(string name, Vector2 v) { int l = Location(name); if (l >= 0) _ctx.Gl.Uniform2(l, v.X, v.Y); }
    public void Set(string name, Vector3 v) { int l = Location(name); if (l >= 0) _ctx.Gl.Uniform3(l, v.X, v.Y, v.Z); }
    public void Set(string name, Vector4 v) { int l = Location(name); if (l >= 0) _ctx.Gl.Uniform4(l, v.X, v.Y, v.Z, v.W); }

    /// <summary>Uploads <paramref name="vec4Count"/> vec4s to a uniform vec4 array.</summary>
    public unsafe void SetVec4Array(string name, ReadOnlySpan<float> data, int vec4Count)
    {
        int loc = Location(name + "[0]");
        if (loc < 0) loc = Location(name);
        if (loc < 0) return;
        fixed (float* p = data)
            _ctx.Gl.Uniform4(loc, (uint)vec4Count, p);
    }

    public void Dispose()
    {
        if (Id != 0)
            _ctx.Gl.DeleteProgram(Id);
        Id = 0;
    }
}
