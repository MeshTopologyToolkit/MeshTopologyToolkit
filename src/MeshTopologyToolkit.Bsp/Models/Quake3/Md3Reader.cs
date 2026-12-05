using System.Globalization;
using System.Numerics;
using System.Text;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reads Quake III models (MD3, "IDP3", version 15). Every surface of the file becomes a mesh whose first frame is the geometry and whose other frames
/// are morph targets; the tags (named attachment points that move with the frames) become child nodes that follow the animation.
/// <para>
/// Player models come in three files, "lower", "upper" and "head", joined by the tags "tag_torso" and "tag_head": opening <c>lower.md3</c> loads the other two
/// next to it and assembles them (see <see cref="GameModelReadOptions.AssembleParts"/>). The clips come from the <c>animation.cfg</c> next to the player model:
/// "BOTH_" clips move all parts, "TORSO_" clips the upper body and "LEGS_" clips the legs, the others stay in their bind pose. Other models get one clip with all their frames.
/// </para>
/// <para>
/// Skins come from <c>part_skin.skin</c> files (<see cref="GameModelReadOptions.SkinName"/>) or the shader name of the surface, which is looked up as an image
/// (.tga, .jpg, .png). <c>.shader</c> scripts are not interpreted.
/// </para>
/// </summary>
internal static class Md3Reader
{
    private const int HeaderSize = 108;
    private const int SurfaceHeaderSize = 108;
    private const int FrameSize = 56;
    private const int TagSize = 112;

    /// <summary>The file winds its triangles clockwise, like the other Quake formats (the real-data tests check that the result faces outwards).</summary>
    private const bool ReverseWinding = true;

    private enum PartKind { Other, Lower, Upper, Head }

    private sealed class Surface
    {
        public string Name = "";
        public string Shader = "";
        public UnifiedIndexedMesh Mesh = null!;
        public Node Node = null!;
    }

    private sealed class Part
    {
        public string Name = "";
        public PartKind Kind;
        public int FrameCount;
        public readonly List<Surface> Surfaces = new List<Surface>();
        public string[] TagNames = Array.Empty<string>();
        /// <summary>[frame][tag]</summary>
        public Matrix4x4[][] Tags = Array.Empty<Matrix4x4[]>();
        public Node Node = null!;
        public readonly Dictionary<string, Node> TagNodes = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Clip
    {
        public string Name = "";
        public int First, Count;
        public float Fps;
        public bool Looping;
        public bool Torso, Legs;
    }

    public static bool IsMd3(byte[] raw)
        => raw.Length >= HeaderSize && raw[0] == 'I' && raw[1] == 'D' && raw[2] == 'P' && raw[3] == '3' && BitConverter.ToInt32(raw, 4) == 15;

    /// <summary>Reads a model. Returns false when the data is not a well formed Quake III model.</summary>
    public static bool TryRead(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, out GameModel model)
    {
        model = null!;
        try
        {
            if (!IsMd3(d)) return false;
            model = Build(entry, d, options);
            return true;
        }
        catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException || e is OverflowException || e is InvalidDataException)
        {
            return false;
        }
    }

    private static int I32(byte[] d, int o) => BitConverter.ToInt32(d, o);
    private static float F32(byte[] d, int o) => BitConverter.ToSingle(d, o);

    private static string Str(byte[] d, int o, int max)
    {
        var end = o;
        while (end < o + max && end < d.Length && d[end] != 0) ++end;
        return Encoding.ASCII.GetString(d, o, end - o);
    }

    private static byte[]? ReadAll(IFileSystemEntry? entry)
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

