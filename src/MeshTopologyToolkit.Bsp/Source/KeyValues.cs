using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// A node of a Valve KeyValues text file (VMT, gameinfo.txt): a key with either a string value or child nodes.
/// Keys are compared case-insensitively.
/// </summary>
internal sealed class KeyValues
{
    private readonly List<KeyValues> _children = new List<KeyValues>();

    public KeyValues(string key) { Key = key; }

    public string Key { get; }

    /// <summary>The value of a leaf node; null for a node with children.</summary>
    public string? Value { get; private set; }

    public IReadOnlyList<KeyValues> Children => _children;

    public bool IsSection => Value == null;

    public KeyValues? Find(string key)
    {
        foreach (var child in _children)
            if (child.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                return child;
        return null;
    }

    public string? GetString(string key) => Find(key)?.Value;

    public bool GetBool(string key)
    {
        var value = GetString(key);
        return value != null && value.Trim() != "0" && value.Trim().Length > 0;
    }

    /// <summary>Parses text into a root node that holds the top level entries as children.</summary>
    public static KeyValues Parse(string text)
    {
        var root = new KeyValues("");
        var pos = 0;
        ParseInto(root, text, ref pos, topLevel: true);
        return root;
    }

    public static KeyValues Parse(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return Parse(reader.ReadToEnd());
    }

    private static void ParseInto(KeyValues node, string text, ref int pos, bool topLevel)
    {
        while (true)
        {
            var key = NextToken(text, ref pos, out var keyQuoted);
            if (key == null) return;
            if (!keyQuoted && key == "}")
            {
                if (topLevel) continue;
                return;
            }

            var value = NextToken(text, ref pos, out var valueQuoted);
            if (value == null) return;
            // Skip platform conditionals like [$X360] that follow a value.
            SkipConditional(text, ref pos);

            if (!valueQuoted && value == "{")
            {
                var child = new KeyValues(key);
                ParseInto(child, text, ref pos, false);
                node._children.Add(child);
            }
            else
            {
                var leaf = new KeyValues(key) { Value = value };
                node._children.Add(leaf);
            }
        }
    }

    private static void SkipConditional(string text, ref int pos)
    {
        var p = pos;
        while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) ++p;
        if (p < text.Length && text[p] == '[')
        {
            var end = text.IndexOf(']', p);
            if (end >= 0) pos = end + 1;
        }
    }

    private static string? NextToken(string text, ref int pos, out bool quoted)
    {
        quoted = false;
        while (pos < text.Length)
        {
            var c = text[pos];
            if (char.IsWhiteSpace(c)) { ++pos; continue; }
            if (c == '/' && pos + 1 < text.Length && text[pos + 1] == '/')
            {
                while (pos < text.Length && text[pos] != '\n') ++pos;
                continue;
            }
            break;
        }
        if (pos >= text.Length) return null;

        if (text[pos] == '"')
        {
            quoted = true;
            ++pos;
            var sb = new StringBuilder();
            while (pos < text.Length && text[pos] != '"')
            {
                if (text[pos] == '\\' && pos + 1 < text.Length && (text[pos + 1] == '"' || text[pos + 1] == '\\'))
                    ++pos;
                sb.Append(text[pos++]);
            }
            ++pos; // closing quote
            return sb.ToString();
        }
        if (text[pos] == '{' || text[pos] == '}')
            return text[pos++].ToString();

        var start = pos;
        while (pos < text.Length && !char.IsWhiteSpace(text[pos]) && text[pos] != '{' && text[pos] != '}' && text[pos] != '"')
            ++pos;
        return text.Substring(start, pos - start);
    }
}
