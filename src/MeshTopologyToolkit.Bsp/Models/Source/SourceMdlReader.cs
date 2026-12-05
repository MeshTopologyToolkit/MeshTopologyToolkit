using System.Numerics;
using System.Text;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>A bone of a Source studio model.</summary>
internal sealed class SourceBone
{
    public string Name = "";
    public int Parent = -1;
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.Identity;
    /// <summary>The default angles (x roll, y pitch, z yaw, radians): animated rotations are offsets from them.</summary>
    public Vector3 Angles;
    public Vector3 PositionScale;
    public Vector3 RotationScale;
    /// <summary>Bind pose in model space.</summary>
    public Matrix4x4 World = Matrix4x4.Identity;
    public Node Node = null!;
}

/// <summary>Finds the files of a model: next to the .mdl first, then through the search path (the game's archives and folders).</summary>
internal sealed class SourceFiles
{
    private readonly IFileSystemEntry _entry;
    private readonly SearchPathFileSystem _search;

    public SourceFiles(IFileSystemEntry entry, SearchPathFileSystem search)
    {
        _entry = entry;
        _search = search;
    }

    public SearchPathFileSystem Search => _search;

    public static byte[]? ReadAll(IFileSystemEntry? entry)
    {
        if (entry == null) return null;
        try
        {
            if (!entry.Exists) return null;
            using var stream = entry.OpenRead();
            if (stream == null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>A file in the folder of the model that is being read.</summary>
    public byte[]? Neighbour(string fileName)
    {
        try
        {
            return ReadAll(_entry.GetNeigbourEntry(fileName)) ?? ReadAll(_entry.GetNeigbourEntry(fileName.ToLowerInvariant()));
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>A file by game path ("models/player/shared.mdl"): the search path, or the folder of the model by its file name.</summary>
    public byte[]? Find(string gamePath)
    {
        var path = gamePath.Replace('\\', '/').TrimStart('/');
        var found = ReadAll(_search.Find(path)) ?? ReadAll(_search.Find(path.ToLowerInvariant()));
        return found ?? Neighbour(path.Substring(path.LastIndexOf('/') + 1));
    }
}

/// <summary>
/// Reads Source studio models (MDL 44 to 49 with the .vvd and .vtx files next to it) as a skinned mesh: the skeleton as a skin, the bone weights of
/// every vertex, the submodels selected by <see cref="GameModelReadOptions.Body"/>, the skin family, materials, attachments and the sequences as clips
/// (see <see cref="SourceAnimations"/>). The geometry comes from <see cref="StudioModelReader"/>, which the BSP reader uses for static props.
/// Not read: flexes, IK, pose parameters (only the first blend of a sequence), bone controllers, procedural bones, physics, LODs other than 0.
/// </summary>
internal static class SourceMdlReader
{
    private const int BoneSize = 216;
    private const int AttachmentSize = 92;

    public static bool IsSource(byte[] raw)
        => raw.Length >= 240 && raw[0] == 'I' && raw[1] == 'D' && raw[2] == 'S' && raw[3] == 'T' && BitConverter.ToInt32(raw, 4) >= 44 && BitConverter.ToInt32(raw, 4) <= 49;

    /// <summary>Reads a model. Returns false when the data is not a well formed Source model or its .vvd and .vtx files cannot be found.</summary>
    public static bool TryRead(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, out GameModel model)
    {
        model = null!;
        try
        {
            if (!IsSource(d)) return false;
            var owned = options.SearchPath == null;
            var search = options.SearchPath ?? GameSearchPath.Build(entry, options.GameDirectories, ancestorLevels: 5);
            try
            {
                var built = Build(entry, d, options, new SourceFiles(entry, search));
                if (built == null) return false;
                model = built;
                return true;
            }
            finally
            {
                if (owned) search.Dispose();
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException || e is InvalidDataException)
        {
            return false;
        }
    }

    internal static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);
    internal static short I16(byte[] d, int o) => BitConverter.ToInt16(d, o);
    internal static float F32(byte[] d, int o) => BitConverter.ToSingle(d, o);
    internal static Vector3 V3(byte[] d, int o) => new Vector3(F32(d, o), F32(d, o + 4), F32(d, o + 8));

    internal static string Str(byte[] d, int o)
    {
        if (o < 0 || o >= d.Length) return "";
        var end = o;
        while (end < d.Length && d[end] != 0) ++end;
        return Encoding.ASCII.GetString(d, o, end - o);
    }

    /// <summary>The Source AngleQuaternion: x is roll, y pitch and z yaw, in radians.</summary>
    internal static Quaternion AngleQuaternion(Vector3 a)
    {
        float sy = MathF.Sin(a.Z * 0.5f), cy = MathF.Cos(a.Z * 0.5f);
        float sp = MathF.Sin(a.Y * 0.5f), cp = MathF.Cos(a.Y * 0.5f);
        float sr = MathF.Sin(a.X * 0.5f), cr = MathF.Cos(a.X * 0.5f);
        return new Quaternion(
            sr * cp * cy - cr * sp * sy,
            cr * sp * cy + sr * cp * sy,
            cr * cp * sy - sr * sp * cy,
            cr * cp * cy + sr * sp * sy);
    }

    internal static Matrix4x4 Local(Vector3 position, Quaternion rotation)
        => Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    internal static List<SourceBone> ReadBones(byte[] d)
    {
        var count = I32(d, 156);
        var index = I32(d, 160);
        if (count < 0 || count > 512 || index < 0 || (long)index + (long)count * BoneSize > d.Length) throw new InvalidDataException("bones");

        var bones = new List<SourceBone>(count);
        for (int i = 0; i < count; ++i)
        {
            var o = index + i * BoneSize;
            var bone = new SourceBone
            {
                Name = Str(d, o + I32(d, o)),
                Parent = I32(d, o + 4),
                Position = V3(d, o + 32),
                Rotation = Quaternion.Normalize(new Quaternion(F32(d, o + 44), F32(d, o + 48), F32(d, o + 52), F32(d, o + 56))),
                Angles = V3(d, o + 60),
                PositionScale = V3(d, o + 72),
                RotationScale = V3(d, o + 84),
            };
            var local = Local(bone.Position, bone.Rotation);
            bone.World = bone.Parent >= 0 && bone.Parent < i ? local * bones[bone.Parent].World : local;
            bones.Add(bone);
        }
        return bones;
    }

    private static GameModel? Build(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, SourceFiles files)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(entry.Name);

        var placeholder = new Lazy<Texture>(() => GameTextures.Create("missing", 2, 2,
            new[] { new Color32(255, 0, 255, 255), new Color32(0, 0, 0, 255), new Color32(0, 0, 0, 255), new Color32(255, 0, 255, 255) }, TextureFilter.Nearest));
        var materials = new SourceMaterials(files.Search, () => placeholder.Value);

        var geometry = StudioModelReader.Load(materials, d, suffix => files.Neighbour(stem + suffix), options.Skin, options.Body);
        if (geometry == null) return null;

        var bones = ReadBones(d);
        bool skinned = bones.Count > 0 && geometry.Parts.All(p => p.Joints.Count == p.Positions.Count);

        var mesh = new UnifiedIndexedMesh(stem);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var joints = new ListMeshVertexAttribute<Vector4>();
        var weights = new ListMeshVertexAttribute<Vector4>();
        var materialList = new List<Material>();
        foreach (var part in geometry.Parts)
        {
            var baseVertex = positions.Count;
            for (int i = 0; i < part.Positions.Count; ++i)
            {
                positions.Add(part.Positions[i]);
                normals.Add(part.Normals[i]);
                uvs.Add(part.Uvs[i]);
                if (skinned)
                {
                    joints.Add(part.Joints[i]);
                    weights.Add(part.Weights[i]);
                }
            }
            var start = mesh.Indices.Count;
            foreach (var index in part.Indices) mesh.Indices.Add(baseVertex + index);
            mesh.DrawCalls.Add(new MeshDrawCall(materialList.Count, MeshTopology.TriangleList, start, part.Indices.Count));
            materialList.Add(CreateMaterial(materials, part.Material));
        }
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        if (skinned)
        {
            mesh.AddAttribute(MeshAttributeKey.Joints, joints);
            mesh.AddAttribute(MeshAttributeKey.Weights, weights);
        }

        var content = new FileContainer();
        var transform = new SpaceTransform(SpaceTransform.X_ZY, options.Scale);
        content.FileToGltfTransform = transform;
        var bounds = positions.Count > 0 ? new BoundingBox3(positions) : BoundingBox3.Empty;
        var result = new GameModel(content, "Source", transform)
        {
            SkinFamilies = Math.Max(1, I32(d, 224)),
            BoundsMin = bounds.Min,
            BoundsMax = bounds.Max,
            EyePosition = V3(d, 80),
        };

        // The scene: the mesh node and the bones as its siblings (a skinned mesh ignores the transform of its own node).
        var reference = content.AddSingleMeshScene(new MeshReference(mesh, materialList));
        var scene = content.Scenes[content.Scenes.Count - 1];
        foreach (var bone in bones) bone.Node = new Node(bone.Name);
        if (bones.Count > 0)
        {
            var roots = new List<Node>();
            var skin = new Skin(stem);
            for (int i = 0; i < bones.Count; ++i)
            {
                var bone = bones[i];
                bone.Node.Transform = new TRSTransform(bone.Position, bone.Rotation, Vector3.One);
                if (bone.Parent >= 0 && bone.Parent < i) bones[bone.Parent].Node.AddChild(bone.Node);
                else roots.Add(bone.Node);
                skin.Joints.Add(bone.Node);
                skin.InverseBindMatrices.Add(Matrix4x4.Invert(bone.World, out var inverse) ? inverse : Matrix4x4.Identity);
            }
            skin.Skeleton = roots.Count > 0 ? roots[0] : null;
            if (skinned) reference.Skin = skin;
            content.Add(skin);
            foreach (var root in roots) scene.AddChild(root);
        }

        result.Attachments = ReadAttachments(d, bones);
        SourceAnimations.Read(d, bones, options, files, content, result, stem);
        return result;
    }

    private static Material CreateMaterial(SourceMaterials materials, string name)
    {
        var resolved = materials.Resolve(name);
        var material = new Material(resolved.Name, resolved.BaseColorFactor);
        if (resolved.BaseColor != null)
            material.SetTexture(MaterialParam.BaseColor, resolved.BaseColor);
        material.SetScalar(MaterialParam.MetallicFactor, 0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1f);
        material.AlphaMode = resolved.AlphaMode;
        material.DoubleSided = resolved.DoubleSided;
        return material;
    }

    /// <summary>mstudioattachment_t: name, flags, bone, then the 3x4 matrix (columns are the axes, the last column the origin).</summary>
    private static List<GameModelAttachment> ReadAttachments(byte[] d, List<SourceBone> bones)
    {
        var result = new List<GameModelAttachment>();
        int count = I32(d, 240), index = I32(d, 244);
        if (count <= 0 || count > 1024 || index <= 0 || (long)index + (long)count * AttachmentSize > d.Length) return result;
        for (int i = 0; i < count; ++i)
        {
            var o = index + i * AttachmentSize;
            var name = Str(d, o + I32(d, o));
            if (name.Length == 0) name = "attachment" + i;
            int boneId = I32(d, o + 8);
            float M(int row, int column) => F32(d, o + 12 + (row * 4 + column) * 4);
            var origin = new Vector3(M(0, 3), M(1, 3), M(2, 3));
            // The rotation is column-vector convention; System.Numerics multiplies row vectors, so it is transposed.
            var rotation = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
                M(0, 0), M(1, 0), M(2, 0), 0,
                M(0, 1), M(1, 1), M(2, 1), 0,
                M(0, 2), M(1, 2), M(2, 2), 0,
                0, 0, 0, 1));
            var bone = boneId >= 0 && boneId < bones.Count ? bones[boneId] : null;
            result.Add(new GameModelAttachment(name, bone?.Name, origin));
            bone?.Node.AddChild(new Node(name) { Transform = new TRSTransform(origin, Quaternion.Normalize(rotation), Vector3.One) });
        }
        return result;
    }
}
