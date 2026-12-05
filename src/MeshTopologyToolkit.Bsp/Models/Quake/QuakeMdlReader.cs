using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reads Quake models (MDL version 6, "IDPO"). The model animates by storing the position of every vertex in every frame, so the
/// first frame becomes the mesh and every other frame a morph target (deltas relative to the first frame). Consecutive frames that
/// share a name without its trailing digits ("stand1", "stand2", ...) form one clip: an animation that drives the weights of the targets.
/// <para>
/// Normals are computed from the geometry of each frame (area weighted, shared by the two copies of a seam vertex) instead of decoding the
/// 162 entry normal table of the format: the table only holds quantised lighting normals.
/// </para>
/// </summary>
internal static class QuakeMdlReader
{
    private const int HeaderSize = 84;
    private const int FrameNameSize = 16;

    public static bool IsQuake(byte[] raw)
        => raw.Length >= HeaderSize && raw[0] == 'I' && raw[1] == 'D' && raw[2] == 'P' && raw[3] == 'O' && BitConverter.ToInt32(raw, 4) == 6;

    /// <summary>Reads a model. Returns false when the data is not a well formed Quake model.</summary>
    public static bool TryRead(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, out GameModel model)
    {
        model = null!;
        try
        {
            if (!IsQuake(d)) return false;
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
    private static Vector3 V3(byte[] d, int o) => new Vector3(F32(d, o), F32(d, o + 4), F32(d, o + 8));

    private static string Str(byte[] d, int o, int max)
    {
        var end = o;
        while (end < o + max && end < d.Length && d[end] != 0) ++end;
        return Encoding.ASCII.GetString(d, o, end - o);
    }

    private sealed class Frame
    {
        public string Name = "";
        /// <summary>Seconds this frame lasts.</summary>
        public float Duration;
        /// <summary>x, y, z and the light normal index of every vertex.</summary>
        public int Offset;
    }

    private static GameModel Build(IFileSystemEntry entry, byte[] d, GameModelReadOptions options)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
        var scale = V3(d, 8);
        var translate = V3(d, 20);
        var numSkins = I32(d, 48);
        int skinWidth = I32(d, 52), skinHeight = I32(d, 56);
        int numVerts = I32(d, 60), numTris = I32(d, 64), numFrames = I32(d, 68);
        if (numSkins < 0 || numSkins > 1024 || skinWidth <= 0 || skinHeight <= 0 || skinWidth > 4096 || skinHeight > 4096) throw new InvalidDataException("skin size");
        if (numVerts <= 0 || numVerts > 65536 || numTris <= 0 || numTris > 65536 || numFrames <= 0 || numFrames > 8192) throw new InvalidDataException("counts");

        var pos = HeaderSize;
        var skinBytes = skinWidth * skinHeight;

        // Skins: a single image, or a group of images of which the first is used.
        var skins = new List<int>(numSkins);
        for (int i = 0; i < numSkins; ++i)
        {
            var group = I32(d, pos);
            pos += 4;
            if (group != 0)
            {
                var count = I32(d, pos);
                if (count <= 0 || count > 1024) throw new InvalidDataException("skin group");
                pos += 4 + count * 4;
                skins.Add(pos);
                pos += count * skinBytes;
            }
            else
            {
                skins.Add(pos);
                pos += skinBytes;
            }
        }

        // Texture coordinates and triangles.
        var texCoords = pos;
        pos += numVerts * 12;
        var triangles = pos;
        pos += numTris * 16;

        // Frames: simple ones, or groups whose members are expanded.
        var frameSize = FrameNameSize + 8 + numVerts * 4;
        var frames = new List<Frame>(numFrames);
        var frameDuration = 1f / Math.Max(options.QuakeFrameRate, 0.001f);
        for (int i = 0; i < numFrames; ++i)
        {
            var type = I32(d, pos);
            pos += 4;
            if (type == 0)
            {
                frames.Add(new Frame { Name = Str(d, pos + 8, FrameNameSize), Duration = frameDuration, Offset = pos + 8 + FrameNameSize });
                pos += frameSize;
            }
            else
            {
                var count = I32(d, pos);
                if (count <= 0 || count > 1024) throw new InvalidDataException("frame group");
                var times = pos + 12;
                pos = times + count * 4;
                var previous = 0f;
                for (int k = 0; k < count; ++k)
                {
                    var end = F32(d, times + k * 4);
                    var duration = end - previous;
                    previous = end;
                    frames.Add(new Frame { Name = Str(d, pos + 8, FrameNameSize), Duration = duration > 0 ? duration : frameDuration, Offset = pos + 8 + FrameNameSize });
                    pos += frameSize;
                }
            }
        }
        if (pos > d.Length) throw new InvalidDataException("truncated");

        // Vertices: a vertex on the seam of the skin is used twice (front and back half), so it is split.
        var newIndex = new Dictionary<int, int>();
        var source = new List<int>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var indices = new List<int>(numTris * 3);
        var corner = new int[3];
        for (int t = 0; t < numTris; ++t)
        {
            var to = triangles + t * 16;
            var frontFacing = I32(d, to) != 0;
            for (int c = 0; c < 3; ++c)
            {
                var v = I32(d, to + 4 + c * 4);
                if (v < 0 || v >= numVerts) throw new InvalidDataException("vertex index");
                var tc = texCoords + v * 12;
                var shifted = I32(d, tc) != 0 && !frontFacing;
                var key = v * 2 + (shifted ? 1 : 0);
                if (!newIndex.TryGetValue(key, out var id))
                {
                    id = source.Count;
                    newIndex[key] = id;
                    source.Add(v);
                    var s = I32(d, tc + 4) + (shifted ? skinWidth / 2 : 0);
                    var tt = I32(d, tc + 8);
                    uvs.Add(new Vector2((s + 0.5f) / skinWidth, (tt + 0.5f) / skinHeight));
                }
                corner[c] = id;
            }
            // The file winds triangles clockwise.
            indices.Add(corner[0]);
            indices.Add(corner[2]);
            indices.Add(corner[1]);
        }

        // The position of every vertex in every frame.
        var vertexFrames = new List<VertexFrame>(frames.Count);
        foreach (var frame in frames)
        {
            var o = frame.Offset;
            var positions = new Vector3[numVerts];
            for (int v = 0; v < numVerts; ++v)
                positions[v] = new Vector3(d[o + v * 4], d[o + v * 4 + 1], d[o + v * 4 + 2]) * scale + translate;
            vertexFrames.Add(new VertexFrame(frame.Name, frame.Duration, positions));
        }

        var material = CreateMaterial(entry, d, options, stem, skins, skinWidth, skinHeight);
        var result = VertexAnimation.Build(stem, "Quake", options, source, uvs, indices, vertexFrames, material);
        result.SkinFamilies = Math.Max(1, numSkins);
        result.EyePosition = V3(d, 36);
        return result;
    }

    private static Material CreateMaterial(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, string stem, List<int> skins, int width, int height)
    {
        var material = new Material(stem, Vector4.One);
        material.SetScalar(MaterialParam.MetallicFactor, 0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1f);
        if (skins.Count == 0)
            return material;

        var skin = options.Skin >= 0 && options.Skin < skins.Count ? options.Skin : 0;
        var offset = skins[skin];

        var owned = options.SearchPath == null;
        var search = options.SearchPath ?? GameSearchPath.Build(entry, options.GameDirectories);
        byte[]? palette;
        try
        {
            palette = QuakeTextureSource.ReadPalette(search);
        }
        finally
        {
            if (owned) search.Dispose();
        }

        var pixels = new Color32[width * height];
        Color32[]? fullbright = null;
        for (int i = 0; i < pixels.Length; ++i)
        {
            var index = d[offset + i];
            var color = palette != null
                ? new Color32(palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], 255)
                : new Color32(index, index, index, 255);
            pixels[i] = color;

            if (options.ExtractFullbright && palette != null && index >= MiptexDecoder.FullbrightFirst && index < 255)
            {
                fullbright ??= Enumerable.Repeat(new Color32(0, 0, 0, 255), pixels.Length).ToArray();
                fullbright[i] = color;
            }
        }

        material.SetTexture(MaterialParam.BaseColor, GameTextures.Create(stem, width, height, pixels, TextureFilter.Nearest));
        if (fullbright != null)
        {
            material.SetTexture(MaterialParam.Emissive, GameTextures.Create(stem + "_fb", width, height, fullbright, TextureFilter.Nearest));
            material.SetVector4(MaterialParam.Emissive, Vector4.One); // The glTF emissive factor: without it the texture adds nothing.
        }
        return material;
    }
}