    private static IFileSystemEntry? Neighbour(IFileSystemEntry entry, string fileName)
    {
        try
        {
            var found = entry.GetNeigbourEntry(fileName);
            if (found.Exists) return found;
            return entry.GetNeigbourEntry(fileName.ToLowerInvariant());
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static Vector3 DecodeNormal(int packed)
    {
        float lat = ((packed >> 8) & 255) * (2f * MathF.PI / 255f);
        float lng = (packed & 255) * (2f * MathF.PI / 255f);
        return new Vector3(MathF.Cos(lat) * MathF.Sin(lng), MathF.Sin(lat) * MathF.Sin(lng), MathF.Cos(lng));
    }

    /// <summary>The tag matrix in the space of its parent: the rows are the axes, then the origin (row vector convention).</summary>
    private static Matrix4x4 TagMatrix(byte[] d, int o)
    {
        var origin = new Vector3(F32(d, o + 64), F32(d, o + 68), F32(d, o + 72));
        Vector3 Axis(int i) => new Vector3(F32(d, o + 76 + i * 12), F32(d, o + 80 + i * 12), F32(d, o + 84 + i * 12));
        var a0 = Axis(0);
        var a1 = Axis(1);
        var a2 = Axis(2);
        return new Matrix4x4(
            a0.X, a0.Y, a0.Z, 0,
            a1.X, a1.Y, a1.Z, 0,
            a2.X, a2.Y, a2.Z, 0,
            origin.X, origin.Y, origin.Z, 1);
    }

    private static ITransform ToTransform(Matrix4x4 m)
    {
        var rotation = Quaternion.CreateFromRotationMatrix(m);
        return new TRSTransform(m.Translation, Quaternion.Normalize(rotation), Vector3.One);
    }

    private static PartKind KindOf(string stem)
    {
        switch (stem.ToLowerInvariant())
        {
            case "lower": return PartKind.Lower;
            case "upper": return PartKind.Upper;
            case "head": return PartKind.Head;
            default: return PartKind.Other;
        }
    }

    /// <summary>Parses one file into meshes (without nodes and materials).</summary>
    private static Part ReadPart(string name, byte[] d)
    {
        int numFrames = I32(d, 76), numTags = I32(d, 80), numSurfaces = I32(d, 84);
        int ofsFrames = I32(d, 92), ofsTags = I32(d, 96), ofsSurfaces = I32(d, 100);
        if (numFrames <= 0 || numFrames > 4096 || numTags < 0 || numTags > 256 || numSurfaces < 0 || numSurfaces > 256) throw new InvalidDataException("counts");
        if (ofsFrames < HeaderSize || (long)ofsFrames + (long)numFrames * FrameSize > d.Length) throw new InvalidDataException("frames");
        if (ofsTags < HeaderSize || (long)ofsTags + (long)numFrames * numTags * TagSize > d.Length) throw new InvalidDataException("tags");

        var part = new Part { Name = name, Kind = KindOf(name), FrameCount = numFrames };

        part.TagNames = new string[numTags];
        for (int t = 0; t < numTags; ++t) part.TagNames[t] = Str(d, ofsTags + t * TagSize, 64);
        part.Tags = new Matrix4x4[numFrames][];
        for (int f = 0; f < numFrames; ++f)
        {
            part.Tags[f] = new Matrix4x4[numTags];
            for (int t = 0; t < numTags; ++t) part.Tags[f][t] = TagMatrix(d, ofsTags + (f * numTags + t) * TagSize);
        }

        var frameNames = new string[numFrames];
        for (int f = 0; f < numFrames; ++f)
        {
            frameNames[f] = Str(d, ofsFrames + f * FrameSize + 40, 16);
            if (frameNames[f].Length == 0) frameNames[f] = "frame" + f;
        }

        var surfaceOffset = ofsSurfaces;
        for (int s = 0; s < numSurfaces; ++s)
        {
            if (surfaceOffset < HeaderSize || (long)surfaceOffset + SurfaceHeaderSize > d.Length) throw new InvalidDataException("surface");
            var so = surfaceOffset;
            var surfaceName = Str(d, so + 4, 64);
            int frames = I32(d, so + 72), numShaders = I32(d, so + 76), numVerts = I32(d, so + 80), numTris = I32(d, so + 84);
            int ofsTris = I32(d, so + 88), ofsShaders = I32(d, so + 92), ofsSt = I32(d, so + 96), ofsXyz = I32(d, so + 100), ofsEnd = I32(d, so + 104);
            if (frames != numFrames || numVerts <= 0 || numVerts > 65535 || numTris <= 0 || numTris > 65536 || numShaders < 0 || numShaders > 256 || ofsEnd <= 0)
                throw new InvalidDataException("surface sizes");
            if ((long)so + ofsTris + (long)numTris * 12 > d.Length || (long)so + ofsSt + (long)numVerts * 8 > d.Length
                || (long)so + ofsXyz + (long)numFrames * numVerts * 8 > d.Length || (long)so + ofsShaders + (long)numShaders * 68 > d.Length)
                throw new InvalidDataException("surface data");

            var uvs = new ListMeshVertexAttribute<Vector2>();
            for (int v = 0; v < numVerts; ++v)
                uvs.Add(new Vector2(F32(d, so + ofsSt + v * 8), F32(d, so + ofsSt + v * 8 + 4)));

            var indices = new List<int>(numTris * 3);
            for (int t = 0; t < numTris; ++t)
            {
                int a = I32(d, so + ofsTris + t * 12), b = I32(d, so + ofsTris + t * 12 + 4), c = I32(d, so + ofsTris + t * 12 + 8);
                if ((uint)a >= numVerts || (uint)b >= numVerts || (uint)c >= numVerts) throw new InvalidDataException("vertex index");
                indices.Add(a);
                indices.Add(ReverseWinding ? c : b);
                indices.Add(ReverseWinding ? b : c);
            }

            var vertexFrames = new List<VertexFrame>(numFrames);
            for (int f = 0; f < numFrames; ++f)
            {
                var positions = new Vector3[numVerts];
                var normals = new Vector3[numVerts];
                var o = so + ofsXyz + f * numVerts * 8;
                for (int v = 0; v < numVerts; ++v)
                {
                    positions[v] = new Vector3(BitConverter.ToInt16(d, o + v * 8), BitConverter.ToInt16(d, o + v * 8 + 2), BitConverter.ToInt16(d, o + v * 8 + 4)) / 64f;
                    normals[v] = DecodeNormal(BitConverter.ToUInt16(d, o + v * 8 + 6));
                }
                vertexFrames.Add(new VertexFrame(frameNames[f], 0f, positions, normals));
            }

            var source = Enumerable.Range(0, numVerts).ToList();
            part.Surfaces.Add(new Surface
            {
                Name = surfaceName.Length > 0 ? surfaceName : "surface" + s,
                Shader = numShaders > 0 ? Str(d, so + ofsShaders, 64) : "",
                Mesh = VertexAnimation.CreateMesh(surfaceName.Length > 0 ? surfaceName : "surface" + s, source, uvs, indices, vertexFrames),
            });
            surfaceOffset += ofsEnd;
        }
        return part;
    }

    private static Part? ReadSibling(IFileSystemEntry entry, string stem)
    {
        var data = ReadAll(Neighbour(entry, stem + ".md3"));
        return data != null && IsMd3(data) ? ReadPart(stem, data) : null;
    }

    private static GameModel Build(IFileSystemEntry entry, byte[] d, GameModelReadOptions options)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
        var main = ReadPart(stem, d);
        var parts = new List<Part> { main };

        // A player: the upper body hangs on the legs, the head on the upper body.
        Part? upper = null, head = null;
        if (options.AssembleParts && main.Kind == PartKind.Lower)
        {
            upper = ReadSibling(entry, "upper");
            if (upper != null) parts.Add(upper);
            head = ReadSibling(entry, "head");
            if (head != null) parts.Add(head);
        }

        var content = new FileContainer();
        var transform = new SpaceTransform(SpaceTransform.X_ZY, options.Scale);
        content.FileToGltfTransform = transform;
        var scene = new Scene(stem);
        content.Add(scene);

        var owned = options.SearchPath == null;
        var search = options.SearchPath ?? GameSearchPath.Build(entry, options.GameDirectories, ancestorLevels: 5);
        try
        {
            foreach (var part in parts)
                BuildNodes(entry, part, content, search, options);
        }
        finally
        {
            if (owned) search.Dispose();
        }

        scene.AddChild(main.Node);
        AttachTo(main, "tag_torso", upper, scene);
        AttachTo(upper, "tag_head", head, scene);

        var bounds = new BoundingBox3(main.Surfaces.SelectMany(s => s.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position)).ToArray());
        var result = new GameModel(content, "Quake3", transform) { BoundsMin = bounds.Min, BoundsMax = bounds.Max };

        var attachments = new List<GameModelAttachment>();
        foreach (var part in parts)
            for (int t = 0; t < part.TagNames.Length; ++t)
                attachments.Add(new GameModelAttachment(part.TagNames[t], null, part.Tags[0][t].Translation));
        result.Attachments = attachments;

        result.Sequences = BuildClips(entry, parts, main, options, content);
        return result;
    }

