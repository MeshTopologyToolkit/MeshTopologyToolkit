using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>One frame of a vertex animated model: the position of every source vertex.</summary>
internal sealed class VertexFrame
{
    public VertexFrame(string name, float duration, Vector3[] positions, Vector3[]? normals = null)
    {
        Name = name;
        Duration = duration;
        Positions = positions;
        Normals = normals;
    }

    public string Name { get; }

    /// <summary>Seconds the frame lasts.</summary>
    public float Duration { get; }

    /// <summary>One position per source vertex.</summary>
    public Vector3[] Positions { get; }

    /// <summary>One normal per source vertex when the format stores them; null to compute them from the geometry.</summary>
    public Vector3[]? Normals { get; }
}

/// <summary>
/// Turns the frames of a vertex animated model (Quake MDL, Quake II MD2, Quake III MD3) into meshes and clips: the first frame is the mesh and
/// every other frame a morph target (deltas relative to the first frame). Consecutive frames that share a name without its trailing digits form
/// one clip that drives the weights of the targets. Normals are computed from the geometry of each frame (area weighted, shared by the copies
/// of a split vertex) unless the frames bring their own.
/// </summary>
internal static class VertexAnimation
{
    /// <summary>
    /// Builds the mesh of the first frame with a morph target for every other frame. <paramref name="source"/> maps every output vertex to its source
    /// vertex (the index into the positions of a frame), <paramref name="indices"/> are the triangles of the output vertices, counter clockwise.
    /// </summary>
    public static UnifiedIndexedMesh CreateMesh(string name, IReadOnlyList<int> source, ListMeshVertexAttribute<Vector2> uvs, IReadOnlyList<int> indices, IReadOnlyList<VertexFrame> frames)
    {
        var sourceCount = frames[0].Positions.Length;
        var framePositions = new Vector3[frames.Count][];
        var frameNormals = new Vector3[frames.Count][];
        var sourceNormals = new Vector3[sourceCount];
        for (int f = 0; f < frames.Count; ++f)
        {
            var sourcePositions = frames[f].Positions;
            var given = frames[f].Normals;
            if (given == null)
            {
                Array.Clear(sourceNormals, 0, sourceNormals.Length);
                for (int i = 0; i + 2 < indices.Count; i += 3)
                {
                    int a = source[indices[i]], b = source[indices[i + 1]], c = source[indices[i + 2]];
                    var n = Vector3.Cross(sourcePositions[b] - sourcePositions[a], sourcePositions[c] - sourcePositions[a]);
                    sourceNormals[a] += n;
                    sourceNormals[b] += n;
                    sourceNormals[c] += n;
                }
            }

            var positions = new Vector3[source.Count];
            var normals = new Vector3[source.Count];
            for (int i = 0; i < source.Count; ++i)
            {
                positions[i] = sourcePositions[source[i]];
                var n = given != null ? given[source[i]] : sourceNormals[source[i]];
                normals[i] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
            }
            framePositions[f] = positions;
            frameNormals[f] = normals;
        }

        var mesh = new UnifiedIndexedMesh(name);
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3>(framePositions[0]));
        mesh.AddAttribute(MeshAttributeKey.Normal, new ListMeshVertexAttribute<Vector3>(frameNormals[0]));
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        foreach (var index in indices) mesh.Indices.Add(index);
        mesh.DrawCalls.Add(new MeshDrawCall(0, MeshTopology.TriangleList, 0, indices.Count));

        for (int f = 1; f < frames.Count; ++f)
        {
            var positionDeltas = new ListMeshVertexAttribute<Vector3>();
            var normalDeltas = new ListMeshVertexAttribute<Vector3>();
            for (int i = 0; i < source.Count; ++i)
            {
                positionDeltas.Add(framePositions[f][i] - framePositions[0][i]);
                normalDeltas.Add(frameNormals[f][i] - frameNormals[0][i]);
            }
            mesh.MorphTargets.Add(new MorphTarget(frames[f].Name) { PositionDeltas = positionDeltas, NormalDeltas = normalDeltas });
        }
        return mesh;
    }

    /// <summary>Builds a model of one mesh (Quake MDL, MD2): the mesh of <see cref="CreateMesh"/>, one node and a clip for every run of frames.</summary>
    public static GameModel Build(string name, string format, GameModelReadOptions options, IReadOnlyList<int> source, ListMeshVertexAttribute<Vector2> uvs,
        IReadOnlyList<int> indices, IReadOnlyList<VertexFrame> frames, Material material)
    {
        var mesh = CreateMesh(name, source, uvs, indices, frames);
        var content = new FileContainer();
        var transform = new SpaceTransform(SpaceTransform.X_ZY, options.Scale);
        content.FileToGltfTransform = transform;
        content.AddSingleMeshScene(new MeshReference(mesh, new[] { material }));
        var node = content.Scenes[content.Scenes.Count - 1].Children[0];

        var bounds = new BoundingBox3(mesh.GetAttribute<Vector3>(MeshAttributeKey.Position));
        var result = new GameModel(content, format, transform)
        {
            BoundsMin = bounds.Min,
            BoundsMax = bounds.Max,
        };

        // Clips: runs of frames with the same name once the trailing digits are removed.
        var sequences = new List<GameModelSequence>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var numTargets = frames.Count - 1;
        for (int first = 0; first < frames.Count;)
        {
            var label = ClipName(frames[first].Name);
            var last = first + 1;
            // A run goes on while the name matches and the number counts up (Quake II has death101..death112 and then death201..).
            while (last < frames.Count && ClipName(frames[last].Name) == label && Continues(frames[last - 1].Name, frames[last].Name)) ++last;

            var clipName = label;
            for (int n = 2; !usedNames.Add(clipName); ++n) clipName = label + "_" + n;
            var lower = label.ToLowerInvariant();
            var looping = !lower.Contains("death") && !lower.Contains("deth");
            var sequence = new GameModelSequence(clipName, options.QuakeFrameRate, last - first, looping, 0, Vector3.Zero, Array.Empty<GameModelEvent>());
            sequences.Add(sequence);

            if (options.IncludeAnimations && numTargets > 0)
            {
                var curve = new MorphWeightCurve();
                var time = 0f;
                for (int f = first; f < last; ++f)
                {
                    var weights = new float[numTargets];
                    if (f > 0) weights[f - 1] = 1f;
                    curve.Add(time, weights);
                    time += frames[f].Duration;
                }
                var animation = new Animation(clipName);
                animation.Tracks.Add(new AnimationTrack(node, node.Name) { MorphWeights = curve });
                content.Add(animation);
                sequence.AnimationName = clipName;
            }
            first = last;
        }
        result.Sequences = sequences;
        return result;
    }

    /// <summary>False when both names end in a number and the second is not the first plus one.</summary>
    private static bool Continues(string previous, string next)
        => !TryTrailingNumber(previous, out var a) || !TryTrailingNumber(next, out var b) || b == a + 1;

    private static bool TryTrailingNumber(string name, out long number)
    {
        var end = name.Length;
        while (end > 0 && char.IsDigit(name[end - 1])) --end;
        var digits = name.Substring(end);
        number = 0;
        return end > 0 && digits.Length > 0 && digits.Length <= 9 && long.TryParse(digits, out number);
    }

    /// <summary>"stand12" becomes "stand". A name made only of digits is kept as it is.</summary>
    public static string ClipName(string frameName)
    {
        var end = frameName.Length;
        while (end > 0 && char.IsDigit(frameName[end - 1])) --end;
        return end == 0 ? frameName : frameName.Substring(0, end);
    }
}
