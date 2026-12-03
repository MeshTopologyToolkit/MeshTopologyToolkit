using System.Globalization;
using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>An entity of a Doom 3 map: a set of key/value pairs ("classname", "name", "origin", "model", ...).</summary>
public sealed class Doom3Entity
{
    public Doom3Entity(IReadOnlyDictionary<string, string> properties)
    {
        Properties = properties;
    }

    public IReadOnlyDictionary<string, string> Properties { get; }

    public string ClassName => GetString("classname");

    public string Name => GetString("name");

    public Vector3 Origin => TryGetVector3("origin", out var v) ? v : Vector3.Zero;

    public string GetString(string key, string defaultValue = "") => Properties.TryGetValue(key, out var v) ? v : defaultValue;

    public bool TryGetFloat(string key, out float value)
    {
        value = 0;
        return Properties.TryGetValue(key, out var s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public bool TryGetInt(string key, out int value)
    {
        value = 0;
        return Properties.TryGetValue(key, out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    public bool TryGetVector3(string key, out Vector3 value)
    {
        value = Vector3.Zero;
        if (!TryGetFloats(key, 3, out var f)) return false;
        value = new Vector3(f[0], f[1], f[2]);
        return true;
    }

    /// <summary>The orientation of the entity as a rotation matrix: the "rotation" key (nine numbers) or the "angle" key (yaw in degrees).</summary>
    public Matrix4x4 GetRotation()
    {
        if (TryGetFloats("rotation", 9, out var r))
            return new Matrix4x4(r[0], r[1], r[2], 0, r[3], r[4], r[5], 0, r[6], r[7], r[8], 0, 0, 0, 0, 1);
        if (TryGetFloat("angle", out var angle) && angle != 0f)
        {
            var rad = angle * MathF.PI / 180f;
            var c = MathF.Cos(rad);
            var s = MathF.Sin(rad);
            return new Matrix4x4(c, s, 0, 0, -s, c, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        }
        return Matrix4x4.Identity;
    }

    private bool TryGetFloats(string key, int count, out float[] values)
    {
        values = new float[count];
        if (!Properties.TryGetValue(key, out var s)) return false;
        var parts = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < count) return false;
        for (int i = 0; i < count; ++i)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return false;
        }
        return true;
    }

    public override string ToString() => $"{ClassName} {Name}";

    /// <summary>Reads the entities of a ".map" file. The brush and patch primitives are skipped; the geometry of a map comes from its proc file.</summary>
    public static List<Doom3Entity> ParseMap(string text)
    {
        var lexer = new IdLexer(text);
        var entities = new List<Doom3Entity>();
        if (lexer.TryConsume("Version")) lexer.Next();
        while (!lexer.AtEnd)
        {
            lexer.Expect("{");
            var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (true)
            {
                var token = lexer.Peek(out var quoted);
                if (token == null) throw new InvalidDataException("Unexpected end of the map file.");
                if (!quoted && token == "}") { lexer.Next(); break; }
                if (!quoted && token == "{") { lexer.SkipBracedSection(); continue; }
                var key = lexer.NextString();
                var value = lexer.NextString();
                properties[key] = value;
            }
            entities.Add(new Doom3Entity(properties));
        }
        return entities;
    }
}
