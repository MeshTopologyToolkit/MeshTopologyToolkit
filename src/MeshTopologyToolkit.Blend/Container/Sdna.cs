using System.Buffers.Binary;
using System.Text;

namespace MeshTopologyToolkit.Blend;

public enum BlendFieldKind
{
    Struct,
    Char,
    UChar,
    Short,
    UShort,
    Int,
    UInt,
    Int64,
    UInt64,
    Float,
    Double,
    Void,
}

/// <summary>A field of an SDNA struct.</summary>
public sealed class BlendField
{
    /// <summary>Field name without pointer stars and array dimensions.</summary>
    public string Name { get; internal set; } = "";

    /// <summary>Raw declaration as stored in the file, e.g. "*mat" or "co[3]".</summary>
    public string Declaration { get; internal set; } = "";

    public string TypeName { get; internal set; } = "";
    public int TypeIndex { get; internal set; }
    public BlendFieldKind Kind { get; internal set; }

    /// <summary>True for pointers, including pointers to pointers and function pointers.</summary>
    public bool IsPointer { get; internal set; }

    /// <summary>Number of pointer stars. 0 for plain values.</summary>
    public int PointerDepth { get; internal set; }

    /// <summary>Total number of array elements (1 when not an array).</summary>
    public int ArrayLength { get; internal set; }

    /// <summary>Size of one element in bytes. For pointers this is the file pointer size.</summary>
    public int ElementSize { get; internal set; }

    /// <summary>Offset from the start of the struct.</summary>
    public int Offset { get; internal set; }

    public int Size => ElementSize * ArrayLength;

    public override string ToString() => $"{TypeName} {Declaration} @{Offset}";
}

/// <summary>A struct of the file's SDNA schema.</summary>
public sealed class SdnaStruct
{
    private readonly Dictionary<string, BlendField> _byName = new Dictionary<string, BlendField>();

    public string Name { get; internal set; } = "";
    public int Index { get; internal set; }
    public int TypeIndex { get; internal set; }
    public int Size { get; internal set; }
    public IReadOnlyList<BlendField> Fields { get; internal set; } = Array.Empty<BlendField>();

    internal void BuildLookup()
    {
        foreach (var f in Fields)
            if (!_byName.ContainsKey(f.Name)) _byName.Add(f.Name, f);
    }

    public BlendField? FindField(string name) => _byName.TryGetValue(name, out var f) ? f : null;

    public BlendField? FindField(string[] names)
    {
        foreach (var n in names)
            if (_byName.TryGetValue(n, out var f)) return f;
        return null;
    }

    public override string ToString() => $"{Name} ({Size} bytes)";
}

/// <summary>The structure definitions (DNA1 block) embedded in every .blend file.</summary>
public sealed class Sdna
{
    private readonly Dictionary<string, SdnaStruct> _byName = new Dictionary<string, SdnaStruct>();

