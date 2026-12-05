using MeshTopologyToolkit.Archives;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>The triangles of a studio model that use one material.</summary>
internal sealed class StudioMeshPart
{
    /// <summary>Material name relative to the "materials" folder.</summary>
    public string Material = "";
    public readonly List<Vector3> Positions = new List<Vector3>();
    public readonly List<Vector3> Normals = new List<Vector3>();
    public readonly List<Vector2> Uvs = new List<Vector2>();
    /// <summary>Up to four bone indices and weights per vertex (Source stores three).</summary>
    public readonly List<Vector4> Joints = new List<Vector4>();
    public readonly List<Vector4> Weights = new List<Vector4>();
    public readonly List<int> Indices = new List<int>();
}

/// <summary>The level of detail 0 geometry of a Source studio model (.mdl with its .vvd and .vtx files), grouped by material.</summary>
internal sealed class StudioModelData
{
    public readonly List<StudioMeshPart> Parts = new List<StudioMeshPart>();

    /// <summary>The bytes of the .mdl, for the readers that need more than the geometry (bones, animations).</summary>
    public byte[] Mdl = Array.Empty<byte>();
}

/// <summary>Reads Source studio models (MDL versions 44 to 49, VVD version 4, VTX version 7) as static, unskinned geometry.</summary>
internal static class StudioModelReader
{
    private const int VertexSize = 48;
    private const int StripIsTriList = 0x01;

    /// <summary>Loads a model such as "models/props/crate.mdl". Returns null when a file is missing or malformed.</summary>
    public static StudioModelData? TryLoad(SearchPathFileSystem search, SourceMaterials materials, string modelPath, int skin, int body = 0)
    {
        var path = modelPath.Replace('\\', '/').TrimStart('/');
        if (!path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)) return null;
        var stem = path.Substring(0, path.Length - 4);

