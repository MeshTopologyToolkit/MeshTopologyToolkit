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

namespace MeshTopologyToolkit.UltimateTrim.Editor;

/// <summary>Reads models into glTF space (meters, Y up) and writes them back.</summary>
internal static class ModelIO
{
    private static IFileFormat[] CreateFormats() => new IFileFormat[]
    {
        new GltfFileFormat(),
        new AseFileFormat(),
        new ColladaFileFormat(),
        new FbxFileFormat(),
        new ObjFileFormat(),
        new StlFileFormat(),
        new ObjectFileFormat(),
        new BlendFileFormat(),
        new LwoFileFormat(),
    };

    private static readonly FileFormatCollection ReadFormats = new FileFormatCollection(true, CreateFormats());
    private static readonly FileFormatCollection WriteFormats = new FileFormatCollection(CreateFormats());

    public static bool TryRead(string path, out FileContainer container) => ReadFormats.TryRead(new FileSystemEntry(path), out container);

    public static bool TryWrite(FileContainer container, string fileName)
    {
        switch (Path.GetExtension(fileName).ToLowerInvariant())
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
        return WriteFormats.TryWrite(fileName, container);
    }
}
