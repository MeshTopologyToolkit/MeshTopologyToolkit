using System.Numerics;
using MeshTopologyToolkit.Operators;

namespace MeshTopologyToolkit.Viewer;

/// <summary>
/// Coordinate convention to assume for the data of a loaded file. <see cref="Auto"/> trusts the file format;
/// the others override it, which is useful for formats that do not declare their axes (STL, ASE, OBJ, ...).
/// </summary>
public enum AxisConvention
{
    /// <summary>Use the transform the file format reports (glTF space when the format knows nothing).</summary>
    Auto,
    /// <summary>Y up, right handed (glTF, OpenGL).</summary>
    YUpRight,
    /// <summary>Z up, right handed (Quake, Blender, 3ds Max, most CAD).</summary>
    ZUpRight,
    /// <summary>Y up, left handed (Unity, DirectX).</summary>
    YUpLeft,
    /// <summary>Z up, left handed (Unreal Engine).</summary>
    ZUpLeft,
}

public static class AxisConventionExtensions
{
    public static string Describe(this AxisConvention convention) => convention switch
    {
        AxisConvention.YUpRight => "Y up, right handed",
        AxisConvention.ZUpRight => "Z up, right handed",
        AxisConvention.YUpLeft => "Y up, left handed",
        AxisConvention.ZUpLeft => "Z up, left handed",
        _ => "from file",
    };

    /// <summary>
    /// Builds the transform that converts file data in this convention to glTF space (Y up, right handed).
    /// Scale and V flip are taken from <paramref name="fileTransform"/> so unit conversion survives an override.
    /// Returns null for <see cref="AxisConvention.Auto"/>.
    /// </summary>
    public static SpaceTransform? ToTransform(this AxisConvention convention, SpaceTransform? fileTransform)
    {
        if (convention == AxisConvention.Auto)
            return null;

        bool zUp = convention == AxisConvention.ZUpRight || convention == AxisConvention.ZUpLeft;
        bool left = convention == AxisConvention.YUpLeft || convention == AxisConvention.ZUpLeft;

        // Row-vector convention: v * mirror * up. A left handed file is first mirrored along its "sideways" axis.
        var mirror = !left ? SpaceTransform.XYZ : (zUp ? SpaceTransform.X_YZ : SpaceTransform.XY_Z);
        var up = zUp ? SpaceTransform.X_ZY : SpaceTransform.XYZ;
        var rotation = Matrix4x4.Multiply(mirror, up);

        return new SpaceTransform(rotation, fileTransform?.Scale ?? 1.0f, fileTransform?.FlipV ?? false, left);
    }

    /// <summary>Converts raw file content to glTF space, honouring the override.</summary>
    public static FileContainer ApplyTo(this AxisConvention convention, FileContainer raw)
    {
        var transform = convention.ToTransform(raw.FileToGltfTransform);
        if (transform == null)
            return raw.ToGltfSpace();
        return new SpaceTransformOperator(transform).Transform(raw);
    }
}
