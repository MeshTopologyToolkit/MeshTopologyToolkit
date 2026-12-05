using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reads Quake II models (MD2, "IDP2", version 8). Like Quake MDL the model stores the position of every vertex in every frame, so the first
/// frame becomes the mesh and every other frame a morph target; frames that share a name without its trailing digits ("stand01", "stand02", ...)
/// form a clip (see <see cref="VertexAnimation"/>). The OpenGL command list of the file is ignored: the triangles hold the same geometry.
/// <para>
/// The skin is a PCX file named in the model. It is looked up as written through the search path (the archive that holds the model and the game
/// folders around it), then by its file name next to the model. The models of the players do not name their skin: use <see cref="GameModelReadOptions.SkinFile"/>.
/// </para>
/// </summary>
internal static class Md2Reader
{
    private const int HeaderSize = 68;
    private const int SkinNameSize = 64;
    private const int FrameHeaderSize = 40;

    public static bool IsMd2(byte[] raw)
        => raw.Length >= HeaderSize && raw[0] == 'I' && raw[1] == 'D' && raw[2] == 'P' && raw[3] == '2' && BitConverter.ToInt32(raw, 4) == 8;

    /// <summary>Reads a model. Returns false when the data is not a well formed Quake II model.</summary>
    public static bool TryRead(IFileSystemEntry entry, byte[] d, GameModelReadOptions options, out GameModel model)
    {
        model = null!;
        try
        {
            if (!IsMd2(d)) return false;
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

    private static string Str(byte[] d, int o, int max)
    {
        var end = o;
        while (end < o + max && end < d.Length && d[end] != 0) ++end;
        return Encoding.ASCII.GetString(d, o, end - o);
    }

    private static GameModel Build(IFileSystemEntry entry, byte[] d, GameModelReadOptions options)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(entry.Name);
        int skinWidth = I32(d, 8), skinHeight = I32(d, 12), frameSize = I32(d, 16);
        int numSkins = I32(d, 20), numXyz = I32(d, 24), numSt = I32(d, 28), numTris = I32(d, 32), numFrames = I32(d, 40);
        int ofsSkins = I32(d, 44), ofsSt = I32(d, 48), ofsTris = I32(d, 52), ofsFrames = I32(d, 56);

        if (skinWidth <= 0 || skinHeight <= 0 || skinWidth > 4096 || skinHeight > 4096) throw new InvalidDataException("skin size");
        if (numXyz <= 0 || numXyz > 65535 || numSt <= 0 || numSt > 65535 || numTris <= 0 || numTris > 65536 || numFrames <= 0 || numFrames > 8192) throw new InvalidDataException("counts");
        if (numSkins < 0 || numSkins > 1024 || frameSize < FrameHeaderSize + numXyz * 4) throw new InvalidDataException("sizes");
        if (ofsSkins < HeaderSize || (long)ofsSkins + (long)numSkins * SkinNameSize > d.Length) throw new InvalidDataException("skins");
        if (ofsSt < HeaderSize || (long)ofsSt + (long)numSt * 4 > d.Length) throw new InvalidDataException("texture coordinates");
        if (ofsTris < HeaderSize || (long)ofsTris + (long)numTris * 12 > d.Length) throw new InvalidDataException("triangles");
        if (ofsFrames < HeaderSize || (long)ofsFrames + (long)numFrames * frameSize > d.Length) throw new InvalidDataException("frames");

        // Vertices: a position that is used with two texture coordinates is split.
        var newIndex = new Dictionary<int, int>();
        var source = new List<int>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var indices = new List<int>(numTris * 3);
        var corner = new int[3];
        for (int t = 0; t < numTris; ++t)
        {
            var o = ofsTris + t * 12;
            for (int c = 0; c < 3; ++c)
            {
                int xyz = (ushort)I16(d, o + c * 2), st = (ushort)I16(d, o + 6 + c * 2);
                if (xyz >= numXyz || st >= numSt) throw new InvalidDataException("vertex index");
                var key = xyz * 65536 + st;
                if (!newIndex.TryGetValue(key, out var id))
                {
                    id = source.Count;
                    newIndex[key] = id;
                    source.Add(xyz);
                    uvs.Add(new Vector2(I16(d, ofsSt + st * 4) / (float)skinWidth, I16(d, ofsSt + st * 4 + 2) / (float)skinHeight));
                }
                corner[c] = id;
            }
            // The file winds triangles clockwise.
            indices.Add(corner[0]);
            indices.Add(corner[2]);
            indices.Add(corner[1]);
        }

        // Frames: every one has its own scale and translation.
        var frameDuration = 1f / Math.Max(options.QuakeFrameRate, 0.001f);
        var frames = new List<VertexFrame>(numFrames);
        for (int f = 0; f < numFrames; ++f)
        {
            var o = ofsFrames + f * frameSize;
            var scale = new Vector3(F32(d, o), F32(d, o + 4), F32(d, o + 8));
            var translate = new Vector3(F32(d, o + 12), F32(d, o + 16), F32(d, o + 20));
            var positions = new Vector3[numXyz];
            var v = o + FrameHeaderSize;
            for (int i = 0; i < numXyz; ++i)
                positions[i] = new Vector3(d[v + i * 4], d[v + i * 4 + 1], d[v + i * 4 + 2]) * scale + translate;
            frames.Add(new VertexFrame(Str(d, o + 24, 16), frameDuration, positions));
        }

        var skinNames = new List<string>(numSkins);
        for (int i = 0; i < numSkins; ++i) skinNames.Add(Str(d, ofsSkins + i * SkinNameSize, SkinNameSize));

        var material = CreateMaterial(entry, options, stem, skinNames);
        var result = VertexAnimation.Build(stem, "Quake2", options, source, uvs, indices, frames, material);
        result.SkinFamilies = Math.Max(1, numSkins);
        return result;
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

    private static Material CreateMaterial(IFileSystemEntry entry, GameModelReadOptions options, string stem, List<string> skinNames)
    {
        var material = new Material(stem, Vector4.One);
        material.SetScalar(MaterialParam.MetallicFactor, 0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1f);

        string? skinPath = options.SkinFile;
        if (string.IsNullOrEmpty(skinPath) && skinNames.Count > 0)
            skinPath = skinNames[options.Skin >= 0 && options.Skin < skinNames.Count ? options.Skin : 0];
        if (string.IsNullOrEmpty(skinPath))
            return material;

        var owned = options.SearchPath == null;
        var search = options.SearchPath ?? GameSearchPath.Build(entry, options.GameDirectories);
        try
        {
            var normalized = skinPath!.Replace('\\', '/');
            var fileName = normalized.Substring(normalized.LastIndexOf('/') + 1);
            var data = ReadAll(search.Find(normalized)) ?? ReadAll(search.Find(normalized.ToLowerInvariant()));
            data ??= ReadAll(TryNeighbour(entry, fileName)) ?? ReadAll(TryNeighbour(entry, fileName.ToLowerInvariant()));
            if (data == null) return material;

            var colormap = ReadAll(search.Find("pics/colormap.pcx"));
            byte[]? fallback = colormap != null && PcxPalette.TryRead(colormap, out var palette) ? palette : null;
            if (!PcxImage.TryDecode(data, fallback, out var width, out var height, out var pixels)) return material;

            var name = System.IO.Path.GetFileNameWithoutExtension(fileName);
            material.Name = name;
            material.SetTexture(MaterialParam.BaseColor, GameTextures.Create(name, width, height, pixels, TextureFilter.Nearest));
        }
        finally
        {
            if (owned) search.Dispose();
        }
        return material;
    }

    private static IFileSystemEntry? TryNeighbour(IFileSystemEntry entry, string fileName)
    {
        try { return entry.GetNeigbourEntry(fileName); }
        catch (IOException) { return null; }
    }
}
