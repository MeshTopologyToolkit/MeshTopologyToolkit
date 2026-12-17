using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// Chamfer of edges and vertices with one segment, on closed manifold surfaces. Every touched vertex disappears: each polygon around it
/// gets its corner cut back along its edges, each chamfered edge becomes a strip and each vertex a small polygon.
/// </summary>
public static class ChamferOps
{
    private const string NeedsClosedRing = "Chamfer needs edges and vertices with a closed ring of polygons around them (not on an open border).";

    /// <param name="segments">How many strips replace each edge (1 is flat).</param>
    /// <param name="round">0 keeps the strips flat, 1 rounds them (a quadratic curve through the old corner).</param>
    public static OpResult ChamferEdges(PolyMesh mesh, SubSelection selection, float amount, int segments = 1, float round = 0f)
    {
        var edges = selection.Edges.Where(e => e.A >= 0 && e.B >= 0 && e.A < mesh.Positions.Count && e.B < mesh.Positions.Count && mesh.Topology.FacesOfEdge(e).Count > 0).ToHashSet();
        if (edges.Count == 0)
            return OpResult.Fail(mesh, selection, "Select edges to chamfer.");
        if (edges.Any(e => mesh.Topology.FacesOfEdge(e).Count != 2))
            return OpResult.Fail(mesh, selection, "Chamfer needs edges with a polygon on both sides (not border edges).");
        return Core(mesh, selection, edges, new HashSet<int>(), amount, segments, round);
    }

