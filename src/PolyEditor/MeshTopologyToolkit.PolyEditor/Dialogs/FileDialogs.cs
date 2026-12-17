using Avalonia.Controls;
using Avalonia.Platform.Storage;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Dialogs;

/// <summary>The open and save pickers of the editor.</summary>
internal static class FileDialogs
{
    private static readonly FilePickerFileType SceneType = new("Poly scene") { Patterns = new[] { "*" + PolySceneSerializer.Extension, "*.json" } };

    private static readonly FilePickerFileType ModelType = new("3D models")
    {
        Patterns = ModelFiles.ReadExtensions.Select(e => "*" + e).ToList(),
    };

    public static async Task<string?> OpenScene(Window owner, string? folder)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Scene",
            AllowMultiple = false,
            SuggestedStartLocation = await Folder(owner, folder),
            FileTypeFilter = new[] { SceneType, ModelType },
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public static async Task<string?> OpenImage(Window owner, string? folder)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Background Image",
            AllowMultiple = false,
            SuggestedStartLocation = await Folder(owner, folder),
            FileTypeFilter = new[] { new FilePickerFileType("Images") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.tga", "*.gif", "*.dds", "*.ktx" } } },
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public static async Task<string?> OpenTrimSheet(Window owner, string? folder)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load Trim Sheet",
            AllowMultiple = false,
            SuggestedStartLocation = await Folder(owner, folder),
            FileTypeFilter = new[] { new FilePickerFileType("Trim sheet") { Patterns = new[] { "*.json" } } },
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public static async Task<string?> ImportModel(Window owner, string? folder)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import Model",
            AllowMultiple = false,
            SuggestedStartLocation = await Folder(owner, folder),
            FileTypeFilter = new[] { ModelType },
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }

    public static async Task<string?> SaveScene(Window owner, string? folder, string suggestedName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save Scene",
            SuggestedFileName = suggestedName,
            DefaultExtension = "json",
            SuggestedStartLocation = await Folder(owner, folder),
            FileTypeChoices = new[] { SceneType },
        });
        return Ensure(file?.TryGetLocalPath());
    }

    public static async Task<string?> ExportModel(Window owner, string? folder, string suggestedName)
    {
        var types = ModelFiles.WriteFormatList.Select(f => new FilePickerFileType(f.Description) { Patterns = new[] { "*" + f.Extension } }).ToList();
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export",
            SuggestedFileName = suggestedName,
            DefaultExtension = "glb",
            SuggestedStartLocation = await Folder(owner, folder),
            FileTypeChoices = types,
        });
        return file?.TryGetLocalPath();
    }

    /// <summary>A scene file always ends in .polyscene.json.</summary>
    private static string? Ensure(string? path)
    {
        if (path == null || path.EndsWith(PolySceneSerializer.Extension, StringComparison.OrdinalIgnoreCase))
            return path;
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            path = path[..^5];
        return path + PolySceneSerializer.Extension;
    }

    private static async Task<IStorageFolder?> Folder(Window owner, string? folder) =>
        folder != null && Directory.Exists(folder) ? await owner.StorageProvider.TryGetFolderFromPathAsync(folder) : null;
}
