using Cocona;
namespace MeshTopologyToolkit.TrimGenerator
{
    class Program
    {
        static int Main(string[] args)
        {
            CoconaLiteApp.Run(new[] {
                typeof(PrintInfoCommand),
                typeof(GenerateSheetCommand),
                typeof(UnwrapCommand),
                typeof(GenerateBoxCommand),
                typeof(GenerateBoxPaletteCommand),
                typeof(GenerateBrickWallCommand),
                typeof(GenerateNormalMapCommand),
                typeof(GenerateNoiseMapCommand),
                typeof(GenerateMaskMapCommand),
                typeof(GenerateOccluderQuadCommand),
                typeof(GenerateCheckerMapCommand) });

            return 0;
        }
    }
}