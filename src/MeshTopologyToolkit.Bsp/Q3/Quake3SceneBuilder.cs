using MeshTopologyToolkit.Archives;
using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Converts a parsed Quake III BSP into scenes, meshes and materials (in map space).</summary>
internal sealed class Quake3SceneBuilder : BspSceneBuilderBase
{
    private readonly Q3BspData _bsp;
    private readonly Quake3Materials _textures;
    private readonly Dictionary<(string shader, int page), Material> _materials = new Dictionary<(string, int), Material>();
    private readonly Dictionary<int, (int page, int x, int y)> _lightmapBlocks = new Dictionary<int, (int, int, int)>();
    private (int page, int x, int y)? _whiteBlock;

    public Quake3SceneBuilder(Q3BspData bsp, BspReadOptions options, SearchPathFileSystem search, string mapName, IFileSystemEntry entry)
        : base(options, search, mapName, entry)
    {
        _bsp = bsp;
        _textures = new Quake3Materials(search, Q3ShaderLibrary.Load(search), () => GetMissingTexture(TextureFilter.Linear));
    }

    protected override string EntityText => _bsp.Entities;

    protected override int ModelCount => _bsp.Models.Length;

    protected override IEnumerable<Material> Materials => _materials.Values;

    private sealed class Group
    {
        public string Shader = "";
        public int Page;
        public readonly ListMeshVertexAttribute<Vector3> Positions = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector3> Normals = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector2> Uv0 = new ListMeshVertexAttribute<Vector2>();
        public readonly ListMeshVertexAttribute<Vector2> Uv1 = new ListMeshVertexAttribute<Vector2>();
        public readonly ListMeshVertexAttribute<Vector4> Colors = new ListMeshVertexAttribute<Vector4>();
        public readonly List<int> Indices = new List<int>();
        public bool VertexLit;
    }

