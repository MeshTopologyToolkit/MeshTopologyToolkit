using System.Globalization;
using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Tokenizer for the idTech 4 text formats (.proc, .map, .mtr, .def): words, quoted strings, numbers, the punctuation characters { } ( ) [ ] , and
/// the comments "// ..." and "/* ... */". A quoted string is returned without the quotes.
/// </summary>
internal sealed class IdLexer
{
    private readonly string _text;
    private int _pos;
    private int _peekPos = -1;
    private string? _peekToken;
    private bool _peekQuoted;
    private int _peekEnd;

    public IdLexer(string text)
    {
        _text = text;
    }

    public bool AtEnd
    {
        get
        {
            SkipWhitespace(ref _pos);
            return _pos >= _text.Length;
        }
    }

    /// <summary>Line number of the current position (for error messages).</summary>
    public int Line
    {
        get
        {
            var line = 1;
            for (int i = 0; i < _pos && i < _text.Length; ++i)
                if (_text[i] == '\n') ++line;
            return line;
        }
    }

    private void SkipWhitespace(ref int pos)
    {
        while (pos < _text.Length)
        {
            var c = _text[pos];
            if (c <= ' ')
            {
                ++pos;
            }
            else if (c == '/' && pos + 1 < _text.Length && _text[pos + 1] == '/')
            {
                while (pos < _text.Length && _text[pos] != '\n') ++pos;
            }
            else if (c == '/' && pos + 1 < _text.Length && _text[pos + 1] == '*')
            {
                var end = _text.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = end < 0 ? _text.Length : end + 2;
            }
            else
            {
                break;
            }
        }
    }

    private string? Scan(int start, out int end, out bool quoted)
    {
        var pos = start;
        SkipWhitespace(ref pos);
        quoted = false;
        end = pos;
        if (pos >= _text.Length) return null;
        var c = _text[pos];
        if (c == '"')
        {
            quoted = true;
            var close = _text.IndexOf('"', pos + 1);
            if (close < 0) close = _text.Length;
            end = Math.Min(close + 1, _text.Length);
            return _text.Substring(pos + 1, close - pos - 1);
        }
        if (c == '{' || c == '}' || c == '(' || c == ')' || c == '[' || c == ']' || c == ',')
        {
            end = pos + 1;
            return c.ToString();
        }
        var s = pos;
        while (pos < _text.Length)
        {
            c = _text[pos];
            if (c <= ' ' || c == '{' || c == '}' || c == '(' || c == ')' || c == '[' || c == ']' || c == ',' || c == '"') break;
            if (c == '/' && pos + 1 < _text.Length && (_text[pos + 1] == '/' || _text[pos + 1] == '*')) break;
            ++pos;
        }
        end = pos;
        return _text.Substring(s, pos - s);
    }

    public string? Peek(out bool quoted)
    {
        if (_peekPos != _pos)
        {
            _peekToken = Scan(_pos, out _peekEnd, out _peekQuoted);
            _peekPos = _pos;
        }
        quoted = _peekQuoted;
        return _peekToken;
    }

    public string? Peek() => Peek(out _);

    public string? Next() => Next(out _);

    public string? Next(out bool quoted)
    {
        var token = Peek(out quoted);
        if (token != null) _pos = _peekEnd;
        return token;
    }

    /// <summary>Consumes the next token if it equals <paramref name="expected"/> (case insensitive, unquoted).</summary>
    public bool TryConsume(string expected)
    {
        var token = Peek(out var quoted);
        if (token == null || quoted || !string.Equals(token, expected, StringComparison.OrdinalIgnoreCase)) return false;
        _pos = _peekEnd;
        return true;
    }

    public void Expect(string expected)
    {
        if (!TryConsume(expected)) throw new InvalidDataException($"Line {Line}: expected '{expected}' but found '{Peek() ?? "end of file"}'.");
    }

    public string NextString()
    {
        var token = Next();
        if (token == null) throw new InvalidDataException("Unexpected end of file.");
        return token;
    }

    public int NextInt()
    {
        var token = NextString();
        if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return (int)f;
        throw new InvalidDataException($"Line {Line}: expected an integer but found '{token}'.");
    }

    public float NextFloat()
    {
        var token = NextString();
        if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
        throw new InvalidDataException($"Line {Line}: expected a number but found '{token}'.");
    }

    /// <summary>Reads "( a b c ... )".</summary>
    public float[] NextVector(int count)
    {
        Expect("(");
        var v = new float[count];
        for (int i = 0; i < count; ++i) v[i] = NextFloat();
        Expect(")");
        return v;
    }

    public Vector3 NextVector3()
    {
        var v = NextVector(3);
        return new Vector3(v[0], v[1], v[2]);
    }

    /// <summary>Skips a braced section; the opening brace is the next token.</summary>
    public void SkipBracedSection()
    {
        Expect("{");
        var depth = 1;
        while (depth > 0)
        {
            var token = Next(out var quoted);
            if (token == null) throw new InvalidDataException("Unexpected end of file in a braced section.");
            if (quoted) continue;
            if (token == "{") ++depth;
            else if (token == "}") --depth;
        }
    }
}
