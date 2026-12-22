using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MeshTopologyToolkit.Operators
{
    /// <summary>
    /// Replaces the normals of a mesh: triangles connected through edges that are not steeper than <see cref="AngleDegrees"/> form a smooth
    /// patch and share normals, triangles of different patches do not. The input mesh is not modified.
    /// <para>
    /// Vertices at the same position count as one, so texture seams do not show up as hard edges. Each level of detail is smoothed on its own,
    /// materials don't separate patches. As with smoothing groups, an edge stays smooth at its vertices when its two sides belong to the same
    /// patch through other edges.
    /// </para>
    /// <para>
    /// Triangle strips and fans become triangle lists. Tangents are recomputed when the mesh has texture coordinates and removed otherwise,
    /// morph targets lose their normal deltas. Meshes without positions or draw calls are returned as they are.
    /// </para>
    /// </summary>
    public class AutoSmoothNormalsOperator : ContentOperatorBase
    {
        public AutoSmoothNormalsOperator(float angleDegrees = 45f)
        {
            AngleDegrees = angleDegrees;
        }

        /// <summary>The largest angle between the normals of two neighbouring triangles that is still smooth, 0 to 180.</summary>
        public float AngleDegrees { get; set; }

        /// <summary>Positions closer than this are the same vertex.</summary>
        public float PositionEpsilon { get; set; } = 1e-5f;

        private sealed class DrawCallCorners
        {
            public MeshDrawCall Call;
            public bool IsTriangles;
            /// <summary>Offsets into the source index buffer.</summary>
            public List<int> Corners = new List<int>();
            /// <summary>The normal index of every entry of <see cref="Corners"/>.</summary>
            public int[] Normals = Array.Empty<int>();
        }

        private sealed class NormalList
        {
            private readonly Dictionary<Vector3, int> _indices = new Dictionary<Vector3, int>();

            public ListMeshVertexAttribute<Vector3> Values { get; } = new ListMeshVertexAttribute<Vector3>();

            public int Add(Vector3 normal)
            {
                if (!_indices.TryGetValue(normal, out var index))
                {
                    index = Values.Count;
                    Values.Add(normal);
                    _indices.Add(normal, index);
                }
                return index;
            }
        }

        public override IMesh Transform(IMesh mesh)
        {
            if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions) || mesh.DrawCalls.Count == 0)
                return mesh;
            var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);

            var vertexOf = Weld(positions, out var welded);

            var calls = new List<DrawCallCorners>();
            foreach (var call in mesh.DrawCalls)
            {
                var work = new DrawCallCorners
                {
                    Call = call,
                    IsTriangles = call.Type == MeshTopology.TriangleList || call.Type == MeshTopology.TriangleStrip || call.Type == MeshTopology.TriangleFan,
                };
                if (work.IsTriangles)
                {
                    foreach (var face in call.GetFaces())
                    {
                        work.Corners.Add(face.A);
                        work.Corners.Add(face.B);
                        work.Corners.Add(face.C);
                    }
                }
                else
                {
                    work.Corners.AddRange(Enumerable.Range(call.StartIndex, call.NumIndices));
                }
                work.Normals = new int[work.Corners.Count];
                calls.Add(work);
            }

            var normals = new NormalList();
            foreach (var lod in calls.Where(c => c.IsTriangles).GroupBy(c => c.Call.LodLevel))
                Smooth(lod.ToList(), welded, vertexOf, positionIndices, normals);

            CopyNonTriangleNormals(mesh, calls, normals);

            return Assemble(mesh, calls, normals.Values);
        }

        // Maps every position element to a vertex shared by all elements at the same place.
        private int[] Weld(IMeshVertexAttribute<Vector3> positions, out List<Vector3> welded)
        {
            float eps = PositionEpsilon;
            var vertexOf = new int[positions.Count];
            var tree = new RTree3();
            var treeVertices = new List<int>();
            welded = new List<Vector3>();
            for (int i = 0; i < positions.Count; ++i)
            {
                var p = positions[i];
                int found = -1;
                bool finite = !p.IsNanOrInf();
                if (finite)
                {
                    foreach (var candidate in tree.Query(new BoundingBox3(p, eps)))
                    {
                        if (Vector3.DistanceSquared(welded[treeVertices[candidate]], p) <= eps * eps)
                        {
                            found = treeVertices[candidate];
                            break;
                        }
                    }
                }
                if (found < 0)
                {
                    found = welded.Count;
                    welded.Add(p);
                    if (finite)
                    {
                        tree.Insert(new BoundingBox3(p, eps));
                        treeVertices.Add(found);
                    }
                }
                vertexOf[i] = found;
            }

            // Normals are computed around the middle of the mesh, which keeps the precision of meshes far from the origin.
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var p in welded)
            {
                if (p.IsNanOrInf())
                    continue;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var center = (min + max) * 0.5f;
            if (!center.IsNanOrInf())
            {
                for (int i = 0; i < welded.Count; ++i)
                    welded[i] -= center;
            }
            return vertexOf;
        }

        private void Smooth(List<DrawCallCorners> calls, List<Vector3> welded, int[] vertexOf, IReadOnlyList<int> positionIndices, NormalList normals)
        {
            var faces = new List<IReadOnlyList<int>>();
            var targets = new List<(DrawCallCorners Call, int Corner)>();
            var degenerate = new List<(DrawCallCorners Call, int Corner)>();
            foreach (var call in calls)
            {
                for (int c = 0; c + 2 < call.Corners.Count; c += 3)
                {
                    var face = new int[3];
                    for (int k = 0; k < 3; ++k)
                        face[k] = vertexOf[positionIndices[call.Corners[c + k]]];
                    // Triangles that collapse to a line (strip stitching) would make the edges around them look non manifold.
                    if (face[0] == face[1] || face[1] == face[2] || face[0] == face[2])
                    {
                        degenerate.Add((call, c));
                        continue;
                    }
                    faces.Add(face);
                    targets.Add((call, c));
                }
            }

            var adjacency = new FaceAdjacency(welded, faces);
            var patchOf = new int[faces.Count];
            var patches = AutoSmoothing.FindPatches(adjacency, AngleDegrees);
            for (int p = 0; p < patches.Count; ++p)
                foreach (var f in patches[p])
                    patchOf[f] = p;
            var corners = AutoSmoothing.CornerNormals(adjacency, (face, other) => patchOf[face] == patchOf[other]);

            var normalOfVertex = new Dictionary<int, int>();
            for (int f = 0; f < faces.Count; ++f)
            {
                var (call, c) = targets[f];
                for (int k = 0; k < 3; ++k)
                {
                    int index = normals.Add(corners[f][k]);
                    call.Normals[c + k] = index;
                    normalOfVertex[faces[f][k]] = index;
                }
            }

            // Degenerate triangles are invisible: they reuse a normal of their vertex to not add vertices of their own.
            foreach (var (call, c) in degenerate)
            {
                for (int k = 0; k < 3; ++k)
                {
                    int vertex = vertexOf[positionIndices[call.Corners[c + k]]];
                    call.Normals[c + k] = normalOfVertex.TryGetValue(vertex, out var index) ? index : normals.Add(Vector3.UnitY);
                }
            }
        }

        // Lines and points have no surface to compute from, they keep the normals they had.
        private static void CopyNonTriangleNormals(IMesh mesh, List<DrawCallCorners> calls, NormalList normals)
        {
            IReadOnlyList<int>? sourceIndices = null;
            if (mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var source))
                sourceIndices = mesh.GetAttributeIndices(MeshAttributeKey.Normal);

            foreach (var call in calls.Where(c => !c.IsTriangles))
            {
                for (int i = 0; i < call.Corners.Count; ++i)
                    call.Normals[i] = normals.Add(sourceIndices != null ? source[sourceIndices[call.Corners[i]]] : Vector3.UnitY);
            }
        }

        private static IMesh Assemble(IMesh mesh, List<DrawCallCorners> calls, IMeshVertexAttribute<Vector3> normals)
        {
            var corners = calls.SelectMany(c => c.Corners).ToList();
            var result = new SeparatedIndexedMesh(mesh.Name);
            foreach (var key in mesh.GetAttributeKeys())
            {
                if (key == MeshAttributeKey.Normal || key == MeshAttributeKey.Tangent)
                    continue;
                var indices = mesh.GetAttributeIndices(key);
                result.AddAttribute(key, mesh.GetAttribute(key).DeepCopy(), corners.Select(c => indices[c]).ToList());
            }
            result.AddAttribute(MeshAttributeKey.Normal, normals, calls.SelectMany(c => c.Normals).ToList());

            int start = 0;
            foreach (var work in calls)
            {
                var type = work.IsTriangles ? MeshTopology.TriangleList : work.Call.Type;
                result.DrawCalls.Add(new MeshDrawCall(work.Call.LodLevel, work.Call.MaterialIndex, type, start, work.Corners.Count));
                start += work.Corners.Count;
            }

            foreach (var target in mesh.MorphTargets)
            {
                var copy = target.DeepCopy();
                copy.NormalDeltas = null;
                result.MorphTargets.Add(copy);
            }

            IMesh output = result;
            if (mesh.HasAttribute(MeshAttributeKey.Tangent) && mesh.HasAttribute(MeshAttributeKey.TexCoord))
                output = new EnsureTangentsOperator(true).Transform(output);
            if (mesh is UnifiedIndexedMesh)
                output = output.AsUnified();

            output.Name = mesh.Name;
            output.Lods.Clear();
            foreach (var lod in mesh.Lods)
                output.Lods.Add(lod);
            return output;
        }
    }
}
