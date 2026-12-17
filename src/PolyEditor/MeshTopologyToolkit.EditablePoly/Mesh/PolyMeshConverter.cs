using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Converts between <see cref="PolyMesh"/> and the toolkit's indexed triangle meshes.</summary>
public static class PolyMeshConverter
{
    /// <summary>
    /// A triangle mesh for rendering and export: n-gons are triangulated, normals follow the smoothing groups, there is one UV channel
    /// and one draw call per material ID (the material index of a draw call is its ID minus one).
    /// </summary>
    public static UnifiedIndexedMesh ToMesh(PolyMesh mesh, string? name = null) => ToMesh(mesh, name, out _);

    /// <summary>Like <see cref="ToMesh(PolyMesh, string?)"/>; <paramref name="sourceVertices"/> tells which vertex of <paramref name="mesh"/> each output vertex came from (for per vertex data such as skin weights).</summary>
    public static UnifiedIndexedMesh ToMesh(PolyMesh mesh, string? name, out int[] sourceVertices)
    {
        var sources = new List<int>();
        var normals = Shading.CornerNormals(mesh);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normalList = new ListMeshVertexAttribute<Vector3>();
        var uvList = new ListMeshVertexAttribute<Vector2>();
        var lookup = new Dictionary<(Vector3, Vector3, Vector2), int>();
        var indices = new List<int>();
        var result = new UnifiedIndexedMesh(name);

        var order = Enumerable.Range(0, mesh.Faces.Count).OrderBy(f => mesh.Faces[f].MaterialId).ThenBy(f => f).ToList();
        var corners = new List<Vector3>();
        var local = new List<int>();
        int drawStart = 0, drawMaterial = -1;
        foreach (var f in order)
        {
            var face = mesh.Faces[f];
            if (face.MaterialId != drawMaterial)
            {
                if (drawMaterial >= 0)
                    result.DrawCalls.Add(new MeshDrawCall(drawMaterial - 1, MeshTopology.TriangleList, drawStart, indices.Count - drawStart));
                drawMaterial = face.MaterialId;
                drawStart = indices.Count;
            }

            corners.Clear();
            foreach (var v in face.Vertices)
                corners.Add(mesh.Positions[v]);
            local.Clear();
            PolygonTriangulator.TriangulatePlanar(corners, local);
            foreach (var c in local)
            {
                var key = (corners[c], normals[f][c], face.Uv[c]);
                if (!lookup.TryGetValue(key, out var index))
                {
                    index = positions.Count;
                    lookup[key] = index;
                    positions.Add(key.Item1);
                    normalList.Add(key.Item2);
                    uvList.Add(key.Item3);
                    sources.Add(face.Vertices[c]);
                }
                indices.Add(index);
            }
        }
        if (drawMaterial >= 0)
            result.DrawCalls.Add(new MeshDrawCall(drawMaterial - 1, MeshTopology.TriangleList, drawStart, indices.Count - drawStart));

        foreach (var i in indices)
            result.Indices.Add(i);
        result.AddAttribute(MeshAttributeKey.Position, positions);
        result.AddAttribute(MeshAttributeKey.Normal, normalList);
        result.AddAttribute(MeshAttributeKey.TexCoord, uvList);
        sourceVertices = sources.ToArray();
        return result;
    }

    /// <summary>
    /// A poly mesh made of the triangles of <paramref name="mesh"/>: positions closer than <paramref name="weldDistance"/> become one vertex,
    /// material index + 1 becomes the material ID, smoothing is off. Returns null for meshes it cannot edit (no positions, morph targets).
    /// </summary>
    public static PolyMesh? FromMesh(IMesh mesh, float weldDistance = 1e-5f)
    {
        if (mesh.MorphTargets.Count > 0 || !mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions))
            return null;
        var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        IMeshVertexAttribute<Vector2>? uvs = null;
        IReadOnlyList<int>? uvIndices = null;
        if (mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uvAttribute) && mesh.TryGetAttributeIndices(MeshAttributeKey.TexCoord, out var found))
        {
            uvs = uvAttribute;
            uvIndices = found;
        }

        var builder = new PolyMeshBuilder();
        var welded = new Dictionary<(long, long, long), int>();
        float cell = Math.Max(weldDistance, 1e-9f);
        int Weld(Vector3 p)
        {
            var key = ((long)MathF.Round(p.X / cell), (long)MathF.Round(p.Y / cell), (long)MathF.Round(p.Z / cell));
            if (!welded.TryGetValue(key, out var index))
            {
                index = builder.AddVertex(p);
                welded[key] = index;
            }
            return index;
        }

        foreach (var draw in mesh.DrawCalls)
        {
            if (draw.LodLevel != 0)
                continue;
            int material = Math.Max(draw.MaterialIndex, 0) + 1;
            foreach (var corner in draw.GetFaces())
            {
                var corners = new[] { corner.A, corner.B, corner.C };
                var vertices = corners.Select(c => Weld(positions[positionIndices[c]])).ToArray();
                if (vertices.Distinct().Count() != 3)
                    continue;
                var uv = corners.Select(c => uvs != null && uvIndices != null ? uvs[uvIndices[c]] : Vector2.Zero).ToArray();
                builder.AddFace(vertices, uv, material);
            }
        }
        return builder.Faces.Count == 0 ? null : builder.ToMesh();
    }
}
