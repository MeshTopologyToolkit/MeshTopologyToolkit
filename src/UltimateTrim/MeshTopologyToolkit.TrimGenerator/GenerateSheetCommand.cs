using Cocona;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.TrimGenerator
{
    public class GenerateSheetCommand
    {
        [Command("sheet", Description = "Write a trim sheet description file (JSON) that other commands and the trim editor can load.")]
        public int Build(
            [Option('t', Description = "Trim height in pixels")] int[] trimHeight,
            [Option('w', Description = "Texture width in pixels")] int width = 1024,
            [Option(Description = "Full trim width in world units")] float widthInUnits = 5.0f,
            [Option('b', Description = "Bevel width in pixels")] int bevelWidth = 8,
            [Option('a', Description = "Base color (albedo) texture file name")] string? albedo = null,
            [Option('n', Description = "Normal map file name")] string? normal = null,
            [Option('o', Description = "Output file name")] string output = "sheet.json")
        {
            var sheet = new TrimSheet(trimHeight, width, bevelWidth, widthInUnits) { Albedo = albedo, Normal = normal };
            sheet.ToArguments();
            sheet.Save(output);
            return 0;
        }
    }
}
