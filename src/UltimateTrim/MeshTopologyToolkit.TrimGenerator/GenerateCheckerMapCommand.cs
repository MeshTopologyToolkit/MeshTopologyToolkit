using Cocona;
using MeshTopologyToolkit.UltimateTrim;
using System.Numerics;

namespace MeshTopologyToolkit.TrimGenerator
{
    public class GenerateCheckerMapCommand
    {
        [Command("checkermap", Description = "Generate checker map.")]
        public int Build(
            [Option('w', Description = "Texture width in pixels")] int width = 1024,
            [Option('h', Description = "Texture height in pixels")] int height = 1024,
            [Option('s', Description = "Maximum number of shades of gray, rounded to next power of 2")] int levels = 8,
            [Option('c', Description = "Cell size in pixels")] int cellSize = 0,
            [Option('g', Description = "Maximum number of grid levels, rounded to next power of 2")] int gridLevels = 0,
            [Option('o', Description = "Output file name")] string? output = null)
        {
            var pixels = TrimTextures.BuildCheckerMap(width, height, levels, cellSize, gridLevels);

            StbImageFormat.SaveAs(output ?? "checker.png", pixels, width, height);
            return 0;
        }

        internal static IFileSystemEntry BuildPng(int width, int height, int levels, int cellSize, int gridLevels)
            => TrimTextures.BuildCheckerPng(width, height, levels, cellSize, gridLevels);
    }
}