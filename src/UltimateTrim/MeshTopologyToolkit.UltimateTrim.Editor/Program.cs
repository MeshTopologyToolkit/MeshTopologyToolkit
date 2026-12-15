using Avalonia;
using System.CommandLine;

namespace MeshTopologyToolkit.UltimateTrim.Editor;

class Program
{
    public static int Main(string[] args)
    {
        var inputOption = new Option<string?>("--input") { Description = "The model to open." };
        var mappingOption = new Option<string?>("--mapping") { Description = "The trim mapping file (.trimmap.json). By default the file next to the model is used when it exists." };
        var sheetOption = new Option<string?>("--sheet") { Description = "The trim sheet file (see the trimgen sheet command)." };

        var root = new RootCommand("MeshTopologyToolkit.UltimateTrim.Editor") { inputOption, mappingOption, sheetOption };
        root.SetAction(parseResult =>
            Run(args, parseResult.GetValue(inputOption), parseResult.GetValue(mappingOption), parseResult.GetValue(sheetOption)));
        return root.Parse(args).Invoke();
    }

    private static int Run(string[] args, string? input, string? mapping, string? sheet)
    {
        return AppBuilder.Configure(() => new App(input, mapping, sheet))
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                RenderingMode = new List<Win32RenderingMode>() { Win32RenderingMode.Wgl, Win32RenderingMode.Software }
            })
            .StartWithClassicDesktopLifetime(args);
    }
}
