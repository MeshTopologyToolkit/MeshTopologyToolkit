using System.Numerics;

namespace MeshTopologyToolkit.Blend;

internal sealed partial class BlendSceneReader
{
    private const int KeyTypeRelative = 1;   // KEY_RELATIVE
    private const int KeyBlockMute = 1;      // KEYBLOCK_MUTE

    /// <summary>Morph target names and current values per mesh, in morph target order. Used for node weights and animation.</summary>
    private readonly Dictionary<ulong, List<MorphInfo>> _morphs = new Dictionary<ulong, List<MorphInfo>>();

    private sealed class MorphInfo
    {
        public string Name = "";
        public float Value;
    }

    /// <summary>
    /// Shape keys: every key block except the reference (basis) becomes a <see cref="MorphTarget"/> with position deltas relative to the block
    /// it is relative to. Deltas follow the position attribute, which holds one element per Blender vertex.
    /// </summary>
    partial void OnMeshBuilt(BlendStruct mesh, BlendMeshBuildResult built)
    {
        var key = mesh.Deref("key");
        if (!key.HasValue || key.Value.GetInt("type") != KeyTypeRelative) return;

        var blocks = key.Value.List("block").ToList();
        if (blocks.Count < 2) return;
        var vertexCount = built.Source.VertexCount;
        var reference = key.Value.Deref("refkey");
        var referenceIndex = reference.HasValue ? blocks.FindIndex(b => b.Block.OldPointer == reference.Value.Block.OldPointer && b.Offset == reference.Value.Offset) : -1;
        if (referenceIndex < 0) referenceIndex = 0;

        var infos = new List<MorphInfo>();
        for (int i = 0; i < blocks.Count; ++i)
        {
            if (i == referenceIndex) continue;
            var block = blocks[i];
            if (block.GetInt("totelem") != vertexCount) continue;

            // Each key is relative to another key (normally the basis).
            var relativeIndex = block.GetInt("relative");
            var relative = relativeIndex >= 0 && relativeIndex < blocks.Count ? blocks[relativeIndex] : blocks[referenceIndex];
            var target = block.DerefFloats(vertexCount * 3, "data");
            var basis = relative.DerefFloats(vertexCount * 3, "data");
            if (target.Length < vertexCount * 3 || basis.Length < vertexCount * 3) continue;

            var deltas = new ListMeshVertexAttribute<Vector3>(vertexCount);
            for (int v = 0; v < vertexCount; ++v)
                deltas.Add(new Vector3(target[v * 3] - basis[v * 3], target[v * 3 + 1] - basis[v * 3 + 1], target[v * 3 + 2] - basis[v * 3 + 2]));

            var name = block.GetString("name");
            built.Mesh.MorphTargets.Add(new MorphTarget(name) { PositionDeltas = deltas });
            var muted = (block.GetInt("flag") & KeyBlockMute) != 0;
            infos.Add(new MorphInfo { Name = name, Value = muted ? 0f : block.GetFloat("curval") });
        }
        if (infos.Count > 0) _morphs[mesh.Block.OldPointer] = infos;
    }

    private void ApplyMorphWeights(BlendStruct mesh, Node node)
    {
        if (!_morphs.TryGetValue(mesh.Block.OldPointer, out var infos)) return;
        node.MorphWeights = infos.Select(i => i.Value).ToArray();
    }
}
