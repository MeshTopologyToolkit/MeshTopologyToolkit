using MeshTopologyToolkit.Archives;
using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Converts a parsed Source engine BSP (VBSP 19 / 20) into scenes, meshes and materials (in map space).</summary>
internal sealed class SourceSceneBuilder : BspSceneBuilderBase
{
    private const int LightmapTexelSize = 4; // ColorRGBExp32

    private readonly VbspData _bsp;
    private readonly SourceMaterials _textures;
    private readonly Dictionary<(string name, int page), Material> _materials = new Dictionary<(string, int), Material>();
    private readonly Dictionary<(string path, int skin), (IMesh mesh, List<Material> materials)?> _propMeshes = new Dictionary<(string, int), (IMesh, List<Material>)?>();

    public SourceSceneBuilder(VbspData bsp, BspReadOptions options, SearchPathFileSystem search, string mapName, IFileSystemEntry entry)
        : base(options, search, mapName, entry)
    {
        _bsp = bsp;
        _textures = new SourceMaterials(search, () => GetMissingTexture(TextureFilter.Linear));
    }

    protected override string EntityText => _bsp.Entities;

    protected override int ModelCount => _bsp.Models.Length;

    protected override IEnumerable<Material> Materials => _materials.Values;

    protected override IReadOnlyList<BspModelInfo> GetModelInfos()
        => _bsp.Models.Select((m, i) => new BspModelInfo(i, m.Min, m.Max, m.Origin, m.FirstFace, m.NumFaces)).ToList();

    protected override IReadOnlyList<BspStaticProp> GetStaticProps()
    {
        var result = new List<BspStaticProp>(_bsp.StaticProps.Length);
        foreach (var prop in _bsp.StaticProps)
        {
            if (prop.ModelIndex < 0 || prop.ModelIndex >= _bsp.StaticPropModels.Length) continue;
            result.Add(new BspStaticProp(_bsp.StaticPropModels[prop.ModelIndex], prop.Origin, prop.Angles, prop.Skin, prop.Solid));
        }
        return result;
    }

    #region Geometry

    private sealed class Group
    {
        public string Material = "";
        public int Page;
        public readonly ListMeshVertexAttribute<Vector3> Positions = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector3> Normals = new ListMeshVertexAttribute<Vector3>();
        public readonly ListMeshVertexAttribute<Vector2> Uv0 = new ListMeshVertexAttribute<Vector2>();
        public readonly ListMeshVertexAttribute<Vector2> Uv1 = new ListMeshVertexAttribute<Vector2>();
        public readonly List<int> Indices = new List<int>();
    }

