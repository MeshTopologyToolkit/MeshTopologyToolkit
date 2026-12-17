using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A point of a mesh surface a cut can start or end at: an existing vertex, or a point on an edge (t runs from edge.A to edge.B).</summary>
public readonly record struct SurfacePoint(int Vertex, EdgeKey Edge, float T)
{
    public static SurfacePoint AtVertex(int vertex) => new(vertex, default, 0f);

    public static SurfacePoint OnEdge(EdgeKey edge, float t) => new(-1, edge, t);

    public bool IsVertex => Vertex >= 0;
}

/// <summary>Cut: a new edge between two surface points, running across the polygons along the plane through both points and the view direction.</summary>
public static class CutOps
{
    private const float Epsilon = 1e-5f;
    private const int MaxSteps = 1000;

    private sealed class Work
    {
        public List<Vector3> Positions = new();
        public List<PolyFace> Faces = new();
        public List<EdgeKey> Chords = new();

        public IEnumerable<int> FacesOf(int vertex) => Enumerable.Range(0, Faces.Count).Where(f => Faces[f].Vertices.Contains(vertex));

        public int InsertOnEdge(EdgeKey edge, float t)
        {
            int index = Positions.Count;
            Positions.Add(Positions[edge.A] + (Positions[edge.B] - Positions[edge.A]) * t);
            for (int f = 0; f < Faces.Count; ++f)
            {
                var face = Faces[f];
                int n = face.Count;
                var vs = new List<int>();
                var uv = new List<Vector2>();
                bool changed = false;
                for (int i = 0; i < n; ++i)
                {
                    int a = face.Vertices[i], b = face.Vertices[(i + 1) % n];
                    vs.Add(a);
                    uv.Add(face.Uv[i]);
                    if (new EdgeKey(a, b).Equals(edge))
                    {
                        float u = a == edge.A ? t : 1f - t;
                        vs.Add(index);
                        uv.Add(Vector2.Lerp(face.Uv[i], face.Uv[(i + 1) % n], u));
                        changed = true;
                    }
                }
                if (changed)
                    Faces[f] = face.WithVertices(vs, uv);
            }
            return index;
        }

        /// <summary>Splits a polygon along the chord between two of its corners that are not neighbours.</summary>
        public bool Split(int faceIndex, int v1, int v2)
        {
            var face = Faces[faceIndex];
            int n = face.Count;
            int i = face.Vertices.ToList().IndexOf(v1), j = face.Vertices.ToList().IndexOf(v2);
            if (i < 0 || j < 0 || i == j)
                return false;
            if (i > j)
                (i, j) = (j, i);
            if (j - i == 1 || (i == 0 && j == n - 1))
                return false;
            var first = Enumerable.Range(i, j - i + 1).ToList();
            var second = Enumerable.Range(j, n - j).Concat(Enumerable.Range(0, i + 1)).ToList();
            Faces[faceIndex] = face.WithVertices(first.Select(k => face.Vertices[k]).ToList(), first.Select(k => face.Uv[k]).ToList());
            Faces.Add(face.WithVertices(second.Select(k => face.Vertices[k]).ToList(), second.Select(k => face.Uv[k]).ToList()));
            Chords.Add(new EdgeKey(v1, v2));
            return true;
        }
    }

