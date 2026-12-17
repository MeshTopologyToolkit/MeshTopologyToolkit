using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>How a brush stroke changes the weight of the active bone.</summary>
public enum WeightPaintMode { Add, Subtract, Replace, Scale, Smooth }

/// <summary>Editing of skin weights: clean-up, painting and mirroring. Every operation returns a new <see cref="ObjectSkin"/>; weights stay normalized (sum 1) with at most four influences.</summary>
public static class SkinOps
{
    private static List<(int Bone, float Weight)> Read(ObjectSkin skin, int vertex)
    {
        var list = new List<(int, float)>(ObjectSkin.Influences);
        for (int k = 0; k < ObjectSkin.Influences; ++k)
        {
            float w = skin.Weights[vertex * 4 + k];
            if (w > 0f)
                list.Add((skin.Joints[vertex * 4 + k], w));
        }
        return list;
    }

    private static void Write(int[] joints, float[] weights, int vertex, List<(int Bone, float Weight)> list, int max = ObjectSkin.Influences)
    {
        // Merge duplicates, keep the strongest, normalize.
        var merged = list.Where(p => p.Weight > 0f).GroupBy(p => p.Bone).Select(g => (Bone: g.Key, Weight: g.Sum(p => p.Weight)))
            .OrderByDescending(p => p.Weight).Take(Math.Clamp(max, 1, ObjectSkin.Influences)).ToList();
        float total = merged.Sum(p => p.Weight);
        for (int k = 0; k < ObjectSkin.Influences; ++k)
        {
            if (k < merged.Count && total > 1e-8f)
            {
                joints[vertex * 4 + k] = merged[k].Bone;
                weights[vertex * 4 + k] = merged[k].Weight / total;
            }
            else
            {
                joints[vertex * 4 + k] = merged.Count > 0 ? merged[0].Bone : joints[vertex * 4];
                weights[vertex * 4 + k] = 0f;
            }
        }
        if (merged.Count == 0 || total <= 1e-8f)
            weights[vertex * 4] = 1f;
    }

    private static ObjectSkin Rebuild(ObjectSkin skin, Func<int, List<(int Bone, float Weight)>> perVertex, int max = ObjectSkin.Influences)
    {
        var joints = (int[])skin.Joints.Clone();
        var weights = (float[])skin.Weights.Clone();
        for (int v = 0; v < skin.VertexCount; ++v)
            Write(joints, weights, v, perVertex(v), max);
        return skin.With(joints, weights);
    }

    /// <summary>The weight of a bone on a vertex.</summary>
    public static float WeightOf(ObjectSkin skin, int vertex, int bone)
    {
        float sum = 0f;
        for (int k = 0; k < ObjectSkin.Influences; ++k)
            if (skin.Joints[vertex * 4 + k] == bone)
                sum += skin.Weights[vertex * 4 + k];
        return sum;
    }

    public static ObjectSkin Normalize(ObjectSkin skin) => Rebuild(skin, v => Read(skin, v));

    /// <summary>Drops influences below <paramref name="threshold"/> (the strongest one always stays) and normalizes.</summary>
    public static ObjectSkin Prune(ObjectSkin skin, float threshold) => Rebuild(skin, v =>
    {
        var list = Read(skin, v);
        var kept = list.Where(p => p.Weight >= threshold).ToList();
        return kept.Count > 0 ? kept : list.OrderByDescending(p => p.Weight).Take(1).ToList();
    });

    /// <summary>Keeps the <paramref name="max"/> strongest influences of every vertex.</summary>
    public static ObjectSkin Limit(ObjectSkin skin, int max) => Rebuild(skin, v => Read(skin, v), max);

    /// <summary>Gives every listed vertex the weight of one bone, taking it from the others in proportion.</summary>
    public static ObjectSkin SetWeight(ObjectSkin skin, IEnumerable<int> vertices, int bone, float weight)
    {
        var set = vertices.ToHashSet();
        weight = Math.Clamp(weight, 0f, 1f);
        return Rebuild(skin, v => set.Contains(v) ? WithBoneWeight(Read(skin, v), bone, weight) : Read(skin, v));
    }

    private static List<(int Bone, float Weight)> WithBoneWeight(List<(int Bone, float Weight)> list, int bone, float weight)
    {
        float others = list.Where(p => p.Bone != bone).Sum(p => p.Weight);
        var result = new List<(int, float)>();
        foreach (var (b, w) in list)
            if (b != bone)
                result.Add((b, others > 1e-8f ? w / others * (1f - weight) : 0f));
        if (others <= 1e-8f && weight < 1f)
            weight = 1f;
        result.Add((bone, weight));
        return result;
    }

