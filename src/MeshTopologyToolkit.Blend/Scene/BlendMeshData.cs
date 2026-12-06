using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Blend;

/// <summary>
/// The topology and attributes of one Blender <c>Mesh</c>, read independently of the Blender version that wrote it:
/// <list type="bullet">
/// <item>5.x: <c>attribute_storage</c> (named attributes, single values broadcast)</item>
/// <item>3.4 - 4.x: <c>CustomData</c> layers holding named attributes (3.6+ also stores topology as attributes)</item>
/// <item>2.8x - 3.5: fixed arrays <c>MVert</c>, <c>MEdge</c>, <c>MPoly</c>, <c>MLoop</c> plus CustomData layers for UVs and colors</item>
/// </list>
/// </summary>
internal sealed class BlendMeshData
{
    private const int MeshFlagAutoSmooth = 1 << 5; // ME_AUTOSMOOTH, 2.8x - 4.0
    private const int PolyFlagSmooth = 1;          // ME_SMOOTH
    private const int EdgeFlagSharp = 1 << 9;      // ME_SHARP (bit 0 is the selection flag)

    public string Name { get; private set; } = "";
    public int VertexCount { get; private set; }
    public int EdgeCount { get; private set; }
    public int FaceCount { get; private set; }
    public int CornerCount { get; private set; }

    public Vector3[] Positions { get; private set; } = Array.Empty<Vector3>();

    /// <summary>FaceCount + 1 entries: the first corner of each face, and the corner count at the end.</summary>
    public int[] FaceOffsets { get; private set; } = new int[1];

    public int[] CornerVert { get; private set; } = Array.Empty<int>();
    public int[] CornerEdge { get; private set; } = Array.Empty<int>();

    /// <summary>Material slot per face, or null when every face uses slot 0.</summary>
    public int[]? FaceMaterial { get; private set; }

    /// <summary>True for faces with flat shading, or null when every face is smooth.</summary>
    public bool[]? FaceFlat { get; private set; }

    /// <summary>True for edges marked sharp, or null.</summary>
    public bool[]? EdgeSharp { get; private set; }

    /// <summary>Blender up to 4.0 can split smooth shading by angle ("auto smooth"). Angle in radians, or null when disabled.</summary>
    public float? AutoSmoothAngle { get; private set; }

    public List<BlendAttribute> Attributes { get; } = new List<BlendAttribute>();

    public string? DefaultUvName { get; private set; }
    public string? DefaultColorName { get; private set; }

    public BlendAttribute? Find(string name, BlendDomain domain, params BlendAttrType[] types)
    {
        foreach (var a in Attributes)
            if (a.Domain == domain && a.Name == name && (types.Length == 0 || Array.IndexOf(types, a.Type) >= 0)) return a;
        return null;
    }

    public static BlendMeshData Read(BlendStruct mesh)
    {
        var data = new BlendMeshData
        {
            Name = mesh.IdName,
            VertexCount = Math.Max(0, mesh.GetInt("verts_num", "totvert")),
            EdgeCount = Math.Max(0, mesh.GetInt("edges_num", "totedge")),
            FaceCount = Math.Max(0, mesh.GetInt("faces_num", "totpoly")),
            CornerCount = Math.Max(0, mesh.GetInt("corners_num", "totloop")),
        };
        data.ReadAttributes(mesh);
        data.ReadTopology(mesh);
        data.DefaultUvName = ReadStringPointer(mesh, "default_uv_map_attribute", "active_uv_map_attribute");
        data.DefaultColorName = ReadStringPointer(mesh, "default_color_attribute", "active_color_attribute");

        if (mesh.File.Version < 401 && (mesh.GetInt("flag") & MeshFlagAutoSmooth) != 0)
            data.AutoSmoothAngle = mesh.GetFloat("smoothresh");

        // Before 4.1 sharp edges only affect shading while Auto Smooth is enabled.
        if (mesh.File.Version < 401 && !data.AutoSmoothAngle.HasValue) data.EdgeSharp = null;
        return data;
    }

    // ----- attributes -----

    private int DomainCount(BlendDomain domain)
    {
        switch (domain)
        {
            case BlendDomain.Point: return VertexCount;
            case BlendDomain.Edge: return EdgeCount;
            case BlendDomain.Face: return FaceCount;
            default: return CornerCount;
        }
    }

