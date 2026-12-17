using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Marks a public property of a <see cref="PrimitiveParams"/> record as an editable parameter with its range.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ParamAttribute : Attribute
{
    public ParamAttribute(double min, double max, double step = 0.1)
    {
        Min = min;
        Max = max;
        Step = step;
    }

    public double Min { get; }

    public double Max { get; }

    public double Step { get; }
}

public enum ParamKind { Float, Int, Bool }

/// <summary>An editable parameter of a primitive, for building a parameter panel from data.</summary>
public sealed record ParamDescriptor(string Name, ParamKind Kind, double Min, double Max, double Step);

/// <summary>
/// The parameters of a parametric primitive (Box, Cylinder...). Records are immutable; <see cref="WithValue"/> returns a changed copy.
/// All shapes stand on the Y = 0 plane with the center of their base at the origin, Y up.
/// </summary>
public abstract record PrimitiveParams
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo[]> PropertyCache = new();

    /// <summary>Stable identifier used in files, e.g. "box".</summary>
    public abstract string Kind { get; }

    public abstract string DisplayName { get; }

    /// <summary>The primitives the Create panel offers, in display order.</summary>
    public static IReadOnlyList<PrimitiveParams> Defaults { get; } = new PrimitiveParams[]
    {
        new BoxParams(), new PlaneParams(), new CylinderParams(), new ConeParams(), new SphereParams(),
        new GeoSphereParams(), new TubeParams(), new TorusParams(), new PyramidParams(),
    };

    public static PrimitiveParams? CreateDefault(string kind) => Defaults.FirstOrDefault(p => p.Kind == kind);

    private PropertyInfo[] Properties => PropertyCache.GetOrAdd(GetType(), t =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetCustomAttribute<ParamAttribute>() != null).ToArray());

    public IReadOnlyList<ParamDescriptor> Describe()
    {
        var result = new List<ParamDescriptor>();
        foreach (var p in Properties)
        {
            var a = p.GetCustomAttribute<ParamAttribute>()!;
            var kind = p.PropertyType == typeof(bool) ? ParamKind.Bool : p.PropertyType == typeof(int) ? ParamKind.Int : ParamKind.Float;
            result.Add(new ParamDescriptor(p.Name, kind, a.Min, a.Max, a.Step));
        }
        return result;
    }

    /// <summary>The value of a parameter; booleans are 0 or 1.</summary>
    public double GetValue(string name)
    {
        var p = Find(name);
        var v = p.GetValue(this)!;
        return v switch { bool b => b ? 1.0 : 0.0, int i => i, float f => f, _ => Convert.ToDouble(v, CultureInfo.InvariantCulture) };
    }

    /// <summary>A copy with one parameter changed; the value is clamped to the range of the parameter.</summary>
    public PrimitiveParams WithValue(string name, double value)
    {
        var p = Find(name);
        var a = p.GetCustomAttribute<ParamAttribute>()!;
        if (!double.IsFinite(value))
            value = a.Min;
        value = Math.Clamp(value, a.Min, a.Max);
        var copy = (PrimitiveParams)MemberwiseClone();
        // Separate branches: a conditional expression would promote the int to a float.
        if (p.PropertyType == typeof(bool))
            p.SetValue(copy, value >= 0.5);
        else if (p.PropertyType == typeof(int))
            p.SetValue(copy, (int)Math.Round(value));
        else
            p.SetValue(copy, (float)value);
        return copy;
    }

    /// <summary>All parameter values by name, for saving.</summary>
    public IReadOnlyDictionary<string, double> Values => Properties.ToDictionary(p => p.Name, p => GetValue(p.Name));

    /// <summary>A primitive of <paramref name="kind"/> with the given values; unknown names are ignored, missing ones keep their defaults. Null for an unknown kind.</summary>
    public static PrimitiveParams? FromValues(string kind, IReadOnlyDictionary<string, double> values)
    {
        var result = CreateDefault(kind);
        if (result == null)
            return null;
        foreach (var (name, value) in values)
            if (result.Properties.Any(p => p.Name == name))
                result = result.WithValue(name, value);
        return result;
    }

    private PropertyInfo Find(string name) =>
        Properties.FirstOrDefault(p => p.Name == name) ?? throw new ArgumentException($"{DisplayName} has no parameter {name}.", nameof(name));
}

public sealed record BoxParams : PrimitiveParams
{
    public override string Kind => "box";
    public override string DisplayName => "Box";
    [Param(0.001, 10000)] public float Width { get; init; } = 1f;
    [Param(0.001, 10000)] public float Depth { get; init; } = 1f;
    [Param(0.001, 10000)] public float Height { get; init; } = 1f;
    [Param(1, 100, 1)] public int WidthSegs { get; init; } = 1;
    [Param(1, 100, 1)] public int DepthSegs { get; init; } = 1;
    [Param(1, 100, 1)] public int HeightSegs { get; init; } = 1;
}

