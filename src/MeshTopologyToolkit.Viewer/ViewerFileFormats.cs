using Avalonia.Platform.Storage;
using MeshTopologyToolkit.Ase;
using MeshTopologyToolkit.Blend;
using MeshTopologyToolkit.Bsp;
using MeshTopologyToolkit.Collada;
using MeshTopologyToolkit.Doom;
using MeshTopologyToolkit.Doom3;
using MeshTopologyToolkit.Fbx;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Lwo;
using MeshTopologyToolkit.Off;
using MeshTopologyToolkit.Stl;
using MeshTopologyToolkit.Urho3D;

namespace MeshTopologyToolkit.Viewer;

/// <summary>The file formats the viewer reads and writes, and the file dialog filters built from them.</summary>
public static class ViewerFileFormats
{
    static ViewerFileFormats()
    {
        // A Doom WAD is a game archive of maps; other .wad files (Half-Life textures) are left alone.
        DoomWadArchive.Register();
        // The containers of Doom 3 BFG Edition ("base/_common.resources", "base/maps/alphalabs1.resources").
        ResourcesArchive.Register();
    }

    private static IFileFormat[] CreateFormats() => new IFileFormat[]
    {
        new GltfFileFormat(),
        // Doom 3 takes .ase and .lwo files that lie in a game (with its materials); the generic readers take the others.
        new Doom3FileFormat(),
        new AseFileFormat(),
        new LwoFileFormat(),
        new StlFileFormat(),
        new ObjectFileFormat(),
        new ColladaFileFormat(),
        new FbxFileFormat(),
        new BlendFileFormat(),
        new Urho3DFileFormat(),
        new Urho3DAnimationFormat(),
        new BspFileFormat(),
        // Quake family models; .mdl is shared with Urho3D, each reader checks its own magic number.
        new GameModelFileFormat(),
        new DoomFileFormat(),
    };

    /// <summary>Reads and writes content in glTF space.</summary>
    public static FileFormatCollection Collection { get; } = new FileFormatCollection(true, CreateFormats());

    /// <summary>Reads content in the space of its file so an <see cref="AxisConvention"/> can be applied on top.</summary>
    public static FileFormatCollection RawCollection { get; } = new FileFormatCollection(false, CreateFormats());

    private static readonly string[] ModelSaveExtensions = { ".glb", ".gltf", ".fbx", ".dae", ".mdl", ".ase", ".stl" };
    private static readonly string[] AnimationSaveExtensions = { ".glb", ".gltf", ".fbx", ".ani" };
    private static readonly string[] ArchiveExtensions = { ".pak", ".pk3", ".pk4", ".wad", ".vpk", ".resources" };

    private static FilePickerFileType Type(string name, params string[] extensions)
        => new FilePickerFileType(name) { Patterns = extensions.Select(e => "*" + e).ToList() };

    private static FilePickerFileType? ForExtension(string extension)
    {
        var supported = Collection.SupportedExtensions.FirstOrDefault(s => s.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase));
        return supported.Extension == null ? null : Type(supported.Name, supported.Extension);
    }

    /// <summary>"All supported" followed by one entry per format and the game archives.</summary>
    public static IReadOnlyList<FilePickerFileType> OpenTypes()
    {
        var all = Collection.SupportedExtensions.Select(s => s.Extension).Concat(ArchiveExtensions).ToArray();
        var result = new List<FilePickerFileType> { Type("All supported files", all) };
        result.AddRange(Collection.SupportedExtensions.Select(s => Type(s.Name, s.Extension)));
        result.Add(Type("Game archives (maps inside)", ArchiveExtensions));
        return result;
    }

    public static IReadOnlyList<FilePickerFileType> ModelSaveTypes() => Build(ModelSaveExtensions);

    public static IReadOnlyList<FilePickerFileType> AnimationSaveTypes() => Build(AnimationSaveExtensions);

    private static IReadOnlyList<FilePickerFileType> Build(IEnumerable<string> extensions)
        => extensions.Select(ForExtension).Where(t => t != null).Select(t => t!).ToList();
}
