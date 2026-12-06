using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace MeshTopologyToolkit.Blend;

/// <summary>
/// A parsed .blend file: header, blocks and the embedded SDNA schema. Data is read lazily through <see cref="BlendStruct"/> views.
/// </summary>
public sealed class BlendFile
{
    public const int MinSupportedVersion = 280;

    private readonly Dictionary<ulong, BlendBlock> _firstByPointer = new Dictionary<ulong, BlendBlock>();
    private readonly Dictionary<ulong, List<BlendBlock>> _duplicatesByPointer = new Dictionary<ulong, List<BlendBlock>>();
    private readonly List<BlendBlock> _blocks = new List<BlendBlock>();

    private BlendFile(byte[] data, BlendHeader header, Sdna sdna)
    {
        Data = data;
        Header = header;
        Sdna = sdna;
    }

    /// <summary>The decompressed file bytes. Block payloads are slices of this array.</summary>
    public byte[] Data { get; }

    public BlendHeader Header { get; }

    public Sdna Sdna { get; }

    public IReadOnlyList<BlendBlock> Blocks => _blocks;

    public int PointerSize => Header.PointerSize;

    /// <summary>Blender version that saved the file, e.g. 402 for 4.2.</summary>
    public int Version => Header.FileVersion;

    /// <summary>Decompresses (gzip or zstd) when needed and parses the file.</summary>
    /// <exception cref="InvalidDataException">The data is not a supported .blend file.</exception>
    public static BlendFile Parse(byte[] raw) => Parse(raw, out _);

    public static BlendFile Parse(byte[] raw, out bool wasCompressed)
    {
        var data = Decompress(raw, out wasCompressed);
        if (!BlendHeader.TryParse(data, out var header)) throw new InvalidDataException("Not a .blend file.");
        if (header.FileVersion < MinSupportedVersion)
            throw new InvalidDataException($"Blender file version {header.FileVersion} is not supported (2.80 or newer is required).");

        // First pass: block headers (the schema is needed to interpret them, but not to find them).
        var blocks = new List<BlendBlock>();
        var pos = header.HeaderSize;
        var ownerIndex = -1;
        BlendBlock? dna = null;
        while (true)
        {
            // LargeBHead8 is 32 bytes, SmallBHead8 is 24, BHead4 is 20.
            var bhSize = header.FormatVersion >= 1 ? 32 : (header.PointerSize == 8 ? 24 : 20);
            if (pos + bhSize > data.Length) throw new InvalidDataException("Truncated block header.");

            int code, sdnaNr;
            ulong old;
            long len, nr;
            var s = new ReadOnlySpan<byte>(data, pos, bhSize);
            if (header.FormatVersion >= 1)
            {
                // LargeBHead8: code, SDNAnr, old (u64), len (i64), nr (i64)
                code = ReadInt32(s, 0, false);
                sdnaNr = ReadInt32(s, 4, false);
                old = BinaryPrimitives.ReadUInt64LittleEndian(s.Slice(8));
                len = BinaryPrimitives.ReadInt64LittleEndian(s.Slice(16));
                nr = BinaryPrimitives.ReadInt64LittleEndian(s.Slice(24));
            }
            else if (header.PointerSize == 8)
            {
                // SmallBHead8: code, len, old (u64), SDNAnr, nr
                code = ReadInt32(s, 0, header.BigEndian);
                len = ReadInt32(s, 4, header.BigEndian);
                old = header.BigEndian ? BinaryPrimitives.ReadUInt64BigEndian(s.Slice(8)) : BinaryPrimitives.ReadUInt64LittleEndian(s.Slice(8));
                sdnaNr = ReadInt32(s, 16, header.BigEndian);
                nr = ReadInt32(s, 20, header.BigEndian);
            }
            else
            {
                // BHead4: code, len, old (u32), SDNAnr, nr
                code = ReadInt32(s, 0, header.BigEndian);
                len = ReadInt32(s, 4, header.BigEndian);
                old = (uint)ReadInt32(s, 8, header.BigEndian);
                sdnaNr = ReadInt32(s, 12, header.BigEndian);
                nr = ReadInt32(s, 16, header.BigEndian);
            }

            var codeText = CodeToString(code);
            if (codeText == "ENDB") break;
            if (len < 0 || pos + bhSize + len > data.Length) throw new InvalidDataException("Block exceeds file size.");

            var isId = codeText.Length <= 2 && codeText.Length > 0;
            if (isId) ownerIndex = blocks.Count;
            else if (codeText != "DATA") ownerIndex = -1;
            var block = new BlendBlock
            {
                Code = codeText,
                SdnaIndex = sdnaNr,
                OldPointer = old,
                Length = len,
                Count = nr,
                DataOffset = pos + bhSize,
                OwnerIndex = isId ? blocks.Count : ownerIndex,
                IsId = isId,
            };
            blocks.Add(block);
            if (codeText == "DNA1") dna = block;
            pos += bhSize + (int)len;
        }

        if (dna == null) throw new InvalidDataException("DNA1 block is missing.");
        var sdna = Sdna.Parse(data, dna.DataOffset, (int)dna.Length, header.BigEndian, header.PointerSize);
        var file = new BlendFile(data, header, sdna);
        foreach (var b in blocks)
        {
            file._blocks.Add(b);
            if (b.OldPointer == 0) continue;
            if (file._firstByPointer.TryAdd(b.OldPointer, b)) continue;
            if (!file._duplicatesByPointer.TryGetValue(b.OldPointer, out var list))
            {
                list = new List<BlendBlock> { file._firstByPointer[b.OldPointer] };
                file._duplicatesByPointer.Add(b.OldPointer, list);
            }
            list.Add(b);
        }
        return file;
    }

