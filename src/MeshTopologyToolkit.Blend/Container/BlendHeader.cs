namespace MeshTopologyToolkit.Blend;

/// <summary>
/// The first 12 (low level version 0) or 17 (version 1) bytes of a .blend file.
/// </summary>
public sealed class BlendHeader
{
    /// <summary>Size of the header in bytes.</summary>
    public int HeaderSize { get; private set; }

    /// <summary>Size of a pointer in the file: 4 or 8.</summary>
    public int PointerSize { get; private set; }

    public bool BigEndian { get; private set; }

    /// <summary>Blender file version, for example 402 for Blender 4.2 or 502 for Blender 5.2.</summary>
    public int FileVersion { get; private set; }

    /// <summary>Low level format version: 0 or 1. Version 1 always uses 64 bit block headers.</summary>
    public int FormatVersion { get; private set; }

    public static bool TryParse(byte[] data, out BlendHeader header)
    {
        header = new BlendHeader();
        if (data.Length < 12) return false;
        for (int i = 0; i < 7; ++i)
            if (data[i] != "BLENDER"[i]) return false;

        if (data[7] == (byte)'_' || data[7] == (byte)'-')
        {
            if (!TryDigits(data, 9, 3, out var version)) return false;
            if (data[8] != (byte)'v' && data[8] != (byte)'V') return false;
            header.HeaderSize = 12;
            header.PointerSize = data[7] == (byte)'-' ? 8 : 4;
            header.BigEndian = data[8] == (byte)'V';
            header.FileVersion = version;
            header.FormatVersion = 0;
            return true;
        }

        if (data.Length >= 17 && TryDigits(data, 7, 2, out var size) && size == 17 && data[9] == (byte)'-' &&
            TryDigits(data, 10, 2, out var format) && data[12] == (byte)'v' && TryDigits(data, 13, 4, out var fileVersion))
        {
            header.HeaderSize = 17;
            header.PointerSize = 8;
            header.BigEndian = false;
            header.FileVersion = fileVersion;
            header.FormatVersion = format;
            return true;
        }
        return false;
    }

    private static bool TryDigits(byte[] data, int offset, int count, out int value)
    {
        value = 0;
        for (int i = 0; i < count; ++i)
        {
            var c = data[offset + i];
            if (c < (byte)'0' || c > (byte)'9') return false;
            value = value * 10 + (c - '0');
        }
        return true;
    }
}
