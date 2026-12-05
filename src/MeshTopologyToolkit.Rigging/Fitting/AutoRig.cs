using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>The result of <see cref="AutoRig.Rig"/>.</summary>
public sealed class RigResult
{
    internal RigResult(FitResult fit, IReadOnlyList<Skin> skins)
    {
        Fit = fit;
        Skins = skins;
    }

    /// <summary>The fitted skeleton and what was found in the mesh.</summary>
    public FitResult Fit { get; }

    /// <summary>The skins that were made, one for each mesh node, sharing the joints of the skeleton; they are also in <see cref="FileContainer.Skins"/>.</summary>
    public IReadOnlyList<Skin> Skins { get; }
}

/// <summary>Rigs an unrigged humanoid: fits the human template to it (<see cref="SkeletonFitter"/>) and skins it to the skeleton (<see cref="AutoSkinner"/>).</summary>
public static class AutoRig
{
    /// <summary>
    /// Rigs every mesh of the content that has no skin yet as one character: adds the skeleton's armature to the scene of the first of them,
    /// writes the Joints and Weights attributes and adds the skins to the content.
    /// </summary>
    public static RigResult Rig(FileContainer content, FitOptions? options = null, SkinningOptions? skinning = null)
    {
        var meshNodes = content.Scenes
            .SelectMany(_ => _.VisitAllChildren())
            .Where(_ => _.Mesh != null && _.Mesh.Skin == null)
            .ToList();
        if (meshNodes.Count == 0)
            throw new ArgumentException("The content has no mesh without a skin to rig", nameof(content));

        var fit = new SkeletonFitter(options).Fit(meshNodes);

        var scene = meshNodes[0];
        while (scene.Parent != null)
            scene = scene.Parent;
        scene.AddChild(fit.Armature);

        var skins = new AutoSkinner(fit.Root, SkeletonType.Human).Skin(meshNodes, skinning);
        foreach (var skin in skins)
            content.Skins.Add(skin);
        return new RigResult(fit, skins);
    }
}
