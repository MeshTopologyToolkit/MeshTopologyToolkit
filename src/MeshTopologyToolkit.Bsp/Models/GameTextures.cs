namespace MeshTopologyToolkit.Bsp;

internal static class GameTextures
{
    public static Texture Create(string name, int w, int h, Color32[] pixels, TextureFilter filter)
    {
        var safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        return new Texture(safe + ".png", MiptexDecoder.EncodePng(w, h, pixels)) { Filter = filter };
    }
}
