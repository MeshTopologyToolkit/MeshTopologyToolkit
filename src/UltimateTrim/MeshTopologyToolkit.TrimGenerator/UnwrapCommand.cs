using Cocona;
using MeshTopologyToolkit.Operators;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.TrimGenerator
{
    public class UnwrapCommand : CommandBase
    {
        [Command("unwrap", Description = "Detect the surfaces of a model and map them to the closest trims of a trim sheet.")]
        public int Build(
            [Option('i', Description = "Input model file name")] string input,
            [Option('t', Description = "Trim height in pixels")] int[]? trimHeight = null,
            [Option('w', Description = "Texture width in pixels")] int width = 1024,
            [Option(Description = "Full trim width in world units")] float widthInUnits = 5.0f,
            [Option('b', Description = "Bevel width in pixels")] int bevelWidth = 8,
            [Option('s', Description = "Trim sheet file (see the sheet command). Used instead of the trim heights.")] string? sheet = null,
            [Option(Description = "Faces within this angle (degrees) form one flat chart")] float planarAngle = 5.0f,
            [Option(Description = "Narrow facets that bend by less than this angle (degrees) form one curved band")] float bandAngle = 35.0f,
            [Option('m', Description = "Max deviation from the scale in percents before a surface is cut at the bevels")] float maxDeviation = 10.0f,
            [Option(Description = "Mapping file to apply instead of detecting the surfaces")] string? mapping = null,
            [Option(Description = "Split faces to eliminate T-vertices")] bool noT = false,
            [Option('n', Description = "Add normal map")] bool normalMap = false,
            [Option('c', Description = "Add checker map as base color (albedo)")] bool checkerMap = false,
            [Option('a', Description = "Base color (albedo) texture file name")] string? albedo = null,
            [Option('o', Description = "Output file name")] string? output = null)
        {
            TrimMapping? loaded = null;
            if (!string.IsNullOrEmpty(mapping))
                loaded = TrimMapping.Load(mapping);

            var trimSheet = TrimSheetOptions.Resolve(sheet, trimHeight, width, bevelWidth, widthInUnits) ?? loaded?.Sheet;
            if (trimSheet == null)
            {
                Console.Error.WriteLine("Specify the trims with --trim-height, --sheet or --mapping.");
                return 1;
            }

            if (!ReadFormats.TryRead(new FileSystemEntry(input), out var container))
            {
                Console.Error.WriteLine($"Failed to read file {input}");
                return 1;
            }

            var options = new UnwrapOptions { PlanarAngle = planarAngle, BandAngle = bandAngle, MaxDeviation = maxDeviation };
            var detected = TrimUnwrapper.AutoMap(container, trimSheet, options, Path.GetFileName(input));
            var result = detected;
            if (loaded != null)
            {
                if (loaded.Matches(detected) && loaded.Sheet.SameLayout(trimSheet))
                {
                    result = loaded;
                    result.Sheet = trimSheet;
                }
                else
                {
                    Console.WriteLine("The model differs from the one the mapping was made for. Keeping the settings of the locked charts only.");
                    result = loaded.Rebind(detected);
                }
            }

            var outputContainer = TrimUnwrapper.Apply(container, result, options);
            var args = result.Sheet.ToArguments();
            if (noT)
            {
                outputContainer = new EliminateTVerticesOperator().Transform(outputContainer);
            }
            AssignMaterial(outputContainer, normalMap, checkerMap, albedo ?? result.Sheet.Albedo, result.Sheet.Normal, args);

            var fileName = output ?? "unwrapped.glb";
            if (!SaveOutputModel(outputContainer, fileName))
                return 1;
            var mappingPath = TrimMapping.GetDefaultPath(fileName);
            result.Save(mappingPath);

            PrintSummary(result, args, mappingPath);
            return 0;
        }

        private static void AssignMaterial(FileContainer container, bool normalMap, bool checkerMap, string? albedo, string? normalFile, TrimGenerationArguments args)
        {
            if (!normalMap && !checkerMap && string.IsNullOrEmpty(albedo) && string.IsNullOrEmpty(normalFile))
                return;
            TrimMaterial.Assign(container, TrimMaterial.Create(normalMap, checkerMap, albedo, args, normalFile));
        }

        private static void PrintSummary(TrimMapping mapping, TrimGenerationArguments args, string mappingPath)
        {
            Console.WriteLine($"Charts: {mapping.Charts.Count} ({mapping.Charts.Count(c => c.Kind == ChartKind.Planar)} planar, {mapping.Charts.Count(c => c.Kind == ChartKind.Band)} band, {mapping.Charts.Count(c => c.Kind == ChartKind.Fallback)} fallback)");
            Console.WriteLine("Trims used:");
            foreach (var group in mapping.Charts.GroupBy(c => c.Trim).OrderBy(g => g.Key))
            {
                var recepie = args.TrimRecepies[Math.Clamp(group.Key, 0, args.TrimRecepies.Count - 1)];
                Console.WriteLine($"  {group.Key,2}: {recepie.HeightInPixels,4}px  {group.Count(),4} charts  {group.Sum(c => c.Area):0.###} sq. units");
            }
            Console.WriteLine($"Mapping: {mappingPath}");
        }
    }
}
