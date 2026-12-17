using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Order in which the three axis rotations of an Euler triple are applied to a point (first axis first).</summary>
public enum EulerOrder
{
    XYZ,
    XZY,
    YXZ,
    YZX,
    ZXY,
    ZYX,
}

/// <summary>
/// How a document is shown to the user and exported: which axis is up, the handedness, the unit and the Euler order.
/// The geometry itself always lives in the canonical space (glTF: X right, Y up, Z toward the viewer, right handed, meters).
/// Every display axis is a signed canonical axis, so switching the convention never touches the geometry.
/// </summary>
public sealed class CoordinateConvention : IEquatable<CoordinateConvention>
{
    /// <summary>Y up, left handed, Euler Z then X then Y, meters.</summary>
    public static readonly CoordinateConvention Unity = new("Unity", new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, -1), EulerOrder.ZXY, 1f, upAxis: 1);

    /// <summary>Z up, right handed, Euler X then Y then Z, meters.</summary>
    public static readonly CoordinateConvention Max3ds = new("3ds Max", new Vector3(1, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, 0), EulerOrder.XYZ, 1f, upAxis: 2);

    /// <summary>Z up, right handed, Euler X then Y then Z, meters.</summary>
    public static readonly CoordinateConvention Blender = new("Blender", new Vector3(1, 0, 0), new Vector3(0, 0, -1), new Vector3(0, 1, 0), EulerOrder.XYZ, 1f, upAxis: 2);

    /// <summary>Y up, right handed, meters. The canonical space itself.</summary>
    public static readonly CoordinateConvention GlTF = new("glTF", new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1), EulerOrder.XYZ, 1f, upAxis: 1);

    /// <summary>Z up, left handed (X forward, Y right), centimeters. The Euler order is an approximation of Unreal's pitch/yaw/roll.</summary>
    public static readonly CoordinateConvention Unreal = new("Unreal", new Vector3(0, 0, -1), new Vector3(1, 0, 0), new Vector3(0, 1, 0), EulerOrder.XYZ, 100f, upAxis: 2);

    public static IReadOnlyList<CoordinateConvention> Presets { get; } = new[] { Unity, Max3ds, Blender, GlTF, Unreal };

    // _axes[i] is the canonical-space direction display axis i points along, so display[i] = dot(_axes[i], canonical).
    private readonly Vector3[] _axes;

    /// <param name="displayX">The canonical direction (a signed unit axis) of the display X axis.</param>
    /// <param name="displayY">The canonical direction of the display Y axis.</param>
    /// <param name="displayZ">The canonical direction of the display Z axis.</param>
    public CoordinateConvention(string name, Vector3 displayX, Vector3 displayY, Vector3 displayZ, EulerOrder eulerOrder, float unitScale, int upAxis)
    {
        if (!IsSignedAxis(displayX) || !IsSignedAxis(displayY) || !IsSignedAxis(displayZ))
            throw new ArgumentException("Every display axis must be a signed canonical axis.");
        if (MathF.Abs(Determinant(displayX, displayY, displayZ)) < 0.5f)
            throw new ArgumentException("The display axes must be distinct.");
        if (unitScale <= 0f)
            throw new ArgumentOutOfRangeException(nameof(unitScale));
        if (upAxis < 0 || upAxis > 2)
            throw new ArgumentOutOfRangeException(nameof(upAxis));
        var axes = new[] { displayX, displayY, displayZ };
        // Every named view and the grid assume that up is canonical +Y; a convention only relabels the axes.
        if (axes[upAxis] != Vector3.UnitY)
            throw new ArgumentException("The up axis must point along canonical +Y.", nameof(upAxis));
        Name = name;
        _axes = axes;
        EulerOrder = eulerOrder;
        UnitScale = unitScale;
        UpAxis = upAxis;
        IsLeftHanded = Determinant(displayX, displayY, displayZ) < 0f;
    }

    public string Name { get; }

    /// <summary>The same axes with another display unit (1 = meters, 100 = centimeters, 1000 = millimeters); for showing values only.</summary>
    public CoordinateConvention WithUnitScale(float unitScale) =>
        new(Name, AxisDirection(0), AxisDirection(1), AxisDirection(2), EulerOrder, unitScale, UpAxis);

    /// <summary>Display units per canonical meter.</summary>
    public float UnitScale { get; }

    public EulerOrder EulerOrder { get; }

    /// <summary>Index (0..2) of the display axis that points up.</summary>
    public int UpAxis { get; }

    public bool IsLeftHanded { get; }

    /// <summary>Canonical-space direction of the display axis (0 = X, 1 = Y, 2 = Z).</summary>
    public Vector3 AxisDirection(int displayAxis) => _axes[displayAxis];

    public Vector3 ToDisplayDirection(Vector3 canonical) => new(Vector3.Dot(_axes[0], canonical), Vector3.Dot(_axes[1], canonical), Vector3.Dot(_axes[2], canonical));

    public Vector3 FromDisplayDirection(Vector3 display) => _axes[0] * display.X + _axes[1] * display.Y + _axes[2] * display.Z;

    public Vector3 ToDisplayPosition(Vector3 canonical) => ToDisplayDirection(canonical) * UnitScale;

    public Vector3 FromDisplayPosition(Vector3 display) => FromDisplayDirection(display / UnitScale);

    /// <summary>Scale factors do not change sign or unit when the axes are permuted, so only the permutation applies.</summary>
    public Vector3 ToDisplayScale(Vector3 canonical) => Vector3.Abs(ToDisplayDirection(canonical));

    public Vector3 FromDisplayScale(Vector3 display) => Vector3.Abs(FromDisplayDirection(display));

    /// <summary>Euler angles in degrees of a canonical rotation as this convention shows it.</summary>
    public Vector3 ToDisplayEuler(Quaternion canonicalRotation)
    {
        var m = ToMatrix(canonicalRotation);
        var basis = Basis();
        var display = Multiply(Multiply(basis, m), Transpose(basis));
        return ToEuler(display, EulerOrder) * (180f / MathF.PI);
    }

    /// <summary>The canonical rotation of Euler angles in degrees typed in this convention.</summary>
    public Quaternion FromDisplayEuler(Vector3 degrees)
    {
        var display = FromEuler(degrees * (MathF.PI / 180f), EulerOrder);
        var basis = Basis();
        var canonical = Multiply(Multiply(Transpose(basis), display), basis);
        return FromMatrix(canonical);
    }

    /// <summary>
    /// The export transform: canonical data becomes this convention's data (axes, unit, and flipped faces when the handedness changes).
    /// </summary>
    public SpaceTransform ToExportTransform()
    {
        // SpaceTransform rows are the images of the canonical basis vectors.
        var rotation = SpaceTransform.CreateMatrix(
            new Vector3(_axes[0].X, _axes[1].X, _axes[2].X),
            new Vector3(_axes[0].Y, _axes[1].Y, _axes[2].Y),
            new Vector3(_axes[0].Z, _axes[1].Z, _axes[2].Z));
        return new SpaceTransform(rotation, UnitScale, flipV: false, flipFaceIndices: IsLeftHanded);
    }

    // ---- 3x3 helpers. Matrices are column-vector, row-major: m[row, col]. ----

    private float[,] Basis()
    {
        var b = new float[3, 3];
        for (int r = 0; r < 3; ++r)
        {
            b[r, 0] = _axes[r].X;
            b[r, 1] = _axes[r].Y;
            b[r, 2] = _axes[r].Z;
        }
        return b;
    }

    private static bool IsSignedAxis(Vector3 v)
    {
        var a = Vector3.Abs(v);
        return MathF.Abs(a.X + a.Y + a.Z - 1f) < 1e-6f && MathF.Abs(a.X * a.Y) + MathF.Abs(a.Y * a.Z) + MathF.Abs(a.X * a.Z) < 1e-6f;
    }

    private static float Determinant(Vector3 x, Vector3 y, Vector3 z) => Vector3.Dot(Vector3.Cross(x, y), z);

    private static float[,] Multiply(float[,] a, float[,] b)
    {
        var r = new float[3, 3];
        for (int i = 0; i < 3; ++i)
            for (int j = 0; j < 3; ++j)
                r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
        return r;
    }

    private static float[,] Transpose(float[,] a)
    {
        var r = new float[3, 3];
        for (int i = 0; i < 3; ++i)
            for (int j = 0; j < 3; ++j)
                r[i, j] = a[j, i];
        return r;
    }

    private static float[,] ToMatrix(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        float x = q.X, y = q.Y, z = q.Z, w = q.W;
        return new float[3, 3]
        {
            { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
            { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
            { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
        };
    }

    private static Quaternion FromMatrix(float[,] m)
    {
        // System.Numerics matrices are row-vector, so the column-vector matrix is transposed.
        var row = new Matrix4x4(m[0, 0], m[1, 0], m[2, 0], 0, m[0, 1], m[1, 1], m[2, 1], 0, m[0, 2], m[1, 2], m[2, 2], 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(row));
    }

    private static float[,] AxisRotation(int axis, float angle)
    {
        float c = MathF.Cos(angle), s = MathF.Sin(angle);
        int a = (axis + 1) % 3, b = (axis + 2) % 3;
        var r = new float[3, 3];
        r[axis, axis] = 1;
        r[a, a] = c;
        r[a, b] = -s;
        r[b, a] = s;
        r[b, b] = c;
        return r;
    }

    private static (int First, int Second, int Third) Axes(EulerOrder order) => order switch
    {
        EulerOrder.XYZ => (0, 1, 2),
        EulerOrder.XZY => (0, 2, 1),
        EulerOrder.YXZ => (1, 0, 2),
        EulerOrder.YZX => (1, 2, 0),
        EulerOrder.ZXY => (2, 0, 1),
        _ => (2, 1, 0),
    };

    /// <summary>R = R_third(c) * R_second(b) * R_first(a): the first axis is applied to a point first.</summary>
    internal static float[,] FromEuler(Vector3 radians, EulerOrder order)
    {
        var (p, q, r) = Axes(order);
        var angles = new[] { radians.X, radians.Y, radians.Z };
        return Multiply(AxisRotation(r, angles[r]), Multiply(AxisRotation(q, angles[q]), AxisRotation(p, angles[p])));
    }

    internal static Vector3 ToEuler(float[,] m, EulerOrder order)
    {
        var (p, q, r) = Axes(order);
        // +1 when (p, q, r) is a cyclic permutation of (0, 1, 2).
        float s = ((q - p + 3) % 3) == 1 ? 1f : -1f;
        float sinB = Math.Clamp(-s * m[r, p], -1f, 1f);
        float b = MathF.Asin(sinB);
        float a, c;
        if (MathF.Abs(sinB) < 0.999999f)
        {
            a = MathF.Atan2(s * m[r, q], m[r, r]);
            c = MathF.Atan2(s * m[q, p], m[p, p]);
        }
        else
        {
            // Gimbal lock: the first and third rotations are about the same line; put everything in the first.
            c = 0f;
            a = MathF.Atan2(-s * m[q, r], m[q, q]);
        }
        var angles = new float[3];
        angles[p] = a;
        angles[q] = b;
        angles[r] = c;
        return new Vector3(angles[0], angles[1], angles[2]);
    }

    public bool Equals(CoordinateConvention? other) =>
        other != null && Name == other.Name && _axes.SequenceEqual(other._axes) && EulerOrder == other.EulerOrder && UnitScale == other.UnitScale && UpAxis == other.UpAxis;

    public override bool Equals(object? obj) => Equals(obj as CoordinateConvention);

    public override int GetHashCode() => HashCode.Combine(Name, _axes[0], _axes[1], _axes[2], EulerOrder, UnitScale);

    public override string ToString() => Name;
}
