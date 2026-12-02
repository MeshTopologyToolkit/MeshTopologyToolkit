using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>The GL entry points (Silk.NET) plus capabilities of the context the viewer renders into.</summary>
public sealed class GlContext
{
    private const GLEnum MaxTextureMaxAnisotropy = (GLEnum)0x84FF;

    private GlContext(GL gl, GlslDialect dialect, Action<string> log)
    {
        Gl = gl;
        Dialect = dialect;
        Log = log;
        try
        {
            gl.GetFloat(MaxTextureMaxAnisotropy, out float max);
            MaxAnisotropy = max >= 1f ? max : 1f;
            gl.GetError(); // swallow the error on contexts without the extension
        }
        catch
        {
            MaxAnisotropy = 1f;
        }
    }

    public GL Gl { get; }
    public GlslDialect Dialect { get; }
    public Action<string> Log { get; }
    public float MaxAnisotropy { get; }

    /// <param name="getProcAddress">The GetProcAddress function of the Avalonia GlInterface.</param>
    public static GlContext Create(Func<string, nint> getProcAddress, GlslDialect dialect, Action<string>? log = null)
        => new GlContext(GL.GetApi(getProcAddress), dialect, log ?? Console.WriteLine);

    public void CheckError(string where)
    {
        GLEnum error;
        while ((error = Gl.GetError()) != GLEnum.NoError)
            Log($"OpenGL error {error} at {where}");
    }

    /// <summary>Puts GL back into the state Avalonia expects after a render callback.</summary>
    public void ResetState()
    {
        Gl.BindVertexArray(0);
        Gl.UseProgram(0);
        Gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
        Gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, 0);
        Gl.ActiveTexture(TextureUnit.Texture0);
        Gl.BindTexture(TextureTarget.Texture2D, 0);
        Gl.Disable(EnableCap.DepthTest);
        Gl.Disable(EnableCap.CullFace);
        Gl.Disable(EnableCap.Blend);
        Gl.DepthMask(true);
    }
}