    private void ReadAttributes(BlendStruct mesh)
    {
        var file = mesh.File;

        // 5.x
        var storage = mesh.StructAt(0, "attribute_storage");
        if (storage.HasValue)
        {
            var count = storage.Value.GetInt("dna_attributes_num");
            foreach (var attr in storage.Value.DerefArray(count, "dna_attributes"))
            {
                var domainValue = attr.GetInt("domain");
                if (domainValue < 0 || domainValue > 3) continue;
                var domain = (BlendDomain)domainValue;
                var type = (BlendAttrType)attr.GetInt("data_type");
                if (BlendAttribute.ElementSize(type) == 0) continue;
                var name = ReadBlockString(attr.DerefBlock("name"), file);
                var holder = attr.Deref("data");
                if (holder == null) continue;
                var raw = holder.Value.DerefBlock("data");
                if (raw == null) continue;
                var single = attr.GetInt("storage_type") == 1;
                Attributes.Add(new BlendAttribute(file, name, domain, type, DomainCount(domain), raw.DataOffset, 0, single));
            }
        }

        // 3.4 - 4.x (and UVs / colors of older files)
        var domains = new[]
        {
            (BlendDomain.Point, new[] { "vdata", "vert_data" }),
            (BlendDomain.Edge, new[] { "edata", "edge_data" }),
            (BlendDomain.Face, new[] { "pdata", "face_data" }),
            (BlendDomain.Corner, new[] { "ldata", "corner_data" }),
        };
        foreach (var (domain, names) in domains)
        {
            var cdField = mesh.Field(names);
            if (cdField == null) continue;
            var cd = mesh.StructAt(0, names);
            if (!cd.HasValue) continue;
            foreach (var layer in cd.Value.DerefArray(cd.Value.GetInt("totlayer"), "layers"))
            {
                if (!TryMapLayerType(layer.GetInt("type"), out var type, out var stride)) continue;
                var raw = layer.DerefBlock("data");
                if (raw == null) continue;
                Attributes.Add(new BlendAttribute(file, layer.GetString("name"), domain, type, DomainCount(domain), raw.DataOffset, stride, false));
            }
        }
    }

    private static bool TryMapLayerType(int customDataType, out BlendAttrType type, out int stride)
    {
        stride = 0;
        switch (customDataType)
        {
            case 10: type = BlendAttrType.Float; return true;       // CD_PROP_FLOAT
            case 11: type = BlendAttrType.Int32; return true;       // CD_PROP_INT32
            case 16: type = BlendAttrType.Float2; stride = 12; return true; // CD_MLOOPUV: float uv[2]; int flag (2.8x - 3.4)
            case 17: type = BlendAttrType.ColorByte; return true;   // CD_PROP_BYTE_COLOR / CD_MLOOPCOL
            case 22: type = BlendAttrType.Int16x2; return true;     // CD_PROP_INT16_2D
            case 24: type = BlendAttrType.Float4; return true;      // CD_PROP_FLOAT4
            case 45: type = BlendAttrType.Int8; return true;        // CD_PROP_INT8
            case 46: type = BlendAttrType.Int32x2; return true;     // CD_PROP_INT32_2D
            case 47: type = BlendAttrType.ColorFloat; return true;  // CD_PROP_COLOR
            case 48: type = BlendAttrType.Float3; return true;      // CD_PROP_FLOAT3
            case 49: type = BlendAttrType.Float2; return true;      // CD_PROP_FLOAT2
            case 50: type = BlendAttrType.Bool; return true;        // CD_PROP_BOOL
        }
        type = BlendAttrType.Bool;
        return false;
    }

    // ----- topology -----

