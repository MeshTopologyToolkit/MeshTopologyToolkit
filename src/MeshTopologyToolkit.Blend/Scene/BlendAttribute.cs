using System.Numerics;

namespace MeshTopologyToolkit.Blend;

/// <summary>Data type of a Blender attribute. Values match Blender's <c>AttrType</c> (5.x).</summary>
internal enum BlendAttrType
{
    Bool = 0,
    Int8 = 1,
    Int16x2 = 2,
    Int32 = 3,
    Int32x2 = 4,
    Float = 5,
    Float2 = 6,
    Float3 = 7,
    Float4x4 = 8,
    ColorByte = 9,
    ColorFloat = 10,
    Quaternion = 11,
    String = 12,
    Float4 = 13,
}

/// <summary>Mesh element domain. Values match Blender's <c>AttrDomain</c>.</summary>
internal enum BlendDomain
{
    Point = 0,
    Edge = 1,
    Face = 2,
    Corner = 3,
}

/// <summary>
/// One named array of per element values of a mesh, independent of how the Blender version that saved the file stored it
/// (5.x attribute storage, or CustomData layers of 2.8x - 4.x).
/// </summary>
internal sealed class BlendAttribute
{
    private readonly BlendFile _file;
    private readonly int _offset;
    private readonly int _stride;
    private readonly bool _single;

    public BlendAttribute(BlendFile file, string name, BlendDomain domain, BlendAttrType type, int count, int dataOffset, int stride, bool single)
    {
        _file = file;
        Name = name;
        Domain = domain;
        Type = type;
        Count = count;
        _offset = dataOffset;
        _stride = stride > 0 ? stride : ElementSize(type);
        _single = single;
    }

    public string Name { get; }
    public BlendDomain Domain { get; }
    public BlendAttrType Type { get; }

    /// <summary>Number of elements in the domain.</summary>
    public int Count { get; }

    public static int ElementSize(BlendAttrType type)
    {
        switch (type)
        {
            case BlendAttrType.Bool:
            case BlendAttrType.Int8: return 1;
            case BlendAttrType.Int16x2:
            case BlendAttrType.Int32:
            case BlendAttrType.Float:
            case BlendAttrType.ColorByte: return 4;
            case BlendAttrType.Int32x2:
            case BlendAttrType.Float2: return 8;
            case BlendAttrType.Float3: return 12;
            case BlendAttrType.ColorFloat:
            case BlendAttrType.Quaternion:
            case BlendAttrType.Float4: return 16;
            case BlendAttrType.Float4x4: return 64;
        }
        return 0;
    }

    private int At(int index) => _offset + (_single ? 0 : index * _stride);

    private bool InRange(int index, int size) => index >= 0 && index < Count && At(index) + size <= _file.Data.Length;

    public bool GetBool(int index) => InRange(index, 1) && _file.Data[At(index)] != 0;

    public int GetInt(int index)
    {
        if (!InRange(index, 1)) return 0;
        switch (Type)
        {
            case BlendAttrType.Bool: return _file.Data[At(index)] != 0 ? 1 : 0;
            case BlendAttrType.Int8: return (sbyte)_file.Data[At(index)];
            case BlendAttrType.Float: return (int)_file.ReadSingle(At(index));
            default: return _file.ReadInt32(At(index));
        }
    }

    public float GetFloat(int index) => InRange(index, 4) ? _file.ReadSingle(At(index)) : 0f;

    public (int, int) GetInt2(int index) => InRange(index, 8) ? (_file.ReadInt32(At(index)), _file.ReadInt32(At(index) + 4)) : (0, 0);

    public Vector2 GetVector2(int index) =>
        InRange(index, 8) ? new Vector2(_file.ReadSingle(At(index)), _file.ReadSingle(At(index) + 4)) : Vector2.Zero;

    public Vector3 GetVector3(int index) =>
        InRange(index, 12)
            ? new Vector3(_file.ReadSingle(At(index)), _file.ReadSingle(At(index) + 4), _file.ReadSingle(At(index) + 8))
            : Vector3.Zero;

    /// <summary>
    /// A color as linear RGBA. Byte colors are stored sRGB encoded and converted; float colors are already linear.
    /// </summary>
    public Vector4 GetColor(int index)
    {
        if (Type == BlendAttrType.ColorByte)
        {
            if (!InRange(index, 4)) return Vector4.One;
            var o = At(index);
            var d = _file.Data;
            return new Vector4(SrgbToLinear(d[o] / 255f), SrgbToLinear(d[o + 1] / 255f), SrgbToLinear(d[o + 2] / 255f), d[o + 3] / 255f);
        }
        if (Type == BlendAttrType.ColorFloat || Type == BlendAttrType.Float4 || Type == BlendAttrType.Quaternion)
        {
            if (!InRange(index, 16)) return Vector4.One;
            var o = At(index);
            return new Vector4(_file.ReadSingle(o), _file.ReadSingle(o + 4), _file.ReadSingle(o + 8), _file.ReadSingle(o + 12));
        }
        return Vector4.One;
    }

    private static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public override string ToString() => $"{Name} {Domain} {Type} x{Count}";
}