    protected override (IMesh mesh, List<Material> materials)? BuildModelMesh(int modelIndex)
    {
        var model = _bsp.Models[modelIndex];
        var groups = new Dictionary<(string, int), Group>();
        var order = new List<Group>();

        var first = Math.Max(0, model.FirstSurface);
        var last = Math.Min(_bsp.Surfaces.Length, model.FirstSurface + model.NumSurfaces);
        for (int s = first; s < last; ++s)
            AddSurface(_bsp.Surfaces[s], groups, order);
        if (order.Count == 0) return null;

        var mesh = new UnifiedIndexedMesh(MeshName(modelIndex));
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uv0 = new ListMeshVertexAttribute<Vector2>();
        var uv1 = new ListMeshVertexAttribute<Vector2>();
        var colors = new ListMeshVertexAttribute<Vector4>();
        var materials = new List<Material>();
        var anyLightmap = false;
        var anyVertexLit = false;

        foreach (var group in order)
        {
            var baseVertex = positions.Count;
            positions.AddRange(group.Positions);
            normals.AddRange(group.Normals);
            uv0.AddRange(group.Uv0);
            uv1.AddRange(group.Uv1);
            colors.AddRange(group.Colors);
            var start = mesh.Indices.Count;
            foreach (var index in group.Indices)
                mesh.Indices.Add(baseVertex + index);
            mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, start, group.Indices.Count));
            materials.Add(GetMaterial(group.Shader, group.Page));
            anyLightmap |= group.Page >= 0;
            anyVertexLit |= group.VertexLit;
        }

        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uv0);
        if (anyLightmap)
            mesh.AddAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), uv1);
        if (anyVertexLit)
            mesh.AddAttribute(MeshAttributeKey.Color, colors);

        _content.Add(mesh);
        return (mesh, materials);
    }

    private void AddSurface(Q3Surface surface, Dictionary<(string, int), Group> groups, List<Group> order)
    {
        if (surface.Type == Q3SurfaceType.Flare || surface.Type == Q3SurfaceType.Bad) return;
        if (surface.Shader < 0 || surface.Shader >= _bsp.Shaders.Length) return;
        var shaderRef = _bsp.Shaders[surface.Shader];

        var flags = shaderRef.SurfaceFlags;
        if ((flags & (Q3BspData.SurfNoDraw | Q3BspData.SurfHint | Q3BspData.SurfSkip)) != 0) return;
        if ((flags & Q3BspData.SurfSky) != 0 && !_options.IncludeSky) return;

        var resolved = _textures.Resolve(shaderRef.Name);
        if (resolved.Skip && !((flags & Q3BspData.SurfSky) != 0 && _options.IncludeSky)) return;

        // Gather local vertices (with lightmap and colour handling) and triangles.
        var vertices = new List<Q3Vertex>();
        var triangles = new List<int>();
        if (surface.Type == Q3SurfaceType.Patch)
        {
            if (!TessellatePatch(surface, vertices, triangles)) return;
        }
        else
        {
            if (surface.FirstVertex < 0 || surface.NumVertices <= 0 || surface.FirstVertex + surface.NumVertices > _bsp.Vertices.Length) return;
            if (surface.FirstIndex < 0 || surface.NumIndices < 3 || surface.FirstIndex + surface.NumIndices > _bsp.Indices.Length) return;
            for (int i = 0; i < surface.NumVertices; ++i)
                vertices.Add(_bsp.Vertices[surface.FirstVertex + i]);
            for (int i = 0; i + 2 < surface.NumIndices; i += 3)
            {
                int a = _bsp.Indices[surface.FirstIndex + i], b = _bsp.Indices[surface.FirstIndex + i + 1], c = _bsp.Indices[surface.FirstIndex + i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= vertices.Count || b >= vertices.Count || c >= vertices.Count) continue;
                // Quake III triangles are clockwise seen from the front: reverse them.
                triangles.Add(a);
                triangles.Add(c);
                triangles.Add(b);
            }
        }
        if (triangles.Count == 0) return;

        // Lightmap: a block of the shared atlas, or the white block when the surface is lit by vertex colours.
        var vertexLit = true;
        var page = -1;
        (int page, int x, int y) block = default;
        if (_options.IncludeLightmaps)
        {
            if (surface.LightmapNum >= 0 && surface.LightmapNum < _bsp.LightmapCount && TryGetLightmapBlock(surface.LightmapNum, out block))
            {
                vertexLit = false;
                page = block.page;
            }
            else if (TryGetWhiteBlock(out block))
            {
                page = block.page;
            }
        }
        // Without lightmaps the baked vertex colours are only applied for surfaces that rely on them.
        var useVertexColors = surface.LightmapNum == -3;

        var key = (shaderRef.Name, page);
        if (!groups.TryGetValue(key, out var group))
        {
            group = new Group { Shader = shaderRef.Name, Page = page };
            groups[key] = group;
            order.Add(group);
        }
        group.VertexLit |= vertexLit && useVertexColors;

        var baseIndex = group.Positions.Count;
        foreach (var v in vertices)
        {
            group.Positions.Add(v.Position);
            group.Normals.Add(v.Normal);
            group.Uv0.Add(v.St);
            if (page >= 0)
            {
                if (vertexLit)
                    group.Uv1.Add(new Vector2((block.x + 1f) / _atlas.Size, (block.y + 1f) / _atlas.Size));
                else
                    group.Uv1.Add(new Vector2((block.x + v.Lightmap.X * Q3BspData.LightmapSize) / _atlas.Size,
                                              (block.y + v.Lightmap.Y * Q3BspData.LightmapSize) / _atlas.Size));
            }
            else
            {
                group.Uv1.Add(Vector2.Zero);
            }
            group.Colors.Add(vertexLit && useVertexColors ? BakeColor(v) : Vector4.One);
        }
        foreach (var index in triangles)
            group.Indices.Add(baseIndex + index);
    }

    /// <summary>Quake III applies 2x overbright to vertex light and keeps the hue when a channel clips.</summary>
    private static Vector4 BakeColor(Q3Vertex v)
    {
        float r = v.R * 2f, g = v.G * 2f, b = v.B * 2f;
        var max = Math.Max(r, Math.Max(g, b));
        if (max > 255f)
        {
            var scale = 255f / max;
            r *= scale; g *= scale; b *= scale;
        }
        return new Vector4(r / 255f, g / 255f, b / 255f, v.A / 255f);
    }

    #region Lightmaps

    private bool TryGetLightmapBlock(int number, out (int page, int x, int y) block)
    {
        if (_lightmapBlocks.TryGetValue(number, out block))
            return true;

        const int size = Q3BspData.LightmapSize;
        var rgb = new byte[size * size * 3];
        var source = number * size * size * 3;
        for (int i = 0; i < rgb.Length; i += 3)
        {
            // Overbright x2 with hue preserving clamp, like the Quake III renderer.
            float r = _bsp.Lightmaps[source + i] * 2f, g = _bsp.Lightmaps[source + i + 1] * 2f, b = _bsp.Lightmaps[source + i + 2] * 2f;
            var max = Math.Max(r, Math.Max(g, b));
            if (max > 255f)
            {
                var scale = 255f / max;
                r *= scale; g *= scale; b *= scale;
            }
            rgb[i] = (byte)(r + 0.5f);
            rgb[i + 1] = (byte)(g + 0.5f);
            rgb[i + 2] = (byte)(b + 0.5f);
        }

        if (!_atlas.TryAdd(size, size, rgb, out var page, out var x, out var y))
            return false;
        block = (page, x, y);
        _lightmapBlocks[number] = block;
        return true;
    }

    private bool TryGetWhiteBlock(out (int page, int x, int y) block)
    {
        if (_whiteBlock.HasValue)
        {
            block = _whiteBlock.Value;
            return true;
        }
        var white = new byte[2 * 2 * 3];
        for (int i = 0; i < white.Length; ++i) white[i] = 255;
        if (!_atlas.TryAdd(2, 2, white, out var page, out var x, out var y))
        {
            block = default;
            return false;
        }
        _whiteBlock = block = (page, x, y);
        return true;
    }

    #endregion

    #region Materials

    private Material GetMaterial(string shaderName, int page)
    {
        if (_materials.TryGetValue((shaderName, page), out var existing))
            return existing;

        var resolved = _textures.Resolve(shaderName);
        var material = new Material(shaderName, Vector4.One);
        if (resolved.BaseColor != null)
            material.SetTexture(MaterialParam.BaseColor, resolved.BaseColor);
        material.SetScalar(MaterialParam.MetallicFactor, 0.0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1.0f);
        material.AlphaMode = resolved.AlphaMode;
        material.DoubleSided = resolved.DoubleSided;
        if (resolved.Glow != null)
        {
            material.SetTexture(MaterialParam.Emissive, resolved.Glow);
            material.SetVector4(MaterialParam.Emissive, Vector4.One);
        }
        if (page >= 0)
        {
            material.SetTexture(MaterialParam.Lightmap, GetPageTexture(page));
            material.SetTexCoord(MaterialParam.Lightmap, 1);
        }
        _materials[(shaderName, page)] = material;
        return material;
    }

    #endregion

    #region Bezier patches

    /// <summary>
    /// Tessellates a width x height control grid as a set of 3x3 biquadratic Bezier patches. Neighbouring patches
    /// evaluate the same control points along shared edges, so no cracks appear.
    /// </summary>
    private bool TessellatePatch(Q3Surface surface, List<Q3Vertex> vertices, List<int> triangles)
    {
        int w = surface.PatchWidth, h = surface.PatchHeight;
        if (w < 3 || h < 3 || (w & 1) == 0 || (h & 1) == 0) return false;
        if (surface.FirstVertex < 0 || surface.NumVertices < w * h || surface.FirstVertex + w * h > _bsp.Vertices.Length) return false;

        var level = Math.Max(1, _options.PatchSubdivisions);
        var control = new Q3Vertex[w * h];
        Array.Copy(_bsp.Vertices, surface.FirstVertex, control, 0, w * h);

        var stride = level + 1;
        var cells = new Q3Vertex[9];
        for (int pj = 0; pj + 2 < h; pj += 2)
        {
            for (int pi = 0; pi + 2 < w; pi += 2)
            {
                for (int r = 0; r < 3; ++r)
                    for (int c = 0; c < 3; ++c)
                        cells[r * 3 + c] = control[(pj + r) * w + pi + c];

                var baseVertex = vertices.Count;
                for (int r = 0; r <= level; ++r)
                {
                    for (int c = 0; c <= level; ++c)
                        vertices.Add(Evaluate(cells, c / (float)level, r / (float)level));
                }

                for (int r = 0; r < level; ++r)
                {
                    for (int c = 0; c < level; ++c)
                    {
                        int i0 = baseVertex + r * stride + c, i1 = i0 + 1, i2 = i0 + stride, i3 = i2 + 1;
                        AddOriented(vertices, triangles, i0, i1, i3);
                        AddOriented(vertices, triangles, i0, i3, i2);
                    }
                }
            }
        }
        return triangles.Count > 0;
    }

    /// <summary>Emits the triangle counter-clockwise relative to the interpolated vertex normals.</summary>
    private static void AddOriented(List<Q3Vertex> vertices, List<int> triangles, int a, int b, int c)
    {
        var pa = vertices[a].Position;
        var cross = Vector3.Cross(vertices[b].Position - pa, vertices[c].Position - pa);
        if (cross.LengthSquared() < 1e-12f) return; // degenerate (collapsed patch edge)
        var normal = vertices[a].Normal + vertices[b].Normal + vertices[c].Normal;
        if (Vector3.Dot(cross, normal) >= 0)
        {
            triangles.Add(a); triangles.Add(b); triangles.Add(c);
        }
        else
        {
            triangles.Add(a); triangles.Add(c); triangles.Add(b);
        }
    }

    private static Q3Vertex Evaluate(Q3Vertex[] p, float u, float v)
    {
        Span<float> bu = stackalloc float[3];
        Span<float> bv = stackalloc float[3];
        Basis(u, bu);
        Basis(v, bv);

        Vector3 position = Vector3.Zero, normal = Vector3.Zero;
        Vector2 st = Vector2.Zero, lm = Vector2.Zero;
        Vector4 color = Vector4.Zero;
        for (int r = 0; r < 3; ++r)
        {
            for (int c = 0; c < 3; ++c)
            {
                var weight = bu[c] * bv[r];
                var cp = p[r * 3 + c];
                position += cp.Position * weight;
                normal += cp.Normal * weight;
                st += cp.St * weight;
                lm += cp.Lightmap * weight;
                color += new Vector4(cp.R, cp.G, cp.B, cp.A) * weight;
            }
        }
        if (normal.LengthSquared() > 1e-12f) normal = Vector3.Normalize(normal);
        return new Q3Vertex
        {
            Position = position,
            Normal = normal,
            St = st,
            Lightmap = lm,
            R = (byte)Math.Clamp(color.X + 0.5f, 0, 255),
            G = (byte)Math.Clamp(color.Y + 0.5f, 0, 255),
            B = (byte)Math.Clamp(color.Z + 0.5f, 0, 255),
            A = (byte)Math.Clamp(color.W + 0.5f, 0, 255),
        };
    }

    private static void Basis(float t, Span<float> b)
    {
        var s = 1f - t;
        b[0] = s * s;
        b[1] = 2f * t * s;
        b[2] = t * t;
    }

    #endregion
}