    private void ReadTopology(BlendStruct mesh)
    {
        // Positions
        var position = Find("position", BlendDomain.Point, BlendAttrType.Float3);
        if (position != null)
        {
            Positions = new Vector3[VertexCount];
            for (int i = 0; i < Positions.Length; ++i) Positions[i] = position.GetVector3(i);
        }
        else
        {
            var legacy = LegacyArray.Open(mesh, "mvert");
            Positions = new Vector3[VertexCount];
            if (legacy != null)
            {
                var co = legacy.Offset("co");
                for (int i = 0; i < Positions.Length && i < legacy.Count; ++i) Positions[i] = legacy.Vector3(i, co);
            }
        }

        // Faces and corners
        var cornerVert = Find(".corner_vert", BlendDomain.Corner, BlendAttrType.Int32);
        var cornerEdge = Find(".corner_edge", BlendDomain.Corner, BlendAttrType.Int32);
        var offsets = mesh.DerefInts(FaceCount + 1, "face_offset_indices", "poly_offset_indices");
        var legacyPolys = offsets.Length == FaceCount + 1 ? null : LegacyArray.Open(mesh, "mpoly");
        var legacyLoops = cornerVert != null ? null : LegacyArray.Open(mesh, "mloop");

        FaceOffsets = new int[FaceCount + 1];
        if (offsets.Length == FaceCount + 1)
        {
            Array.Copy(offsets, FaceOffsets, offsets.Length);
        }
        else if (legacyPolys != null)
        {
            var loopStart = legacyPolys.Offset("loopstart");
            for (int i = 0; i < FaceCount && i < legacyPolys.Count; ++i) FaceOffsets[i] = legacyPolys.Int(i, loopStart);
            FaceOffsets[FaceCount] = CornerCount;
        }
        else if (FaceCount > 0)
        {
            throw new InvalidDataException("Mesh faces are missing.");
        }

        CornerVert = new int[CornerCount];
        CornerEdge = new int[CornerCount];
        if (cornerVert != null)
        {
            for (int i = 0; i < CornerCount; ++i) CornerVert[i] = cornerVert.GetInt(i);
            if (cornerEdge != null)
                for (int i = 0; i < CornerCount; ++i) CornerEdge[i] = cornerEdge.GetInt(i);
        }
        else if (legacyLoops != null)
        {
            var v = legacyLoops.Offset("v");
            var e = legacyLoops.Offset("e");
            for (int i = 0; i < CornerCount && i < legacyLoops.Count; ++i)
            {
                CornerVert[i] = legacyLoops.Int(i, v);
                CornerEdge[i] = legacyLoops.Int(i, e);
            }
        }
        else if (CornerCount > 0)
        {
            throw new InvalidDataException("Mesh corners are missing.");
        }

        // Everything after this indexes arrays with these values, so reject corrupt files here.
        for (int f = 0; f < FaceCount; ++f)
            if (FaceOffsets[f] < 0 || FaceOffsets[f] > FaceOffsets[f + 1] || FaceOffsets[f + 1] > CornerCount)
                throw new InvalidDataException("Mesh face offsets are invalid.");
        for (int c = 0; c < CornerCount; ++c)
            if (CornerVert[c] < 0 || CornerVert[c] >= VertexCount)
                throw new InvalidDataException("Mesh corner refers to a missing vertex.");

        // Material slots
        var materialIndex = Find("material_index", BlendDomain.Face, BlendAttrType.Int32);
        if (materialIndex != null)
        {
            FaceMaterial = new int[FaceCount];
            for (int i = 0; i < FaceCount; ++i) FaceMaterial[i] = materialIndex.GetInt(i);
        }
        else if (legacyPolys != null)
        {
            var mat = legacyPolys.Offset("mat_nr");
            FaceMaterial = new int[FaceCount];
            for (int i = 0; i < FaceCount && i < legacyPolys.Count; ++i) FaceMaterial[i] = legacyPolys.Short(i, mat);
        }

        // Shading
        var sharpFace = Find("sharp_face", BlendDomain.Face, BlendAttrType.Bool);
        if (sharpFace != null)
        {
            FaceFlat = new bool[FaceCount];
            for (int i = 0; i < FaceCount; ++i) FaceFlat[i] = sharpFace.GetBool(i);
        }
        else if (legacyPolys != null)
        {
            var flag = legacyPolys.Offset("flag");
            FaceFlat = new bool[FaceCount];
            for (int i = 0; i < FaceCount && i < legacyPolys.Count; ++i) FaceFlat[i] = (legacyPolys.Byte(i, flag) & PolyFlagSmooth) == 0;
        }

        var sharpEdge = Find("sharp_edge", BlendDomain.Edge, BlendAttrType.Bool);
        if (sharpEdge != null)
        {
            EdgeSharp = new bool[EdgeCount];
            for (int i = 0; i < EdgeCount; ++i) EdgeSharp[i] = sharpEdge.GetBool(i);
        }
        else
        {
            var legacyEdges = LegacyArray.Open(mesh, "medge");
            if (legacyEdges != null)
            {
                var flag = legacyEdges.Offset("flag");
                EdgeSharp = new bool[EdgeCount];
                for (int i = 0; i < EdgeCount && i < legacyEdges.Count; ++i) EdgeSharp[i] = (legacyEdges.Short(i, flag) & EdgeFlagSharp) != 0;
            }
        }
    }

    // ----- vertex groups -----

