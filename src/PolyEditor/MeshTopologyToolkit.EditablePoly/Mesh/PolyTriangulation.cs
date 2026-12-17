using System.Numerics;
using System.Runtime.CompilerServices;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A triangle list of a <see cref="PolyMesh"/>, cached per mesh, with the polygon each triangle came from.</summary>
public sealed class PolyTriangulation
{
    private static readonly ConditionalWeakTable<PolyMesh, PolyTriangulation> Cache = new();

    private PolyTriangulation(Vector3[] positions, int[] indices, int[] faceOfTriangle)
    {
        Positions = positions;
        Indices = indices;
        FaceOfTriangle = faceOfTriangle;
    }

    /// <summary>The vertex positions of the mesh (a copy; do not modify).</summary>
    public Vector3[] Positions { get; }

    /// <summary>Triples of indices into <see cref="Positions"/>.</summary>
    public int[] Indices { get; }

    /// <summary>The polygon of each triangle.</summary>
    public int[] FaceOfTriangle { get; }

    public int TriangleCount => Indices.Length / 3;

    public static PolyTriangulation Of(PolyMesh mesh) => Cache.GetValue(mesh, Build);

    private static PolyTriangulation Build(PolyMesh mesh)
    {
        var indices = new List<int>();
        var owners = new List<int>();
        var local = new List<int>();
        var corners = new List<Vector3>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            if (face.Hidden)
                continue;
            int before = indices.Count;
            if (face.Count == 3)
            {
                indices.AddRange(face.Vertices);
            }
            else
            {
                corners.Clear();
                local.Clear();
                foreach (var v in face.Vertices)
                    corners.Add(mesh.Positions[v]);
                PolygonTriangulator.TriangulatePlanar(corners, local);
                foreach (var i in local)
                    indices.Add(face.Vertices[i]);
            }
            for (int i = before; i < indices.Count; i += 3)
                owners.Add(f);
        }
        return new PolyTriangulation(mesh.Positions.ToArray(), indices.ToArray(), owners.ToArray());
    }
}
