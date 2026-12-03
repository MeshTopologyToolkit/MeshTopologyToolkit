using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Reads the skinned meshes of Doom 3: the text ".md5mesh" and the binary ".bmd5mesh" of the BFG Edition. The mesh is returned in its bind pose;
/// the skeleton and the weights are not exported.
/// </summary>
internal static class Md5Reader
{
    private const int Md5BinaryMagic = '5' << 24 | 'D' << 16 | 'M' << 8 | 106;

    public static bool HasTextMagic(string text) => text.TrimStart().StartsWith("MD5Version", StringComparison.OrdinalIgnoreCase);

    #region Text

    public static Doom3Model ReadText(string text, string name)
    {
        var lexer = new IdLexer(text);
        lexer.Expect("MD5Version");
        lexer.NextInt();
        lexer.Expect("commandline");
        lexer.Next();
        lexer.Expect("numJoints");
        var numJoints = lexer.NextInt();
        lexer.Expect("numMeshes");
        var numMeshes = lexer.NextInt();
        if (numJoints < 0 || numJoints > 4096 || numMeshes < 0 || numMeshes > 4096) throw new InvalidDataException("Invalid MD5 mesh header.");

        lexer.Expect("joints");
        lexer.Expect("{");
        var jointPos = new Vector3[numJoints];
        var jointRot = new Quaternion[numJoints];
        for (int i = 0; i < numJoints; ++i)
        {
            lexer.Next(); // name
            lexer.NextInt(); // parent
            jointPos[i] = lexer.NextVector3();
            var q = lexer.NextVector(3);
            jointRot[i] = Complete(q[0], q[1], q[2]);
        }
        lexer.Expect("}");

        var model = new Doom3Model(name);
        for (int m = 0; m < numMeshes; ++m)
        {
            lexer.Expect("mesh");
            lexer.Expect("{");
            if (lexer.TryConsume("name")) lexer.Next();
            lexer.Expect("shader");
            var surface = new Doom3Surface(lexer.NextString());
            lexer.Expect("numverts");
            var numVerts = lexer.NextInt();
            var uvs = new Vector2[numVerts];
            var firstWeight = new int[numVerts];
            var weightCount = new int[numVerts];
            for (int v = 0; v < numVerts; ++v)
            {
                lexer.Expect("vert");
                lexer.NextInt();
                var uv = lexer.NextVector(2);
                uvs[v] = new Vector2(uv[0], uv[1]);
                firstWeight[v] = lexer.NextInt();
                weightCount[v] = lexer.NextInt();
            }
            lexer.Expect("numtris");
            var numTris = lexer.NextInt();
            for (int t = 0; t < numTris; ++t)
            {
                lexer.Expect("tri");
                lexer.NextInt();
                surface.Indices.Add(lexer.NextInt());
                surface.Indices.Add(lexer.NextInt());
                surface.Indices.Add(lexer.NextInt());
            }
            lexer.Expect("numweights");
            var numWeights = lexer.NextInt();
            var weights = new (int joint, float bias, Vector3 offset)[numWeights];
            for (int w = 0; w < numWeights; ++w)
            {
                lexer.Expect("weight");
                lexer.NextInt();
                var joint = lexer.NextInt();
                var bias = lexer.NextFloat();
                weights[w] = (joint, bias, lexer.NextVector3());
            }
            lexer.Expect("}");

            for (int v = 0; v < numVerts; ++v)
            {
                var p = Vector3.Zero;
                for (int k = 0; k < weightCount[v]; ++k)
                {
                    var w = weights[firstWeight[v] + k];
                    p += w.bias * (jointPos[w.joint] + Vector3.Transform(w.offset, jointRot[w.joint]));
                }
                surface.Positions.Add(p);
                surface.TexCoords.Add(uvs[v]);
            }
            ComputeNormals(surface);
            if (surface.HasGeometry) model.Surfaces.Add(surface);
        }
        return model;
    }

