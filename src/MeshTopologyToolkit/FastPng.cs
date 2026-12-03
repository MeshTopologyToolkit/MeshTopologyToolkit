using System;
using System.IO;
using System.IO.Compression;

namespace MeshTopologyToolkit;

/// <summary>
/// A small PNG encoder tuned for speed: Sub filter and the fastest deflate level. Source maps carry hundreds of megapixels of
/// textures, where the general purpose encoder takes longer than everything else together.
/// </summary>
public static class FastPng
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Encodes RGBA pixels. Images without transparency are written as RGB, which is a quarter smaller to compress.</summary>
    public static byte[] Encode(int width, int height, Color32[] pixels)
    {
        var opaque = true;
        for (int i = 0; i < pixels.Length; ++i)
        {
            if (pixels[i].A != 255) { opaque = false; break; }
        }
        var channels = opaque ? 3 : 4;
        var stride = width * channels;

        // Scanlines: a filter byte (1 = Sub) followed by the filtered bytes.
        var raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; ++y)
        {
            var row = y * (stride + 1);
            raw[row] = 1;
            for (int x = 0; x < width; ++x)
            {
                var p = pixels[y * width + x];
                var o = row + 1 + x * channels;
                raw[o] = p.R;
                raw[o + 1] = p.G;
                raw[o + 2] = p.B;
                if (channels == 4) raw[o + 3] = p.A;
            }
            // Sub filter in place, right to left so each byte still sees the unfiltered left neighbour.
            for (int i = stride - 1; i >= channels; --i)
                raw[row + 1 + i] = (byte)(raw[row + 1 + i] - raw[row + 1 + i - channels]);
        }

        using var output = new MemoryStream(raw.Length / 2 + 128);
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

        var header = new byte[13];
        WriteBigEndian(header, 0, (uint)width);
        WriteBigEndian(header, 4, (uint)height);
        header[8] = 8;                          // bit depth
        header[9] = (byte)(opaque ? 2 : 6);     // colour type: RGB or RGBA
        WriteChunk(output, "IHDR", header, 13);

        using (var zlib = new MemoryStream(raw.Length / 2 + 64))
        {
            zlib.WriteByte(0x78);
            zlib.WriteByte(0x01);
            using (var deflate = new DeflateStream(zlib, CompressionLevel.Fastest, true))
                deflate.Write(raw, 0, raw.Length);
            var adler = new byte[4];
            WriteBigEndian(adler, 0, Adler32(raw));
            zlib.Write(adler, 0, 4);
            WriteChunk(output, "IDAT", zlib.GetBuffer(), (int)zlib.Length);
        }
        WriteChunk(output, "IEND", Array.Empty<byte>(), 0);
        return output.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data, int length)
    {
        var buffer = new byte[4];
        WriteBigEndian(buffer, 0, (uint)length);
        stream.Write(buffer, 0, 4);

        var typeBytes = new[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
        stream.Write(typeBytes, 0, 4);
        stream.Write(data, 0, length);

        var crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes, 4);
        crc = UpdateCrc(crc, data, length);
        WriteBigEndian(buffer, 0, crc ^ 0xFFFFFFFFu);
        stream.Write(buffer, 0, 4);
    }

    private static uint UpdateCrc(uint crc, byte[] data, int length)
    {
        for (int i = 0; i < length; ++i)
            crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        var i = 0;
        while (i < data.Length)
        {
            // 5552 is the largest block that cannot overflow the 32 bit sums before the modulo.
            var end = Math.Min(data.Length, i + 5552);
            for (; i < end; ++i)
            {
                a += data[i];
                b += a;
            }
            a %= 65521;
            b %= 65521;
        }
        return (b << 16) | a;
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; ++n)
        {
            var c = n;
            for (int k = 0; k < 8; ++k)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