    private static void AttachTo(Part? parent, string tag, Part? child, Scene scene)
    {
        if (parent == null || child == null) return;
        if (parent.TagNodes.TryGetValue(tag, out var node)) node.AddChild(child.Node);
        else parent.Node.AddChild(child.Node);
    }

    /// <summary>The nodes of a part: one per surface (with its mesh and material) and one per tag.</summary>
    private static void BuildNodes(IFileSystemEntry entry, Part part, FileContainer content, SearchPathFileSystem search, GameModelReadOptions options)
    {
        part.Node = new Node(part.Name);

        var skinImages = ReadSkinFile(entry, part, options.SkinName);
        foreach (var surface in part.Surfaces)
        {
            var image = skinImages.TryGetValue(surface.Name, out var fromSkin) ? fromSkin : surface.Shader;
            var material = CreateMaterial(surface.Name, image, search);
            content.Add(surface.Mesh);
            content.Add(material);
            surface.Node = new Node(surface.Name) { Mesh = new MeshReference(surface.Mesh, new[] { material }) };
            part.Node.AddChild(surface.Node);
        }

        for (int t = 0; t < part.TagNames.Length; ++t)
        {
            var node = new Node(part.TagNames[t]) { Transform = ToTransform(part.Tags[0][t]) };
            part.TagNodes[part.TagNames[t]] = node;
            part.Node.AddChild(node);
        }
    }