    public static OpResult Cut(PolyMesh mesh, SurfacePoint from, SurfacePoint to, Vector3 viewDirection)
    {
        var none = SubSelection.Empty;
        var work = new Work { Positions = mesh.Positions.ToList(), Faces = mesh.Faces.ToList() };

        if (!from.IsVertex && !to.IsVertex && from.Edge.Equals(to.Edge))
            return OpResult.Fail(mesh, none, "Both cut points are on the same edge.");
        int a, b;
        if (!from.IsVertex && !to.IsVertex)
        {
            a = work.InsertOnEdge(from.Edge, from.T);
            b = work.InsertOnEdge(to.Edge, to.T);
        }
        else
        {
            a = from.IsVertex ? from.Vertex : work.InsertOnEdge(from.Edge, from.T);
            b = to.IsVertex ? to.Vertex : work.InsertOnEdge(to.Edge, to.T);
        }
        if (a == b)
            return OpResult.Fail(mesh, none, "The cut points are the same.");

        var origin = work.Positions[a];
        var direction = work.Positions[b] - origin;
        float length2 = direction.LengthSquared();
        var normal = Vector3.Cross(direction, viewDirection);
        if (!(length2 > 1e-12f) || normal.LengthSquared() < 1e-12f)
            return OpResult.Fail(mesh, none, "The cut direction is not valid.");
        normal = Vector3.Normalize(normal);

        float Progress(Vector3 p) => Vector3.Dot(p - origin, direction) / length2;
        float Side(Vector3 p)
        {
            float s = Vector3.Dot(normal, p - origin);
            return MathF.Abs(s) <= Epsilon ? 0f : s;
        }

        int current = a, previous = -1;
        for (int step = 0; step < MaxSteps && current != b; ++step)
        {
            // A polygon that has both points is split directly.
            var around = work.FacesOf(current).ToList();
            int shared = around.FirstOrDefault(f => work.Faces[f].Vertices.Contains(b), -1);
            if (shared >= 0)
            {
                var vs = work.Faces[shared].Vertices;
                int i = vs.ToList().IndexOf(current), j = vs.ToList().IndexOf(b);
                bool neighbours = Math.Abs(i - j) == 1 || Math.Abs(i - j) == vs.Count - 1;
                if (!neighbours && !work.Split(shared, current, b))
                    return OpResult.Fail(mesh, none, "The cut could not be made.");
                current = b;
                break;
            }

            // Otherwise find where the line leaves the polygons around the current vertex.
            float here = Progress(work.Positions[current]);
            int bestFace = -1, bestVertex = -1, bestA = -1, bestB = -1;
            float bestT = float.MaxValue, bestCross = 0f;
            foreach (var f in around)
            {
                var vs = work.Faces[f].Vertices;
                if (previous >= 0 && vs.Contains(previous))
                    continue;
                int n = vs.Count;
                for (int i = 0; i < n; ++i)
                {
                    int p = vs[i], q = vs[(i + 1) % n];
                    if (p == current || q == current)
                        continue;
                    float sp = Side(work.Positions[p]), sq = Side(work.Positions[q]);
                    if (sp == 0f)
                    {
                        float t = Progress(work.Positions[p]);
                        if (t > here + 1e-6f && t < bestT)
                            (bestT, bestFace, bestVertex, bestA, bestB) = (t, f, p, -1, -1);
                    }
                    else if (sp * sq < 0f)
                    {
                        float c = sp / (sp - sq);
                        float t = Progress(work.Positions[p] + (work.Positions[q] - work.Positions[p]) * c);
                        if (t > here + 1e-6f && t < bestT)
                            (bestT, bestFace, bestVertex, bestA, bestB, bestCross) = (t, f, -1, p, q, c);
                    }
                }
            }
            if (bestFace < 0)
                return OpResult.Fail(mesh, none, "The cut could not reach the second point (it ran into a border or turned back).");

            int target;
            if (bestVertex >= 0)
            {
                target = bestVertex;
            }
            else
            {
                var edge = new EdgeKey(bestA, bestB);
                float t = bestA == edge.A ? bestCross : 1f - bestCross;
                target = work.InsertOnEdge(edge, t);
            }
            // The polygon may have changed shape when the point was inserted; split the one that has both corners.
            int host = work.FacesOf(current).FirstOrDefault(f => work.Faces[f].Vertices.Contains(target), -1);
            if (host < 0)
                return OpResult.Fail(mesh, none, "The cut could not be made.");
            work.Split(host, current, target);
            previous = current;
            current = target;
        }
        if (current != b)
            return OpResult.Fail(mesh, none, "The cut could not reach the second point.");

        var compaction = MeshEdit.Compact(work.Positions, work.Faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithEdges(compaction.Edges(work.Chords)));
    }
}
