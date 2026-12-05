namespace MeshTopologyToolkit.Csg;

/// <summary>
/// Boolean operations on meshes. Meshes must be closed and wound counter-clockwise when seen from outside.
/// Only LOD 0 triangle draw calls are used; morph targets, skinning attributes (joints, weights) and skins are not preserved.
/// The options of the first operand are used for the result.
/// </summary>
public static class CsgExtensions
{
    /// <summary>Space that is in <paramref name="a"/> or in <paramref name="b"/>.</summary>
    public static IMesh Union(this IMesh a, IMesh b, CsgOptions? options = null)
        => CsgSolid.FromMesh(a, options).Union(CsgSolid.FromMesh(b, options)).ToMesh().WithName(a);

    /// <summary>Space that is in <paramref name="a"/> but not in <paramref name="b"/>.</summary>
    public static IMesh Subtract(this IMesh a, IMesh b, CsgOptions? options = null)
        => CsgSolid.FromMesh(a, options).Subtract(CsgSolid.FromMesh(b, options)).ToMesh().WithName(a);

    /// <summary>Space that is in both <paramref name="a"/> and <paramref name="b"/>.</summary>
    public static IMesh Intersect(this IMesh a, IMesh b, CsgOptions? options = null)
        => CsgSolid.FromMesh(a, options).Intersect(CsgSolid.FromMesh(b, options)).ToMesh().WithName(a);

    /// <summary>Mesh with solid and empty space switched (inside out).</summary>
    public static IMesh Inverse(this IMesh mesh, CsgOptions? options = null)
        => CsgSolid.FromMesh(mesh, options).Inverse().ToMesh().WithName(mesh);

    /// <summary>Union of two mesh references. Materials of <paramref name="b"/> are appended to the materials of <paramref name="a"/>.</summary>
    public static MeshReference Union(this MeshReference a, MeshReference b, CsgOptions? options = null)
        => Combine(a, b, options, (x, y) => x.Union(y));

    /// <summary>Subtraction of two mesh references. Materials of <paramref name="b"/> are appended to the materials of <paramref name="a"/>.</summary>
    public static MeshReference Subtract(this MeshReference a, MeshReference b, CsgOptions? options = null)
        => Combine(a, b, options, (x, y) => x.Subtract(y));

    /// <summary>Intersection of two mesh references. Materials of <paramref name="b"/> are appended to the materials of <paramref name="a"/>.</summary>
    public static MeshReference Intersect(this MeshReference a, MeshReference b, CsgOptions? options = null)
        => Combine(a, b, options, (x, y) => x.Intersect(y));

    private static MeshReference Combine(MeshReference a, MeshReference b, CsgOptions? options, Func<CsgSolid, CsgSolid, CsgSolid> op)
    {
        // Faces may refer to materials the reference doesn't list (a mesh without materials uses index 0),
        // so B's materials start after the highest index A uses.
        var materials = a.Materials.ToList();
        int offset = Math.Max(materials.Count, MaxMaterialIndex(a.Mesh) + 1);
        var solidA = CsgSolid.FromMesh(a.Mesh, options);
        var solidB = CsgSolid.FromMesh(b.Mesh, options, offset);
        var mesh = op(solidA, solidB).ToMesh().WithName(a.Mesh);

        Material? placeholder = null;
        while (materials.Count < offset)
            materials.Add(placeholder ??= new Material("Default"));
        materials.AddRange(b.Materials);
        int used = MaxMaterialIndex(mesh) + 1;
        while (materials.Count < used)
            materials.Add(placeholder ??= new Material("Default"));
        return new MeshReference(mesh, materials);
    }

    private static int MaxMaterialIndex(IMesh mesh)
    {
        int max = 0;
        foreach (var drawCall in mesh.DrawCalls)
            max = Math.Max(max, drawCall.MaterialIndex);
        return max;
    }

    private static IMesh WithName(this IMesh result, IMesh source)
    {
        result.Name = source.Name;
        return result;
    }
}