    /// <summary>The "surface,image" lines of part_skin.skin, by lower case surface name.</summary>
    private static Dictionary<string, string> ReadSkinFile(IFileSystemEntry entry, Part part, string skinName)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var data = ReadAll(Neighbour(entry, $"{part.Name}_{skinName}.skin"));
        if (data == null) return result;
        foreach (var line in Encoding.ASCII.GetString(data).Split('\n'))
        {
            var comma = line.IndexOf(',');
            if (comma <= 0) continue;
            var surface = line.Substring(0, comma).Trim();
            var image = line.Substring(comma + 1).Trim();
            if (surface.Length > 0 && image.Length > 0 && !surface.StartsWith("tag_", StringComparison.OrdinalIgnoreCase))
                result[surface] = image;
        }
        return result;
    }

    private static Material CreateMaterial(string name, string image, SearchPathFileSystem search)
    {
        var material = new Material(name, Vector4.One);
        material.SetScalar(MaterialParam.MetallicFactor, 0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1f);
        if (string.IsNullOrEmpty(image)) return material;

        var normalized = image.Replace('\\', '/').TrimStart('/');
        var dot = normalized.LastIndexOf('.');
        var withoutExtension = dot > normalized.LastIndexOf('/') && dot >= 0 ? normalized.Substring(0, dot) : normalized;
        foreach (var candidate in new[] { normalized, withoutExtension + ".tga", withoutExtension + ".jpg", withoutExtension + ".png" })
        {
            var found = search.Find(candidate) ?? search.Find(candidate.ToLowerInvariant());
            if (found == null) continue;
            try
            {
                if (!new StbImageFormat().TryRead(found, out var decoded) || decoded.Count == 0) continue;
                var mip = decoded[0];
                var pixels = mip.GetPixels().ToArray();
                var textureName = System.IO.Path.GetFileNameWithoutExtension(candidate);
                material.SetTexture(MaterialParam.BaseColor, GameTextures.Create(textureName, mip.Width, mip.Height, pixels, TextureFilter.Linear));
                if (pixels.Any(p => p.A < 255)) material.AlphaMode = AlphaMode.Mask;
                return material;
            }
            catch (Exception e) when (e is InvalidDataException || e is IOException || e is InvalidOperationException)
            {
                // Not a readable image: try the next extension.
            }
        }
        return material;
    }

    private static List<Clip> ReadAnimationConfig(byte[] data)
    {
        var clips = new List<Clip>();
        foreach (var rawLine in Encoding.ASCII.GetString(data).Split('\n'))
        {
            var comment = rawLine.IndexOf("//", StringComparison.Ordinal);
            var line = (comment >= 0 ? rawLine.Substring(0, comment) : rawLine).Trim();
            var numbers = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (numbers.Length < 4 || !int.TryParse(numbers[0], out var first)) continue; // "sex m", "headoffset ...", "footsteps ..."
            if (!int.TryParse(numbers[1], out var count) || !int.TryParse(numbers[2], out var looping)
                || !float.TryParse(numbers[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var fps)) continue;

            var label = "";
            if (comment >= 0)
            {
                var words = rawLine.Substring(comment + 2).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 0) label = words[0];
            }
            if (label.Length == 0) label = "ANIM_" + clips.Count;
            var upperLabel = label.ToUpperInvariant();
            clips.Add(new Clip
            {
                Name = label,
                First = first,
                Count = count,
                Fps = fps > 0 ? fps : 15f,
                Looping = looping > 0,
                Torso = upperLabel.StartsWith("TORSO_", StringComparison.Ordinal),
                Legs = upperLabel.StartsWith("LEGS_", StringComparison.Ordinal),
            });
        }

        // The leg frames of the file are numbered as if they came after the torso frames: Quake III subtracts the distance between the two groups.
        var gesture = clips.FirstOrDefault(c => c.Name.Equals("TORSO_GESTURE", StringComparison.OrdinalIgnoreCase));
        var walkCrouch = clips.FirstOrDefault(c => c.Name.Equals("LEGS_WALKCR", StringComparison.OrdinalIgnoreCase));
        if (gesture != null && walkCrouch != null)
        {
            var skip = walkCrouch.First - gesture.First;
            foreach (var clip in clips.Where(c => c.Legs)) clip.First -= skip;
        }
        return clips;
    }

    private static List<GameModelSequence> BuildClips(IFileSystemEntry entry, List<Part> parts, Part main, GameModelReadOptions options, FileContainer content)
    {
        var sequences = new List<GameModelSequence>();
        List<Clip> clips;
        var config = main.Kind != PartKind.Other ? ReadAll(Neighbour(entry, "animation.cfg")) : null;
        if (config != null)
            clips = ReadAnimationConfig(config);
        else if (main.FrameCount > 1)
            clips = new List<Clip> { new Clip { Name = "frames", First = 0, Count = main.FrameCount, Fps = options.QuakeFrameRate, Looping = true } };
        else
            return sequences;

        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in clips)
        {
            var animation = new Animation(clip.Name);
            foreach (var part in parts)
            {
                bool drives = clip.Torso ? part.Kind == PartKind.Upper : clip.Legs ? part.Kind == PartKind.Lower : true;
                if (drives) AddTracks(animation, part, clip);
            }
            if (animation.Tracks.Count == 0) continue;

            var name = clip.Name;
            for (int n = 2; !usedNames.Add(name); ++n) name = clip.Name + "_" + n;
            animation.Name = name;
            var sequence = new GameModelSequence(name, clip.Fps, clip.Count, clip.Looping, 0, Vector3.Zero, Array.Empty<GameModelEvent>());
            sequences.Add(sequence);
            if (options.IncludeAnimations)
            {
                content.Add(animation);
                sequence.AnimationName = name;
            }
        }
        return sequences;
    }

    /// <summary>Adds the tracks that play the frames of the clip on a part: weights of the surfaces, transform of the tags.</summary>
    private static void AddTracks(Animation animation, Part part, Clip clip)
    {
        if (part.FrameCount < 2) return;
        var first = Math.Max(0, clip.First);
        var last = Math.Min(part.FrameCount, clip.First + clip.Count);
        if (last <= first) return;
        var targets = part.FrameCount - 1;

        foreach (var surface in part.Surfaces)
        {
            var curve = new MorphWeightCurve();
            for (int f = first; f < last; ++f)
            {
                var weights = new float[targets];
                if (f > 0) weights[f - 1] = 1f;
                curve.Add((f - first) / clip.Fps, weights);
            }
            animation.Tracks.Add(new AnimationTrack(surface.Node, surface.Node.Name) { MorphWeights = curve });
        }

        for (int t = 0; t < part.TagNames.Length; ++t)
        {
            var node = part.TagNodes[part.TagNames[t]];
            var translation = AnimationCurve.CreateVector3();
            var rotation = AnimationCurve.CreateQuaternion();
            var previous = Quaternion.Identity;
            for (int f = first; f < last; ++f)
            {
                var m = part.Tags[f][t];
                var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
                if (f > first && Quaternion.Dot(previous, q) < 0) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
                previous = q;
                var time = (f - first) / clip.Fps;
                translation.Add(time, m.Translation);
                rotation.Add(time, q);
            }
            animation.Tracks.Add(new AnimationTrack(node, node.Name) { Translation = translation, Rotation = rotation });
        }
    }
}
