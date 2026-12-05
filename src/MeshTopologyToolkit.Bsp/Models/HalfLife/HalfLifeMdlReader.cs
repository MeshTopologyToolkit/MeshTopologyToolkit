using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reads Half-Life studio models (MDL version 10, "IDST"): the skeleton, the skinned mesh of the selected body, the textures and the animation sequences.
/// Textures may live in a companion "nameT.mdl" and sequences in "nameNN.mdl" ("IDSQ") files next to the model.
/// </summary>
internal static class HalfLifeMdlReader
{
    private const int HeaderSize = 244;
    private const int BoneSize = 112;
    private const int SeqSize = 176;
    private const int TextureSize = 80;
    private const int BodyPartSize = 76;
    private const int ModelSize = 112;
    private const int MeshSize = 20;
    private const int AttachmentSize = 88;
    private const int EventSize = 76;

    private const int FlagMasked = 0x40;
    private const int FlagAdditive = 0x20;
    private const int SeqLooping = 0x0001;

    public static bool IsHalfLife(byte[] raw)
        => raw.Length >= HeaderSize && raw[0] == 'I' && raw[1] == 'D' && raw[2] == 'S' && raw[3] == 'T' && BitConverter.ToInt32(raw, 4) == 10;

    private sealed class Bone
    {
        public string Name = "";
        public int Parent;
        public Vector3 Position;
        public Vector3 Angles;
        public readonly float[] Scale = new float[6];
        public Matrix4x4 World = Matrix4x4.Identity;
        public Node Node = null!;
    }

    private sealed class StudioTexture
    {
        public string Name = "";
        public int Flags, Width, Height;
        public Color32[] Pixels = Array.Empty<Color32>();
    }

