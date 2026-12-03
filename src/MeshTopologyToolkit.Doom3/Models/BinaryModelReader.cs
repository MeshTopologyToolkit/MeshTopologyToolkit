using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Reads the binary render model of Doom 3 BFG Edition (idRenderModelStatic::LoadBinaryModel): the ".blwo" files and the models inside ".bproc" files.
/// Both file versions are supported: the original BFG version ("BRMl") and the newer RBDOOM-3-BFG one ("BRMn").
/// </summary>
internal static class BinaryModelReader
{
    private const int MagicBfg = 'B' << 24 | 'R' << 16 | 'M' << 8 | 108;
    private const int MagicMoc = 'B' << 24 | 'R' << 16 | 'M' << 8 | 110;

    public static bool HasMagic(byte[] data)
        => data.Length >= 4 && data[0] == 'B' && data[1] == 'R' && data[2] == 'M' && (data[3] == 108 || data[3] == 110);

    /// <summary>Reads a model. The name of the model is the one stored in the file unless <paramref name="nameOverride"/> is given.</summary>
    public static Doom3Model Read(BigReader r, string? nameOverride = null)
    {
        var magic = r.ReadBigInt();
        if (magic != MagicBfg && magic != MagicMoc) throw new InvalidDataException("Not a binary render model.");
        var bfg = magic == MagicBfg;
        r.ReadBigInt64(); // time stamp

        var surfaces = new List<Doom3Surface>();
        var numSurfaces = r.ReadBigInt();
        if (numSurfaces < 0 || numSurfaces > 100000) throw new InvalidDataException("Invalid surface count.");
        for (int i = 0; i < numSurfaces; ++i)
        {
            r.ReadBigInt(); // surface id
            var surface = new Doom3Surface(r.ReadString());
            surfaces.Add(surface);
            if (!r.ReadBool()) continue;

            r.Skip(24); // bounds
            if (bfg) r.ReadBigInt(); // ambient view count
            r.Skip(4); // generateNormals, tangentsCalculated, perfectHull, referencedIndexes

            var numVerts = r.ReadBigInt();
            var vertsInFile = r.ReadBigInt();
            if (numVerts < 0 || numVerts > 10_000_000) throw new InvalidDataException("Invalid vertex count.");
            if (vertsInFile > 0)
            {
                for (int v = 0; v < numVerts; ++v)
                {
                    surface.Positions.Add(r.ReadLittleVec3());
                    var s = BigReader.HalfToSingle(r.ReadBigU16());
                    var t = BigReader.HalfToSingle(r.ReadBigU16());
                    surface.TexCoords.Add(new Vector2(s, t));
                    var nx = r.ReadByte();
                    var ny = r.ReadByte();
                    var nz = r.ReadByte();
                    r.ReadByte();
                    surface.Normals.Add(UnpackNormal(nx, ny, nz));
                    r.Skip(12); // tangent, color, color2
                }
            }

            if (bfg)
            {
                var prelight = r.ReadBigInt();
                if (prelight > 0) r.Skip(prelight * 16);
            }

            var numIndexes = r.ReadBigInt();
            if (numIndexes < 0 || numIndexes > 50_000_000) throw new InvalidDataException("Invalid index count.");
            for (int k = 0; k < numIndexes; ++k) surface.Indices.Add(r.ReadBigU16());
            var silIndexes = r.ReadBigInt();
            if (silIndexes > 0) r.Skip(numIndexes * 2);

            var mirrored = r.ReadBigInt();
            if (mirrored > 0) r.Skip(mirrored * 4);
            var dup = r.ReadBigInt();
            if (dup > 0) r.Skip(dup * 8);

            if (bfg)
            {
                var silEdges = r.ReadBigInt();
                if (silEdges > 0) r.Skip(silEdges * 8);
            }

            if (r.ReadBool()) r.Skip(numVerts * 16); // dominant triangles: two 16 bit indexes and three floats

            if (bfg)
            {
                r.Skip(12);
            }
            else
            {
                var mocVerts = r.ReadBigInt();
                if (mocVerts > 0) r.Skip(mocVerts * 16);
                var mocIndexes = r.ReadBigInt();
                if (mocIndexes > 0) r.Skip(mocIndexes * 4);
            }
        }

        r.Skip(24); // bounds
        r.Skip(12); // overlaysAdded, lastModifiedFrame, lastArchivedFrame
        var name = r.ReadString();
        r.Skip(9); // flags

        var model = new Doom3Model(nameOverride ?? name);
        foreach (var surface in surfaces)
        {
            if (surface.HasGeometry) model.Surfaces.Add(surface);
        }
        return model;
    }

    internal static Vector3 UnpackNormal(byte x, byte y, byte z)
    {
        var n = new Vector3(x / 127.5f - 1f, y / 127.5f - 1f, z / 127.5f - 1f);
        var l = n.Length();
        return l > 1e-6f ? n / l : Vector3.UnitZ;
    }
}
