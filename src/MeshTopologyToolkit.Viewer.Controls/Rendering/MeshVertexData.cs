using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>One draw call of a packed mesh: a range of its index buffer drawn with one material.</summary>
public readonly struct MeshDrawRange
{
    public MeshDrawRange(MeshTopology topology, int startIndex, int indexCount, int materialIndex)
    {
        Topology = topology;
        StartIndex = startIndex;
        IndexCount = indexCount;
        MaterialIndex = materialIndex;
    }

    public MeshTopology Topology { get; }
    public int StartIndex { get; }
    public int IndexCount { get; }
    public int MaterialIndex { get; }
}

/// <summary>
/// CPU-side, GL-free vertex data of a mesh in the viewer's fixed interleaved layout
/// (all floats): position(3) normal(3) uv0(2) uv1(2) tangent(4) color(4) joints(4) weights(4).
/// Missing attributes get neutral defaults so one vertex format serves every mesh; <see cref="Features"/> tells the shader
/// which of them are real.
/// </summary>
public sealed class MeshVertexData
{
    public const int PositionOffset = 0;
    public const int NormalOffset = 3;
    public const int Uv0Offset = 6;
    public const int Uv1Offset = 8;
    public const int TangentOffset = 10;
    public const int ColorOffset = 14;
    public const int JointsOffset = 18;
    public const int WeightsOffset = 22;
    public const int FloatsPerVertex = 26;
    public const int Stride = FloatsPerVertex * sizeof(float);

    private MeshVertexData(float[] vertices, int[] indices, List<MeshDrawRange> draws, MeshVertexFeatures features, BoundingBox3 bounds)
    {
        Vertices = vertices;
        Indices = indices;
        Draws = draws;
        Features = features;
        Bounds = bounds;
    }

    public float[] Vertices { get; }
    public int[] Indices { get; }
    public IReadOnlyList<MeshDrawRange> Draws { get; }
    public MeshVertexFeatures Features { get; }

    /// <summary>Bounds of the bind-pose positions in mesh space.</summary>
    public BoundingBox3 Bounds { get; }

    public int VertexCount => Vertices.Length / FloatsPerVertex;

    public static MeshVertexData Build(IMesh mesh)
    {
        var unified = mesh.AsUnified();
        if (!unified.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions))
            throw new InvalidOperationException("Mesh has no positions.");