    /// <summary>Reads a model. Returns false when the data is not a well formed Half-Life model.</summary>
    public static bool TryRead(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, out GameModel model)
    {
        model = null!;
        try
        {
            if (!IsHalfLife(d)) return false;
            model = Build(entry, d, options);
            return true;
        }
        catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException || e is InvalidDataException)
        {
            return false;
        }
    }

    private static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);
    private static short I16(byte[] d, int o) => BitConverter.ToInt16(d, o);
    private static float F32(byte[] d, int o) => BitConverter.ToSingle(d, o);
    private static Vector3 V3(byte[] d, int o) => new Vector3(F32(d, o), F32(d, o + 4), F32(d, o + 8));

    private static string Str(byte[] d, int o, int max)
    {
        var end = o;
        while (end < o + max && end < d.Length && d[end] != 0) ++end;
        return Encoding.ASCII.GetString(d, o, end - o);
    }

    private static byte[]? ReadAll(IFileSystemEntry entry)
    {
        if (!entry.Exists) return null;
        using var stream = entry.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static byte[]? ReadCompanion(IFileSystemEntry entry, string fileName)
    {
        foreach (var name in new[] { fileName, fileName.ToLowerInvariant() })
        {
            try
            {
                var data = ReadAll(entry.GetNeigbourEntry(name));
                if (data != null) return data;
            }
            catch (IOException) { }
        }
        return null;
    }

    /// <summary>Half-Life angles: x is roll, y pitch and z yaw, in radians (the AngleQuaternion of the HLSDK).</summary>
    private static Quaternion AngleQuaternion(Vector3 a)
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

    private static Matrix4x4 Local(Vector3 position, Quaternion rotation)
        => Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    private static GameModel Build(IFileSystemEntry entry, byte[] d, GameModelReadOptions options)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
        var modelName = Str(d, 8, 64);

        var numBones = I32(d, 140);
        var boneIndex = I32(d, 144);
        var numSeq = I32(d, 164);
        var seqIndex = I32(d, 168);
        var numTextures = I32(d, 180);
        var textureIndex = I32(d, 184);
        var numSkinRef = I32(d, 192);
        var numSkinFamilies = I32(d, 196);
        var skinIndex = I32(d, 200);
        var numBodyParts = I32(d, 204);
        var bodyPartIndex = I32(d, 208);
        var numAttachments = I32(d, 212);
        var attachmentIndex = I32(d, 216);
        if (numBones < 0 || numBones > 512) throw new InvalidDataException("bone count");

        // Bones and their bind pose. Layout: name[32] parent flags bonecontroller[6] value[6] scale[6].
        var bones = new List<Bone>(numBones);
        for (int i = 0; i < numBones; ++i)
        {
            var o = boneIndex + i * BoneSize;
            var bone = new Bone
            {
                Name = Str(d, o, 32),
                Parent = I32(d, o + 32),
                Position = V3(d, o + 64),
                Angles = V3(d, o + 76),
            };
            for (int j = 0; j < 6; ++j) bone.Scale[j] = F32(d, o + 88 + j * 4);
            var local = Local(bone.Position, AngleQuaternion(bone.Angles));
            bone.World = bone.Parent >= 0 && bone.Parent < i ? local * bones[bone.Parent].World : local;
            bones.Add(bone);
        }

        var content = new FileContainer();
        var transform = new SpaceTransform(SpaceTransform.X_ZY, options.Scale);
        content.FileToGltfTransform = transform;
        var result = new GameModel(content, "HalfLife", transform)
        {
            SkinFamilies = Math.Max(1, numSkinFamilies),
            BoundsMin = V3(d, 112),
            BoundsMax = V3(d, 124),
            EyePosition = V3(d, 76),
        };

        // Textures: in this file, or in the companion "nameT.mdl".
        var textureData = d;
        if (numTextures == 0)
        {
            var companion = ReadCompanion(entry, stem + "T.mdl");
            if (companion != null && IsHalfLife(companion))
            {
                textureData = companion;
                numTextures = I32(companion, 180);
                textureIndex = I32(companion, 184);
                numSkinRef = I32(companion, 192);
                numSkinFamilies = I32(companion, 196);
                skinIndex = I32(companion, 200);
                result.SkinFamilies = Math.Max(1, numSkinFamilies);
            }
        }
        var textures = new List<StudioTexture>(numTextures);
        for (int i = 0; i < numTextures; ++i)
            textures.Add(ReadTexture(textureData, textureIndex + i * TextureSize));

        var family = options.Skin >= 0 && options.Skin < numSkinFamilies ? options.Skin : 0;
        StudioTexture? TextureForSkinRef(int skinRef)
        {
            int id = skinRef;
            if (numSkinFamilies > 0 && skinRef >= 0 && skinRef < numSkinRef)
                id = I16(textureData, skinIndex + (family * numSkinRef + skinRef) * 2);
            return id >= 0 && id < textures.Count ? textures[id] : null;
        }

        // The mesh of the selected submodels, skinned rigidly to one bone per vertex.
        var mesh = new UnifiedIndexedMesh(string.IsNullOrEmpty(stem) ? modelName : stem);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var joints = new ListMeshVertexAttribute<Vector4>();
        var weights = new ListMeshVertexAttribute<Vector4>();
        var materialIndices = new Dictionary<StudioTexture, int>();
        var materials = new List<Material>();
        var indexLists = new List<List<int>>();
        var bodyParts = new List<GameModelBodyPart>();
        var missing = new StudioTexture { Name = "missing" };

        var bodyDivisor = 1;
        for (int bp = 0; bp < numBodyParts; ++bp)
        {
            var bpo = bodyPartIndex + bp * BodyPartSize;
            var numModels = I32(d, bpo + 64);
            var baseValue = I32(d, bpo + 68);
            var modelIndex = I32(d, bpo + 72);
            if (baseValue <= 0) baseValue = bodyDivisor;
            var selected = numModels > 0 ? (options.Body / baseValue) % numModels : 0;
            if (selected < 0) selected = 0;
            bodyDivisor = baseValue * Math.Max(1, numModels);

            var names = new List<string>();
            for (int m = 0; m < numModels; ++m)
                names.Add(Str(d, modelIndex + m * ModelSize, 64));
            bodyParts.Add(new GameModelBodyPart(Str(d, bpo, 64), names, selected));
            if (numModels <= 0) continue;

            var mo = modelIndex + selected * ModelSize;
            var numMesh = I32(d, mo + 72);
            var meshIndex = I32(d, mo + 76);
            var vertInfoIndex = I32(d, mo + 84);
            var vertIndex = I32(d, mo + 88);
            var normInfoIndex = I32(d, mo + 96);
            var normIndex = I32(d, mo + 100);

            var unified = new Dictionary<(int, int, int, int), int>();
            for (int m = 0; m < numMesh; ++m)
            {
                var meo = meshIndex + m * MeshSize;
                var triIndex = I32(d, meo + 4);
                var texture = TextureForSkinRef(I32(d, meo + 8)) ?? missing;
                var tw = texture.Width > 0 ? texture.Width : 1;
                var th = texture.Height > 0 ? texture.Height : 1;
                var indices = indexLists[GetMaterialIndex(texture, materialIndices, materials, indexLists)];

                int Vertex(int v, int n, int s, int t)
                {
                    if (unified.TryGetValue((v, n, s, t), out var existing)) return existing;
                    var vb = d[vertInfoIndex + v];
                    var nb = d[normInfoIndex + n];
                    var p = Vector3.Transform(V3(d, vertIndex + v * 12), bones[vb].World);
                    var nrm = Vector3.TransformNormal(V3(d, normIndex + n * 12), bones[nb].World);
                    if (nrm.LengthSquared() > 0) nrm = Vector3.Normalize(nrm);
                    var index = positions.Count;
                    positions.Add(p);
                    normals.Add(nrm);
                    uvs.Add(new Vector2(s / (float)tw, t / (float)th));
                    joints.Add(new Vector4(vb, 0, 0, 0));
                    weights.Add(new Vector4(1, 0, 0, 0));
                    unified[(v, n, s, t)] = index;
                    return index;
                }

                var pos = triIndex;
                while (true)
                {
                    int count = I16(d, pos);
                    pos += 2;
                    if (count == 0) break;
                    bool fan = count < 0;
                    count = Math.Abs(count);
                    var ids = new int[count];
                    for (int k = 0; k < count; ++k, pos += 8)
                        ids[k] = Vertex(I16(d, pos), I16(d, pos + 2), I16(d, pos + 4), I16(d, pos + 6));

                    // The compiler's triangles are clockwise seen from the front: reverse them.
                    for (int k = 0; k + 2 < count; ++k)
                    {
                        if (fan)
                        {
                            indices.Add(ids[0]); indices.Add(ids[k + 2]); indices.Add(ids[k + 1]);
                        }
                        else if ((k & 1) == 0)
                        {
                            indices.Add(ids[k]); indices.Add(ids[k + 2]); indices.Add(ids[k + 1]);
                        }
                        else
                        {
                            indices.Add(ids[k + 1]); indices.Add(ids[k + 2]); indices.Add(ids[k]);
                        }
                    }
                }
            }
        }
        result.BodyParts = bodyParts;

        for (int i = 0; i < indexLists.Count; ++i)
        {
            if (indexLists[i].Count == 0) continue;
            var start = mesh.Indices.Count;
            foreach (var index in indexLists[i]) mesh.Indices.Add(index);
            mesh.DrawCalls.Add(new MeshDrawCall(i, MeshTopology.TriangleList, start, indexLists[i].Count));
        }
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        mesh.AddAttribute(MeshAttributeKey.Joints, joints);
        mesh.AddAttribute(MeshAttributeKey.Weights, weights);

        // The scene: the mesh node and the bones as its siblings (a skinned mesh ignores the transform of its own node).
        var reference = content.AddSingleMeshScene(new MeshReference(mesh, materials));
        var scene = content.Scenes[content.Scenes.Count - 1];
        foreach (var bone in bones)
            bone.Node = new Node(bone.Name);
        if (bones.Count > 0)
        {
            var skin = new Skin(mesh.Name);
            var roots = new List<Node>();
            for (int i = 0; i < bones.Count; ++i)
            {
                var bone = bones[i];
                bone.Node.Transform = new TRSTransform(bone.Position, AngleQuaternion(bone.Angles), Vector3.One);
                if (bone.Parent >= 0 && bone.Parent < i) bones[bone.Parent].Node.AddChild(bone.Node);
                else roots.Add(bone.Node);
                skin.Joints.Add(bone.Node);
                skin.InverseBindMatrices.Add(Matrix4x4.Invert(bone.World, out var inverse) ? inverse : Matrix4x4.Identity);
            }
            skin.Skeleton = roots.Count > 0 ? roots[0] : null;
            reference.Skin = skin;
            content.Add(skin);
            foreach (var root in roots) scene.AddChild(root);
        }

        // Attachment points.
        var attachments = new List<GameModelAttachment>();
        for (int i = 0; i < numAttachments; ++i)
        {
            var ao = attachmentIndex + i * AttachmentSize;
            var boneId = I32(d, ao + 36);
            var origin = V3(d, ao + 40);
            var name = Str(d, ao, 32);
            if (name.Length == 0) name = "attachment" + i;
            var boneName = boneId >= 0 && boneId < bones.Count ? bones[boneId].Name : null;
            attachments.Add(new GameModelAttachment(name, boneName, origin));
            if (boneId >= 0 && boneId < bones.Count)
                bones[boneId].Node.AddChild(new Node(name) { Transform = new TRSTransform(origin) });
        }
        result.Attachments = attachments;

        // Sequences.
        var sequences = new List<GameModelSequence>();
        var groupFiles = new Dictionary<int, byte[]?>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        for (int s = 0; s < numSeq; ++s)
        {
            var so = seqIndex + s * SeqSize;
            var label = Str(d, so, 32);
            var fps = F32(d, so + 32);
            if (fps <= 0) fps = 30;
            var flags = I32(d, so + 36);
            var frames = Math.Max(1, I32(d, so + 56));

            var events = new List<GameModelEvent>();
            var numEvents = I32(d, so + 48);
            var eventIndex = I32(d, so + 52);
            for (int e = 0; e < numEvents; ++e)
            {
                var eo = eventIndex + e * EventSize;
                events.Add(new GameModelEvent(I32(d, eo), I32(d, eo + 4), Str(d, eo + 12, 64)));
            }

            var sequence = new GameModelSequence(label, fps, frames, (flags & SeqLooping) != 0, I32(d, so + 40), V3(d, so + 76), events);
            sequences.Add(sequence);
            if (!options.IncludeAnimations || bones.Count == 0) continue;

            // Animation data is in this file or in a sequence group file.
            var group = I32(d, so + 156);
            byte[]? animData = d;
            if (group > 0)
            {
                if (!groupFiles.TryGetValue(group, out animData))
                {
                    animData = ReadCompanion(entry, $"{stem}{group:00}.mdl");
                    groupFiles[group] = animData;
                }
                if (animData == null || animData.Length < 8 || animData[0] != 'I' || animData[1] != 'D' || animData[2] != 'S' || animData[3] != 'Q') continue;
            }

            var name = label;
            for (int n = 2; !usedNames.Add(name); ++n) name = label + "_" + n;
            var animation = ReadSequenceAnimation(animData!, I32(d, so + 124), bones, frames, fps, name);
            if (animation != null)
            {
                content.Add(animation);
                sequence.AnimationName = name;
            }
        }
        result.Sequences = sequences;
        return result;
    }

    private static int GetMaterialIndex(StudioTexture texture, Dictionary<StudioTexture, int> indices, List<Material> materials, List<List<int>> indexLists)
    {
        if (indices.TryGetValue(texture, out var index)) return index;
        index = materials.Count;
        indices[texture] = index;
        materials.Add(CreateMaterial(texture));
        indexLists.Add(new List<int>());
        return index;
    }

    private static Material CreateMaterial(StudioTexture texture)
    {
        var name = texture.Name;
        var dot = name.LastIndexOf('.');
        if (dot > 0) name = name.Substring(0, dot);
        var material = new Material(name, Vector4.One) { DoubleSided = (texture.Flags & FlagAdditive) != 0 };
        if (texture.Pixels.Length > 0)
        {
            material.SetTexture(MaterialParam.BaseColor, GameTextures.Create(name, texture.Width, texture.Height, texture.Pixels, TextureFilter.Linear));
            if ((texture.Flags & FlagMasked) != 0) material.AlphaMode = AlphaMode.Mask;
            else if ((texture.Flags & FlagAdditive) != 0) material.AlphaMode = AlphaMode.Blend;
        }
        else
            material.SetVector4(MaterialParam.BaseColor, new Vector4(1f, 0f, 1f, 1f));
        return material;
    }

    /// <summary>The 8 bit pixels of a texture followed by its palette.</summary>
    private static StudioTexture ReadTexture(byte[] d, int o)
    {
        var texture = new StudioTexture
        {
            Name = Str(d, o, 64),
            Flags = I32(d, o + 64),
            Width = I32(d, o + 68),
            Height = I32(d, o + 72),
        };
        var data = I32(d, o + 76);
        if (texture.Width <= 0 || texture.Height <= 0 || texture.Width > 4096 || texture.Height > 4096) return texture;
        var count = texture.Width * texture.Height;
        var palette = data + count;
        if (data < 0 || palette + 768 > d.Length) return texture;

        var masked = (texture.Flags & FlagMasked) != 0;
        var pixels = new Color32[count];
        for (int i = 0; i < count; ++i)
        {
            var index = d[data + i];
            var p = palette + index * 3;
            pixels[i] = new Color32(d[p], d[p + 1], d[p + 2], masked && index == 255 ? (byte)0 : (byte)255);
        }
        texture.Pixels = pixels;
        return texture;
    }

    /// <summary>
    /// Decodes blend 0 of a sequence. Every bone has six run length coded channels (position x, y, z, then the euler angles), each an offset from the bone's animation record
    /// to a list of (valid, total) runs; a channel with offset 0 keeps the bone's default value.
    /// </summary>
    private static Animation? ReadSequenceAnimation(byte[] f, int animIndex, List<Bone> bones, int frames, float fps, string name)
    {
        try
        {
            var animation = new Animation(name);
            for (int b = 0; b < bones.Count; ++b)
            {
                var bone = bones[b];
                var record = animIndex + b * 12;
                var offsets = new int[6];
                for (int j = 0; j < 6; ++j) offsets[j] = (ushort)I16(f, record + j * 2);

                var track = new AnimationTrack(bone.Node, bone.Node.Name);
                var translation = AnimationCurve.CreateVector3();
                var rotation = AnimationCurve.CreateQuaternion();
                var previous = Quaternion.Identity;
                for (int frame = 0; frame < frames; ++frame)
                {
                    var values = new float[6];
                    for (int j = 0; j < 6; ++j)
                    {
                        var baseValue = j < 3 ? Component(bone.Position, j) : Component(bone.Angles, j - 3);
                        values[j] = offsets[j] == 0 ? baseValue : baseValue + DecodeValue(f, record + offsets[j], frame) * bone.Scale[j];
                    }
                    var time = frame / fps;
                    translation.Add(time, new Vector3(values[0], values[1], values[2]));
                    var q = AngleQuaternion(new Vector3(values[3], values[4], values[5]));
                    if (frame > 0 && Quaternion.Dot(previous, q) < 0) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
                    previous = q;
                    rotation.Add(time, q);
                }
                track.Translation = translation;
                track.Rotation = rotation;
                animation.Tracks.Add(track);
            }
            return animation;
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }
    }

    private static float Component(Vector3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

    private static float DecodeValue(byte[] f, int p, int frame)
    {
        var k = frame;
        while (true)
        {
            int valid = f[p], total = f[p + 1];
            if (total == 0) return 0;
            if (total > k)
                return valid > k ? I16(f, p + 2 + k * 2) : I16(f, p + 2 * valid);
            k -= total;
            p += (valid + 1) * 2;
        }
    }
}
