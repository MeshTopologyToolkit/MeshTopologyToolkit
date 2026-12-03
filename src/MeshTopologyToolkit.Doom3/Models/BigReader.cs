using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Reads the mixed encoding of the idTech 4 binary files: "Big" values (ints, bools, 16 bit values, floats written with WriteBig) are big endian,
/// while strings (length prefix), ReadInt, ReadFloat and vectors are little endian.
/// </summary>
internal sealed class BigReader
{
    private readonly byte[] _data;

    public BigReader(byte[] data)
    {
        _data = data;
    }

    public int Position { get; set; }

    public int Length => _data.Length;

    public bool AtEnd => Position >= _data.Length;

    private void Need(int count)
    {
        if (count < 0 || Position + count > _data.Length) throw new InvalidDataException("Unexpected end of binary file.");
    }

    public byte ReadByte()
    {
        Need(1);
        return _data[Position++];
    }

    public bool ReadBool() => ReadByte() != 0;

    public ushort ReadBigU16()
    {
        Need(2);
        var v = (ushort)(_data[Position] << 8 | _data[Position + 1]);
        Position += 2;
        return v;
    }

    public int ReadBigInt()
    {
        Need(4);
        var v = _data[Position] << 24 | _data[Position + 1] << 16 | _data[Position + 2] << 8 | _data[Position + 3];
        Position += 4;
        return v;
    }

    public long ReadBigInt64()
    {
        var hi = (long)(uint)ReadBigInt();
        var lo = (long)(uint)ReadBigInt();
        return hi << 32 | lo;
    }

    public float ReadBigFloat() => BitConverter.Int32BitsToSingle(ReadBigInt());

    public int ReadLittleInt()
    {
        Need(4);
        var v = BitConverter.ToInt32(_data, Position);
        Position += 4;
        return v;
    }

    public float ReadLittleFloat()
    {
        Need(4);
        var v = BitConverter.ToSingle(_data, Position);
        Position += 4;
        return v;
    }

    public Vector3 ReadLittleVec3() => new Vector3(ReadLittleFloat(), ReadLittleFloat(), ReadLittleFloat());

    public string ReadString()
    {
        var length = ReadLittleInt();
        if (length < 0 || length > 4096) throw new InvalidDataException("Invalid string length in binary file.");
        Need(length);
        var s = Encoding.GetEncoding(28591).GetString(_data, Position, length);
        Position += length;
        return s;
    }

    public void Skip(int count)
    {
        Need(count);
        Position += count;
    }

    public static float HalfToSingle(ushort h)
    {
        var sign = (h >> 15) & 1;
        var exp = (h >> 10) & 0x1f;
        var mant = h & 0x3ff;
        float v;
        if (exp == 0) v = mant * (1f / (1 << 24));
        else if (exp == 31) v = mant == 0 ? float.PositiveInfinity : float.NaN;
        else v = (1f + mant / 1024f) * MathF.Pow(2f, exp - 15);
        return sign == 1 ? -v : v;
    }
}
