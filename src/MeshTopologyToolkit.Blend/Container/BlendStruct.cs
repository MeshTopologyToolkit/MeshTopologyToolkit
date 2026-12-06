using System.Text;

namespace MeshTopologyToolkit.Blend;

/// <summary>
/// A view of one struct instance inside a .blend file. Fields are looked up by name, and every accessor accepts several
/// alternative names so that fields renamed between Blender versions (for example <c>verts_num</c> / <c>totvert</c>) keep working.
/// Missing fields return default values rather than throwing, which keeps readers tolerant of version differences.
/// </summary>
public readonly struct BlendStruct
{
    public BlendStruct(BlendFile file, BlendBlock block, int offset, SdnaStruct type)
    {
        File = file;
        Block = block;
        Offset = offset;
        Type = type;
    }

    public BlendFile File { get; }
    public BlendBlock Block { get; }

    /// <summary>Absolute offset of the struct in <see cref="BlendFile.Data"/>.</summary>
    public int Offset { get; }

    public SdnaStruct Type { get; }

    public string TypeName => Type.Name;

    public bool Has(params string[] names) => Type.FindField(names) != null;

    public BlendField? Field(params string[] names) => Type.FindField(names);

    // ----- scalars -----

    private bool TryField(string[] names, out BlendField field)
    {
        var f = Type.FindField(names);
        if (f == null) { field = null!; return false; }
        field = f;
        return true;
    }

    private long ReadInteger(BlendField f, int offset)
    {
        if (f.IsPointer) return (long)File.ReadPointer(offset);
        switch (f.Kind)
        {
            case BlendFieldKind.Char: return (sbyte)File.Data[offset];
            case BlendFieldKind.UChar: return File.Data[offset];
            case BlendFieldKind.Short: return File.ReadInt16(offset);
            case BlendFieldKind.UShort: return (ushort)File.ReadInt16(offset);
            case BlendFieldKind.Int: return File.ReadInt32(offset);
            case BlendFieldKind.UInt: return (uint)File.ReadInt32(offset);
            case BlendFieldKind.Int64:
            case BlendFieldKind.UInt64:
                return f.ElementSize == 4 ? File.ReadInt32(offset) : File.ReadInt64(offset);
            case BlendFieldKind.Float: return (long)File.ReadSingle(offset);
            case BlendFieldKind.Double: return (long)File.ReadDouble(offset);
        }
        return 0;
    }

    private double ReadReal(BlendField f, int offset)
    {
        switch (f.Kind)
        {
            case BlendFieldKind.Float: return File.ReadSingle(offset);
            case BlendFieldKind.Double: return File.ReadDouble(offset);
        }
        return ReadInteger(f, offset);
    }

    public long GetLong(params string[] names) => TryField(names, out var f) ? ReadInteger(f, Offset + f.Offset) : 0;
    public int GetInt(params string[] names) => (int)GetLong(names);
    public bool GetBool(params string[] names) => GetLong(names) != 0;
    public float GetFloat(params string[] names) => TryField(names, out var f) ? (float)ReadReal(f, Offset + f.Offset) : 0f;
    public double GetDouble(params string[] names) => TryField(names, out var f) ? ReadReal(f, Offset + f.Offset) : 0.0;

    /// <summary>Reads an array field (any numeric element type) as floats.</summary>
    public float[] GetFloats(params string[] names)
    {
        if (!TryField(names, out var f)) return Array.Empty<float>();
        var result = new float[f.ArrayLength];
        for (int i = 0; i < result.Length; ++i) result[i] = (float)ReadReal(f, Offset + f.Offset + i * f.ElementSize);
        return result;
    }

    /// <summary>Reads an array field (any integer element type) as ints.</summary>
    public int[] GetInts(params string[] names)
    {
        if (!TryField(names, out var f)) return Array.Empty<int>();
        var result = new int[f.ArrayLength];
        for (int i = 0; i < result.Length; ++i) result[i] = (int)ReadInteger(f, Offset + f.Offset + i * f.ElementSize);
        return result;
    }

    /// <summary>Reads a null terminated string stored in a char array.</summary>
    public string GetString(params string[] names)
    {
        if (!TryField(names, out var f) || f.IsPointer) return "";
        var start = Offset + f.Offset;
        var max = f.Size;
        var len = 0;
        while (len < max && File.Data[start + len] != 0) len++;
        return Encoding.UTF8.GetString(File.Data, start, len);
    }

    /// <summary>Reads raw bytes of an array field.</summary>
    public byte[] GetBytes(params string[] names)
    {
        if (!TryField(names, out var f)) return Array.Empty<byte>();
        var result = new byte[f.Size];
        Buffer.BlockCopy(File.Data, Offset + f.Offset, result, 0, result.Length);
        return result;
    }

    // ----- ID helpers -----

    /// <summary>For ID structs (Object, Mesh, Material, ...): the name without the two character type prefix.</summary>
    public string IdName
    {
        get
        {
            var id = Type.FindField("id") != null ? Struct("id") : this;
            var name = id.GetString("name");
            return name.Length >= 2 ? name.Substring(2) : name;
        }
    }

    // ----- nested data -----

    /// <summary>An embedded (non pointer) struct field, e.g. <c>id</c> in Object.</summary>
    public BlendStruct Struct(params string[] names) => StructAt(0, names) ?? throw new InvalidDataException($"{TypeName}: missing struct field {string.Join("/", names)}.");

    /// <summary>Element <paramref name="index"/> of an embedded struct field (or array of structs), or null when the field does not exist.</summary>
    public BlendStruct? StructAt(int index, params string[] names)
    {
        if (!TryField(names, out var f) || f.IsPointer || f.Kind != BlendFieldKind.Struct) return null;
        if (index < 0 || index >= f.ArrayLength) return null;
        var type = File.Sdna.Structs.FirstOrDefault(s => s.TypeIndex == f.TypeIndex);
        if (type == null) return null;
        return new BlendStruct(File, Block, Offset + f.Offset + index * f.ElementSize, type);
    }

    /// <summary>The raw pointer value stored in a pointer field (an old address in the file). 0 for null or missing fields.</summary>
    public ulong GetPointer(params string[] names) => TryField(names, out var f) && f.IsPointer ? File.ReadPointer(Offset + f.Offset) : 0;

    /// <summary>The block a pointer field refers to.</summary>
    public BlendBlock? DerefBlock(params string[] names) => File.ResolvePointer(GetPointer(names), Block);

    /// <summary>Follows a pointer to a single struct. Returns null for null pointers and pointers to data that is not in the file (e.g. linked libraries).</summary>
    public BlendStruct? Deref(params string[] names)
    {
        var block = DerefBlock(names);
        return block == null ? null : File.StructAt(block);
    }

    /// <summary>Follows a pointer to an array of structs. The number of elements comes from the block header unless <paramref name="count"/> is given.</summary>
    public IEnumerable<BlendStruct> DerefArray(int count, params string[] names)
    {
        var block = DerefBlock(names);
        if (block == null) yield break;
        var n = count >= 0 ? count : (int)block.Count;
        for (int i = 0; i < n; ++i)
        {
            var s = File.StructAt(block, i);
            if (!s.HasValue) yield break;
            yield return s.Value;
        }
    }

    /// <summary>Follows a pointer to a block of struct pointers (e.g. <c>ActionLayer **layer_array</c>) and resolves each one.</summary>
    public IEnumerable<BlendStruct> DerefPointerArray(int count, params string[] names)
    {
        var block = DerefBlock(names);
        if (block == null) yield break;
        var ps = File.PointerSize;
        var n = (int)Math.Min(count, block.Length / ps);
        for (int i = 0; i < n; ++i)
        {
            var ptr = File.ReadPointer(block.DataOffset + i * ps);
            var target = File.ResolvePointer(ptr, block);
            if (target == null) continue;
            var s = File.StructAt(target);
            if (s.HasValue) yield return s.Value;
        }
    }

    /// <summary>Entry <paramref name="index"/> of an array of struct pointers (e.g. <c>Material **mat</c>), or null when that entry is null or the array is missing.</summary>
    public BlendStruct? DerefPointerAt(int index, params string[] names)
    {
        var block = DerefBlock(names);
        var ps = File.PointerSize;
        if (block == null || index < 0 || (long)(index + 1) * ps > block.Length) return null;
        var target = File.ResolvePointer(File.ReadPointer(block.DataOffset + index * ps), block);
        return target == null ? null : File.StructAt(target);
    }

    /// <summary>Reads one byte of the raw array a pointer field refers to, or 0 when missing.</summary>
    public byte DerefByteAt(int index, params string[] names)
    {
        var block = DerefBlock(names);
        return block == null || index < 0 || index >= block.Length ? (byte)0 : File.Data[block.DataOffset + index];
    }

    /// <summary>Iterates a ListBase field: a pair of first/last pointers to a chain of structs linked by their first <c>next</c> pointer.</summary>
    public IEnumerable<BlendStruct> List(params string[] names)
    {
        if (!TryField(names, out var f) || f.IsPointer) yield break;
        var ptr = File.ReadPointer(Offset + f.Offset);
        var guard = 0;
        while (ptr != 0 && guard++ < 10_000_000)
        {
            var block = File.ResolvePointer(ptr, Block);
            if (block == null) yield break;
            var item = File.StructAt(block);
            if (!item.HasValue) yield break;
            yield return item.Value;
            ptr = item.Value.GetPointer("next");
        }
    }

    // ----- raw arrays behind pointers -----

    /// <summary>Reads <paramref name="count"/> floats from the raw block a pointer field refers to.</summary>
    public float[] DerefFloats(int count, params string[] names)
    {
        var block = DerefBlock(names);
        if (block == null) return Array.Empty<float>();
        var n = (int)Math.Min(count, block.Length / 4);
        var result = new float[n];
        for (int i = 0; i < n; ++i) result[i] = File.ReadSingle(block.DataOffset + i * 4);
        return result;
    }

    /// <summary>Reads <paramref name="count"/> 32 bit ints from the raw block a pointer field refers to.</summary>
    public int[] DerefInts(int count, params string[] names)
    {
        var block = DerefBlock(names);
        if (block == null) return Array.Empty<int>();
        var n = (int)Math.Min(count, block.Length / 4);
        var result = new int[n];
        for (int i = 0; i < n; ++i) result[i] = File.ReadInt32(block.DataOffset + i * 4);
        return result;
    }

    public override string ToString() => $"{TypeName} @{Offset}";
}