public sealed record PlaneParams : PrimitiveParams
{
    public override string Kind => "plane";
    public override string DisplayName => "Plane";
    [Param(0.001, 10000)] public float Width { get; init; } = 1f;
    [Param(0.001, 10000)] public float Depth { get; init; } = 1f;
    [Param(1, 100, 1)] public int WidthSegs { get; init; } = 1;
    [Param(1, 100, 1)] public int DepthSegs { get; init; } = 1;
}

public sealed record CylinderParams : PrimitiveParams
{
    public override string Kind => "cylinder";
    public override string DisplayName => "Cylinder";
    [Param(0.001, 10000)] public float Radius { get; init; } = 0.5f;
    [Param(0.001, 10000)] public float Height { get; init; } = 1f;
    [Param(1, 100, 1)] public int HeightSegs { get; init; } = 1;
    [Param(1, 50, 1)] public int CapSegs { get; init; } = 1;
    [Param(3, 200, 1)] public int Sides { get; init; } = 12;
    [Param(0, 1, 1)] public bool Smooth { get; init; } = true;
}

public sealed record ConeParams : PrimitiveParams
{
    public override string Kind => "cone";
    public override string DisplayName => "Cone";
    [Param(0, 10000)] public float Radius1 { get; init; } = 0.5f;
    [Param(0, 10000)] public float Radius2 { get; init; }
    [Param(0.001, 10000)] public float Height { get; init; } = 1f;
    [Param(1, 100, 1)] public int HeightSegs { get; init; } = 1;
    [Param(1, 50, 1)] public int CapSegs { get; init; } = 1;
    [Param(3, 200, 1)] public int Sides { get; init; } = 12;
    [Param(0, 1, 1)] public bool Smooth { get; init; } = true;
}

public sealed record SphereParams : PrimitiveParams
{
    public override string Kind => "sphere";
    public override string DisplayName => "Sphere";
    [Param(0.001, 10000)] public float Radius { get; init; } = 0.5f;
    [Param(3, 200, 1)] public int Segments { get; init; } = 12;
    [Param(0, 1, 1)] public bool Smooth { get; init; } = true;
}

public sealed record GeoSphereParams : PrimitiveParams
{
    public override string Kind => "geosphere";
    public override string DisplayName => "GeoSphere";
    [Param(0.001, 10000)] public float Radius { get; init; } = 0.5f;
    [Param(1, 32, 1)] public int Segments { get; init; } = 2;
    [Param(0, 1, 1)] public bool Smooth { get; init; } = true;
}

public sealed record TubeParams : PrimitiveParams
{
    public override string Kind => "tube";
    public override string DisplayName => "Tube";
    [Param(0.001, 10000)] public float Radius1 { get; init; } = 0.5f;
    [Param(0.001, 10000)] public float Radius2 { get; init; } = 0.35f;
    [Param(0.001, 10000)] public float Height { get; init; } = 1f;
    [Param(1, 100, 1)] public int HeightSegs { get; init; } = 1;
    [Param(1, 50, 1)] public int CapSegs { get; init; } = 1;
    [Param(3, 200, 1)] public int Sides { get; init; } = 12;
    [Param(0, 1, 1)] public bool Smooth { get; init; } = true;
}

public sealed record TorusParams : PrimitiveParams
{
    public override string Kind => "torus";
    public override string DisplayName => "Torus";
    [Param(0.001, 10000)] public float Radius1 { get; init; } = 0.4f;
    [Param(0.001, 10000)] public float Radius2 { get; init; } = 0.1f;
    [Param(3, 200, 1)] public int Segments { get; init; } = 12;
    [Param(3, 100, 1)] public int Sides { get; init; } = 8;
    [Param(0, 1, 1)] public bool Smooth { get; init; } = true;
}

public sealed record PyramidParams : PrimitiveParams
{
    public override string Kind => "pyramid";
    public override string DisplayName => "Pyramid";
    [Param(0.001, 10000)] public float Width { get; init; } = 1f;
    [Param(0.001, 10000)] public float Depth { get; init; } = 1f;
    [Param(0.001, 10000)] public float Height { get; init; } = 1f;
    [Param(1, 100, 1)] public int WidthSegs { get; init; } = 1;
    [Param(1, 100, 1)] public int DepthSegs { get; init; } = 1;
    [Param(1, 100, 1)] public int HeightSegs { get; init; } = 1;
}