    protected override (IMesh mesh, List<Material> materials)? BuildModelMesh(int modelIndex)
    {
        var model = _bsp.Models[modelIndex];
        var groups = new Dictionary<(string, int), Group>();
        var order = new List<Group>();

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
        var anyLightmap = false;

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
            materials.Add(GetMaterial(group.Material, group.Page));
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

    private void AddFace(int faceIndex, Dictionary<(string, int), Group> groups, List<Group> order)
    {
        var face = _bsp.Faces[faceIndex];
        if (face.NumEdges < 3 || face.FirstEdge < 0 || face.FirstEdge + face.NumEdges > _bsp.SurfEdges.Length) return;
        if (face.TexInfo < 0 || face.TexInfo >= _bsp.TexInfos.Length) return;
        var tex = _bsp.TexInfos[face.TexInfo];
        if (tex.TexData < 0 || tex.TexData >= _bsp.TexData.Length) return;
        var texData = _bsp.TexData[tex.TexData];

        var flags = tex.Flags;
        if ((flags & (VbspData.SurfNoDraw | VbspData.SurfHint | VbspData.SurfSkip | VbspData.SurfTrigger)) != 0) return;

        var materialName = texData.NameIndex >= 0 && texData.NameIndex < _bsp.TexDataNames.Length ? _bsp.TexDataNames[texData.NameIndex] : "";
        var material = _textures.Resolve(materialName);
        var isSky = material.Sky || (flags & (VbspData.SurfSky | VbspData.SurfSky2D)) != 0;
        if (isSky && !_options.IncludeSky) return;
        if (material.Skip && !isSky) return;

        // What the material is used for, for the consumer of the map (see BspMap.MaterialFlags).
        var surface = BspSurfaceFlags.None;
        if (isSky) surface |= BspSurfaceFlags.Sky;
        if (material.Liquid) surface |= BspSurfaceFlags.Liquid;
        if (material.Trigger) surface |= BspSurfaceFlags.Trigger;
        AddMaterialFlags(material.Name, surface);

        var count = face.NumEdges;
        var points = new Vector3[count];
        for (int i = 0; i < count; ++i)
        {
            var surfEdge = _bsp.SurfEdges[face.FirstEdge + i];
            var edge = Math.Abs(surfEdge);
            if (edge * 2 + 1 >= _bsp.Edges.Length) return;
            var vertex = _bsp.Edges[edge * 2 + (surfEdge >= 0 ? 0 : 1)];
            if (vertex < 0 || vertex >= _bsp.Vertices.Length) return;
            points[i] = _bsp.Vertices[vertex];
        }

        // The vertex order is what the engine culls by (clockwise seen from the front), whatever the face's plane and side say:
        // the stored order is clockwise around the plane normal for both sides. Take the facing from the polygon itself.
        var normal = FrontNormal(points, face.PlaneNum >= 0 && face.PlaneNum < _bsp.PlaneNormals.Length ? _bsp.PlaneNormals[face.PlaneNum] : Vector3.UnitZ);

        var texWidth = Math.Max(1, texData.Width);
        var texHeight = Math.Max(1, texData.Height);
        var uvs = new Vector2[count];
        for (int i = 0; i < count; ++i)
            uvs[i] = TextureUv(tex, points[i], texWidth, texHeight);

        // Lightmap.
        var wantsLightmap = _options.IncludeLightmaps && !material.Unlit && (flags & VbspData.SurfNoLight) == 0 && !isSky;
        var lightmapW = face.LightSizeS + 1;
        var lightmapH = face.LightSizeT + 1;
        var page = -1;
        int pageX = 0, pageY = 0;
        if (wantsLightmap && TryReadLightmap(face, lightmapW, lightmapH, out var rgb) &&
            _atlas.TryAdd(lightmapW, lightmapH, rgb, out var p, out pageX, out pageY))
            page = p;

        var key = (material.Name, page);
        if (!groups.TryGetValue(key, out var group))
        {
            group = new Group { Material = material.Name, Page = page };
            groups[key] = group;
            order.Add(group);
        }

        if (face.DispInfo >= 0)
        {
            AddDisplacement(face, points, normal, uvs, page, pageX, pageY, group);
            return;
        }

        var baseIndex = group.Positions.Count;
        for (int i = 0; i < count; ++i)
        {
            group.Positions.Add(points[i]);
            group.Normals.Add(normal);
            group.Uv0.Add(uvs[i]);
            if (page >= 0)
            {
                var lu = Vector3.Dot(points[i], new Vector3(tex.LightS.X, tex.LightS.Y, tex.LightS.Z)) + tex.LightS.W - face.LightMinS;
                var lv = Vector3.Dot(points[i], new Vector3(tex.LightT.X, tex.LightT.Y, tex.LightT.Z)) + tex.LightT.W - face.LightMinT;
                group.Uv1.Add(new Vector2((pageX + lu + 0.5f) / _atlas.Size, (pageY + lv + 0.5f) / _atlas.Size));
            }
            else
            {
                group.Uv1.Add(Vector2.Zero);
            }
        }

        // Source faces are clockwise when seen from the front: reverse the fan so triangles are counter-clockwise.
        for (int i = 1; i < count - 1; ++i)
        {
            group.Indices.Add(baseIndex);
            group.Indices.Add(baseIndex + i + 1);
            group.Indices.Add(baseIndex + i);
        }
    }

    /// <summary>The normal of the front of a polygon stored clockwise seen from the front (Newell's method, reversed). Falls back to <paramref name="fallback"/> for degenerate polygons.</summary>
    private static Vector3 FrontNormal(Vector3[] points, Vector3 fallback)
    {
        var sum = Vector3.Zero;
        for (int i = 0; i < points.Length; ++i)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Length];
            sum += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }
        // Newell's sum is the normal of the counter-clockwise order; the stored order is clockwise.
        return sum.LengthSquared() > 1e-12f ? Vector3.Normalize(-sum) : fallback;
    }

    private static Vector2 TextureUv(VbspTexInfo tex, Vector3 p, int width, int height)
    {
        var s = (double)p.X * tex.S.X + (double)p.Y * tex.S.Y + (double)p.Z * tex.S.Z + tex.S.W;
        var t = (double)p.X * tex.T.X + (double)p.Y * tex.T.Y + (double)p.Z * tex.T.Z + tex.T.W;
        return new Vector2((float)(s / width), (float)(t / height));
    }

    #endregion

    #region Displacements

    private void AddDisplacement(VbspFace face, Vector3[] corners, Vector3 planeNormal, Vector2[] cornerUvs, int page, int pageX, int pageY, Group group)
    {
        if (face.DispInfo >= _bsp.DispInfos.Length || corners.Length != 4) return;
        var info = _bsp.DispInfos[face.DispInfo];
        if (info.Power < 2 || info.Power > 4) return;
        var size = (1 << info.Power) + 1;
        if (info.VertStart < 0 || info.VertStart + size * size > _bsp.DispVerts.Length) return;

        // Corner 0 is the one the displacement starts at; the others follow in face order.
        var start = 0;
        var best = float.MaxValue;
        for (int i = 0; i < 4; ++i)
        {
            var distance = Vector3.DistanceSquared(corners[i], info.StartPosition);
            if (distance < best) { best = distance; start = i; }
        }
        Vector3 C(int k) => corners[(start + k) & 3];
        Vector2 U(int k) => cornerUvs[(start + k) & 3];

        var baseIndex = group.Positions.Count;
        var last = size - 1;
        for (int i = 0; i < size; ++i)
        {
            var v = i / (float)last;
            var left = Vector3.Lerp(C(0), C(1), v);
            var right = Vector3.Lerp(C(3), C(2), v);
            var uvLeft = Vector2.Lerp(U(0), U(1), v);
            var uvRight = Vector2.Lerp(U(3), U(2), v);
            for (int j = 0; j < size; ++j)
            {
                var u = j / (float)last;
                var dv = _bsp.DispVerts[info.VertStart + i * size + j];
                group.Positions.Add(Vector3.Lerp(left, right, u) + dv.Vec * dv.Dist);
                group.Normals.Add(Vector3.Zero);
                group.Uv0.Add(Vector2.Lerp(uvLeft, uvRight, u));
                // One lightmap texel per displacement vertex (the face lightmap is (2^power + 1) texels square).
                group.Uv1.Add(page >= 0
                    ? new Vector2((pageX + j * (face.LightSizeS / (float)last) + 0.5f) / _atlas.Size,
                                  (pageY + i * (face.LightSizeT / (float)last) + 0.5f) / _atlas.Size)
                    : Vector2.Zero);
            }
        }

        // Two triangles per cell with the diagonal alternating like the Source engine.
        for (int i = 0; i < last; ++i)
        {
            for (int j = 0; j < last; ++j)
            {
                int a = baseIndex + i * size + j, b = a + 1, c = a + size, d = c + 1;
                if (((i + j) & 1) == 0)
                {
                    AddOriented(group, planeNormal, a, c, b);
                    AddOriented(group, planeNormal, b, c, d);
                }
                else
                {
                    AddOriented(group, planeNormal, a, c, d);
                    AddOriented(group, planeNormal, a, d, b);
                }
            }
        }

        // Smooth the normals over the grid.
        for (int i = baseIndex; i < group.Positions.Count; ++i)
        {
            var n = group.Normals[i];
            group.Normals[i] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : planeNormal;
        }
    }

    /// <summary>Adds the triangle counter-clockwise relative to the face plane normal and accumulates its normal.</summary>
    private static void AddOriented(Group group, Vector3 planeNormal, int a, int b, int c)
    {
        var pa = group.Positions[a];
        var cross = Vector3.Cross(group.Positions[b] - pa, group.Positions[c] - pa);
        if (cross.LengthSquared() < 1e-12f) return;
        if (Vector3.Dot(cross, planeNormal) < 0)
        {
            (b, c) = (c, b);
            cross = -cross;
        }
        group.Indices.Add(a);
        group.Indices.Add(b);
        group.Indices.Add(c);
        group.Normals[a] += cross;
        group.Normals[b] += cross;
        group.Normals[c] += cross;
    }

    #endregion

    #region Lightmaps

    /// <summary>
    /// Reads the first lightmap of a face (light style 0, the flat one on bump mapped faces) as RGB texels.
    /// Texels are ColorRGBExp32: a mantissa per channel and a shared power of two exponent.
    /// </summary>
    private bool TryReadLightmap(VbspFace face, int width, int height, out byte[] rgb)
    {
        rgb = Array.Empty<byte>();
        if (face.LightOffset < 0 || face.Style0 == 255 || width <= 0 || height <= 0) return false;
        if (width > _atlas.Size - 2 || height > _atlas.Size - 2) return false;
        var texels = width * height;
        if ((long)face.LightOffset + (long)texels * LightmapTexelSize > _bsp.Lighting.Length) return false;

        rgb = new byte[texels * 3];
        for (int i = 0; i < texels; ++i)
        {
            var o = face.LightOffset + i * LightmapTexelSize;
            var scale = (float)Math.Pow(2.0, (sbyte)_bsp.Lighting[o + 3]) / 255f * _options.LightmapOverbright * 0.5f;
            for (int c = 0; c < 3; ++c)
            {
                var linear = _bsp.Lighting[o + c] * scale;
                // Lightmaps hold linear light; the viewer multiplies them as gamma encoded colours.
                rgb[i * 3 + c] = (byte)(Math.Clamp(Math.Pow(Math.Min(linear, 1.0), 1.0 / 2.2), 0.0, 1.0) * 255.0 + 0.5);
            }
        }
        return true;
    }

    #endregion

    #region Materials

    private Material GetMaterial(string name, int page)
    {
        if (_materials.TryGetValue((name, page), out var existing))
            return existing;

        var resolved = _textures.Resolve(name);
        var material = new Material(resolved.Name, resolved.BaseColorFactor);
        if (resolved.BaseColor != null)
            material.SetTexture(MaterialParam.BaseColor, resolved.BaseColor);
        material.SetScalar(MaterialParam.MetallicFactor, 0.0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1.0f);
        material.AlphaMode = resolved.AlphaMode;
        material.DoubleSided = resolved.DoubleSided;
        if (page >= 0)
        {
            material.SetTexture(MaterialParam.Lightmap, GetPageTexture(page));
            material.SetTexCoord(MaterialParam.Lightmap, 1);
        }
        _materials[(name, page)] = material;
        return material;
    }

    #endregion

    #region Props

    protected override void AddExtraNodes(Scene scene, IReadOnlyList<BspEntity> entities)
    {
        if (!_options.IncludeStaticProps) return;

        for (int i = 0; i < _bsp.StaticProps.Length; ++i)
        {
            var prop = _bsp.StaticProps[i];
            if (prop.ModelIndex < 0 || prop.ModelIndex >= _bsp.StaticPropModels.Length) continue;
            AddPropNode(scene, "prop_static_" + i, _bsp.StaticPropModels[prop.ModelIndex], prop.Skin, prop.Origin, prop.Angles);
        }

        // Model entities that are not compiled into the static prop lump.
        for (int i = 0; i < entities.Count; ++i)
        {
            var entity = entities[i];
            var className = entity.ClassName;
            if (!className.StartsWith("prop_", StringComparison.OrdinalIgnoreCase) || className.Equals("prop_static", StringComparison.OrdinalIgnoreCase)) continue;
            var model = entity.GetString("model");
            if (model == null || !model.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) continue;
            entity.TryGetVector3("angles", out var angles);
            entity.TryGetInt("skin", out var skin);
            AddPropNode(scene, className + "_" + i, model, skin, entity.Origin, angles);
        }
    }

    private void AddPropNode(Scene scene, string name, string modelPath, int skin, Vector3 origin, Vector3 angles)
    {
        var built = GetPropMesh(modelPath, skin);
        if (built == null) return;
        scene.AddChild(new Node(name)
        {
            Mesh = new MeshReference(built.Value.mesh, built.Value.materials),
            Transform = new TRSTransform(origin, AnglesToQuaternion(angles)),
        });
    }

    /// <summary>The rotation of Source angles (pitch around Y, yaw around Z, roll around X; degrees) as a quaternion.</summary>
    internal static Quaternion AnglesToQuaternion(Vector3 angles)
    {
        const float toRad = (float)(Math.PI / 180.0);
        float sp = MathF.Sin(angles.X * toRad), cp = MathF.Cos(angles.X * toRad);
        float sy = MathF.Sin(angles.Y * toRad), cy = MathF.Cos(angles.Y * toRad);
        float sr = MathF.Sin(angles.Z * toRad), cr = MathF.Cos(angles.Z * toRad);

        // Source's AngleMatrix, used as m * v (column vectors).
        float m00 = cp * cy, m01 = sr * sp * cy - cr * sy, m02 = cr * sp * cy + sr * sy;
        float m10 = cp * sy, m11 = sr * sp * sy + cr * cy, m12 = cr * sp * sy - sr * cy;
        float m20 = -sp, m21 = sr * cp, m22 = cr * cp;

        // System.Numerics matrices multiply row vectors, so the same rotation is the transpose.
        var matrix = new Matrix4x4(
            m00, m10, m20, 0,
            m01, m11, m21, 0,
            m02, m12, m22, 0,
            0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(matrix));
    }

    private (IMesh mesh, List<Material> materials)? GetPropMesh(string modelPath, int skin)
    {
        var key = (modelPath.Replace('\\', '/').ToLowerInvariant(), skin);
        if (_propMeshes.TryGetValue(key, out var cached))
            return cached;

        (IMesh, List<Material>)? result = null;
        var data = StudioModelReader.TryLoad(_search, _textures, modelPath, skin);
        if (data != null)
        {
            var mesh = new UnifiedIndexedMesh(skin == 0 ? key.Item1 : key.Item1 + "#" + skin);
            var positions = new ListMeshVertexAttribute<Vector3>();
            var normals = new ListMeshVertexAttribute<Vector3>();
            var uvs = new ListMeshVertexAttribute<Vector2>();
            var materials = new List<Material>();
            foreach (var part in data.Parts)
            {
                var baseVertex = positions.Count;
                for (int i = 0; i < part.Positions.Count; ++i)
                {
                    positions.Add(part.Positions[i]);
                    normals.Add(part.Normals[i]);
                    uvs.Add(part.Uvs[i]);
                }
                var startIndex = mesh.Indices.Count;
                foreach (var index in part.Indices)
                    mesh.Indices.Add(baseVertex + index);
                mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, startIndex, part.Indices.Count));
                materials.Add(GetMaterial(part.Material, -1));
            }
            mesh.AddAttribute(MeshAttributeKey.Position, positions);
            mesh.AddAttribute(MeshAttributeKey.Normal, normals);
            mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
            _content.Add(mesh);
            result = (mesh, materials);
        }
        _propMeshes[key] = result;
        return result;
    }

    #endregion
}
