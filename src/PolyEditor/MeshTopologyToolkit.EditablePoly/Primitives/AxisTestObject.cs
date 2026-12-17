using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>An asymmetric object to check axes and handedness in another program: red, green and blue bars along the display X, Y and Z, and a yellow cube on the X bar.</summary>
public static class AxisTestObject
{
    public static ImportedScene Build(CoordinateConvention convention)
    {
        var materials = new[]
        {
            new DocMaterial("Axis X (red)", new Vector4(0.9f, 0.1f, 0.1f, 1f)),
            new DocMaterial("Axis Y (green)", new Vector4(0.1f, 0.8f, 0.2f, 1f)),
            new DocMaterial("Axis Z (blue)", new Vector4(0.15f, 0.3f, 0.95f, 1f)),
            new DocMaterial("X marker (yellow)", new Vector4(0.95f, 0.85f, 0.1f, 1f)),
        };
        var mesh = PolyMesh.Empty;
        for (int axis = 0; axis < 3; ++axis)
        {
            var direction = convention.AxisDirection(axis);
            var size = new Vector3(MathF.Abs(direction.X) > 0.5f ? 1f : 0.1f, MathF.Abs(direction.Y) > 0.5f ? 1f : 0.1f, MathF.Abs(direction.Z) > 0.5f ? 1f : 0.1f);
            mesh = Append(mesh, size, direction * 0.5f, axis + 1);
        }
        mesh = Append(mesh, new Vector3(0.3f), convention.AxisDirection(0) * 1.15f, 4);
        return new ImportedScene(new[] { new ImportedObject("AxisTest", mesh, Vector3.Zero, Quaternion.Identity, Vector3.One) }, materials);
    }

    private static PolyMesh Append(PolyMesh target, Vector3 size, Vector3 center, int material)
    {
        // The primitive box stands on the origin (y from 0 to height); the test bars are centered on their position.
        var box = PrimitiveBuilder.Build(new BoxParams());
        var part = MeshMerge.Attach(PolyMesh.Empty, box, Matrix4x4.CreateTranslation(0, -0.5f, 0) * Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(center));
        part = new PolyMesh(part.Positions, part.Faces.Select(f => f.WithMaterial(material)).ToList());
        return MeshMerge.Attach(target, part, Matrix4x4.Identity);
    }
}
