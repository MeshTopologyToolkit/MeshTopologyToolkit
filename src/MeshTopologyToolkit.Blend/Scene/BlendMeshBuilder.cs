using System.Numerics;

namespace MeshTopologyToolkit.Blend;

/// <summary>A mesh built from a Blender mesh, with the mapping needed to attach skin weights and morph targets.</summary>
internal sealed class BlendMeshBuildResult
{
    public BlendMeshBuildResult(SeparatedIndexedMesh mesh, BlendMeshData source, int[] cornerVertex, int[] sourceCorner, List<int> materialSlots)
    {
        Mesh = mesh;
        Source = source;
        CornerVertex = cornerVertex;
        SourceCorner = sourceCorner;
        MaterialSlots = materialSlots;
    }

    public SeparatedIndexedMesh Mesh { get; }
    public BlendMeshData Source { get; }

    /// <summary>Blender vertex of every output (triangle) corner. These are also the indices of the position attribute.</summary>
    public int[] CornerVertex { get; }

    /// <summary>Blender corner (loop) of every output corner.</summary>
    public int[] SourceCorner { get; }

    /// <summary>Material slot of each draw call, in draw call order.</summary>
    public List<int> MaterialSlots { get; }
}

/// <summary>
/// Converts <see cref="BlendMeshData"/> to a <see cref="SeparatedIndexedMesh"/>: polygons are triangulated and grouped by material slot,
/// normals follow Blender's flat / smooth / sharp edge / auto smooth rules, UV maps and color attributes become texture coordinate and color sets.
/// Blender's own coordinate system and UV origin are kept; <see cref="BlendFileFormat.FormatToGltfTransform"/> converts them.
/// </summary>
internal static class BlendMeshBuilder
{
    public static BlendMeshBuildResult? Build(BlendMeshData d, string name)
    {
        if (d.FaceCount == 0 || d.VertexCount == 0 || d.CornerCount == 0) return null;

        // Triangulate and group by material slot.
        var bySlot = new SortedDictionary<int, List<int>>(); // slot -> flat list of (face, localA, localB, localC)
        var polygon = new List<Vector3>();
        var tris = new List<int>();
        for (int f = 0; f < d.FaceCount; ++f)
        {
            int start = d.FaceOffsets[f], end = d.FaceOffsets[f + 1];
            int n = end - start;
            if (n < 3 || start < 0 || end > d.CornerCount) continue;

            tris.Clear();
            if (n == 3)
            {
                tris.Add(0); tris.Add(1); tris.Add(2);
            }
            else
            {
                polygon.Clear();
                var valid = true;
                for (int c = start; c < end; ++c)
                {
                    var v = d.CornerVert[c];
                    if (v < 0 || v >= d.VertexCount) { valid = false; break; }
                    polygon.Add(d.Positions[v]);
                }
                if (!valid) continue;
                PolygonTriangulator.TriangulatePlanar(polygon, tris);
            }

            var slot = d.FaceMaterial != null ? Math.Max(0, d.FaceMaterial[f]) : 0;
            if (!bySlot.TryGetValue(slot, out var list)) bySlot[slot] = list = new List<int>();
            for (int t = 0; t + 2 < tris.Count; t += 3)
            {
                list.Add(f);
                list.Add(start + tris[t]);
                list.Add(start + tris[t + 1]);
                list.Add(start + tris[t + 2]);
            }
        }
        if (bySlot.Count == 0) return null;

        var mesh = new SeparatedIndexedMesh(name);
        var cornerVertex = new List<int>();
        var sourceCorner = new List<int>();
        var slots = new List<int>();
        foreach (var kv in bySlot)
        {
            int first = cornerVertex.Count;
            var list = kv.Value;
            for (int i = 0; i < list.Count; i += 4)
            {
                for (int k = 1; k <= 3; ++k)
                {
                    var corner = list[i + k];
                    sourceCorner.Add(corner);
                    cornerVertex.Add(d.CornerVert[corner]);
                }
            }
            mesh.DrawCalls.Add(new MeshDrawCall(kv.Key, MeshTopology.TriangleList, first, cornerVertex.Count - first));
            slots.Add(kv.Key);
        }

        // Positions: one element per Blender vertex, so morph target deltas and skin weights line up with vertices.
        var positions = new ListMeshVertexAttribute<Vector3>(d.VertexCount);
        positions.AddRange(d.Positions);
        mesh.SetAttribute(MeshAttributeKey.Position, positions, cornerVertex);

        // Normals
        var normals = ComputeNormals(d, out var normalOfCorner);
        mesh.SetAttribute(MeshAttributeKey.Normal, normals, sourceCorner.Select(c => normalOfCorner[c]).ToList());

        // UV maps
        var uvAttributes = d.Attributes.Where(a => a.Domain == BlendDomain.Corner && a.Type == BlendAttrType.Float2 && !a.Name.StartsWith(".")).ToList();
        var defaultUv = uvAttributes.FirstOrDefault(a => a.Name == d.DefaultUvName);
        if (defaultUv != null)
        {
            uvAttributes.Remove(defaultUv);
            uvAttributes.Insert(0, defaultUv);
        }
        for (int set = 0; set < uvAttributes.Count; ++set)
        {
            var attribute = uvAttributes[set];
            var uvs = new ListMeshVertexAttribute<Vector2>(d.CornerCount);
            for (int c = 0; c < d.CornerCount; ++c) uvs.Add(attribute.GetVector2(c));
            mesh.SetAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, set), uvs, sourceCorner);
        }

        // Colors
        var colorAttributes = d.Attributes.Where(a => (a.Domain == BlendDomain.Corner || a.Domain == BlendDomain.Point) &&
                                                      (a.Type == BlendAttrType.ColorByte || a.Type == BlendAttrType.ColorFloat) && !a.Name.StartsWith(".")).ToList();
        var defaultColor = colorAttributes.FirstOrDefault(a => a.Name == d.DefaultColorName);
        if (defaultColor != null)
        {
            colorAttributes.Remove(defaultColor);
            colorAttributes.Insert(0, defaultColor);
        }
        for (int set = 0; set < colorAttributes.Count; ++set)
        {
            var attribute = colorAttributes[set];
            var colors = new ListMeshVertexAttribute<Vector4>(attribute.Count);
            for (int i = 0; i < attribute.Count; ++i) colors.Add(attribute.GetColor(i));
            mesh.SetAttribute(new MeshAttributeKey(MeshAttributeNames.Color, set), colors, attribute.Domain == BlendDomain.Point ? cornerVertex : sourceCorner);
        }

        return new BlendMeshBuildResult(mesh, d, cornerVertex.ToArray(), sourceCorner.ToArray(), slots);
    }

    // ----- normals -----

    /// <summary>
    /// Blender's shading rules: flat faces use the face normal. Smooth faces share a normal at a vertex with the neighbouring smooth faces they
    /// are connected to through edges that are not sharp (and, with auto smooth, not steeper than the smoothing angle). Edges used by more than
    /// two faces count as sharp. A shared normal is the average of the face normals weighted by the angle each face has at the vertex.
    /// </summary>
    private static ListMeshVertexAttribute<Vector3> ComputeNormals(BlendMeshData d, out int[] normalOfCorner)
    {
        var faceNormals = new Vector3[d.FaceCount];
        for (int f = 0; f < d.FaceCount; ++f) faceNormals[f] = FaceNormal(d, f);

        // Edge identity from the vertex pair, which does not depend on the stored edge indices being present.
        var edgeIds = new Dictionary<(int, int), int>();
        var edgeCorners = new List<List<int>>();
        var cornerFace = new int[d.CornerCount];
        var cornerEdge = new int[d.CornerCount];
        var edgeSharp = new List<bool>();
        for (int f = 0; f < d.FaceCount; ++f)
        {
            int start = d.FaceOffsets[f], end = d.FaceOffsets[f + 1];
            for (int c = start; c < end; ++c)
            {
                cornerFace[c] = f;
                int next = c + 1 == end ? start : c + 1;
                int a = d.CornerVert[c], b = d.CornerVert[next];
                var key = a < b ? (a, b) : (b, a);
                if (!edgeIds.TryGetValue(key, out var id))
                {
                    id = edgeCorners.Count;
                    edgeIds.Add(key, id);
                    edgeCorners.Add(new List<int>(2));
                    edgeSharp.Add(false);
                }
                cornerEdge[c] = id;
                edgeCorners[id].Add(c);
                var stored = d.CornerEdge[c];
                if (d.EdgeSharp != null && stored >= 0 && stored < d.EdgeSharp.Length && d.EdgeSharp[stored]) edgeSharp[id] = true;
            }
        }

        var parent = new int[d.CornerCount];
        for (int i = 0; i < parent.Length; ++i) parent[i] = i;
        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }
        void Union(int a, int b)
        {
            a = Find(a); b = Find(b);
            if (a != b) parent[a] = b;
        }
        int NextCorner(int c)
        {
            int f = cornerFace[c];
            return c + 1 == d.FaceOffsets[f + 1] ? d.FaceOffsets[f] : c + 1;
        }

        var cosLimit = d.AutoSmoothAngle.HasValue ? MathF.Cos(d.AutoSmoothAngle.Value) : -2f;
        for (int e = 0; e < edgeCorners.Count; ++e)
        {
            var uses = edgeCorners[e];
            if (uses.Count != 2 || edgeSharp[e]) continue;
            int ca = uses[0], cb = uses[1];
            int fa = cornerFace[ca], fb = cornerFace[cb];
            if (fa == fb) continue;
            if (d.FaceFlat != null && (d.FaceFlat[fa] || d.FaceFlat[fb])) continue;
            if (Vector3.Dot(faceNormals[fa], faceNormals[fb]) < cosLimit) continue;

            int na = NextCorner(ca), nb = NextCorner(cb);
            foreach (var vertex in new[] { d.CornerVert[ca], d.CornerVert[na] })
            {
                int cornerA = d.CornerVert[ca] == vertex ? ca : na;
                int cornerB = d.CornerVert[cb] == vertex ? cb : nb;
                Union(cornerA, cornerB);
            }
        }

        // Accumulate, angle weighted, per group.
        var sums = new Dictionary<int, Vector3>();
        for (int f = 0; f < d.FaceCount; ++f)
        {
            if (d.FaceFlat != null && d.FaceFlat[f]) continue;
            int start = d.FaceOffsets[f], end = d.FaceOffsets[f + 1];
            int n = end - start;
            if (n < 3) continue;
            for (int c = start; c < end; ++c)
            {
                int prev = c == start ? end - 1 : c - 1;
                int next = c + 1 == end ? start : c + 1;
                var p = d.Positions[d.CornerVert[c]];
                var toPrev = d.Positions[d.CornerVert[prev]] - p;
                var toNext = d.Positions[d.CornerVert[next]] - p;
                var lp = toPrev.Length();
                var ln = toNext.Length();
                var angle = lp > 1e-12f && ln > 1e-12f ? MathF.Acos(Math.Clamp(Vector3.Dot(toPrev, toNext) / (lp * ln), -1f, 1f)) : 0f;
                var root = Find(c);
                sums[root] = (sums.TryGetValue(root, out var s) ? s : Vector3.Zero) + faceNormals[f] * angle;
            }
        }

        var normals = new ListMeshVertexAttribute<Vector3>();
        normalOfCorner = new int[d.CornerCount];
        var groupIndex = new Dictionary<int, int>();
        for (int f = 0; f < d.FaceCount; ++f)
        {
            int start = d.FaceOffsets[f], end = d.FaceOffsets[f + 1];
            if (end - start < 3) continue;
            if (d.FaceFlat != null && d.FaceFlat[f])
            {
                int index = normals.Count;
                normals.Add(faceNormals[f]);
                for (int c = start; c < end; ++c) normalOfCorner[c] = index;
                continue;
            }
            for (int c = start; c < end; ++c)
            {
                var root = Find(c);
                if (!groupIndex.TryGetValue(root, out var index))
                {
                    index = normals.Count;
                    groupIndex.Add(root, index);
                    var sum = sums.TryGetValue(root, out var s) ? s : faceNormals[f];
                    normals.Add(sum.LengthSquared() > 1e-20f ? Vector3.Normalize(sum) : faceNormals[f]);
                }
                normalOfCorner[c] = index;
            }
        }
        if (normals.Count == 0) normals.Add(Vector3.UnitZ);
        return normals;
    }

    /// <summary>Unit face normal by Newell's method (counter clockwise winding gives the outward direction).</summary>
    private static Vector3 FaceNormal(BlendMeshData d, int face)
    {
        int start = d.FaceOffsets[face], end = d.FaceOffsets[face + 1];
        var normal = Vector3.Zero;
        for (int c = start; c < end; ++c)
        {
            int next = c + 1 == end ? start : c + 1;
            var a = d.Positions[d.CornerVert[c]];
            var b = d.Positions[d.CornerVert[next]];
            normal.X += (a.Y - b.Y) * (a.Z + b.Z);
            normal.Y += (a.Z - b.Z) * (a.X + b.X);
            normal.Z += (a.X - b.X) * (a.Y + b.Y);
        }
        return normal.LengthSquared() > 1e-20f ? Vector3.Normalize(normal) : Vector3.UnitZ;
    }
}