        var mdl = ReadFile(search, path);
        if (mdl == null) return null;
        return Load(materials, mdl, suffix => ReadFile(search, stem + suffix), skin, body);
    }

    /// <summary>
    /// Loads the geometry of a model whose .mdl is already read. <paramref name="companion"/> returns the file next to it with the given
    /// suffix (".vvd", ".dx90.vtx", ...) or null.
    /// </summary>
    public static StudioModelData? Load(SourceMaterials materials, byte[] mdl, Func<string, byte[]?> companion, int skin, int body)
    {
        try
        {
            var vvd = companion(".vvd");
            var vtx = companion(".dx90.vtx") ?? companion(".dx80.vtx") ?? companion(".sw.vtx");
            if (vvd == null || vtx == null) return null;
            return Build(materials, mdl, vvd, vtx, skin, body);
        }
        catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException || e is InvalidDataException || e is OverflowException)
        {
            return null;
        }
    }

    private static byte[]? ReadFile(SearchPathFileSystem search, string path)
    {
        var entry = search.Find(path);
        if (entry == null) return null;
        using var stream = entry.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static StudioModelData? Build(SourceMaterials materials, byte[] mdl, byte[] vvd, byte[] vtx, int skin, int body)
    {
        if (mdl.Length < 240 || mdl[0] != 'I' || mdl[1] != 'D' || mdl[2] != 'S' || mdl[3] != 'T') return null;
        var version = BitConverter.ToInt32(mdl, 4);
        if (version < 44 || version > 49) return null;
        if (vvd.Length < 64 || vvd[0] != 'I' || vvd[1] != 'D' || vvd[2] != 'S' || vvd[3] != 'V') return null;
        var mdlChecksum = BitConverter.ToInt32(mdl, 8);
        if (BitConverter.ToInt32(vvd, 8) != mdlChecksum) return null;

        var vertices = ReadLod0Vertices(vvd);
        if (vertices == null) return null;

        // Material names: texture names searched in every cdmaterials directory.
        var numTextures = BitConverter.ToInt32(mdl, 204);
        var textureIndex = BitConverter.ToInt32(mdl, 208);
        var numCd = BitConverter.ToInt32(mdl, 212);
        var cdIndex = BitConverter.ToInt32(mdl, 216);
        var numSkinRef = BitConverter.ToInt32(mdl, 220);
        var numSkinFamilies = BitConverter.ToInt32(mdl, 224);
        var skinIndex = BitConverter.ToInt32(mdl, 228);
        var numBodyParts = BitConverter.ToInt32(mdl, 232);
        var bodyPartIndex = BitConverter.ToInt32(mdl, 236);

        var textureNames = new string[numTextures];
        for (int i = 0; i < numTextures; ++i)
        {
            var o = textureIndex + i * 64;
            textureNames[i] = ReadString(mdl, o + BitConverter.ToInt32(mdl, o)).Replace('\\', '/');
        }
        var cdDirs = new List<string>();
        for (int i = 0; i < numCd; ++i)
        {
            var dir = ReadString(mdl, BitConverter.ToInt32(mdl, cdIndex + i * 4)).Replace('\\', '/');
            if (dir.Length > 0 && !dir.EndsWith("/", StringComparison.Ordinal)) dir += "/";
            cdDirs.Add(dir.TrimStart('/'));
        }
        if (cdDirs.Count == 0) cdDirs.Add("");

        var family = skin >= 0 && skin < numSkinFamilies ? skin : 0;
        string MaterialFor(int skinRef)
        {
            var textureId = skinRef;
            if (numSkinFamilies > 0 && skinRef >= 0 && skinRef < numSkinRef)
                textureId = BitConverter.ToInt16(mdl, skinIndex + (family * numSkinRef + skinRef) * 2);
            if (textureId < 0 || textureId >= textureNames.Length) return "";
            var name = textureNames[textureId];
            foreach (var dir in cdDirs)
                if (materials.Exists(dir + name)) return dir + name;
            return cdDirs[0] + name;
        }

        // VTX header.
        if (vtx.Length < 36 || BitConverter.ToInt32(vtx, 0) != 7) return null;
        if (BitConverter.ToInt32(vtx, 16) != mdlChecksum) return null;
        var vtxBodyParts = BitConverter.ToInt32(vtx, 28);
        var vtxBodyPartOffset = BitConverter.ToInt32(vtx, 32);
        if (vtxBodyParts != numBodyParts) return null;

        var result = new StudioModelData { Mdl = mdl };
        var parts = new Dictionary<string, StudioMeshPart>(StringComparer.OrdinalIgnoreCase);

        for (int bp = 0; bp < numBodyParts; ++bp)
        {
            var mdlBodyPart = bodyPartIndex + bp * 16;
            var numModels = BitConverter.ToInt32(mdl, mdlBodyPart + 4);
            if (numModels <= 0) continue;
            var bodyBase = Math.Max(1, BitConverter.ToInt32(mdl, mdlBodyPart + 8));
            var modelNumber = Math.Max(0, body / bodyBase) % numModels; // the submodel the body value selects
            var mdlModel = mdlBodyPart + BitConverter.ToInt32(mdl, mdlBodyPart + 12) + modelNumber * 148;

            var vtxBodyPart = vtxBodyPartOffset + bp * 8;
            if (BitConverter.ToInt32(vtx, vtxBodyPart) <= modelNumber) continue;
            var vtxModel = vtxBodyPart + BitConverter.ToInt32(vtx, vtxBodyPart + 4) + modelNumber * 8;
            if (BitConverter.ToInt32(vtx, vtxModel) <= 0) continue;
            var vtxLod = vtxModel + BitConverter.ToInt32(vtx, vtxModel + 4); // LOD 0

            var numMeshes = BitConverter.ToInt32(mdl, mdlModel + 72);
            var meshIndex = mdlModel + BitConverter.ToInt32(mdl, mdlModel + 76);
            var modelVertexBase = BitConverter.ToInt32(mdl, mdlModel + 84) / VertexSize;

            var vtxMeshCount = BitConverter.ToInt32(vtx, vtxLod);
            var vtxMeshOffset = vtxLod + BitConverter.ToInt32(vtx, vtxLod + 4);
            if (vtxMeshCount != numMeshes) continue;

            for (int m = 0; m < numMeshes; ++m)
            {
                var mdlMesh = meshIndex + m * 116;
                var materialName = MaterialFor(BitConverter.ToInt32(mdl, mdlMesh));
                var vertexOffset = BitConverter.ToInt32(mdl, mdlMesh + 12);

                var vtxMesh = vtxMeshOffset + m * 9;
                var numStripGroups = BitConverter.ToInt32(vtx, vtxMesh);
                var stripGroupOffset = vtxMesh + BitConverter.ToInt32(vtx, vtxMesh + 4);

                if (!parts.TryGetValue(materialName, out var part))
                {
                    part = new StudioMeshPart { Material = materialName };
                    parts[materialName] = part;
                    result.Parts.Add(part);
                }

                for (int sg = 0; sg < numStripGroups; ++sg)
                {
                    var group = stripGroupOffset + sg * 25;
                    var numVerts = BitConverter.ToInt32(vtx, group);
                    var vertOffset = group + BitConverter.ToInt32(vtx, group + 4);
                    var indexOffset = group + BitConverter.ToInt32(vtx, group + 12);
                    var numStrips = BitConverter.ToInt32(vtx, group + 16);
                    var stripOffset = group + BitConverter.ToInt32(vtx, group + 20);

                    // Local vertices of this group, appended to the part.
                    var baseIndex = part.Positions.Count;
                    for (int v = 0; v < numVerts; ++v)
                    {
                        var origId = BitConverter.ToUInt16(vtx, vertOffset + v * 9 + 4);
                        var source = modelVertexBase + vertexOffset + origId;
                        if (source < 0 || source >= vertices.Length) source = 0;
                        var vertex = vertices[source];
                        part.Positions.Add(vertex.Position);
                        part.Normals.Add(vertex.Normal);
                        part.Uvs.Add(vertex.Uv);
                        part.Joints.Add(vertex.Joints);
                        part.Weights.Add(vertex.Weights);
                    }

                    for (int s = 0; s < numStrips; ++s)
                    {
                        var strip = stripOffset + s * 27;
                        var numIndices = BitConverter.ToInt32(vtx, strip);
                        var firstIndex = BitConverter.ToInt32(vtx, strip + 4);
                        var flags = vtx[strip + 18];
                        if ((flags & StripIsTriList) == 0) continue; // only triangle lists are produced by the compiler for static props
                        for (int i = 0; i + 2 < numIndices; i += 3)
                        {
                            var a = BitConverter.ToUInt16(vtx, indexOffset + (firstIndex + i) * 2);
                            var b = BitConverter.ToUInt16(vtx, indexOffset + (firstIndex + i + 1) * 2);
                            var c = BitConverter.ToUInt16(vtx, indexOffset + (firstIndex + i + 2) * 2);
                            if (a >= numVerts || b >= numVerts || c >= numVerts) continue;
                            // Source triangles are clockwise seen from the front: reverse them.
                            part.Indices.Add(baseIndex + a);
                            part.Indices.Add(baseIndex + c);
                            part.Indices.Add(baseIndex + b);
                        }
                    }
                }
            }
        }

        result.Parts.RemoveAll(p => p.Indices.Count == 0);
        return result.Parts.Count == 0 ? null : result;
    }

    private struct StudioVertex
    {
        public Vector3 Position, Normal;
        public Vector2 Uv;
        public Vector4 Joints, Weights;
    }

    /// <summary>The vertices of LOD 0, with the fixup table applied when the file has one.</summary>
    private static StudioVertex[]? ReadLod0Vertices(byte[] vvd)
    {
        if (BitConverter.ToInt32(vvd, 4) != 4) return null;
        var numFixups = BitConverter.ToInt32(vvd, 48);
        var fixupStart = BitConverter.ToInt32(vvd, 52);
        var vertexStart = BitConverter.ToInt32(vvd, 56);
        var total = (vvd.Length - vertexStart) / VertexSize;
        if (vertexStart < 64 || total <= 0) return null;

        StudioVertex Read(int index)
        {
            var o = vertexStart + index * VertexSize;

            // The bone weights come first: weight[3] floats, bone[3] bytes, the number of bones.
            int numBones = Math.Min((int)vvd[o + 15], 3);
            var weights = new float[4];
            var joints = new float[4];
            float sum = 0;
            for (int i = 0; i < numBones; ++i)
            {
                weights[i] = BitConverter.ToSingle(vvd, o + i * 4);
                joints[i] = vvd[o + 12 + i];
                sum += weights[i];
            }
            if (sum > 1e-6f)
            {
                for (int i = 0; i < 4; ++i) weights[i] /= sum;
            }
            else
            {
                weights[0] = 1f;
                joints[0] = numBones > 0 ? vvd[o + 12] : 0;
            }

            return new StudioVertex
            {
                Position = new Vector3(BitConverter.ToSingle(vvd, o + 16), BitConverter.ToSingle(vvd, o + 20), BitConverter.ToSingle(vvd, o + 24)),
                Normal = new Vector3(BitConverter.ToSingle(vvd, o + 28), BitConverter.ToSingle(vvd, o + 32), BitConverter.ToSingle(vvd, o + 36)),
                Uv = new Vector2(BitConverter.ToSingle(vvd, o + 40), BitConverter.ToSingle(vvd, o + 44)),
                Joints = new Vector4(joints[0], joints[1], joints[2], joints[3]),
                Weights = new Vector4(weights[0], weights[1], weights[2], weights[3]),
            };
        }

        var list = new List<StudioVertex>();
        if (numFixups <= 0)
        {
            var lod0 = Math.Min(BitConverter.ToInt32(vvd, 16), total);
            for (int i = 0; i < lod0; ++i) list.Add(Read(i));
        }
        else
        {
            for (int f = 0; f < numFixups; ++f)
            {
                var o = fixupStart + f * 12;
                var lod = BitConverter.ToInt32(vvd, o);
                var source = BitConverter.ToInt32(vvd, o + 4);
                var count = BitConverter.ToInt32(vvd, o + 8);
                if (lod < 0) continue; // the fixup applies to LOD 0 when its lod is 0 or more
                for (int i = 0; i < count && source + i < total; ++i) list.Add(Read(source + i));
            }
        }
        return list.ToArray();
    }

    private static string ReadString(byte[] data, int offset)
    {
        var end = offset;
        while (end < data.Length && data[end] != 0) ++end;
        return Encoding.ASCII.GetString(data, offset, end - offset);
    }
}
