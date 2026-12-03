using MeshTopologyToolkit.Ase;
using MeshTopologyToolkit.Gltf;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests;

public class AseFileFormatTests
{
    private readonly ITestOutputHelper _testOutput;

    public AseFileFormatTests(ITestOutputHelper testOutput)
    {
        this._testOutput = testOutput;
    }

    [Theory]
    //[InlineData("samples.corner.TwoCorners.glb")]
    //[InlineData("samples.kronos.AnimatedMorphCube.glb")]
    [InlineData("samples.kronos.MultiUVTest.glb")]
    [InlineData("samples.kronos.NormalTangentMirrorTest.glb")]
    [InlineData("samples.kronos.SimpleInstancing.glb")]
    [InlineData("samples.kronos.SimpleMeshes.gltf")]
    [InlineData("samples.kronos.SimpleMorph.gltf")]
    [InlineData("samples.kronos.SimpleSkin.gltf")]
    [InlineData("samples.kronos.VC.glb")]
    [InlineData("samples.primitives.Primitives.glb")]
    public void ReadAndWriteSamples(string fileName)
    {
        var resourceName = this.GetType().Namespace + "." + fileName;

        var fileFormat = new FileFormatCollection(new GltfFileFormat(), new AseFileFormat());

        Assert.True(fileFormat.TryRead(StreamFileSystemEntry.FromEmbeddedResource(resourceName), out var content));
        Assert.NotNull(content);

        var output = new FileSystemEntry(Path.GetFileNameWithoutExtension(fileName) + ".ase");
        Assert.True(fileFormat.TryWrite(output, content));

        // The written file reads back with the same number of objects that have a mesh, and the same number of triangles.
        Assert.True(fileFormat.TryRead(output, out var readBack));
        var written = content.Scenes.SelectMany(s => s.VisitAllChildren()).Where(n => n.Mesh != null).ToList();
        var read = readBack.Scenes.SelectMany(s => s.VisitAllChildren()).Where(n => n.Mesh != null).ToList();
        Assert.Equal(written.Count, read.Count);
        Assert.Equal(written.Sum(n => n.Mesh!.Mesh.DrawCalls.Sum(d => d.GetFaces().Count())), read.Sum(n => n.Mesh!.Mesh.DrawCalls.Sum(d => d.GetFaces().Count())));
    }
}