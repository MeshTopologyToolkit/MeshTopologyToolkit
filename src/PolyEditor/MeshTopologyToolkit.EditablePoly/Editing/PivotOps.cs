using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A new transform of an object together with the mesh that keeps its geometry in place.</summary>
public sealed record PivotResult(Vector3 Position, Quaternion Rotation, Vector3 Scale, PolyMesh Mesh);

/// <summary>Moving and turning the pivot of an object while its geometry stays where it is in the world.</summary>
public static class PivotOps
{
    /// <summary>
    /// The object with a new position and rotation (and scale) whose mesh was re-expressed so that every vertex keeps its world position.
    /// </summary>
    public static PivotResult? Change(SceneObject o, Vector3 position, Quaternion rotation, Vector3? scale = null)
    {
        var newScale = scale ?? o.Scale;
        var target = Matrix4x4.CreateScale(newScale) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation)) * Matrix4x4.CreateTranslation(position);
        if (!Matrix4x4.Invert(target, out var inverse))
            return null;
        var map = o.LocalToWorld * inverse;
        var positions = o.Mesh.Positions.Select(p => Vector3.Transform(p, map)).ToList();
        var faces = o.Mesh.Faces;
        if (map.GetDeterminant() < 0)
            faces = faces.Select(f => f.Flipped()).ToList();
        return new PivotResult(position, Quaternion.Normalize(rotation), newScale, new PolyMesh(positions, faces));
    }

    /// <summary>The pivot goes to the center of the bounds in world space.</summary>
    public static PivotResult? CenterToObject(SceneObject o)
    {
        var bounds = o.WorldBounds;
        return bounds.IsEmpty ? null : Change(o, (bounds.Min + bounds.Max) * 0.5f, o.Rotation);
    }

    /// <summary>The pivot goes to the middle of the lowest face of the bounds, along the up axis of the convention.</summary>
    public static PivotResult? BottomCenter(SceneObject o, CoordinateConvention convention)
    {
        var bounds = o.WorldBounds;
        if (bounds.IsEmpty)
            return null;
        var up = convention.AxisDirection(convention.UpAxis);
        var center = (bounds.Min + bounds.Max) * 0.5f;
        var half = (bounds.Max - bounds.Min) * 0.5f;
        // The extent of the box along the (signed unit) up direction, and the pivot on its lowest side.
        float extent = MathF.Abs(up.X) * half.X + MathF.Abs(up.Y) * half.Y + MathF.Abs(up.Z) * half.Z;
        return Change(o, center - up * extent, o.Rotation);
    }

    /// <summary>The rotation becomes identity (the axes of the world); the position stays.</summary>
    public static PivotResult? AlignToWorld(SceneObject o) => Change(o, o.Position, Quaternion.Identity);

    /// <summary>Rotation and scale are baked into the mesh; the object keeps its position and has identity rotation and scale.</summary>
    public static PivotResult? ResetXForm(SceneObject o) => Change(o, o.Position, Quaternion.Identity, Vector3.One);
}
