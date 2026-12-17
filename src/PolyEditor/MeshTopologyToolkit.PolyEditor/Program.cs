using Avalonia;

namespace MeshTopologyToolkit.PolyEditor;

class Program
{
    public static int Main(string[] args)
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions
            {
                RenderingMode = new List<Win32RenderingMode>() { Win32RenderingMode.Wgl, Win32RenderingMode.Software }
            })
            .StartWithClassicDesktopLifetime(args);
    }
}