        var hasNormals = unified.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals);
        var hasUv0 = unified.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uv0);
        var hasUv1 = unified.TryGetAttribute<Vector2>(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), out var uv1);
        var hasTangents = unified.TryGetAttribute<Vector4>(MeshAttributeKey.Tangent, out var tangents);
        var hasColors = unified.TryGetAttribute<Vector4>(MeshAttributeKey.Color, out var colors);
        var hasJoints = unified.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints);
        var hasWeights = unified.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights);
        bool hasSkin = hasJoints && hasWeights;

        int count = positions.Count;
        var data = new float[count * FloatsPerVertex];
        for (int i = 0; i < count; i++)
        {
            int o = i * FloatsPerVertex;
            Set3(data, o + PositionOffset, positions[i]);
            Set3(data, o + NormalOffset, hasNormals && i < normals.Count ? normals[i] : Vector3.UnitY);
            Set2(data, o + Uv0Offset, hasUv0 && i < uv0.Count ? uv0[i] : Vector2.Zero);
            Set2(data, o + Uv1Offset, hasUv1 && i < uv1.Count ? uv1[i] : Vector2.Zero);
            Set4(data, o + TangentOffset, hasTangents && i < tangents.Count ? tangents[i] : new Vector4(1, 0, 0, 1));
            Set4(data, o + ColorOffset, hasColors && i < colors.Count ? colors[i] : Vector4.One);
            Set4(data, o + JointsOffset, hasSkin && i < joints.Count ? joints[i] : Vector4.Zero);
            Set4(data, o + WeightsOffset, hasSkin && i < weights.Count ? weights[i] : Vector4.Zero);
        }

        var draws = new List<MeshDrawRange>();
        foreach (var call in unified.DrawCalls)
            draws.Add(new MeshDrawRange(call.Type, call.StartIndex, call.NumIndices, call.MaterialIndex));

        var features = MeshVertexFeatures.None;
        if (hasNormals) features |= MeshVertexFeatures.Normals;
        if (hasUv0) features |= MeshVertexFeatures.Uv0;
        if (hasUv1) features |= MeshVertexFeatures.Uv1;
        if (hasTangents) features |= MeshVertexFeatures.Tangents;
        if (hasColors) features |= MeshVertexFeatures.Colors;
        if (hasSkin) features |= MeshVertexFeatures.Skin;

        var bounds = count > 0 ? new BoundingBox3(positions) : BoundingBox3.Empty;
        var result = new MeshVertexData(data, unified.Indices.ToArray(), draws, features, bounds);
        if (unified.MorphTargets.Count > 0)
            result._morphSource = unified;
        return result;
    }

    private UnifiedIndexedMesh? _morphSource;
    private Vector3[]? _morphPositions;
    private Vector3[]? _morphNormals;

    /// <summary>True when the mesh has morph targets, so <see cref="ApplyMorph"/> can deform it.</summary>
    public bool HasMorph => _morphSource != null;

    /// <summary>
    /// Fills <paramref name="destination"/> (as long as <see cref="Vertices"/>) with the bind-pose vertices deformed by the morph targets:
    /// positions and normals are blended, everything else is copied. The weights are one per target; missing weights count as zero.
    /// </summary>
    public void ApplyMorph(ReadOnlySpan<float> weights, float[] destination)
    {
        if (_morphSource == null)
            throw new InvalidOperationException("The mesh has no morph targets.");
        if (destination.Length < Vertices.Length)
            throw new ArgumentException("The destination is too small.", nameof(destination));

        Array.Copy(Vertices, destination, Vertices.Length);
        int count = VertexCount;
        bool normals = (Features & MeshVertexFeatures.Normals) != 0;
        _morphPositions ??= new Vector3[count];
        if (normals)
            _morphNormals ??= new Vector3[count];

        MorphBlender.Blend(_morphSource, weights, _morphPositions, normals ? _morphNormals : Span<Vector3>.Empty);
        for (int i = 0; i < count; i++)
        {
            int o = i * FloatsPerVertex;
            Set3(destination, o + PositionOffset, _morphPositions[i]);
            if (normals)
                Set3(destination, o + NormalOffset, _morphNormals![i]);
        }
    }

    /// <summary>
    /// Turns every triangle draw into a de-duplicated list of its edges (a <see cref="MeshTopology.LineList"/> over the same vertices),
    /// for the wireframe view. The result has one range per entry of <see cref="Draws"/>; draws that are not triangles get an empty range.
    /// </summary>
    public WireframeData BuildWireframe()
    {
        var lines = new List<int>();
        var ranges = new MeshDrawRange[Draws.Count];
        var seen = new HashSet<long>();
        var indices = (IList<int>)Indices;

        for (int i = 0; i < Draws.Count; i++)
        {
            var draw = Draws[i];
            bool triangles = draw.Topology is MeshTopology.TriangleList or MeshTopology.TriangleStrip or MeshTopology.TriangleFan;
            if (!triangles || draw.StartIndex < 0 || draw.IndexCount <= 0 || draw.StartIndex + draw.IndexCount > Indices.Length)
            {
                ranges[i] = new MeshDrawRange(MeshTopology.LineList, 0, 0, draw.MaterialIndex);
                continue;
            }

            seen.Clear();
            int start = lines.Count;
            void Edge(int a, int b)
            {
                if (a == b)
                    return;
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!seen.Add(key))
                    return;
                lines.Add(a);
                lines.Add(b);
            }

            foreach (var face in new MeshDrawCall(draw.Topology, draw.StartIndex, draw.IndexCount).GetFaces(indices))
            {
                Edge(face.A, face.B);
                Edge(face.B, face.C);
                Edge(face.C, face.A);
            }
            ranges[i] = new MeshDrawRange(MeshTopology.LineList, start, lines.Count - start, draw.MaterialIndex);
        }
        return new WireframeData(lines.ToArray(), ranges);
    }

    private static void Set2(float[] d, int o, Vector2 v) { d[o] = v.X; d[o + 1] = v.Y; }
    private static void Set3(float[] d, int o, Vector3 v) { d[o] = v.X; d[o + 1] = v.Y; d[o + 2] = v.Z; }
    private static void Set4(float[] d, int o, Vector4 v) { d[o] = v.X; d[o + 1] = v.Y; d[o + 2] = v.Z; d[o + 3] = v.W; }
}

/// <summary>Edge index buffer of a mesh for the wireframe view; <see cref="Ranges"/> is aligned with <see cref="MeshVertexData.Draws"/>.</summary>
public sealed class WireframeData
{
    public WireframeData(int[] indices, MeshDrawRange[] ranges)
    {
        Indices = indices;
        Ranges = ranges;
    }

    public int[] Indices { get; }
    public MeshDrawRange[] Ranges { get; }
}

/// <summary>Which optional vertex attributes a mesh really has (the rest hold neutral defaults).</summary>
[Flags]
public enum MeshVertexFeatures
{
    None = 0,
    Normals = 1,
    Uv0 = 2,
    Uv1 = 4,
    Tangents = 8,
    Colors = 16,
    Skin = 32,
}
