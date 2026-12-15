using Cocona;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.TrimGenerator
{
    public class GenerateMaskMapCommand
    {
        [Command("maskmap", Description = "Generate mask from trim height data.")]
        public int Build(
            [Option('t', Description = "Trim height in pixels")] int[] trimHeight,
            [Option('w', Description = "Texture width in pixels")] int width = 1024,
            [Option('b', Description = "Bevel width in pixels")] int bevelWidth = 8,
            [Option('o', Description = "Output file name")] string? output = null)
        {
            var args = new TrimGenerationArguments(trimHeight, width: width, bevelInPixels: bevelWidth);

            var colors = TrimTextures.BuildMaskMap(args);

            StbImageFormat.SaveAs(output ?? "mask.png", colors, args.WidthInPixels, args.HeightInPixels);

            return 0;
        }
    }
}