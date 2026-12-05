using Avalonia;
using MeshTopologyToolkit.Viewer.Rendering;
using System.CommandLine;

namespace MeshTopologyToolkit.Viewer;

class Program
{
    public static int Main(string[] args)
    {
        var inputOption = new Option<string?>("--input") { Description = "The model, scene or game map to open. A file inside an archive is addressed as archive/path/inside." };
        var clipOption = new Option<int?>("--clip") { Description = "The index of the animation clip to play." };
        var axesOption = new Option<AxisConvention>("--axes") { Description = "The axis convention of the file.", DefaultValueFactory = _ => AxisConvention.Auto };
        var modeOption = new Option<ViewMode>("--mode") { Description = "The initial rendering mode.", DefaultValueFactory = _ => ViewMode.Shaded };

        var root = new RootCommand("MeshTopologyToolkit.Viewer") { inputOption, clipOption, axesOption, modeOption };
        root.SetAction(parseResult =>
            Run(args, parseResult.GetValue(inputOption), parseResult.GetValue(clipOption), parseResult.GetValue(axesOption), parseResult.GetValue(modeOption)));
        return root.Parse(args).Invoke();
    }

    private static int Run(string[] args, string? input, int? clip, AxisConvention axes, ViewMode mode)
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
            FileContainer? read = null;
            bool ok;
            try { ok = ViewerInput.TryRead(input, raw: true, out read); }
            catch (IOException e) { Console.Error.WriteLine(e.Message); return -1; }
            if (!ok)
            {
                Console.Error.WriteLine($"Failed to read file {input}.");
                return -1;
            }
            content = read;
        }

        return AppBuilder.Configure(() => new App(content, clip, input, axes, mode))
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                RenderingMode = new List<Win32RenderingMode>() { Win32RenderingMode.Wgl, Win32RenderingMode.Software }
            })
            .StartWithClassicDesktopLifetime(args);
    }
}
