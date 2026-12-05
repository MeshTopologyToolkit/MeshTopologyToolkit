using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>A mesh uploaded to the GPU: one interleaved vertex buffer, a 32-bit index buffer and a VAO.</summary>
public sealed unsafe class GpuMesh : IDisposable
{
    private readonly GlContext _ctx;
    private readonly uint _vao;
    private readonly uint _vbo;
    private readonly uint _ibo;
    private uint _wireIbo;
    private WireframeData? _wireframe;

    public GpuMesh(GlContext ctx, MeshVertexData data)
    {
        _ctx = ctx;
        var gl = ctx.Gl;
        Data = data;

        _vao = gl.GenVertexArray();
        gl.BindVertexArray(_vao);

        _vbo = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* v = data.Vertices)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Vertices.Length * sizeof(float)), v, data.HasMorph ? BufferUsageARB.DynamicDraw : BufferUsageARB.StaticDraw);

        _ibo = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _ibo);
        fixed (int* i = data.Indices)
            gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(data.Indices.Length * sizeof(int)), i, BufferUsageARB.StaticDraw);

        void Attr(uint location, int components, int offsetFloats)
        {
            gl.EnableVertexAttribArray(location);
            gl.VertexAttribPointer(location, components, VertexAttribPointerType.Float, false, (uint)MeshVertexData.Stride, (void*)(offsetFloats * sizeof(float)));
        }
        Attr(AttributeLocation.Position, 3, MeshVertexData.PositionOffset);
        Attr(AttributeLocation.Normal, 3, MeshVertexData.NormalOffset);
        Attr(AttributeLocation.Uv0, 2, MeshVertexData.Uv0Offset);
        Attr(AttributeLocation.Uv1, 2, MeshVertexData.Uv1Offset);
        Attr(AttributeLocation.Tangent, 4, MeshVertexData.TangentOffset);
        Attr(AttributeLocation.Color, 4, MeshVertexData.ColorOffset);
        Attr(AttributeLocation.Joints, 4, MeshVertexData.JointsOffset);
        Attr(AttributeLocation.Weights, 4, MeshVertexData.WeightsOffset);

        gl.BindVertexArray(0);
        ctx.CheckError("GpuMesh upload");
    }

    public MeshVertexData Data { get; }

    public void Bind() => _ctx.Gl.BindVertexArray(_vao);

    private float[]? _morphVertices;
    private float[] _uploadedWeights = Array.Empty<float>();

    /// <summary>
    /// Deforms the mesh with the morph target weights of the node that is about to draw it (null means all zero) and uploads the result.
    /// Nothing happens when the mesh has no morph targets or the buffer already holds these weights.
    /// </summary>
    public void ApplyMorphWeights(float[]? weights)
    {
        if (!Data.HasMorph)
            return;
        weights ??= Array.Empty<float>();
        if (weights.AsSpan().SequenceEqual(_uploadedWeights))
            return;

        _morphVertices ??= new float[Data.Vertices.Length];
        Data.ApplyMorph(weights, _morphVertices);

        var gl = _ctx.Gl;
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* v = _morphVertices)
            gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(_morphVertices.Length * sizeof(float)), v);
        _uploadedWeights = (float[])weights.Clone();
    }

    /// <summary>
    /// Draws the edges of the triangles of one draw call (an index into <see cref="MeshVertexData.Draws"/>). The mesh must be bound.
    /// Lines are used instead of a polygon mode so this works on every GL flavour.
    /// </summary>
    public void DrawWireframe(int drawIndex)
    {
        var gl = _ctx.Gl;
        if (_wireframe == null)
        {
            _wireframe = Data.BuildWireframe();
            if (_wireframe.Indices.Length > 0)
            {
                _wireIbo = gl.GenBuffer();
                gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _wireIbo);
                fixed (int* i = _wireframe.Indices)
                    gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(_wireframe.Indices.Length * sizeof(int)), i, BufferUsageARB.StaticDraw);
            }
        }

        if (_wireIbo == 0 || drawIndex < 0 || drawIndex >= _wireframe.Ranges.Length)
            return;
        var range = _wireframe.Ranges[drawIndex];
        if (range.IndexCount <= 0)
            return;

        // The element buffer binding is part of the VAO state: switch to the edge buffer for this draw and back afterwards.
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _wireIbo);
        gl.DrawElements(PrimitiveType.Lines, (uint)range.IndexCount, DrawElementsType.UnsignedInt, (void*)(range.StartIndex * sizeof(int)));
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, _ibo);
    }

    /// <summary>Draws one range. The mesh must be bound.</summary>
    public void Draw(in MeshDrawRange range)
    {
        if (range.IndexCount <= 0)
            return;
        _ctx.Gl.DrawElements(ToPrimitive(range.Topology), (uint)range.IndexCount, DrawElementsType.UnsignedInt, (void*)(range.StartIndex * sizeof(int)));
    }

    public static PrimitiveType ToPrimitive(MeshTopology topology) => topology switch
    {
        MeshTopology.Points => PrimitiveType.Points,
        MeshTopology.LineList => PrimitiveType.Lines,
        MeshTopology.LineLoop => PrimitiveType.LineLoop,
        MeshTopology.LineStrip => PrimitiveType.LineStrip,
        MeshTopology.TriangleList => PrimitiveType.Triangles,
        MeshTopology.TriangleStrip => PrimitiveType.TriangleStrip,
        MeshTopology.TriangleFan => PrimitiveType.TriangleFan,
        _ => throw new NotSupportedException($"Unsupported topology {topology}"),
    };

    public static bool IsTriangles(MeshTopology t) => t is MeshTopology.TriangleList or MeshTopology.TriangleStrip or MeshTopology.TriangleFan;

    public void Dispose()
    {
        _ctx.Gl.DeleteVertexArray(_vao);
        _ctx.Gl.DeleteBuffer(_vbo);
        _ctx.Gl.DeleteBuffer(_ibo);
        if (_wireIbo != 0)
            _ctx.Gl.DeleteBuffer(_wireIbo);
    }
}
