using System.Numerics;
using MeshTopologyToolkit.Ase;
using MeshTopologyToolkit.Blend;
using MeshTopologyToolkit.Collada;
using MeshTopologyToolkit.Fbx;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Lwo;
using MeshTopologyToolkit.Obj;
using MeshTopologyToolkit.Off;
using MeshTopologyToolkit.Operators;
using MeshTopologyToolkit.Stl;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Reads and writes the model formats of the toolkit. Content is canonical (glTF space) on both sides of this class.</summary>
public static class ModelFiles
{
    /// <summary>Formats whose files carry no axis information, so the display convention is baked into the data on export.</summary>
    private static readonly HashSet<string> BakedFormats = new(StringComparer.OrdinalIgnoreCase) { ".obj", ".stl", ".off", ".ase" };

    /// <summary>Readable extensions, lower case with a dot.</summary>
    public static IReadOnlyList<string> ReadExtensions { get; } = new[]
    {
        ".gltf", ".glb", ".fbx", ".obj", ".stl", ".off", ".dae", ".ase", ".blend", ".lwo",
    };

    /// <summary>Writable extensions with a short description, for the Export dialog.</summary>
    public static IReadOnlyList<(string Extension, string Description)> WriteFormatList { get; } = new[]
    {
        (".glb", "glTF binary"), (".gltf", "glTF"), (".fbx", "Autodesk FBX"), (".obj", "Wavefront OBJ"), (".stl", "STL"),
        (".off", "OFF"), (".dae", "COLLADA"), (".ase", "3ds Max ASE"),
    };

    private static IFileFormat[] CreateFormats() => new IFileFormat[]
    {
        new GltfFileFormat(), new AseFileFormat(), new ColladaFileFormat(), new FbxFileFormat(), new ObjFileFormat(),
        new StlFileFormat(), new ObjectFileFormat(), new BlendFileFormat(), new LwoFileFormat(),
    };

    private static readonly FileFormatCollection ReadFormats = new(true, CreateFormats());
    private static readonly FileFormatCollection WriteFormats = new(CreateFormats());

    public static bool TryRead(string path, out FileContainer container) => ReadFormats.TryRead(new FileSystemEntry(path), out container);

    /// <summary>Writes the container; <paramref name="convention"/> decides the axes of the formats that cannot declare their own.</summary>
    public static bool TryWrite(FileContainer container, string fileName, CoordinateConvention convention)
    {
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        switch (extension)
        {
            case ".dae":
                container = new SpaceTransformOperator(new SpaceTransform(Matrix4x4.Identity, flipV: true)).Transform(container);
                return new ColladaFileFormat(ColladaUpAxis.Y).TryWrite(fileName, container);
            case ".fbx":
                {
                    var fbx = new FbxFileFormat();
                    container = new SpaceTransformOperator(fbx.FormatToGltfTransform.Invert()).Transform(container);
                    return fbx.TryWrite(fileName, container);
                }
        }
        if (BakedFormats.Contains(extension))
            container = new SpaceTransformOperator(convention.ToExportTransform()).Transform(container);
        return WriteFormats.TryWrite(fileName, container);
    }
}
