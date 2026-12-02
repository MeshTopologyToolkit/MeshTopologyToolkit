namespace MeshTopologyToolkit.Viewer.Playback;

using Animation = MeshTopologyToolkit.Animation;

/// <summary>Builds containers for exporting animations on their own.</summary>
public static class AnimationExport
{
    /// <summary>
    /// A container holding a mesh-free copy of the node hierarchy under <paramref name="sceneRoot"/> together with copies of
    /// <paramref name="clips"/> whose tracks target the copied nodes. Tracks whose node is not under the root are dropped.
    /// The transforms of the nodes are the ones they have when this is called, so call it with the rest pose applied.
    /// </summary>
    public static FileContainer BuildSkeletonContainer(Node sceneRoot, IEnumerable<Animation> clips)
    {
        var map = new Dictionary<Node, Node>();
        // A Scene is a Node: copy it as the scene itself, any other node gets wrapped into a new scene.
        Scene scene;
        if (sceneRoot is Scene)
        {
            scene = new Scene(sceneRoot.Name) { Transform = sceneRoot.Transform };
            map[sceneRoot] = scene;
            foreach (var child in sceneRoot.Children)
                scene.AddChild(Clone(child, map));
        }
        else
        {
            scene = new Scene(sceneRoot.Name);
            scene.AddChild(Clone(sceneRoot, map));
        }

        var container = new FileContainer();
        container.Add(scene);
        foreach (var clip in clips)
        {
            var copy = AnimationImport.Detach(clip);
            foreach (var original in clip.Tracks.Zip(copy.Tracks, (o, c) => (o, c)))
            {
                if (original.o.Target != null && map.TryGetValue(original.o.Target, out var node))
                    original.c.Target = node;
            }
            for (int i = copy.Tracks.Count - 1; i >= 0; --i)
                if (copy.Tracks[i].Target == null)
                    copy.Tracks.RemoveAt(i);
            container.Add(copy);
        }
        return container;
    }

    private static Node Clone(Node node, Dictionary<Node, Node> map)
    {
        var copy = new Node(node.Name) { Transform = node.Transform };
        map[node] = copy;
        foreach (var child in node.Children)
            copy.AddChild(Clone(child, map));
        return copy;
    }
}