    public static OpResult ChamferVertices(PolyMesh mesh, SubSelection selection, float amount, int segments = 1, float round = 0f)
    {
        var vertices = selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count).ToHashSet();
        if (vertices.Count == 0)
            return OpResult.Fail(mesh, selection, "Select vertices to chamfer.");
        return Core(mesh, selection, new HashSet<EdgeKey>(), vertices, amount, segments, round);
    }

    private static OpResult Core(PolyMesh mesh, SubSelection selection, HashSet<EdgeKey> edges, HashSet<int> cutVertices, float amount, int segments, float round)
    {
        segments = Math.Clamp(segments, 1, 16);
        round = Math.Clamp(round, 0f, 1f);
        if (!(amount > 0f) || !float.IsFinite(amount))
            return OpResult.Fail(mesh, selection, "The chamfer amount must be positive.");

        var touched = new SortedSet<int>(cutVertices);
        foreach (var e in edges)
        {
            touched.Add(e.A);
            touched.Add(e.B);
        }

        var positions = mesh.Positions.ToList();
        var original = mesh.Positions;
        var slots = new Dictionary<(int, int), int>();
        var inners = new Dictionary<(int, int), int>();
        var lists = new Dictionary<(int, int), List<int>>();
        var rings = new List<List<int>>();
        var fans = new Dictionary<int, List<MeshEdit.FanStep>>();
        var closedFan = new Dictionary<int, bool>();
        var curves = new Dictionary<(int, int, int), int[]>();

        foreach (var v in touched)
        {
            var fan = MeshEdit.VertexFan(mesh, v);
            closedFan[v] = fan != null;
            fan ??= MeshEdit.OpenFan(mesh, v);
            if (fan == null)
                return OpResult.Fail(mesh, selection, NeedsClosedRing);
            fans[v] = fan;
        }

        // The vertices strictly between two cut points at a corner, along a curve through the old corner; shared by everything that uses that corner edge.
        int[] Curve(int v, int from, int to)
        {
            if (segments <= 1 || from == to)
                return Array.Empty<int>();
            bool swap = from > to;
            int lo = swap ? to : from, hi = swap ? from : to;
            if (!curves.TryGetValue((v, lo, hi), out var made))
            {
                var control = Vector3.Lerp((positions[lo] + positions[hi]) * 0.5f, original[v], round);
                made = new int[segments - 1];
                for (int k = 1; k < segments; ++k)
                {
                    float t = k / (float)segments;
                    positions.Add((1 - t) * (1 - t) * positions[lo] + 2 * t * (1 - t) * control + t * t * positions[hi]);
                    made[k - 1] = positions.Count - 1;
                }
                curves[(v, lo, hi)] = made;
            }
            return swap ? made.Reverse().ToArray() : made;
        }

        int Slot(int v, int n)
        {
            if (slots.TryGetValue((v, n), out var existing))
                return existing;
            var along = original[n] - original[v];
            float length = along.Length();
            float d = MathF.Min(amount, 0.49f * length);
            positions.Add(original[v] + (length > 0 ? along / length : Vector3.Zero) * d);
            return slots[(v, n)] = positions.Count - 1;
        }

        int Inner(int v, int face, int prev, int next)
        {
            if (inners.TryGetValue((v, face), out var existing))
                return existing;
            var u1 = MeshEdit.SafeNormalize(original[prev] - original[v], Vector3.UnitX);
            var u2 = MeshEdit.SafeNormalize(original[next] - original[v], Vector3.UnitY);
            var bisector = u1 + u2;
            var position = original[v];
            if (bisector.LengthSquared() > 1e-10f)
            {
                float halfAngleSin = MathF.Sqrt(MathF.Max(1e-6f, (1f - Vector3.Dot(u1, u2)) * 0.5f));
                float shortest = MathF.Min((original[prev] - original[v]).Length(), (original[next] - original[v]).Length());
                position += Vector3.Normalize(bisector) * MathF.Min(amount / halfAngleSin, 0.49f * shortest / MathF.Max(0.1f, halfAngleSin));
            }
            positions.Add(position);
            return inners[(v, face)] = positions.Count - 1;
        }

        foreach (var v in touched)
        {
            var ring = new List<int>();
            foreach (var step in fans[v])
            {
                bool selPrev = edges.Contains(new EdgeKey(v, step.Prev));
                bool selNext = edges.Contains(new EdgeKey(v, step.Next));
                List<int> list;
                if (selPrev && selNext)
                    list = new List<int> { Inner(v, step.Face, step.Prev, step.Next) };
                else if (selPrev)
                    list = new List<int> { Slot(v, step.Next) };
                else if (selNext)
                    list = new List<int> { Slot(v, step.Prev) };
                else
                {
                    int sp = Slot(v, step.Prev), sn = Slot(v, step.Next);
                    list = new List<int> { sp };
                    list.AddRange(Curve(v, sp, sn));
                    list.Add(sn);
                }
                lists[(step.Face, v)] = list;
                // The ring that closes the hole left by the vertex runs against the polygons' winding.
                for (int i = list.Count - 1; i >= 0; --i)
                    ring.Add(list[i]);
            }
            rings.Add(closedFan[v] ? Dedupe(RingWithCurves(ring, v, edges, fans[v], lists, Curve)) : new List<int>());
        }

        var faces = new List<PolyFace>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            if (!face.Vertices.Any(touched.Contains))
            {
                faces.Add(face);
                continue;
            }
            var affine = FaceUv.Affine(original, face);
            var vs = new List<int>();
            foreach (var c in face.Vertices)
            {
                if (touched.Contains(c))
                    vs.AddRange(lists[(f, c)]);
                else
                    vs.Add(c);
            }
            faces.Add(face.WithVertices(vs, vs.Select(v => affine(positions[v])).ToList()));
        }

        var longEdges = new List<EdgeKey>();
        foreach (var e in edges)
        {
            var around = mesh.Topology.FacesOfEdge(e);
            if (around.Count != 2)
                return OpResult.Fail(mesh, selection, NeedsClosedRing);
            int fa = -1, fb = -1;
            foreach (var f in around)
            {
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                {
                    int a = vs[i], b = vs[(i + 1) % vs.Count];
                    if (a == e.A && b == e.B)
                        fa = f;
                    else if (a == e.B && b == e.A)
                        fb = f;
                }
            }
            if (fa < 0 || fb < 0)
                return OpResult.Fail(mesh, selection, NeedsClosedRing);
            // fa runs v->w, fb runs w->v.
            int v0 = e.A, w0 = e.B;
            int va = lists[(fa, v0)][^1];
            int wa = lists[(fa, w0)][0];
            int wb = lists[(fb, w0)][^1];
            int vb = lists[(fb, v0)][0];
            var vLadder = new List<int> { va };
            vLadder.AddRange(Curve(v0, va, vb));
            vLadder.Add(vb);
            var wLadder = new List<int> { wa };
            wLadder.AddRange(Curve(w0, wa, wb));
            wLadder.Add(wb);
            if (vLadder.Count != wLadder.Count)
                return OpResult.Fail(mesh, selection, "The chamfer could not be built here.");
            for (int k = 0; k + 1 < vLadder.Count; ++k)
            {
                var corners = Dedupe(new List<int> { wLadder[k], vLadder[k], vLadder[k + 1], wLadder[k + 1] });
                if (corners.Count < 3)
                    continue;
                faces.Add(new PolyFace(corners, FaceUv.Planar(corners.Select(i => positions[i]).ToList()), mesh.Faces[fa].MaterialId));
            }
            if (va != wa)
                longEdges.Add(new EdgeKey(va, wa));
            if (vb != wb)
                longEdges.Add(new EdgeKey(vb, wb));
        }

        foreach (var v in touched)
        {
            var ring = rings[touched.ToList().IndexOf(v)];
            if (ring.Count < 3)
                continue;
            var firstFace = mesh.Faces[fans[v][0].Face];
            faces.Add(new PolyFace(ring, FaceUv.Planar(ring.Select(i => positions[i]).ToList()), firstFace.MaterialId));
        }

        var compaction = MeshEdit.Compact(positions, faces);
        var result = SubSelection.Empty.WithEdges(compaction.Edges(longEdges));
        if (edges.Count == 0)
            result = SubSelection.Empty.WithVertices(compaction.Vertices(slots.Values));
        return new OpResult(compaction.Mesh, result);
    }

    /// <summary>Adds the curve points on the strip ends between the faces of a corner ring (the places where a chamfered edge leaves the vertex).</summary>
    private static List<int> RingWithCurves(List<int> ring, int v, HashSet<EdgeKey> edges, List<MeshEdit.FanStep> fan, Dictionary<(int, int), List<int>> lists, Func<int, int, int, int[]> curve)
    {
        var result = new List<int>();
        for (int i = 0; i < fan.Count; ++i)
        {
            var current = fan[i];
            var next = fan[(i + 1) % fan.Count];
            var l = lists[(current.Face, v)];
            for (int k = l.Count - 1; k >= 0; --k)
                result.Add(l[k]);
            // Between this polygon (ending at its Prev edge) and the next one, a chamfered edge leaves a gap that the curve fills.
            if (edges.Contains(new EdgeKey(v, current.Prev)))
            {
                int fromVertex = l[0];
                int toVertex = lists[(next.Face, v)][^1];
                result.AddRange(curve(v, fromVertex, toVertex));
            }
        }
        return result;
    }

    private static List<int> Dedupe(List<int> ring)
    {
        var result = new List<int>();
        foreach (var v in ring)
            if (result.Count == 0 || result[^1] != v)
                result.Add(v);
        while (result.Count > 1 && result[0] == result[^1])
            result.RemoveAt(result.Count - 1);
        return result;
    }
}
