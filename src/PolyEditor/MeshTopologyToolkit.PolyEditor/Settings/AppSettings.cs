using System.Text.Json;

namespace MeshTopologyToolkit.PolyEditor.Settings;

/// <summary>Per user settings kept in <c>%APPDATA%\MeshTopologyToolkit\PolyEditor\settings.json</c>: recent files and the last used folder.</summary>
internal sealed class AppSettings
{
    private const int MaxRecent = 10;

    public AppSettings(string? path = null)
    {
        Path = path ?? DefaultPath;
    }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeshTopologyToolkit", "PolyEditor", "settings.json");

    public string Path { get; }

    /// <summary>Full paths, the most recently used first.</summary>
    public List<string> RecentFiles { get; private set; } = new();

    public string? LastFolder { get; set; }

    /// <summary>Four viewports instead of one.</summary>
    public bool QuadLayout { get; set; }

    /// <summary>The scene panel on the left is folded into a strip.</summary>
    public bool ExplorerCollapsed { get; set; }

    /// <summary>Viewport, Selected or SubObject: what the camera orbits around.</summary>
    public string? OrbitMode { get; set; }

    public double ExplorerWidth { get; set; } = 210;

    /// <summary>Minutes between autosaves; 0 turns autosave off.</summary>
    public int AutosaveMinutes { get; set; } = 5;

    /// <summary>Name of the convention and of the navigation style a new session starts with (null = built-in defaults).</summary>
    public string? DefaultConvention { get; set; }

    public string? DefaultNavigation { get; set; }

    public bool ShowGrid { get; set; } = true;

    public bool ShowAxes { get; set; } = true;

    public bool EdgedFaces { get; set; }

    public bool IgnoreBackfacing { get; set; }

    public float GridSpacing { get; set; } = 0.1f;

    /// <summary>"Convention" (the unit of the display convention), "m", "cm" or "mm".</summary>
    public string DisplayUnits { get; set; } = "Convention";

    public int UndoDepth { get; set; } = 100;

    /// <summary>Imported triangles that lie in one plane are merged back into polygons.</summary>
    public bool MergeImportedTriangles { get; set; } = true;

    /// <summary>Display units per meter for <see cref="DisplayUnits"/>, or null for the convention's own unit.</summary>
    public float? DisplayUnitScale => DisplayUnits switch
    {
        "m" => 1f,
        "cm" => 100f,
        "mm" => 1000f,
        _ => null,
    };

    /// <summary>The last settings of the Export dialog.</summary>
    public MeshTopologyToolkit.EditablePoly.ExportOptions Export { get; set; } = new();

    public string? LastExportPath { get; set; }

    public static string AutosavePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MeshTopologyToolkit", "PolyEditor", "autosave.polyscene.json");

    public void Load()
    {
        try
        {
            if (!File.Exists(Path))
                return;
            var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(Path));
            RecentFiles = (data?.RecentFiles ?? new List<string>()).Take(MaxRecent).ToList();
            LastFolder = data?.LastFolder;
            QuadLayout = data?.QuadLayout ?? false;
            ExplorerCollapsed = data?.ExplorerCollapsed ?? false;
            OrbitMode = data?.OrbitMode;
            ExplorerWidth = Math.Clamp(data?.ExplorerWidth ?? 210, 120, 600);
            AutosaveMinutes = Math.Clamp(data?.AutosaveMinutes ?? 5, 0, 120);
            DefaultConvention = data?.DefaultConvention;
            DefaultNavigation = data?.DefaultNavigation;
            ShowGrid = data?.ShowGrid ?? true;
            ShowAxes = data?.ShowAxes ?? true;
            EdgedFaces = data?.EdgedFaces ?? false;
            IgnoreBackfacing = data?.IgnoreBackfacing ?? false;
            GridSpacing = data?.GridSpacing is > 0 ? data.GridSpacing.Value : 0.1f;
            DisplayUnits = data?.DisplayUnits is "m" or "cm" or "mm" ? data.DisplayUnits : "Convention";
            UndoDepth = Math.Clamp(data?.UndoDepth ?? 100, 10, 1000);
            MergeImportedTriangles = data?.MergeImportedTriangles ?? true;
            Export = data?.Export ?? new MeshTopologyToolkit.EditablePoly.ExportOptions();
            LastExportPath = data?.LastExportPath;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Settings are a convenience; a broken file is replaced the next time they are saved.
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, JsonSerializer.Serialize(new Data
            {
                RecentFiles = RecentFiles, LastFolder = LastFolder, QuadLayout = QuadLayout, ExplorerCollapsed = ExplorerCollapsed, OrbitMode = OrbitMode, ExplorerWidth = ExplorerWidth, AutosaveMinutes = AutosaveMinutes,
                DefaultConvention = DefaultConvention, DefaultNavigation = DefaultNavigation, ShowGrid = ShowGrid, ShowAxes = ShowAxes,
                EdgedFaces = EdgedFaces, IgnoreBackfacing = IgnoreBackfacing, GridSpacing = GridSpacing, DisplayUnits = DisplayUnits, UndoDepth = UndoDepth, MergeImportedTriangles = MergeImportedTriangles, Export = Export, LastExportPath = LastExportPath,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Puts the file at the top of the recent list and remembers its folder.</summary>
    public void AddRecent(string file)
    {
        file = System.IO.Path.GetFullPath(file);
        RecentFiles.RemoveAll(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, file);
        if (RecentFiles.Count > MaxRecent)
            RecentFiles.RemoveRange(MaxRecent, RecentFiles.Count - MaxRecent);
        LastFolder = System.IO.Path.GetDirectoryName(file);
        Save();
    }

    private sealed class Data
    {
        public List<string>? RecentFiles { get; set; }
        public string? LastFolder { get; set; }
        public bool? QuadLayout { get; set; }
        public bool? ExplorerCollapsed { get; set; }
        public string? OrbitMode { get; set; }
        public double? ExplorerWidth { get; set; }
        public int? AutosaveMinutes { get; set; }
        public string? DefaultConvention { get; set; }
        public string? DefaultNavigation { get; set; }
        public bool? ShowGrid { get; set; }
        public bool? ShowAxes { get; set; }
        public bool? EdgedFaces { get; set; }
        public bool? IgnoreBackfacing { get; set; }
        public float? GridSpacing { get; set; }
        public string? DisplayUnits { get; set; }
        public int? UndoDepth { get; set; }
        public bool? MergeImportedTriangles { get; set; }
        public MeshTopologyToolkit.EditablePoly.ExportOptions? Export { get; set; }
        public string? LastExportPath { get; set; }
    }
}
