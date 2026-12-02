using MeshTopologyToolkit.Gltf;

namespace MeshTopologyToolkit.Rigging.Templates;

/// <summary>Access to the built-in (CC0) rig templates.</summary>
public static class RigTemplates
{
    /// <summary>
    /// Loads the template skeleton for <paramref name="type"/> as a fresh <see cref="Scene"/>
    /// (a new copy on every call, so callers may edit it freely).
    /// </summary>
    public static Scene LoadSkeleton(SkeletonType type)
    {
        var config = RigConfig.For(type);
        var assembly = typeof(RigTemplates).Assembly;
        var resource = $"MeshTopologyToolkit.Rigging.Templates.{config.TemplateName}.skeleton.glb";
        var entry = StreamFileSystemEntry.FromEmbeddedResource(assembly, resource);
        if (!new GltfFileFormat().TryRead(entry, out var content))
            throw new InvalidDataException($"Failed to read rig template {resource}");
        return content.Scenes.First();
    }
}
