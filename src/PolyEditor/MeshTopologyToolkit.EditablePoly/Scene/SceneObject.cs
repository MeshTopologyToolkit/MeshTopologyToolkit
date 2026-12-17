using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A material of the document; a face refers to it by its 1 based position in <see cref="PolyDocument.Materials"/>.</summary>
public sealed record DocMaterial(string Name, Vector4 Color, string? Texture = null);

/// <summary>
/// An object of the scene: a mesh with a transform. Immutable; the document replaces it when something changes.
/// While <see cref="Primitive"/> is set the mesh is generated from it (like a Max primitive before Convert To Editable Poly).
/// </summary>
public sealed record SceneObject(
    int Id,
    string Name,
    Vector3 Position,
    Quaternion Rotation,
    Vector3 Scale,
    PolyMesh Mesh,
    PrimitiveParams? Primitive,
    Vector4 Color)
{
    /// <summary>Local to world, for column-vector math applied with <see cref="Vector3.Transform(Vector3, Matrix4x4)"/> (row-vector convention).</summary>
    public Matrix4x4 LocalToWorld =>
        Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);

    /// <summary>The mesh bounds in world space; empty for an empty mesh.</summary>
    public BoundingBox3 WorldBounds
    {
        get
        {
            var local = Mesh.Bounds;
            return local.IsEmpty ? local : local.Transform(LocalToWorld);
        }
    }

    public bool IsParametric => Primitive != null;
}
