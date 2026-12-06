namespace MeshTopologyToolkit.Blend;

internal sealed partial class BlendSceneReader
{
    /// <summary>Per object data that depends on the object and its mesh together: morph weights and skinning.</summary>
    partial void OnMeshAttached(BlendStruct ob, BlendStruct mesh, Node node, BlendMeshBuildResult built)
    {
        ApplyMorphWeights(mesh, node);
    }
}
