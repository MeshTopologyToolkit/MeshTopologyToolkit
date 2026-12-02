using System.Reflection;
using System.Text;

namespace MeshTopologyToolkit.Viewer.Rendering;

public enum ShaderStage
{
    Vertex,
    Fragment,
}

/// <summary>The GLSL flavour the current GL context accepts.</summary>
public enum GlslDialect
{
    /// <summary>Desktop GL, "#version 120" style (attribute / varying / texture2D).</summary>
    Desktop120,
    /// <summary>Core-profile GLSL ("#version 150"), as required on macOS.</summary>
    Core150,
    /// <summary>OpenGL ES / ANGLE, "#version 100".</summary>
    Es100,
}

/// <summary>Builds complete GLSL sources from the 1.20-style shader bodies in <c>Shaders/*.glsl</c>. GL-free, so unit-testable.</summary>
public static class ShaderSource
{
    public static string Compose(ShaderStage stage, string body, string defines, GlslDialect dialect)
    {
        var sb = new StringBuilder();
        switch (dialect)
        {
            case GlslDialect.Desktop120:
                sb.Append("#version 120\n");
                break;
            case GlslDialect.Core150:
                sb.Append("#version 150\n");
                break;
            case GlslDialect.Es100:
                sb.Append("#version 100\n");
                if (stage == ShaderStage.Fragment)
                    sb.Append("#extension GL_OES_standard_derivatives : enable\n");
                sb.Append(stage == ShaderStage.Fragment ? "precision mediump float;\n" : "precision highp float;\n");
                break;
        }

        sb.Append(stage == ShaderStage.Vertex ? "#define VERTEX_SHADER\n" : "#define FRAGMENT_SHADER\n");
        sb.Append(defines);

        if (dialect == GlslDialect.Core150)
        {
            body = body.Replace("texture2D(", "texture(");
            if (stage == ShaderStage.Vertex)
            {
                body = body.Replace("attribute ", "in ").Replace("varying ", "out ");
            }
            else
            {
                body = body.Replace("varying ", "in ")
                    .Replace("//DECLAREGLFRAG", "out vec4 outFragColor;")
                    .Replace("gl_FragColor", "outFragColor");
            }
        }

        sb.Append(body);
        return sb.ToString();
    }

    /// <summary>Reads an embedded shader body (e.g. "mesh.vert.glsl").</summary>
    public static string LoadEmbedded(string fileName)
    {
        var assembly = typeof(ShaderSource).Assembly;
        var resource = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("." + fileName, StringComparison.Ordinal))
            ?? throw new FileNotFoundException($"Embedded shader {fileName} not found.");
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
