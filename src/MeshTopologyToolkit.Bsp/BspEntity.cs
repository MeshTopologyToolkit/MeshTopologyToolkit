using System.Globalization;
using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>One entity of the BSP entity lump: a class name and its key/value pairs (point entities, brush entities and the world).</summary>
public sealed class BspEntity
{
    private readonly Dictionary<string, string> _properties;

    internal BspEntity(Dictionary<string, string> properties)
    {
        _properties = properties;
    }

    /// <summary>The "classname" value, or an empty string.</summary>
    public string ClassName => _properties.TryGetValue("classname", out var value) ? value : "";

    /// <summary>All key/value pairs. Keys are compared case-insensitively.</summary>
    public IReadOnlyDictionary<string, string> Properties => _properties;

    /// <summary>The model number of a brush entity ("model" "*N" gives N), or null for point entities.</summary>
    public int? ModelIndex
    {
        get
        {
            if (!_properties.TryGetValue("model", out var model) || !model.StartsWith("*", StringComparison.Ordinal)) return null;
            return int.TryParse(model.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index) ? index : null;
        }
    }

    /// <summary>The "origin" in map units, or zero.</summary>
    public Vector3 Origin => TryGetVector3("origin", out var value) ? value : Vector3.Zero;

    /// <summary>The "angle" in degrees, or null. Quake uses -1 for up and -2 for down on doors and platforms.</summary>
    public float? Angle => TryGetFloat("angle", out var value) ? value : null;

    /// <summary>The "spawnflags" bit field, or zero.</summary>
    public int SpawnFlags => TryGetInt("spawnflags", out var value) ? value : 0;

    public string? GetString(string key) => _properties.TryGetValue(key, out var value) ? value : null;

    public bool TryGetFloat(string key, out float value)
    {
        value = 0;
        return _properties.TryGetValue(key, out var text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Reads an integer; a value written as a float ("2.0") is accepted and truncated, which is what Quake's atoi/atof tools do.</summary>
    public bool TryGetInt(string key, out int value)
    {
        value = 0;
        if (!_properties.TryGetValue(key, out var text)) return false;
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return false;
        value = (int)f;
        return true;
    }

    public bool TryGetVector3(string key, out Vector3 value) => EntityLumpParser.TryGetVector3(_properties, key, out value);

    /// <summary>Parses the text of an entity lump.</summary>
    public static IReadOnlyList<BspEntity> Parse(string entityLump)
    {
        var result = new List<BspEntity>();
        foreach (var properties in EntityLumpParser.Parse(entityLump ?? ""))
            result.Add(new BspEntity(properties));
        return result;
    }

    public override string ToString() => ModelIndex is { } model ? $"{ClassName} *{model}" : ClassName;
}
