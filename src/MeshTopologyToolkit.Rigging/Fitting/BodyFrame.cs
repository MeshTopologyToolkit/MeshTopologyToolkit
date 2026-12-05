using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>
/// The axes of a character in the space of its mesh: which way is its left, up and forward. The rig templates stand in the frame
/// left = +X, up = +Y, forward = +Z; a mesh that faces another way (AI generators often face +X) is brought into that frame before it is fitted.
/// </summary>
public readonly struct BodyFrame
{
    public BodyFrame(Vector3 left, Vector3 up, Vector3 forward)
    {
        Left = left;
        Up = up;
        Forward = forward;
    }

    /// <summary>The character's left, unit length.</summary>
    public Vector3 Left { get; }

    /// <summary>Up, unit length.</summary>
    public Vector3 Up { get; }

    /// <summary>The way the character faces, unit length.</summary>
    public Vector3 Forward { get; }

    /// <summary>The frame of the templates: left +X, up +Y, forward +Z.</summary>
    public static BodyFrame Identity => new BodyFrame(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>Mesh space to template space.</summary>
    public Vector3 ToCanonical(Vector3 p) => new Vector3(Vector3.Dot(p, Left), Vector3.Dot(p, Up), Vector3.Dot(p, Forward));

    /// <summary>Template space to mesh space.</summary>
    public Vector3 ToMesh(Vector3 c) => Left * c.X + Up * c.Y + Forward * c.Z;

    /// <summary>The rotation that takes template-space vectors to mesh space (row-vector convention): row 0 is the left axis, row 1 up, row 2 forward.</summary>
    public Matrix4x4 CanonicalToMesh => new Matrix4x4(
        Left.X, Left.Y, Left.Z, 0f,
        Up.X, Up.Y, Up.Z, 0f,
        Forward.X, Forward.Y, Forward.Z, 0f,
        0f, 0f, 0f, 1f);

    /// <summary>
    /// Works out the frame of an upright character (up is +Y) from cuts of its mesh: the lateral axis is the main horizontal direction of the outline
    /// of the upper body (the arms make it the widest), the forward side is the one the feet reach out to from the ankles.
    /// </summary>
    public static BodyFrame Detect(MeshSlicer slicer, ICollection<string>? warnings = null)
    {
        float y0 = slicer.Min.Y, h = slicer.Max.Y - slicer.Min.Y;
        if (slicer.Positions.Count == 0 || h <= 0f)
            throw new ArgumentException("The mesh is empty or flat", nameof(slicer));

        // The horizontal covariance of the outline of the upper body, in cuts between 55% and 85% of the height.
        double total = 0, sx = 0, sz = 0, sxx = 0, szz = 0, sxz = 0;
        for (int i = 0; i < 30; ++i)
        {
            foreach (var region in slicer.SliceHorizontal(y0 + h * (0.55f + 0.30f * (i + 0.5f) / 30f)))
            {
                foreach (var (a, b) in region.Segments)
                {
                    var m = (a + b) * 0.5f;
                    double w = Vector3.Distance(a, b);
                    total += w;
                    sx += w * m.X; sz += w * m.Z;
                    sxx += w * m.X * m.X; szz += w * m.Z * m.Z; sxz += w * m.X * m.Z;
                }
            }
        }
        if (total <= 0)
        {
            warnings?.Add("The upper body has no outline to find the lateral axis from; assuming the mesh is already in the template frame.");
            return Identity;
        }
        double mx = sx / total, mz = sz / total;
        double cxx = sxx / total - mx * mx, czz = szz / total - mz * mz, cxz = sxz / total - mx * mz;
        // The major axis of the 2D covariance.
        double angle = 0.5 * Math.Atan2(2 * cxz, cxx - czz);
        var lateral = new Vector3((float)Math.Cos(angle), 0f, (float)Math.Sin(angle));
        var depth = new Vector3(-lateral.Z, 0f, lateral.X);

        // The forward side: the feet reach out from the ankles towards the toes more than back to the heels.
        float footMin = float.MaxValue, footMax = float.MinValue;
        foreach (float rel in new[] { 0.01f, 0.025f, 0.04f })
        {
            foreach (var region in slicer.SliceHorizontal(y0 + h * rel))
            {
                foreach (var (a, b) in region.Segments)
                {
                    float da = Vector3.Dot(a, depth), db = Vector3.Dot(b, depth);
                    footMin = Math.Min(footMin, Math.Min(da, db));
                    footMax = Math.Max(footMax, Math.Max(da, db));
                }
            }
        }
        double ankleSum = 0, ankleWeight = 0;
        for (int i = 0; i < 6; ++i)
        {
            foreach (var region in slicer.SliceHorizontal(y0 + h * (0.07f + 0.05f * (i + 0.5f) / 6f)))
            {
                foreach (var (a, b) in region.Segments)
                {
                    double w = Vector3.Distance(a, b);
                    ankleSum += w * Vector3.Dot((a + b) * 0.5f, depth);
                    ankleWeight += w;
                }
            }
        }

        float sign = 1f;
        if (ankleWeight > 0 && footMax > footMin)
        {
            float ankle = (float)(ankleSum / ankleWeight);
            float toe = footMax - ankle;
            float heel = ankle - footMin;
            if (Math.Abs(toe - heel) < 0.01f * h)
                warnings?.Add("The feet do not show clearly which way the character faces; assuming the +Z side of the depth axis.");
            sign = toe >= heel ? 1f : -1f;
        }
        else
        {
            warnings?.Add("Could not find the feet to tell which way the character faces.");
        }

        var forward = depth * sign;
        var up = Vector3.UnitY;
        var left = Vector3.Normalize(Vector3.Cross(up, forward));
        return new BodyFrame(left, up, forward);
    }
}
