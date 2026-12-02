using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Parses the text entity lump: <c>{ "key" "value" ... }</c> blocks.</summary>
internal static class EntityLumpParser
{
    public static List<Dictionary<string, string>> Parse(string text)
    {
        var result = new List<Dictionary<string, string>>();
        Dictionary<string, string>? current = null;
        string? key = null;
        int i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\0') break;
            if (c == '{')
            {
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                key = null;
                ++i;
            }
            else if (c == '}')
            {
                if (current != null) result.Add(current);
                current = null;
                ++i;
            }
            else if (c == '"')
            {
                var sb = new StringBuilder();
                ++i;
                while (i < text.Length && text[i] != '"')
                    sb.Append(text[i++]);
                ++i; // closing quote
                if (current == null) continue;
                if (key == null)
                {
                    key = sb.ToString();
                }
                else
                {
                    current[key] = sb.ToString();
                    key = null;
                }
            }
            else
            {
                ++i;
            }
        }
        return result;
    }

    public static bool TryGetVector3(Dictionary<string, string> entity, string key, out System.Numerics.Vector3 value)
    {
        value = default;
        if (!entity.TryGetValue(key, out var text)) return false;
        var parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (!float.TryParse(parts[0], System.Globalization.NumberStyles.Float, inv, out var x)) return false;
        if (!float.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out var y)) return false;
        if (!float.TryParse(parts[2], System.Globalization.NumberStyles.Float, inv, out var z)) return false;
        value = new System.Numerics.Vector3(x, y, z);
        return true;
    }
}
