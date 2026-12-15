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
using System.Numerics;

namespace MeshTopologyToolkit.TrimGenerator
{
    public class CommandBase
    {
        public static readonly FileFormatCollection FileFormats = new FileFormatCollection(
            new AseFileFormat(),
            new ColladaFileFormat(),
            new FbxFileFormat(),
            new GltfFileFormat(),
            new ObjFileFormat(),
            new StlFileFormat(),
            new ObjectFileFormat(),
            new BlendFileFormat(),
            new LwoFileFormat()
            );

        /// <summary>Reads models in glTF space (meters, Y up) so the sizes of the surfaces are in the units of the trim sheet.</summary>
        public static readonly FileFormatCollection ReadFormats = new FileFormatCollection(true,
            new AseFileFormat(),
            new ColladaFileFormat(),
            new FbxFileFormat(),
            new GltfFileFormat(),
            new ObjFileFormat(),
            new StlFileFormat(),
            new ObjectFileFormat(),
            new BlendFileFormat(),
            new LwoFileFormat()
            );

        public static bool SaveOutputModel(FileContainer container, string fileName)
        {
            var ext = Path.GetExtension(fileName).ToLowerInvariant();
            switch (ext)
            {
                case ".dae":
                    container = new SpaceTransformOperator(new SpaceTransform(Matrix4x4.Identity, flipV: true)).Transform(container);
                    return new ColladaFileFormat(ColladaUpAxis.Y).TryWrite(fileName, container);
                case ".fbx":
                    {
                        // The generated content is in glTF space, FBX files are written in centimeters.
                        var fbx = new FbxFileFormat();
                        container = new SpaceTransformOperator(fbx.FormatToGltfTransform.Invert()).Transform(container);
                        return fbx.TryWrite(fileName, container);
                    }
            }

            if (!FileFormats.TryWrite(fileName, container))
            {
                Console.Error.WriteLine($"Failed to save file {fileName}");
                return false;
            }
            return true;
        }

    }
}