    /// <summary>
    /// Applies a brush to the vertices in <paramref name="amounts"/> (vertex to strength 0..1). Add and Subtract move the weight of the bone by the strength,
    /// Replace blends it to 1, Scale multiplies it, Smooth blends it toward the average of the neighboring vertices.
    /// </summary>
    public static ObjectSkin Paint(ObjectSkin skin, PolyMesh mesh, IReadOnlyDictionary<int, float> amounts, int bone, WeightPaintMode mode)
    {
        if (amounts.Count == 0)
            return skin;
        IReadOnlyList<IReadOnlyList<int>>? neighbors = mode == WeightPaintMode.Smooth ? Neighbors(mesh) : null;
        return Rebuild(skin, v =>
        {
            var list = Read(skin, v);
            if (!amounts.TryGetValue(v, out var strength) || strength <= 0f)
                return list;
            if (mode == WeightPaintMode.Smooth)
                return SmoothedWeights(skin, list, neighbors![v], strength);
            float current = WeightOf(skin, v, bone);
            float target = mode switch
            {
                WeightPaintMode.Add => current + strength,
                WeightPaintMode.Subtract => current - strength,
                WeightPaintMode.Replace => current + (1f - current) * strength,
                WeightPaintMode.Scale => current * (1f + strength),
                _ => current,
            };
            return WithBoneWeight(list, bone, Math.Clamp(target, 0f, 1f));
        });
    }

    /// <summary>Blends the whole weight set of a vertex toward the average of its neighbors.</summary>
    private static List<(int Bone, float Weight)> SmoothedWeights(ObjectSkin skin, List<(int Bone, float Weight)> own, IReadOnlyList<int> neighbors, float strength)
    {
        if (neighbors.Count == 0)
            return own;
        var blended = new Dictionary<int, float>();
        foreach (var (bone, weight) in own)
            blended[bone] = weight * (1f - strength);
        foreach (var n in neighbors)
            foreach (var (bone, weight) in Read(skin, n))
                blended[bone] = blended.GetValueOrDefault(bone) + weight / neighbors.Count * strength;
        return blended.Select(p => (p.Key, p.Value)).ToList();
    }

    private static IReadOnlyList<IReadOnlyList<int>> Neighbors(PolyMesh mesh)
    {
        var sets = new HashSet<int>[mesh.Positions.Count];
        for (int i = 0; i < sets.Length; ++i)
            sets[i] = new HashSet<int>();
        foreach (var face in mesh.Faces)
            for (int i = 0; i < face.Vertices.Count; ++i)
            {
                int a = face.Vertices[i], b = face.Vertices[(i + 1) % face.Vertices.Count];
                sets[a].Add(b);
                sets[b].Add(a);
            }
        return sets.Select(s => (IReadOnlyList<int>)s.ToList()).ToList();
    }

    /// <summary>
    /// Copies the weights of the vertices on the +X side (in world space) to the vertices at their mirror image on the -X side, with every bone swapped for its
    /// left/right counterpart. Vertices without a partner within <paramref name="tolerance"/> are left alone.
    /// </summary>
    public static ObjectSkin MirrorPositiveToNegative(ObjectSkin skin, PolyMesh mesh, Matrix4x4 objectToWorld, Rig rig, float tolerance = 0.01f)
    {
        var world = mesh.Positions.Select(p => Vector3.Transform(p, objectToWorld)).ToArray();
        var source = new Dictionary<int, int>();
        for (int v = 0; v < world.Length; ++v)
        {
            if (world[v].X >= -tolerance)
                continue;
            var mirrored = new Vector3(-world[v].X, world[v].Y, world[v].Z);
            int best = -1;
            float bestDistance = tolerance;
            for (int u = 0; u < world.Length; ++u)
            {
                float d = Vector3.Distance(world[u], mirrored);
                if (world[u].X > 0f && d <= bestDistance)
                {
                    bestDistance = d;
                    best = u;
                }
            }
            if (best >= 0)
                source[v] = best;
        }
        int Counterpart(int bone)
        {
            int other = RigOps.MirrorOf(rig, bone);
            return other >= 0 ? other : bone;
        }
        return Rebuild(skin, v => source.TryGetValue(v, out var from) ? Read(skin, from).Select(p => (Counterpart(p.Bone), p.Weight)).ToList() : Read(skin, v));
    }
}