    /// <summary>Quick check of the first bytes: true if the data looks like a (possibly compressed) .blend file.</summary>
    public static bool LooksLikeBlend(byte[] raw)
    {
        if (raw.Length >= 7 && raw[0] == 'B' && raw[1] == 'L' && raw[2] == 'E' && raw[3] == 'N' && raw[4] == 'D' && raw[5] == 'E' && raw[6] == 'R') return true;
        return IsGzip(raw) || IsZstd(raw);
    }

    private static bool IsGzip(byte[] d) => d.Length >= 2 && d[0] == 0x1F && d[1] == 0x8B;
    private static bool IsZstd(byte[] d) => d.Length >= 4 && d[0] == 0x28 && d[1] == 0xB5 && d[2] == 0x2F && d[3] == 0xFD;

    private static byte[] Decompress(byte[] raw, out bool wasCompressed)
    {
        wasCompressed = true;
        try
        {
            if (IsGzip(raw))
            {
                using var input = new MemoryStream(raw);
                using var gzip = new GZipStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                gzip.CopyTo(output);
                return output.ToArray();
            }
            if (IsZstd(raw))
            {
                using var input = new MemoryStream(raw);
                using var zstd = new ZstdSharp.DecompressionStream(input);
                using var output = new MemoryStream();
                zstd.CopyTo(output);
                return output.ToArray();
            }
        }
        catch (Exception e) when (e is not InvalidDataException)
        {
            throw new InvalidDataException("Failed to decompress the .blend file: " + e.Message, e);
        }
        wasCompressed = false;
        return raw;
    }

    private static int ReadInt32(ReadOnlySpan<byte> s, int offset, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadInt32BigEndian(s.Slice(offset)) : BinaryPrimitives.ReadInt32LittleEndian(s.Slice(offset));

    private static string CodeToString(int code)
    {
        // The code is 4 characters packed as a | b << 8 | c << 16 | d << 24.
        var sb = new StringBuilder(4);
        for (int i = 0; i < 4; ++i)
        {
            var c = (code >> (8 * i)) & 0xFF;
            if (c != 0) sb.Append((char)c);
        }
        return sb.ToString();
    }

    // ----- raw reads used by BlendStruct -----

    internal bool BigEndian => Header.BigEndian;

    internal short ReadInt16(int offset) => BigEndian ? BinaryPrimitives.ReadInt16BigEndian(Span(offset, 2)) : BinaryPrimitives.ReadInt16LittleEndian(Span(offset, 2));
    internal int ReadInt32(int offset) => BigEndian ? BinaryPrimitives.ReadInt32BigEndian(Span(offset, 4)) : BinaryPrimitives.ReadInt32LittleEndian(Span(offset, 4));
    internal long ReadInt64(int offset) => BigEndian ? BinaryPrimitives.ReadInt64BigEndian(Span(offset, 8)) : BinaryPrimitives.ReadInt64LittleEndian(Span(offset, 8));

    internal float ReadSingle(int offset) => BitConverter.Int32BitsToSingle(ReadInt32(offset));
    internal double ReadDouble(int offset) => BitConverter.Int64BitsToDouble(ReadInt64(offset));

    internal ulong ReadPointer(int offset) => PointerSize == 8 ? (ulong)ReadInt64(offset) : (uint)ReadInt32(offset);

    private ReadOnlySpan<byte> Span(int offset, int length)
    {
        if (offset < 0 || offset + length > Data.Length) throw new InvalidDataException("Read outside of the file.");
        return new ReadOnlySpan<byte>(Data, offset, length);
    }

    // ----- lookup -----

    /// <summary>Finds the block an old pointer refers to. <paramref name="from"/> disambiguates DATA blocks that share an address across IDs.</summary>
    public BlendBlock? ResolvePointer(ulong pointer, BlendBlock? from = null)
    {
        if (pointer == 0) return null;
        if (!_firstByPointer.TryGetValue(pointer, out var first)) return null;
        if (from != null && _duplicatesByPointer.TryGetValue(pointer, out var list))
        {
            foreach (var candidate in list)
                if (candidate.OwnerIndex == from.OwnerIndex) return candidate;
        }
        return first;
    }

    public BlendStruct? StructAt(BlendBlock block, int index = 0)
    {
        if (block.SdnaIndex < 0 || block.SdnaIndex >= Sdna.Structs.Count || index < 0) return null;
        var type = Sdna.Structs[block.SdnaIndex];
        if (type.Size <= 0 || (long)(index + 1) * type.Size > block.Length) return null;
        return new BlendStruct(this, block, block.DataOffset + index * type.Size, type);
    }

    /// <summary>All ID blocks with the given two letter code ("OB", "ME", "MA", "SC", ...).</summary>
    public IEnumerable<BlendStruct> Ids(string code)
    {
        foreach (var b in _blocks)
        {
            if (!b.IsId || b.Code != code) continue;
            var s = StructAt(b);
            if (s.HasValue) yield return s.Value;
        }
    }

    /// <summary>The first block with the given code, as a struct (e.g. "GLOB").</summary>
    public BlendStruct? FirstBlock(string code)
    {
        foreach (var b in _blocks)
            if (b.Code == code) return StructAt(b);
        return null;
    }
}
