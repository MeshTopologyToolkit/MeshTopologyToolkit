using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Off
{
    /// <summary>The raw content of an OFF file, before it becomes a mesh.</summary>
    internal sealed class OffData
    {
        public readonly List<Vector3> Positions = new List<Vector3>();
        public List<Vector3>? Normals;
        public List<Vector2>? TexCoords;
        public List<Vector4>? VertexColors;
        public readonly List<int[]> Faces = new List<int[]>();
        public readonly List<Vector4?> FaceColors = new List<Vector4?>();
    }

    /// <summary>
    /// Reads the OFF (Object File Format) of Geomview: ASCII and binary, with the <c>ST</c> (texture coordinates), <c>C</c> (colours), <c>N</c> (normals),
    /// <c>4</c> (homogeneous coordinates) and <c>n</c> (any number of dimensions) header prefixes. Never throws on malformed data; returns false.
    /// </summary>
    internal static class OffReader
    {
        private const int MaxFaceSize = 1 << 20;

        private struct Header
        {
            public bool TexCoords, Colors, Normals, Homogeneous, NDim, Binary;
        }

        public static bool TryRead(byte[] data, out OffData result)
        {
            result = new OffData();
            int pos = 0;
            if (!TryReadHeaderToken(data, ref pos, out var headerToken, out var headerLine))
                return false;
            if (!TryParseHeader(headerToken, out var header))
                return false;

            // A "BINARY" word on the header line switches to the binary form; its data starts after the end of that line.
            int lookahead = pos;
            if (TryReadHeaderToken(data, ref lookahead, out var next, out var nextLine) && nextLine == headerLine && next == "BINARY")
            {
                header.Binary = true;
                while (lookahead < data.Length && data[lookahead] != '\n') ++lookahead;
                pos = Math.Min(lookahead + 1, data.Length);
            }

            if (header.Binary)
            {
                if (TryReadBinary(data, pos, header, bigEndian: true, out result))
                    return true;
                return TryReadBinary(data, pos, header, bigEndian: false, out result);
            }
            return TryReadAscii(Encoding.UTF8.GetString(data, pos, data.Length - pos), header, out result);
        }

        private static bool TryParseHeader(string token, out Header header)
        {
            header = default;
            if (!token.EndsWith("OFF", StringComparison.Ordinal))
                return false;
            var prefix = token.Substring(0, token.Length - 3);
            int i = 0;
            if (prefix.Substring(i).StartsWith("ST", StringComparison.Ordinal)) { header.TexCoords = true; i += 2; }
            if (i < prefix.Length && prefix[i] == 'C') { header.Colors = true; ++i; }
            if (i < prefix.Length && prefix[i] == 'N') { header.Normals = true; ++i; }
            if (i < prefix.Length && prefix[i] == '4') { header.Homogeneous = true; ++i; }
            if (i < prefix.Length && prefix[i] == 'n') { header.NDim = true; ++i; }
            return i == prefix.Length;
        }

        /// <summary>Reads a whitespace separated word, skipping whitespace and <c>#</c> comments. Returns the line the word is on.</summary>
        private static bool TryReadHeaderToken(byte[] data, ref int pos, out string token, out int line)
        {
            token = "";
            line = 0;
            int currentLine = 0;
            for (int i = 0; i < pos; ++i)
                if (data[i] == '\n') ++currentLine;

            while (pos < data.Length)
            {
                byte b = data[pos];
                if (b == '#')
                {
                    while (pos < data.Length && data[pos] != '\n') ++pos;
                }
                else if (b == '\n')
                {
                    ++currentLine;
                    ++pos;
                }
                else if (b <= ' ')
                {
                    ++pos;
                }
                else
                {
                    break;
                }
            }
            if (pos >= data.Length)
                return false;
            int start = pos;
            while (pos < data.Length && data[pos] > ' ' && data[pos] != '#')
                ++pos;
            token = Encoding.ASCII.GetString(data, start, pos - start);
            line = currentLine;
            return true;
        }

        #region ASCII

        private sealed class Tokens
        {
            public readonly string Text;
            public readonly List<int> Starts = new List<int>();
            public readonly List<int> Lengths = new List<int>();
            public readonly List<int> Lines = new List<int>();
            public int Position;

            public Tokens(string text)
            {
                Text = text;
                int line = 0;
                int i = 0;
                while (i < text.Length)
                {
                    char c = text[i];
                    if (c == '#')
                    {
                        while (i < text.Length && text[i] != '\n') ++i;
                    }
                    else if (c == '\n')
                    {
                        ++line;
                        ++i;
                    }
                    else if (char.IsWhiteSpace(c))
                    {
                        ++i;
                    }
                    else
                    {
                        int start = i;
                        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '#')
                            ++i;
                        Starts.Add(start);
                        Lengths.Add(i - start);
                        Lines.Add(line);
                    }
                }
            }

            public int Count => Starts.Count;

            public bool HasMore => Position < Count;

            public ReadOnlySpan<char> Peek(int index) => Text.AsSpan(Starts[index], Lengths[index]);

            public bool TryInt(out int value)
            {
                value = 0;
                if (!HasMore) return false;
                return int.TryParse(Peek(Position++), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }

            public bool TryFloat(out float value)
            {
                value = 0;
                if (!HasMore) return false;
                return float.TryParse(Peek(Position++), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && !float.IsNaN(value) && !float.IsInfinity(value);
            }

            /// <summary>The number of tokens from the current one to the end of its line.</summary>
            public int RemainingOnLine(int line)
            {
                int n = 0;
                while (Position + n < Count && Lines[Position + n] == line)
                    ++n;
                return n;
            }

            /// <summary>Reads a colour of <paramref name="count"/> (3 or 4) values: floats 0..1, or integers 0..255.</summary>
            public bool TryColor(int count, out Vector4 color)
            {
                color = Vector4.One;
                if (Position + count > Count) return false;
                var values = new float[4] { 0, 0, 0, 1 };
                bool allInts = true;
                float max = 0;
                for (int i = 0; i < count; ++i)
                {
                    var span = Peek(Position);
                    if (span.IndexOfAny('.', 'e', 'E') >= 0) allInts = false;
                    if (!TryFloat(out values[i])) return false;
                    max = Math.Max(max, values[i]);
                }
                // Integers are 0..255; but an all-integer colour that only uses 0 and 1 is read as it is (floats written without a dot).
                if (allInts && max > 1f)
                    for (int i = 0; i < count; ++i) values[i] /= 255f;
                color = new Vector4(values[0], values[1], values[2], count == 4 ? values[3] : 1f);
                return true;
            }
        }

        private static bool TryReadAscii(string text, Header header, out OffData result)
        {
            result = new OffData();
            var t = new Tokens(text);
            int dim = 3;
            if (header.NDim && (!t.TryInt(out dim) || dim < 1 || dim > 64))
                return false;
            int coordCount = dim + (header.Homogeneous ? 1 : 0);

            if (!t.TryInt(out int nv) || !t.TryInt(out int nf) || nv < 0 || nf < 0)
                return false;
            // The number of edges follows on the same line; some writers leave it out.
            if (t.HasMore && t.Lines[t.Position] == t.Lines[t.Position - 1])
                t.Position++;
            if (nv > t.Count || nf > t.Count)
                return false;

            if (header.Normals) result.Normals = new List<Vector3>(nv);
            if (header.TexCoords) result.TexCoords = new List<Vector2>(nv);
            if (header.Colors) result.VertexColors = new List<Vector4>(nv);

            var coords = new float[coordCount];
            var normal = new float[dim];
            for (int v = 0; v < nv; ++v)
            {
                if (!t.HasMore) return false;
                int line = t.Lines[t.Position];
                for (int i = 0; i < coordCount; ++i)
                    if (!t.TryFloat(out coords[i])) return false;
                result.Positions.Add(ToPosition(coords, dim, header.Homogeneous));
                if (header.Normals)
                {
                    for (int i = 0; i < dim; ++i)
                        if (!t.TryFloat(out normal[i])) return false;
                    result.Normals!.Add(new Vector3(normal[0], dim > 1 ? normal[1] : 0, dim > 2 ? normal[2] : 0));
                }
                if (header.Colors)
                {
                    int count = t.RemainingOnLine(line) - (header.TexCoords ? 2 : 0);
                    if (count != 3 && count != 4) count = 4;
                    if (!t.TryColor(count, out var color)) return false;
                    result.VertexColors!.Add(color);
                }
                if (header.TexCoords)
                {
                    if (!t.TryFloat(out float s) || !t.TryFloat(out float tt)) return false;
                    result.TexCoords!.Add(new Vector2(s, tt));
                }
            }

            for (int f = 0; f < nf; ++f)
            {
                if (!t.HasMore) return false;
                int line = t.Lines[t.Position];
                if (!t.TryInt(out int n) || n < 0 || n > MaxFaceSize || t.Position + n > t.Count)
                    return false;
                var indices = new int[n];
                for (int i = 0; i < n; ++i)
                    if (!t.TryInt(out indices[i]) || indices[i] < 0 || indices[i] >= nv) return false;

                // What is left on the line is the colour of the face: RGB or RGBA; a single value is an index into a colour map that is not supported.
                int rest = t.RemainingOnLine(line);
                Vector4? faceColor = null;
                if (rest == 3 || rest == 4)
                {
                    if (!t.TryColor(rest, out var color)) return false;
                    faceColor = color;
                }
                else
                {
                    t.Position += rest;
                }
                result.Faces.Add(indices);
                result.FaceColors.Add(faceColor);
            }
            return true;
        }

        #endregion

        #region Binary

        private sealed class BinaryData
        {
            private readonly byte[] _data;
            private readonly bool _bigEndian;
            public int Position;

            public BinaryData(byte[] data, int position, bool bigEndian)
            {
                _data = data;
                Position = position;
                _bigEndian = bigEndian;
            }

            public int Remaining => _data.Length - Position;

            public bool TryInt(out int value)
            {
                value = 0;
                if (Remaining < 4) return false;
                var span = new ReadOnlySpan<byte>(_data, Position, 4);
                value = _bigEndian ? BinaryPrimitives.ReadInt32BigEndian(span) : BinaryPrimitives.ReadInt32LittleEndian(span);
                Position += 4;
                return true;
            }

            public bool TryFloat(out float value)
            {
                value = 0;
                if (!TryInt(out int bits)) return false;
                value = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }
        }

        private static bool TryReadBinary(byte[] bytes, int start, Header header, bool bigEndian, out OffData result)
        {
            result = new OffData();
            var b = new BinaryData(bytes, start, bigEndian);
            int dim = 3;
            if (header.NDim && (!b.TryInt(out dim) || dim < 1 || dim > 64))
                return false;
            int coordCount = dim + (header.Homogeneous ? 1 : 0);

            if (!b.TryInt(out int nv) || !b.TryInt(out int nf) || !b.TryInt(out _) || nv < 0 || nf < 0)
                return false;
            if ((long)nv * coordCount * 4 > b.Remaining || (long)nf * 4 > b.Remaining)
                return false;

            if (header.Normals) result.Normals = new List<Vector3>(nv);
            if (header.TexCoords) result.TexCoords = new List<Vector2>(nv);
            if (header.Colors) result.VertexColors = new List<Vector4>(nv);

            var coords = new float[coordCount];
            var normal = new float[dim];
            for (int v = 0; v < nv; ++v)
            {
                for (int i = 0; i < coordCount; ++i)
                    if (!b.TryFloat(out coords[i])) return false;
                result.Positions.Add(ToPosition(coords, dim, header.Homogeneous));
                if (header.Normals)
                {
                    for (int i = 0; i < dim; ++i)
                        if (!b.TryFloat(out normal[i])) return false;
                    result.Normals!.Add(new Vector3(normal[0], dim > 1 ? normal[1] : 0, dim > 2 ? normal[2] : 0));
                }
                if (header.Colors)
                {
                    if (!b.TryFloat(out float r) || !b.TryFloat(out float g) || !b.TryFloat(out float bl) || !b.TryFloat(out float a)) return false;
                    result.VertexColors!.Add(new Vector4(r, g, bl, a));
                }
                if (header.TexCoords)
                {
                    if (!b.TryFloat(out float s) || !b.TryFloat(out float t)) return false;
                    result.TexCoords!.Add(new Vector2(s, t));
                }
            }

            for (int f = 0; f < nf; ++f)
            {
                if (!b.TryInt(out int n) || n < 0 || n > MaxFaceSize || (long)n * 4 > b.Remaining)
                    return false;
                var indices = new int[n];
                for (int i = 0; i < n; ++i)
                    if (!b.TryInt(out indices[i]) || indices[i] < 0 || indices[i] >= nv) return false;
                if (!b.TryInt(out int colorCount) || colorCount < 0 || colorCount > 4 || (long)colorCount * 4 > b.Remaining)
                    return false;
                Vector4? faceColor = null;
                if (colorCount >= 3)
                {
                    var c = new float[4] { 0, 0, 0, 1 };
                    for (int i = 0; i < colorCount; ++i)
                        if (!b.TryFloat(out c[i])) return false;
                    faceColor = new Vector4(c[0], c[1], c[2], c[3]);
                }
                else
                {
                    for (int i = 0; i < colorCount; ++i)
                        if (!b.TryInt(out _)) return false;
                }
                result.Faces.Add(indices);
                result.FaceColors.Add(faceColor);
            }
            return true;
        }

        #endregion

        private static Vector3 ToPosition(float[] coords, int dim, bool homogeneous)
        {
            var p = new Vector3(coords[0], dim > 1 ? coords[1] : 0, dim > 2 ? coords[2] : 0);
            if (homogeneous)
            {
                float w = coords[coords.Length - 1];
                if (w != 0 && w != 1)
                    p /= w;
            }
            return p;
        }
    }
}
