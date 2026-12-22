using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MeshTopologyToolkit
{
    /// <summary>Angle based smoothing of polygons: smooth patches, smoothing groups and corner normals.</summary>
    public static class AutoSmoothing
    {
        /// <summary>
        /// Splits faces into smooth patches. Two faces join across an edge that only they use when their normals differ by no more than
        /// <paramref name="angleDegrees"/>. Degenerate faces never join. A face that joins nothing is a patch of its own.
        /// </summary>
        /// <param name="adjacency">The faces.</param>
        /// <param name="angleDegrees">The largest angle between face normals that is still smooth, 0 to 180.</param>
        /// <param name="picked">The faces to split; null means every face.</param>
        public static List<List<int>> FindPatches(FaceAdjacency adjacency, float angleDegrees, ISet<int>? picked = null)
        {
            float cos = MathF.Cos(Math.Clamp(angleDegrees, 0f, 180f) * MathF.PI / 180f);
            var visited = new bool[adjacency.FaceCount];
            var patches = new List<List<int>>();
            for (int start = 0; start < adjacency.FaceCount; ++start)
            {
                if (visited[start] || (picked != null && !picked.Contains(start)))
                    continue;
                var patch = new List<int>();
                var stack = new Stack<int>();
                stack.Push(start);
                visited[start] = true;
                while (stack.Count > 0)
                {
                    int f = stack.Pop();
                    patch.Add(f);
                    var vs = adjacency.Faces[f];
                    var nf = Vector3.Normalize(adjacency.FaceNormalVector(f));
                    for (int i = 0; i < vs.Count; ++i)
                    {
                        var around = adjacency.FacesOfEdge(new EdgeKey(vs[i], vs[(i + 1) % vs.Count]));
                        if (around.Count != 2)
                            continue;
                        int other = around[0] == f ? around[1] : around[0];
                        if (visited[other] || (picked != null && !picked.Contains(other)))
                            continue;
                        if (Vector3.Dot(nf, Vector3.Normalize(adjacency.FaceNormalVector(other))) >= cos - 1e-6f)
                        {
                            visited[other] = true;
                            stack.Push(other);
                        }
                    }
                }
                patches.Add(patch);
            }
            return patches;
        }

        /// <summary>
        /// Gives the faces of each patch a smoothing group (one of 32 bits) that no face sharing a vertex with the patch uses, so patches that
        /// meet do not blend. If all bits are taken the least used one is repeated. Patches of a single face get no group (flat).
        /// </summary>
        /// <param name="adjacency">The faces.</param>
        /// <param name="patches">The patches to assign, see <see cref="FindPatches"/>.</param>
        /// <param name="existingGroups">The current groups of every face. Faces that are in no patch keep theirs.</param>
        /// <returns>The new groups of every face.</returns>
        public static uint[] AssignGroups(FaceAdjacency adjacency, IReadOnlyList<IReadOnlyList<int>> patches, IReadOnlyList<uint> existingGroups)
        {
            var assigned = existingGroups.ToArray();
            foreach (var patch in patches)
                foreach (var f in patch)
                    assigned[f] = 0u;

            var usage = new int[32];
            foreach (var patch in patches)
            {
                if (patch.Count < 2)
                    continue;
                uint used = 0;
                foreach (var f in patch)
                    foreach (var v in adjacency.Faces[f])
                        foreach (var other in adjacency.FacesOfVertex(v))
                            used |= assigned[other];
                int bit = -1;
                for (int b = 0; b < 32 && bit < 0; ++b)
                    if ((used & (1u << b)) == 0)
                        bit = b;
                if (bit < 0)
                    bit = Enumerable.Range(0, 32).OrderBy(b => usage[b]).First();
                ++usage[bit];
                foreach (var f in patch)
                    assigned[f] = 1u << bit;
            }
            return assigned;
        }

        /// <summary>
        /// One unit normal per corner of every face: the area weighted average of the normals of the faces around the corner's vertex that
        /// <paramref name="blends"/> accepts. A corner with nothing to average gets the normal of its face.
        /// </summary>
        /// <param name="adjacency">The faces.</param>
        /// <param name="blends">Called with a face and a face around one of its vertices (possibly itself).</param>
        public static Vector3[][] CornerNormals(FaceAdjacency adjacency, Func<int, int, bool> blends)
        {
            var result = new Vector3[adjacency.FaceCount][];
            for (int f = 0; f < adjacency.FaceCount; ++f)
            {
                var face = adjacency.Faces[f];
                var normals = new Vector3[face.Count];
                var flat = adjacency.FaceNormal(f);
                for (int c = 0; c < face.Count; ++c)
                {
                    var sum = Vector3.Zero;
                    foreach (var other in adjacency.FacesOfVertex(face[c]))
                        if (blends(f, other))
                            sum += adjacency.FaceNormalVector(other);
                    float length = sum.Length();
                    normals[c] = length > 1e-12f ? sum / length : flat;
                }
                result[f] = normals;
            }
            return result;
        }
    }
}
