using System.Globalization;
using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// The bookkeeping behind a three-field vector editor: what was last shown, and whether the user really changed anything.
/// Text that merely differs from the shown value by rounding is not an edit, so focusing a field never changes the document.
/// </summary>
public sealed class VectorEditState
{
    private Vector3 _value;
    private readonly string[] _shown = { "0", "0", "0" };

    /// <param name="decimals">The number of decimals shown.</param>
    public VectorEditState(int decimals = 3)
    {
        Decimals = decimals;
    }

    public int Decimals { get; }

    /// <summary>The value the fields were last set to.</summary>
    public Vector3 Value => _value;

    /// <summary>Records the shown value and returns the three texts to put into the fields.</summary>
    public string[] Show(Vector3 value)
    {
        _value = value;
        _shown[0] = Format(value.X);
        _shown[1] = Format(value.Y);
        _shown[2] = Format(value.Z);
        return (string[])_shown.Clone();
    }

    /// <summary>The texts last shown.</summary>
    public IReadOnlyList<string> Shown => _shown;

    public string Format(float v) => Math.Round(v, Decimals).ToString("0." + new string('#', Decimals), CultureInfo.InvariantCulture);

    /// <summary>True if the text of a field differs from what was shown.</summary>
    public bool IsEdited(int index, string? text) => !string.Equals(text?.Trim(), _shown[index], StringComparison.Ordinal);

    /// <summary>
    /// Parses the three texts. Returns false (nothing to apply) if no field was edited, if any text is not a finite number, or if the
    /// parsed values equal the shown ones after rounding. Untouched fields keep their full precision value.
    /// </summary>
    public bool TryCommit(IReadOnlyList<string?> texts, out Vector3 result)
    {
        result = _value;
        bool any = false;
        var parsed = new float[] { _value.X, _value.Y, _value.Z };
        for (int i = 0; i < 3; ++i)
        {
            if (!IsEdited(i, texts[i]))
                continue;
            if (!float.TryParse(texts[i]?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !float.IsFinite(v))
                return false;
            if (Format(v) == _shown[i])
                continue;
            parsed[i] = v;
            any = true;
        }
        if (!any)
            return false;
        result = new Vector3(parsed[0], parsed[1], parsed[2]);
        return true;
    }
}