    /// <summary>The quaternion of an MD5 joint stores x, y and z; w is the negative root that makes it a unit quaternion.</summary>
    private static Quaternion Complete(float x, float y, float z)
    {
        var t = 1f - x * x - y * y - z * z;
        return new Quaternion(x, y, z, t < 0f ? 0f : -MathF.Sqrt(t));
    }

    /// <summary>Smooth normals of a surface with clockwise faces.</summary>
    internal static void ComputeNormals(Doom3Surface surface)
    {
        var normals = new Vector3[surface.Positions.Count];
        for (int i = 0; i + 2 < surface.Indices.Count; i += 3)
        {
            int a = surface.Indices[i], b = surface.Indices[i + 1], c = surface.Indices[i + 2];
            if (a >= normals.Length || b >= normals.Length || c >= normals.Length) continue;
            var n = -Vector3.Cross(surface.Positions[b] - surface.Positions[a], surface.Positions[c] - surface.Positions[a]);
            normals[a] += n;
            normals[b] += n;
            normals[c] += n;
        }
        surface.Normals.Clear();
        foreach (var n in normals)
            surface.Normals.Add(n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ);
    }

    #endregion

    #region Binary

    public static bool HasBinaryMagic(byte[] data) => BinaryModelReader.HasMagic(data);

    /// <summary>Reads a ".bmd5mesh". Its output vertices are the bind pose vertices.</summary>
    public static Doom3Model ReadBinary(byte[] data, string name)
    {
        var r = new BigReader(data);
        var baseModel = BinaryModelReader.Read(r, name);
        if (r.ReadBigInt() != Md5BinaryMagic) throw new InvalidDataException("Not a binary MD5 mesh.");

        var numJoints = r.ReadBigInt();
        if (numJoints < 0 || numJoints > 4096) throw new InvalidDataException("Invalid joint count.");
        for (int i = 0; i < numJoints; ++i)
        {
            r.ReadString();
            r.ReadBigInt();
        }
        var numPose = r.ReadBigInt();
        r.Skip(checked(numPose * (16 + 12)));
        var numInverted = r.ReadBigInt();
        r.Skip(checked(numInverted * 48));

        var model = baseModel;
        var numMeshes = r.ReadBigInt();
        if (numMeshes < 0 || numMeshes > 4096) throw new InvalidDataException("Invalid mesh count.");
        for (int m = 0; m < numMeshes; ++m)
        {
            var surface = new Doom3Surface(r.ReadString());
            r.ReadBigInt(); // numVerts
            r.ReadBigInt(); // numTris
            var numMeshJoints = r.ReadBigInt();
            r.Skip(numMeshJoints);
            r.ReadBigFloat(); // maxJointVertDist
            r.ReadBigInt(); // numSourceVerts
            var numOutputVerts = r.ReadBigInt();
            var numIndexes = r.ReadBigInt();
            var numMirrored = r.ReadBigInt();
            var numDup = r.ReadBigInt();
            var numSilEdges = r.ReadBigInt();
            if (numOutputVerts < 0 || numIndexes < 0 || numOutputVerts > 10_000_000 || numIndexes > 50_000_000) throw new InvalidDataException("Invalid mesh size.");

            for (int v = 0; v < numOutputVerts; ++v)
            {
                surface.Positions.Add(new Vector3(r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat()));
                var s = BigReader.HalfToSingle(r.ReadBigU16());
                var t = BigReader.HalfToSingle(r.ReadBigU16());
                surface.TexCoords.Add(new Vector2(s, t));
                r.Skip(4 + 4 + 4 + 4); // normal, tangent, color (joint indexes), color2 (weights)
            }
            for (int i = 0; i < numIndexes; ++i) surface.Indices.Add(r.ReadBigU16());
            r.Skip(numIndexes * 2); // silhouette indexes
            r.Skip(numMirrored * 4);
            r.Skip(numDup * 8);
            r.Skip(numSilEdges * 8);
            r.ReadBigInt(); // surface number

            ComputeNormals(surface);
            if (surface.HasGeometry) model.Surfaces.Add(surface);
        }
        return model;
    }

    #endregion
}
