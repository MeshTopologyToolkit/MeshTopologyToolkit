using MeshTopologyToolkit.Archives;
using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Converts a parsed Quake 1 / Half-Life BSP into scenes, meshes, materials and textures (in map space).</summary>
internal sealed class BspSceneBuilder : BspSceneBuilderBase
{
    private const int TexSpecial = 1;
    private const double LuxelSize = 16.0;
    private const int Q2SurfSky = 0x4, Q2SurfWarp = 0x8, Q2SurfTrans33 = 0x10, Q2SurfTrans66 = 0x20,
        Q2SurfNoDraw = 0x80, Q2SurfHint = 0x100, Q2SurfSkip = 0x200;

    private static readonly HashSet<string> SkippedTextures = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "aaatrigger", "clip", "origin", "null", "hint", "skip", "bevel", "noclip",
    };

    private readonly BspData _bsp;
    private readonly Dictionary<int, Texture?> _baseTextures = new Dictionary<int, Texture?>();
    private readonly Dictionary<(int miptex, int page, int trans), Material> _materials = new Dictionary<(int, int, int), Material>();
    private readonly IBspTextureSource _textures;
    private byte[]? _rgbLighting;
    private readonly HashSet<int> _alphaTested = new HashSet<int>();
    private readonly Dictionary<int, BspSurfaceFlags> _miptexFlags = new Dictionary<int, BspSurfaceFlags>();
    private readonly Dictionary<int, Texture> _fullbrightTextures = new Dictionary<int, Texture>();

    public BspSceneBuilder(BspData bsp, BspReadOptions options, SearchPathFileSystem search, string mapName, IFileSystemEntry entry)
        : base(options, search, mapName, entry)
    {
        _bsp = bsp;
        _textures = bsp.IsQuake2 ? new Quake2TextureSource(bsp, search) : new QuakeTextureSource(bsp, search);
    }

    protected override string EntityText => _bsp.Entities;

    protected override int ModelCount => _bsp.Models.Length;

    protected override IEnumerable<Material> Materials => _materials.Values;

    protected override void Prepare() => LoadRgbLighting();

    protected override IReadOnlyList<BspModelInfo> GetModelInfos()
        => _bsp.Models.Select((m, i) => new BspModelInfo(i, m.Min, m.Max, m.Origin, m.FirstFace, m.NumFaces)).ToList();

    #region Palette, lighting, wads

    private void LoadRgbLighting()
    {
        if (_bsp.RgbLighting || !_options.IncludeLightmaps) return;

        if (_bsp.Bspx.TryGetValue("RGBLIGHTING", out var rgb))
        {
            _rgbLighting = rgb;
            return;
        }

        // Coloured light shipped as a .lit file next to the map.
        var lit = _entry.GetNeigbourEntry(_mapName + ".lit");
        using var stream = lit.Exists ? lit.OpenRead() : null;
        if (stream == null) return;
        var data = ReadAll(stream);
        if (data.Length > 8 && data[0] == 'Q' && data[1] == 'L' && data[2] == 'I' && data[3] == 'T' && BitConverter.ToInt32(data, 4) == 1)
        {
            _rgbLighting = new byte[data.Length - 8];
            Buffer.BlockCopy(data, 8, _rgbLighting, 0, _rgbLighting.Length);
        }
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    #endregion

    #region Textures and materials

    private Texture GetBaseTexture(int id, out bool hasAlpha)
    {
        hasAlpha = false;
        if (_baseTextures.TryGetValue(id, out var cached) && cached != null)
        {
            hasAlpha = _alphaTested.Contains(id);
            return cached;
        }

        Texture texture;
        if (_textures.TryDecode(id, out var w, out var h, out var pixels, out var alphaTested))
        {
            texture = CreateTexture(_textures.GetName(id), w, h, pixels, TextureFilter.Nearest);
            hasAlpha = alphaTested;
            if (alphaTested) _alphaTested.Add(id);
            if (_options.ExtractFullbright && _textures.TryGetFullbright(id, out var fbW, out var fbH, out var fbPixels))
                _fullbrightTextures[id] = CreateTexture(_textures.GetName(id) + "_fb", fbW, fbH, fbPixels, TextureFilter.Nearest);
        }
        else
        {
            texture = GetMissingTexture(TextureFilter.Nearest);
        }
        _baseTextures[id] = texture;
        return texture;
    }

    private Material GetMaterial(int miptex, int page, int trans)
    {
        if (_materials.TryGetValue((miptex, page, trans), out var existing))
            return existing;

        var texture = GetBaseTexture(miptex, out var alphaTested);
        var material = new Material(_textures.GetName(miptex), trans > 0 ? new Vector4(1, 1, 1, trans / 100f) : Vector4.One);
        material.SetTexture(MaterialParam.BaseColor, texture);
        material.SetScalar(MaterialParam.MetallicFactor, 0.0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1.0f);
        if (trans > 0)
        {
            material.AlphaMode = AlphaMode.Blend;
            material.DoubleSided = true;
        }
        else if (alphaTested)
        {
            material.AlphaMode = AlphaMode.Mask;
            material.DoubleSided = true;
        }
        if (page >= 0)
        {
            material.SetTexture(MaterialParam.Lightmap, GetPageTexture(page));
            material.SetTexCoord(MaterialParam.Lightmap, 1);
        }
        _miptexFlags.TryGetValue(miptex, out var flags);
        if (_fullbrightTextures.TryGetValue(miptex, out var fullbright))
        {
            material.SetTexture(MaterialParam.Emissive, fullbright);
            material.SetVector4(MaterialParam.Emissive, Vector4.One); // The glTF emissive factor: without it the texture adds nothing.
            flags |= BspSurfaceFlags.Fullbright;
        }
        AddMaterialFlags(material.Name, flags);
        _materials[(miptex, page, trans)] = material;
        return material;
    }

    #endregion

    #region Geometry

    private sealed class FaceGroup
    {
        public int MipTex;
        public int Page;
        public int Trans;
        public readonly ListMeshVertexAttribute<Vector3> Positions = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector3> Normals = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector2> Uv0 = new ListMeshVertexAttribute<Vector2>();
        public readonly ListMeshVertexAttribute<Vector2> Uv1 = new ListMeshVertexAttribute<Vector2>();
        public readonly List<int> Indices = new List<int>();
    }

    protected override (IMesh mesh, List<Material> materials)? BuildModelMesh(int modelIndex)
    {
        var model = _bsp.Models[modelIndex];
        var groups = new Dictionary<(int, int, int), FaceGroup>();
        var order = new List<FaceGroup>();

        var first = Math.Max(0, model.FirstFace);
        var last = Math.Min(_bsp.Faces.Length, model.FirstFace + model.NumFaces);
        for (int f = first; f < last; ++f)
            AddFace(f, groups, order);

        if (order.Count == 0) return null;

        var mesh = new UnifiedIndexedMesh(MeshName(modelIndex));
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uv0 = new ListMeshVertexAttribute<Vector2>();
        var uv1 = new ListMeshVertexAttribute<Vector2>();
        var materials = new List<Material>();
        bool anyLightmap = false;

        foreach (var group in order)
        {
            var baseVertex = positions.Count;
            positions.AddRange(group.Positions);
            normals.AddRange(group.Normals);
            uv0.AddRange(group.Uv0);
            uv1.AddRange(group.Uv1);
            var start = mesh.Indices.Count;
            foreach (var index in group.Indices)
                mesh.Indices.Add(baseVertex + index);
            mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, start, group.Indices.Count));
            materials.Add(GetMaterial(group.MipTex, group.Page, group.Trans));
            anyLightmap |= group.Page >= 0;
        }

        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uv0);
        if (anyLightmap)
            mesh.AddAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), uv1);

        _content.Add(mesh);
        return (mesh, materials);
    }

    private void AddFace(int faceIndex, Dictionary<(int, int, int), FaceGroup> groups, List<FaceGroup> order)
    {
        var face = _bsp.Faces[faceIndex];
        if (face.NumEdges < 3 || face.FirstEdge < 0 || face.FirstEdge + face.NumEdges > _bsp.SurfEdges.Length) return;
        if (face.TexInfo < 0 || face.TexInfo >= _bsp.TexInfos.Length) return;
        var tex = _bsp.TexInfos[face.TexInfo];

        var name = _textures.GetName(tex.MipTex);
        bool isSky, noLightmap;
        int trans = 0;
        if (_bsp.IsQuake2)
        {
            var flags = tex.Flags;
            if ((flags & (Q2SurfNoDraw | Q2SurfHint | Q2SurfSkip)) != 0) return;
            isSky = (flags & Q2SurfSky) != 0;
            if (isSky && !_options.IncludeSky) return;
            if ((flags & Q2SurfTrans33) != 0) trans = 33;
            else if ((flags & Q2SurfTrans66) != 0) trans = 66;
            noLightmap = isSky || (flags & (Q2SurfWarp | Q2SurfTrans33 | Q2SurfTrans66)) != 0;
        }
        else
        {
            if (SkippedTextures.Contains(name)) return;
            isSky = name.StartsWith("sky", StringComparison.OrdinalIgnoreCase);
            if (isSky && !_options.IncludeSky) return;
            noLightmap = (tex.Flags & TexSpecial) != 0 || isSky || name.Length == 0 || name[0] == '*' || name[0] == '!';
        }

        // What the texture is used for, for the consumer of the map (see BspMap.MaterialFlags).
        var surface = BspSurfaceFlags.None;
        if (isSky) surface |= BspSurfaceFlags.Sky;
        if (name.Equals("trigger", StringComparison.OrdinalIgnoreCase)) surface |= BspSurfaceFlags.Trigger;
        if (_bsp.IsQuake2)
        {
            if ((tex.Flags & Q2SurfWarp) != 0) surface |= BspSurfaceFlags.Liquid;
        }
        else
        {
            if (name.StartsWith("*", StringComparison.Ordinal) || name.StartsWith("!", StringComparison.Ordinal)) surface |= BspSurfaceFlags.Liquid;
            if (name.StartsWith("*teleport", StringComparison.OrdinalIgnoreCase)) surface |= BspSurfaceFlags.Teleport;
        }
        _miptexFlags.TryGetValue(tex.MipTex, out var seenFlags);
        _miptexFlags[tex.MipTex] = seenFlags | surface;

        var count = face.NumEdges;
        var points = new Vector3[count];
        for (int i = 0; i < count; ++i)
        {
            var surfEdge = _bsp.SurfEdges[face.FirstEdge + i];
            int vertex;
            if (surfEdge >= 0)
            {
                if (surfEdge * 2 >= _bsp.Edges.Length) return;
                vertex = _bsp.Edges[surfEdge * 2];
            }
            else
            {
                if (-surfEdge * 2 + 1 >= _bsp.Edges.Length) return;
                vertex = _bsp.Edges[-surfEdge * 2 + 1];
            }
            if (vertex < 0 || vertex >= _bsp.Vertices.Length) return;
            points[i] = _bsp.Vertices[vertex];
        }

        var normal = face.PlaneNum >= 0 && face.PlaneNum < _bsp.PlaneNormals.Length ? _bsp.PlaneNormals[face.PlaneNum] : Vector3.UnitZ;
        if (face.Side != 0) normal = -normal;

        _textures.TryGetSize(tex.MipTex, out var texWidth, out var texHeight);

        // Texture coordinates in texels, computed in double like the original tools.
        var s = new double[count];
        var t = new double[count];
        double minS = double.MaxValue, maxS = double.MinValue, minT = double.MaxValue, maxT = double.MinValue;
        for (int i = 0; i < count; ++i)
        {
            var p = points[i];
            s[i] = (double)p.X * tex.SAxis.X + (double)p.Y * tex.SAxis.Y + (double)p.Z * tex.SAxis.Z + tex.SOffset;
            t[i] = (double)p.X * tex.TAxis.X + (double)p.Y * tex.TAxis.Y + (double)p.Z * tex.TAxis.Z + tex.TOffset;
            minS = Math.Min(minS, s[i]); maxS = Math.Max(maxS, s[i]);
            minT = Math.Min(minT, t[i]); maxT = Math.Max(maxT, t[i]);
        }

        // Lightmap.
        int page = -1;
        double texMinS = 0, texMinT = 0;
        int pageX = 0, pageY = 0;
        var decoupled = _bsp.Decoupled != null ? _bsp.Decoupled[faceIndex] : default;
        bool useDecoupled = _bsp.Decoupled != null && decoupled.HasData;
        var wantsLightmap = _options.IncludeLightmaps && !noLightmap && face.Style0 != 255 &&
                            (useDecoupled || (_bsp.Decoupled == null && face.LightOffset >= 0));
        if (wantsLightmap && useDecoupled)
        {
            if (decoupled.Width <= _atlas.Size - 2 && decoupled.Height <= _atlas.Size - 2)
            {
                var rgb = ReadLightmap((int)Math.Min(decoupled.Offset, int.MaxValue), decoupled.Width, decoupled.Height);
                if (rgb != null && _atlas.TryAdd(decoupled.Width, decoupled.Height, rgb, out var p, out pageX, out pageY))
                    page = p;
            }
        }
        else if (wantsLightmap)
        {
            var smin = (int)Math.Floor(minS / LuxelSize);
            var smax = (int)Math.Ceiling(maxS / LuxelSize);
            var tmin = (int)Math.Floor(minT / LuxelSize);
            var tmax = (int)Math.Ceiling(maxT / LuxelSize);
            var lmW = smax - smin + 1;
            var lmH = tmax - tmin + 1;
            texMinS = smin * LuxelSize;
            texMinT = tmin * LuxelSize;
            if (lmW > 0 && lmH > 0 && lmW <= _atlas.Size - 2 && lmH <= _atlas.Size - 2)
            {
                var rgb = ReadLightmap(face.LightOffset, lmW, lmH);
                if (rgb != null && _atlas.TryAdd(lmW, lmH, rgb, out var p, out pageX, out pageY))
                    page = p;
            }
        }

        var key = (tex.MipTex, page, trans);
        if (!groups.TryGetValue(key, out var group))
        {
            group = new FaceGroup { MipTex = tex.MipTex, Page = page, Trans = trans };
            groups[key] = group;
            order.Add(group);
        }

        var baseIndex = group.Positions.Count;
        for (int i = 0; i < count; ++i)
        {
            group.Positions.Add(points[i]);
            group.Normals.Add(normal);
            group.Uv0.Add(new Vector2((float)(s[i] / texWidth), (float)(t[i] / texHeight)));
            if (page >= 0)
            {
                double lu, lv;
                if (useDecoupled)
                {
                    var pt = points[i];
                    lu = pt.X * decoupled.S.X + pt.Y * decoupled.S.Y + pt.Z * decoupled.S.Z + decoupled.S.W;
                    lv = pt.X * decoupled.T.X + pt.Y * decoupled.T.Y + pt.Z * decoupled.T.Z + decoupled.T.W;
                }
                else
                {
                    lu = (s[i] - texMinS) / LuxelSize;
                    lv = (t[i] - texMinT) / LuxelSize;
                }
                var u = (pageX + lu + 0.5) / _atlas.Size;
                var v = (pageY + lv + 0.5) / _atlas.Size;
                group.Uv1.Add(new Vector2((float)u, (float)v));
            }
            else
            {
                group.Uv1.Add(Vector2.Zero);
            }
        }

        // Quake faces are clockwise when seen from the front: reverse the fan so triangles are counter-clockwise.
        for (int i = 1; i < count - 1; ++i)
        {
            group.Indices.Add(baseIndex);
            group.Indices.Add(baseIndex + i + 1);
            group.Indices.Add(baseIndex + i);
        }
    }

    /// <summary>Reads style 0 of a face lightmap as RGB texels (already scaled by the overbright factor), or null when the data is missing.</summary>
    private byte[]? ReadLightmap(int lightOffset, int width, int height)
    {
        var texels = width * height;
        var rgb = new byte[texels * 3];
        // Quake II lightmaps are stored at their final brightness; Quake 1 and Half-Life engines render them 2x overbright.
        var scale = _bsp.IsQuake2 ? 1f : _options.LightmapOverbright;

        if (_bsp.RgbLighting)
        {
            if ((long)lightOffset + texels * 3 > _bsp.Lighting.Length) return null;
            for (int i = 0; i < texels * 3; ++i)
                rgb[i] = Scale(_bsp.Lighting[lightOffset + i], scale);
        }
        else if (_rgbLighting != null)
        {
            var start = (long)lightOffset * 3;
            if (start + texels * 3 > _rgbLighting.Length) return null;
            for (int i = 0; i < texels * 3; ++i)
                rgb[i] = Scale(_rgbLighting[start + i], scale);
        }
        else
        {
            if ((long)lightOffset + texels > _bsp.Lighting.Length) return null;
            for (int i = 0; i < texels; ++i)
            {
                var v = Scale(_bsp.Lighting[lightOffset + i], scale);
                rgb[i * 3] = rgb[i * 3 + 1] = rgb[i * 3 + 2] = v;
            }
        }
        return rgb;
    }

    private static byte Scale(byte value, float scale) => (byte)Math.Min(255, (int)(value * scale + 0.5f));

    #endregion
}
