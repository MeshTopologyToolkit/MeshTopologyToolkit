using Avalonia;
using Cocona;

namespace MeshTopologyToolkit.Viewer;

class Program
{
    public static void Main(string[] args)
    {
        CoconaLiteApp.Run((string? input, int? clip, AxisConvention axes = AxisConvention.Auto) =>
        {
            FileContainer? content = null;
            if (!string.IsNullOrEmpty(input))
            {
                if (ViewerInput.IsBareArchive(input))
                {
                    var models = ArchiveEntryPicker.ListModels(input);
                    Console.Error.WriteLine($"{input} is an archive. Append one of its files to the path, for example:");
                    foreach (var model in models.Take(20))
                        Console.Error.WriteLine($"  {Path.Combine(input, model.Replace('/', Path.DirectorySeparatorChar))}");
                    if (models.Count > 20)
                        Console.Error.WriteLine($"  ... and {models.Count - 20} more");
                    return -1;
                }
                if (!ViewerInput.TryRead(input, raw: true, out var read))
                {
                    Console.Error.WriteLine($"Failed to read file {input}.");
                    return -1;
                }
                content = read;
            }

            return AppBuilder.Configure(() => new App(content, clip, input, axes))
                .UsePlatformDetect()
                .With(new Win32PlatformOptions
                {
                    RenderingMode = new List<Win32RenderingMode>() { Win32RenderingMode.Wgl, Win32RenderingMode.Software }
                })
                .StartWithClassicDesktopLifetime(args);
        });
    }
}
