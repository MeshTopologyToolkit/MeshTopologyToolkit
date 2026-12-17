namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A generated checker image for judging UV stretching; shown in the viewport only, never saved or exported.</summary>
public static class CheckerTexture
{
    /// <summary>The PNG bytes of a checker of <paramref name="cells"/> x <paramref name="cells"/> squares.</summary>
    public static byte[] CreatePng(int size = 512, int cells = 8)
    {
        var pixels = new Color32[size * size];
        int cell = Math.Max(1, size / cells);
        for (int y = 0; y < size; ++y)
            for (int x = 0; x < size; ++x)
            {
                bool dark = ((x / cell) + (y / cell)) % 2 == 0;
                byte v = (byte)(dark ? 90 : 215);
                // Tint the first row and column so orientation and the origin can be read.
                pixels[y * size + x] = x < cell && y < cell ? new Color32(220, 70, 60) : x / cell == 0 ? new Color32((byte)(v / 2 + 60), v, v) : new Color32(v, v, v);
            }
        return FastPng.Encode(size, size, pixels);
    }

    public static Texture Create() => new("checker.png", CreatePng());
}
