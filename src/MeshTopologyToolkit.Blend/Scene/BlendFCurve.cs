namespace MeshTopologyToolkit.Blend;

/// <summary>
/// One Blender F-curve: a function of the frame number made of keyframes (<c>BezTriple</c>). The segment after each key is constant, linear or
/// a cubic Bezier segment defined by the key's right handle and the next key's left handle, the way Blender evaluates them.
/// </summary>
internal sealed class BlendFCurve
{
    private const int InterpolationConstant = 0;
    private const int InterpolationLinear = 1;
    private const int InterpolationBezier = 2;
    private const int FlagMuted = 1 << 4; // FCURVE_MUTED

    private readonly float[] _vec; // 9 floats per key: left handle, key, right handle (x = frame, y = value)
    private readonly byte[] _interpolation;

    private BlendFCurve(string path, int index, float[] vec, byte[] interpolation)
    {
        Path = path;
        Index = index;
        _vec = vec;
        _interpolation = interpolation;
    }

    /// <summary>RNA path of the animated property, e.g. <c>location</c> or <c>pose.bones["Arm"].rotation_quaternion</c>.</summary>
    public string Path { get; }

    /// <summary>Component of the property (0 = X ...).</summary>
    public int Index { get; }

    public int KeyCount => _interpolation.Length;

    public float FirstFrame => KeyCount == 0 ? 0f : KeyFrame(0);

    public float KeyFrame(int i) => _vec[i * 9 + 3];

    public float KeyValue(int i) => _vec[i * 9 + 4];

    /// <summary>Reads an F-curve struct. Returns null for muted or empty curves and curves without Bezier keys (sampled curves are not supported).</summary>
    public static BlendFCurve? Read(BlendStruct fcurve)
    {
        if ((fcurve.GetInt("flag") & FlagMuted) != 0) return null;
        var pathBlock = fcurve.DerefBlock("rna_path");
        if (pathBlock == null) return null;
        var path = BlendMeshData.ReadBlockString(pathBlock, fcurve.File);

        var count = fcurve.GetInt("totvert");
        var keys = fcurve.DerefBlock("bezt");
        var type = fcurve.File.Sdna.FindStruct("BezTriple");
        var vecField = type?.FindField("vec");
        var ipoField = type?.FindField("ipo");
        if (count <= 0 || keys == null || type == null || vecField == null || ipoField == null) return null;
        count = (int)Math.Min(count, keys.Length / type.Size);

        var file = fcurve.File;
        var vec = new float[count * 9];
        var interpolation = new byte[count];
        for (int i = 0; i < count; ++i)
        {
            var o = keys.DataOffset + i * type.Size;
            for (int k = 0; k < 9; ++k) vec[i * 9 + k] = file.ReadSingle(o + vecField.Offset + k * 4);
            interpolation[i] = file.Data[o + ipoField.Offset];
        }
        return new BlendFCurve(path, fcurve.GetInt("array_index"), vec, interpolation);
    }

    /// <summary>The value at <paramref name="frame"/>. Outside the keys the first / last value is held.</summary>
    public float Evaluate(float frame)
    {
        int n = KeyCount;
        if (n == 0) return 0f;
        if (frame <= KeyFrame(0)) return KeyValue(0);
        if (frame >= KeyFrame(n - 1)) return KeyValue(n - 1);

        // Binary search for the segment [i, i + 1] containing the frame.
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (KeyFrame(mid) <= frame) lo = mid; else hi = mid;
        }

        float x0 = KeyFrame(lo), y0 = KeyValue(lo), x1 = KeyFrame(hi), y1 = KeyValue(hi);
        switch (_interpolation[lo])
        {
            case InterpolationConstant:
                return y0;
            case InterpolationBezier:
                return EvaluateBezier(lo, hi, frame);
            default: // linear, and easing types which are approximated by a straight line
                return x1 > x0 ? y0 + (y1 - y0) * ((frame - x0) / (x1 - x0)) : y1;
        }
    }

    private float EvaluateBezier(int a, int b, float frame)
    {
        float x0 = _vec[a * 9 + 3], y0 = _vec[a * 9 + 4];
        float x1 = _vec[a * 9 + 6], y1 = _vec[a * 9 + 7];   // right handle of the first key
        float x2 = _vec[b * 9 + 0], y2 = _vec[b * 9 + 1];   // left handle of the second key
        float x3 = _vec[b * 9 + 3], y3 = _vec[b * 9 + 4];

        // Handles reaching past the other key would make the curve non monotonic in time: Blender scales them back.
        var length = x3 - x0;
        var handles = Math.Abs(x0 - x1) + Math.Abs(x3 - x2);
        if (length > 0f && handles > length)
        {
            var f = length / handles;
            x1 = x0 + f * (x1 - x0); y1 = y0 + f * (y1 - y0);
            x2 = x3 + f * (x2 - x3); y2 = y3 + f * (y2 - y3);
        }

        // Find the parameter where the curve is at the requested frame (x is monotonic), then take y there.
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 40; ++i)
        {
            var mid = 0.5f * (lo + hi);
            if (Cubic(x0, x1, x2, x3, mid) < frame) lo = mid; else hi = mid;
        }
        return Cubic(y0, y1, y2, y3, 0.5f * (lo + hi));
    }

    private static float Cubic(float p0, float p1, float p2, float p3, float t)
    {
        var u = 1f - t;
        return u * u * u * p0 + 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t * p3;
    }

    /// <summary>
    /// Frames at which the curve has to be sampled so that linear interpolation between the samples reproduces it:
    /// every key, every whole frame inside Bezier segments, and just before the next key for constant segments.
    /// </summary>
    public void AddSampleFrames(SortedSet<float> frames, float stepGapFrames = 0.001f)
    {
        int n = KeyCount;
        for (int i = 0; i < n; ++i)
        {
            frames.Add(KeyFrame(i));
            if (i + 1 >= n) continue;
            float a = KeyFrame(i), b = KeyFrame(i + 1);
            switch (_interpolation[i])
            {
                case InterpolationConstant:
                    if (b - a > 2f * stepGapFrames) frames.Add(b - stepGapFrames);
                    break;
                case InterpolationLinear:
                    break;
                default:
                    for (var f = MathF.Floor(a) + 1f; f < b - 1e-3f; f += 1f)
                        if (f > a + 1e-3f) frames.Add(f);
                    break;
            }
        }
    }
}