    public IReadOnlyList<string> TypeNames { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<SdnaStruct> Structs { get; private set; } = Array.Empty<SdnaStruct>();

    public SdnaStruct? FindStruct(string name) => _byName.TryGetValue(name, out var s) ? s : null;

    public static Sdna Parse(byte[] data, int offset, int length, bool bigEndian, int pointerSize)
    {
        var end = offset + length;
        var pos = offset;

        int ReadInt()
        {
            if (pos + 4 > end) throw new InvalidDataException("Truncated SDNA.");
            var span = new ReadOnlySpan<byte>(data, pos, 4);
            pos += 4;
            return bigEndian ? BinaryPrimitives.ReadInt32BigEndian(span) : BinaryPrimitives.ReadInt32LittleEndian(span);
        }

        short ReadShort()
        {
            if (pos + 2 > end) throw new InvalidDataException("Truncated SDNA.");
            var span = new ReadOnlySpan<byte>(data, pos, 2);
            pos += 2;
            return bigEndian ? BinaryPrimitives.ReadInt16BigEndian(span) : BinaryPrimitives.ReadInt16LittleEndian(span);
        }

        void Expect(string tag)
        {
            if (pos + 4 > end) throw new InvalidDataException("Truncated SDNA.");
            for (int i = 0; i < 4; ++i)
                if (data[pos + i] != tag[i]) throw new InvalidDataException($"SDNA: expected {tag}.");
            pos += 4;
        }

        string ReadCString()
        {
            var start = pos;
            while (pos < end && data[pos] != 0) pos++;
            if (pos >= end) throw new InvalidDataException("Truncated SDNA string.");
            var s = Encoding.ASCII.GetString(data, start, pos - start);
            pos++;
            return s;
        }

        void Align() => pos = offset + ((pos - offset + 3) & ~3);

        Expect("SDNA");
        Expect("NAME");
        var nameCount = ReadInt();
        if (nameCount < 0 || nameCount > 1_000_000) throw new InvalidDataException("Bad SDNA name count.");
        var names = new string[nameCount];
        for (int i = 0; i < nameCount; ++i) names[i] = ReadCString();
        Align();

        Expect("TYPE");
        var typeCount = ReadInt();
        if (typeCount < 0 || typeCount > 1_000_000) throw new InvalidDataException("Bad SDNA type count.");
        var types = new string[typeCount];
        for (int i = 0; i < typeCount; ++i) types[i] = ReadCString();
        Align();

        Expect("TLEN");
        var typeLengths = new int[typeCount];
        for (int i = 0; i < typeCount; ++i) typeLengths[i] = ReadShort();
        Align();

        Expect("STRC");
        var structCount = ReadInt();
        if (structCount < 0 || structCount > 1_000_000) throw new InvalidDataException("Bad SDNA struct count.");

        var raw = new List<(int type, (int type, int name)[] fields)>();
        var structTypes = new HashSet<int>();
        for (int i = 0; i < structCount; ++i)
        {
            var type = ReadShort();
            var fieldCount = ReadShort();
            var fields = new (int, int)[fieldCount];
            for (int j = 0; j < fieldCount; ++j)
            {
                var t = ReadShort();
                var n = ReadShort();
                fields[j] = (t, n);
            }
            raw.Add((type, fields));
            structTypes.Add(type);
        }

        var structs = new List<SdnaStruct>(structCount);
        var sdna = new Sdna();
        for (int i = 0; i < raw.Count; ++i)
        {
            var (type, rawFields) = raw[i];
            if (type < 0 || type >= typeCount) throw new InvalidDataException("Bad SDNA struct type.");
            var fields = new List<BlendField>(rawFields.Length);
            var fieldOffset = 0;
            foreach (var (t, n) in rawFields)
            {
                if (t < 0 || t >= typeCount || n < 0 || n >= nameCount) throw new InvalidDataException("Bad SDNA field.");
                var decl = names[n];
                ParseDeclaration(decl, out var baseName, out var pointerDepth, out var isFunctionPointer, out var arrayLength);
                var isPointer = pointerDepth > 0 || isFunctionPointer;
                var kind = KindOf(types[t], structTypes.Contains(t));
                var elementSize = isPointer ? pointerSize : typeLengths[t];
                fields.Add(new BlendField
                {
                    Name = baseName,
                    Declaration = decl,
                    TypeName = types[t],
                    TypeIndex = t,
                    Kind = kind,
                    IsPointer = isPointer,
                    PointerDepth = isFunctionPointer && pointerDepth == 0 ? 1 : pointerDepth,
                    ArrayLength = arrayLength,
                    ElementSize = elementSize,
                    Offset = fieldOffset,
                });
                fieldOffset += elementSize * arrayLength;
            }

            var s = new SdnaStruct
            {
                Name = types[type],
                Index = i,
                TypeIndex = type,
                Size = typeLengths[type],
                Fields = fields,
            };
            s.BuildLookup();
            structs.Add(s);
            if (!sdna._byName.ContainsKey(s.Name)) sdna._byName.Add(s.Name, s);
        }

        sdna.TypeNames = types;
        sdna.Structs = structs;
        return sdna;
    }

    private static BlendFieldKind KindOf(string typeName, bool isStruct)
    {
        switch (typeName)
        {
            case "char": case "int8_t": return BlendFieldKind.Char;
            case "uchar": case "uint8_t": return BlendFieldKind.UChar;
            case "short": case "int16_t": return BlendFieldKind.Short;
            case "ushort": case "uint16_t": return BlendFieldKind.UShort;
            case "int": case "int32_t": return BlendFieldKind.Int;
            case "uint": case "uint32_t": return BlendFieldKind.UInt;
            case "long": case "int64_t": return BlendFieldKind.Int64;
            case "ulong": case "uint64_t": return BlendFieldKind.UInt64;
            case "float": return BlendFieldKind.Float;
            case "double": return BlendFieldKind.Double;
            case "void": return BlendFieldKind.Void;
        }
        return isStruct ? BlendFieldKind.Struct : BlendFieldKind.Void;
    }

    /// <summary>Parses declarations like "*next", "**mat", "co[3]", "mat[4][4]" and "(*func)()".</summary>
    private static void ParseDeclaration(string decl, out string name, out int pointerDepth, out bool isFunctionPointer, out int arrayLength)
    {
        isFunctionPointer = false;
        pointerDepth = 0;
        arrayLength = 1;
        var s = decl;
        if (s.StartsWith("(*"))
        {
            isFunctionPointer = true;
            var close = s.IndexOf(')');
            s = close > 2 ? s.Substring(2, close - 2) : s.Substring(2);
        }
        var i = 0;
        while (i < s.Length && s[i] == '*') { pointerDepth++; i++; }
        s = s.Substring(i);
        var bracket = s.IndexOf('[');
        if (bracket >= 0)
        {
            var dims = s.Substring(bracket);
            s = s.Substring(0, bracket);
            var total = 1;
            var pos = 0;
            while (pos < dims.Length)
            {
                if (dims[pos] != '[') { pos++; continue; }
                var close = dims.IndexOf(']', pos);
                if (close < 0) break;
                if (int.TryParse(dims.Substring(pos + 1, close - pos - 1), out var n) && n > 0) total *= n;
                pos = close + 1;
            }
            arrayLength = total;
        }
        name = s;
    }
}
