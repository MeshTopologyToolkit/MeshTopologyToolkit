using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Triangles of a mesh in world space with welded vertices and edge adjacency.</summary>
    internal sealed class TriMesh
    {
        public struct Tri
        {
            /// <summary>Corner (index buffer position) of each triangle vertex.</summary>
            public int A, B, C;
            /// <summary>Welded vertex ids.</summary>
            public int V0, V1, V2;
            public int DrawCall;
            public Vector3 Normal;
            public float Area;
            public bool Degenerate;

            public int Corner(int i) => i == 0 ? A : i == 1 ? B : C;
            public int Vertex(int i) => i == 0 ? V0 : i == 1 ? V1 : V2;
        }

        public SeparatedIndexedMesh Mesh { get; }
        public Tri[] Tris { get; }
        public Vector3[] Vertices { get; }
        /// <summary>Neighbour across the edge i (from corner i to corner i+1) of triangle t is at 3*t+i. -1 for border and non-manifold edges.</summary>
        public int[] Neighbors { get; }

        public int TriangleCount => Tris.Length;

        public Vector3 Position(int tri, int corner) => Vertices[Tris[tri].Vertex(corner)];

        public TriMesh(IMesh mesh, Matrix4x4 world)
        {
            Mesh = mesh.AsSeparated();
            var positions = Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
            var positionIndices = Mesh.GetAttributeIndices(MeshAttributeKey.Position);

            // Weld positions in world space.
            var worldPositions = new Vector3[positions.Count];
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (int i = 0; i < positions.Count; ++i)
            {
                var p = Vector3.Transform(positions[i], world);
                worldPositions[i] = p;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var diagonal = positions.Count == 0 ? 1.0f : (max - min).Length();
            double eps = Math.Max(diagonal * 1e-6, 1e-9);
            var weld = new Dictionary<(long, long, long), int>();
            var vertices = new List<Vector3>();
            var weldOf = new int[positions.Count];
            for (int i = 0; i < positions.Count; ++i)
            {
                var p = worldPositions[i];
                var key = ((long)Math.Round(p.X / eps), (long)Math.Round(p.Y / eps), (long)Math.Round(p.Z / eps));
                if (!weld.TryGetValue(key, out var id))
                {
                    id = vertices.Count;
                    vertices.Add(p);
                    weld.Add(key, id);
                }
                weldOf[i] = id;
            }
            Vertices = vertices.ToArray();

            var tris = new List<Tri>();
            for (int d = 0; d < Mesh.DrawCalls.Count; ++d)
            {
                foreach (var face in Mesh.DrawCalls[d].GetFaces())
                {
                    var t = new Tri
                    {
                        A = face.A,
                        B = face.B,
                        C = face.C,
                        V0 = weldOf[positionIndices[face.A]],
                        V1 = weldOf[positionIndices[face.B]],
                        V2 = weldOf[positionIndices[face.C]],
                        DrawCall = d,
                    };
                    var p0 = Vertices[t.V0];
                    var cross = Vector3.Cross(Vertices[t.V1] - p0, Vertices[t.V2] - p0);
                    var length = cross.Length();
                    t.Area = length * 0.5f;
                    t.Degenerate = t.V0 == t.V1 || t.V1 == t.V2 || t.V0 == t.V2 || !(length > 1e-12f);
                    t.Normal = t.Degenerate ? Vector3.Zero : cross / length;
                    tris.Add(t);
                }
            }
            Tris = tris.ToArray();

            Neighbors = new int[Tris.Length * 3];
            Array.Fill(Neighbors, -1);
            var edges = new Dictionary<(int, int), List<(int Tri, int Edge)>>();
            for (int t = 0; t < Tris.Length; ++t)
            {
                if (Tris[t].Degenerate)
                    continue;
                for (int e = 0; e < 3; ++e)
                {
                    var a = Tris[t].Vertex(e);
                    var b = Tris[t].Vertex((e + 1) % 3);
                    var key = a < b ? (a, b) : (b, a);
                    if (!edges.TryGetValue(key, out var list))
                        edges.Add(key, list = new List<(int, int)>(2));
                    list.Add((t, e));
                }
            }
            foreach (var list in edges.Values)
            {
                if (list.Count != 2)
                    continue;
                Neighbors[3 * list[0].Tri + list[0].Edge] = list[1].Tri;
                Neighbors[3 * list[1].Tri + list[1].Edge] = list[0].Tri;
            }
        }

        private TriMesh(TriMesh source, HashSet<int> keep)
        {
            Mesh = source.Mesh;
            Vertices = source.Vertices;
            Tris = (Tri[])source.Tris.Clone();
            Neighbors = (int[])source.Neighbors.Clone();
            for (int t = 0; t < Tris.Length; ++t)
            {
                if (keep.Contains(t))
                {
                    for (int e = 0; e < 3; ++e)
                        if (Neighbors[3 * t + e] >= 0 && !keep.Contains(Neighbors[3 * t + e]))
                            Neighbors[3 * t + e] = -1;
                }
                else
                {
                    // Triangles outside the chart are ignored.
                    Tris[t].Degenerate = true;
                    for (int e = 0; e < 3; ++e)
                        Neighbors[3 * t + e] = -1;
                }
            }
        }

        /// <summary>A view of the mesh that only has the given triangles.</summary>
        public TriMesh Restrict(HashSet<int> triangles) => new TriMesh(this, triangles);

        /// <summary>The corner of triangle <paramref name="tri"/> that has the given welded vertex.</summary>
        public int CornerOfVertex(int tri, int vertex)
        {
            var t = Tris[tri];
            return t.V0 == vertex ? 0 : t.V1 == vertex ? 1 : t.V2 == vertex ? 2 : -1;
        }
    }
}
