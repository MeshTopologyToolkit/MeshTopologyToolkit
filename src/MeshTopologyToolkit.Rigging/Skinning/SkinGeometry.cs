using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>
/// The geometry the skinning solvers work on: world-space vertex positions plus a flat triangle list indexing them.
/// A "vertex" is one element of the mesh Position attribute, so weights computed here are per position element
/// (the same domain the Joints/Weights attributes use).
/// This replaces the three.js BufferGeometry the original solvers operate on.
/// </summary>
public sealed class SkinGeometry
{
    public SkinGeometry(Vector3[] positions, int[] triangleIndices)
    {
        Positions = positions;
        TriangleIndices = triangleIndices;
    }

    /// <summary>World-space vertex positions.</summary>
    public Vector3[] Positions { get; }

    /// <summary>Three entries per triangle, indexing <see cref="Positions"/>.</summary>
    public int[] TriangleIndices { get; }

    public int VertexCount => Positions.Length;

    /// <summary>Builds the solver geometry from a mesh, transforming its positions by <paramref name="meshToWorld"/> (row-vector convention).</summary>
    public static SkinGeometry FromMesh(IMesh mesh, Matrix4x4 meshToWorld)
    {
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var corners = mesh.GetAttributeIndices(MeshAttributeKey.Position);

        var world = new Vector3[positions.Count];
        for (int i = 0; i < world.Length; ++i)
            world[i] = Vector3.Transform(positions[i], meshToWorld);

        var triangles = new List<int>();
        foreach (var drawCall in mesh.DrawCalls)
        {
            foreach (var face in drawCall.GetFaces(corners))
            {
                triangles.Add(face.A);
                triangles.Add(face.B);
                triangles.Add(face.C);
            }
        }
        return new SkinGeometry(world, triangles.ToArray());
    }
}