    /// <summary>
    /// Vertex group weights per vertex: (group index, weight) pairs, or null when the mesh has no vertex groups.
    /// The weights are a CustomData layer (CD_MDEFORMVERT) in 2.8x - 5.x, or the <c>dvert</c> array of the oldest files.
    /// </summary>
    public static (int Group, float Weight)[][]? ReadVertexWeights(BlendStruct mesh, int vertexCount)
    {
        var file = mesh.File;
        BlendBlock? block = null;
        var cd = mesh.StructAt(0, "vdata", "vert_data");
        if (cd.HasValue)
        {
            foreach (var layer in cd.Value.DerefArray(cd.Value.GetInt("totlayer"), "layers"))
            {
                if (layer.GetInt("type") != 2) continue; // CD_MDEFORMVERT
                block = layer.DerefBlock("data");
                break;
            }
        }
        block ??= mesh.DerefBlock("dvert");
        var type = file.Sdna.FindStruct("MDeformVert");
        var weightType = file.Sdna.FindStruct("MDeformWeight");
        if (block == null || type == null || weightType == null || type.Size <= 0) return null;

        var dw = type.FindField("dw")?.Offset ?? -1;
        var total = type.FindField("totweight")?.Offset ?? -1;
        var group = weightType.FindField("def_nr")?.Offset ?? -1;
        var weight = weightType.FindField("weight")?.Offset ?? -1;
        if (dw < 0 || total < 0 || group < 0 || weight < 0) return null;

        var count = (int)Math.Min(vertexCount, block.Length / type.Size);
        var result = new (int, float)[vertexCount][];
        var any = false;
        for (int v = 0; v < result.Length; ++v)
        {
            result[v] = Array.Empty<(int, float)>();
            if (v >= count) continue;
            var o = block.DataOffset + v * type.Size;
            var n = file.ReadInt32(o + total);
            if (n <= 0) continue;
            var weights = file.ResolvePointer(file.ReadPointer(o + dw), block);
            if (weights == null) continue;
            n = (int)Math.Min(n, weights.Length / weightType.Size);
            var list = new (int, float)[n];
            for (int i = 0; i < n; ++i)
            {
                var wo = weights.DataOffset + i * weightType.Size;
                list[i] = (file.ReadInt32(wo + group), file.ReadSingle(wo + weight));
            }
            result[v] = list;
            any = true;
        }
        return any ? result : null;
    }

    // ----- helpers -----

    private static string? ReadStringPointer(BlendStruct s, params string[] names)
    {
        foreach (var name in names)
        {
            var block = s.DerefBlock(name);
            if (block == null) continue;
            var text = ReadBlockString(block, s.File);
            if (text.Length > 0) return text;
        }
        return null;
    }

    internal static string ReadBlockString(BlendBlock? block, BlendFile file)
    {
        if (block == null) return "";
        var len = 0;
        while (len < block.Length && file.Data[block.DataOffset + len] != 0) len++;
        return Encoding.UTF8.GetString(file.Data, block.DataOffset, len);
    }

    /// <summary>A pre-attribute array of structs (MVert, MPoly, ...) read field by field without allocating views.</summary>
    private sealed class LegacyArray
    {
        private readonly BlendFile _file;
        private readonly BlendBlock _block;
        private readonly SdnaStruct _type;

        private LegacyArray(BlendFile file, BlendBlock block, SdnaStruct type)
        {
            _file = file;
            _block = block;
            _type = type;
            Count = type.Size > 0 ? (int)(block.Length / type.Size) : 0;
        }

        public int Count { get; }

        public static LegacyArray? Open(BlendStruct owner, string pointerField)
        {
            var block = owner.DerefBlock(pointerField);
            if (block == null || block.SdnaIndex < 0 || block.SdnaIndex >= owner.File.Sdna.Structs.Count) return null;
            return new LegacyArray(owner.File, block, owner.File.Sdna.Structs[block.SdnaIndex]);
        }

        public int Offset(string field) => _type.FindField(field)?.Offset ?? -1;

        private int Base(int index, int fieldOffset) => _block.DataOffset + index * _type.Size + fieldOffset;

        public int Int(int index, int fieldOffset) => fieldOffset < 0 ? 0 : _file.ReadInt32(Base(index, fieldOffset));
        public int Short(int index, int fieldOffset) => fieldOffset < 0 ? 0 : _file.ReadInt16(Base(index, fieldOffset));
        public int Byte(int index, int fieldOffset) => fieldOffset < 0 ? 0 : _file.Data[Base(index, fieldOffset)];

        public Vector3 Vector3(int index, int fieldOffset)
        {
            if (fieldOffset < 0) return System.Numerics.Vector3.Zero;
            var o = Base(index, fieldOffset);
            return new Vector3(_file.ReadSingle(o), _file.ReadSingle(o + 4), _file.ReadSingle(o + 8));
        }
    }
}
