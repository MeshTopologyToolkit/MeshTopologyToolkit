using System.Numerics;
using MeshTopologyToolkit.Viewer.Playback;
using MeshTopologyToolkit.Viewer.Lighting;
using Silk.NET.OpenGL;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>A line segment in world space and its color.</summary>
public readonly record struct OverlayLine(Vector3 From, Vector3 To, Vector4 Color);

/// <summary>Everything the renderer needs to draw one frame.</summary>
public sealed class RenderFrame
{
    public Matrix4x4 View { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 Projection { get; set; } = Matrix4x4.Identity;
    public Vector3 CameraPosition { get; set; }
    public ResolvedLight Light { get; set; }
    public Vector3 AmbientSky { get; set; }
    public Vector3 AmbientGround { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public Vector4 ClearColor { get; set; } = new Vector4(0.12f, 0.14f, 0.18f, 1f);

    /// <summary>Cull back faces of single-sided materials (off by default: not every file format has consistent winding).</summary>
    public bool BackfaceCulling { get; set; }

    /// <summary>Shaded, flat, without textures or as a wireframe.</summary>
    public ViewMode ViewMode { get; set; } = ViewMode.Shaded;

    /// <summary>Draw the joints of every skin as lines on top of the scene.</summary>
    public bool ShowBones { get; set; }

    /// <summary>Draw the X/Y/Z orientation gizmo in the top-right corner.</summary>
    public bool ShowAxes { get; set; } = true;

    /// <summary>Extra world space lines drawn on top of the scene (selection outlines and the like).</summary>
    public IReadOnlyList<OverlayLine>? OverlayLines { get; set; }

    /// <summary>Device pixels per logical pixel (render scaling), so the gizmo has the same size on HiDPI screens.</summary>
    public float PixelScale { get; set; } = 1f;

    /// <summary>A reference picture drawn behind everything (null = none).</summary>
    public BackdropLayer? Backdrop { get; set; }

    /// <summary>The viewport grid, drawn depth tested before transparent surfaces. Drawn even when no scene is loaded.</summary>
    public OverlayLayer? Grid { get; set; }

    /// <summary>Layers drawn after the scene: the depth tested ones first, then the ones that are always visible.</summary>
    public IReadOnlyList<OverlayLayer>? Overlays { get; set; }

    /// <summary>Axes of the orientation gizmo; null means the canonical X, Y and Z.</summary>
    public IReadOnlyList<GizmoAxis>? GizmoAxes { get; set; }
}

/// <summary>
/// Draws a scene graph (<see cref="Node"/> tree): uploads meshes and textures lazily, evaluates node and skin matrices each
/// frame, and renders opaque, alpha-masked and then alpha-blended draws with a per-pixel lit shader.
/// All methods must be called on the thread that owns the GL context.
/// </summary>
public sealed class SceneRenderer : IDisposable
{
    private sealed class RenderItem
    {
        public Node Node = null!;
        public GpuMesh Gpu = null!;
        public MaterialDescription[] Materials = Array.Empty<MaterialDescription>();
        public Skin? Skin;
        public bool Skinned;
        public Matrix4x4[]? SkinMatrices;
        public float[]? BoneFloats;
        public Vector3 LocalCenter;
    }

    private struct DrawCommand
    {
        public RenderItem Item;
        public MeshDrawRange Range;
        public int DrawIndex;
        public bool Wireframe;
        public MaterialDescription Material;
        public ShaderFeature Features;
        public float Depth;
    }

    private readonly GlContext _ctx;
    private readonly TextureCache _textures;
    private readonly Dictionary<IMesh, GpuMesh?> _meshes = new();
    private readonly Dictionary<ShaderFeature, ShaderProgram?> _programs = new();
    private readonly List<RenderItem> _items = new();
    private readonly List<DrawCommand> _opaque = new();
    private readonly List<DrawCommand> _blended = new();
    private readonly HashSet<Skin> _warnedSkins = new();
    private readonly DebugLines _lines;
    private readonly OverlayRenderer _overlays;
    private readonly BackdropRenderer _backdrops;
    private string? _vertexBody;
    private string? _fragmentBody;
    private ScenePose? _pose;
    private HashSet<Node> _joints = new();

    public SceneRenderer(GlContext ctx)
    {
        _ctx = ctx;
        _textures = new TextureCache(ctx);
        _lines = new DebugLines(ctx);
        _overlays = new OverlayRenderer(ctx);
        _backdrops = new BackdropRenderer(ctx);
    }

    /// <summary>Bounds of the scene in its bind pose (world space). Empty if nothing is drawable.</summary>
    public BoundingBox3 Bounds { get; private set; } = BoundingBox3.Empty;

    /// <summary>Replaces the drawn scene. The nodes are displayed live: later transform changes (animation) show up on the next frame.</summary>
    public void SetScene(Node? root)
    {
        _items.Clear();
        _joints = new HashSet<Node>();
        _warnedSkins.Clear();
        Bounds = BoundingBox3.Empty;
        _pose = null;
        if (root == null)
            return;

        _pose = new ScenePose(root);
        _pose.Update();

        var bounds = BoundingBox3.Empty;
        foreach (var node in new[] { root }.Concat(root.VisitAllChildren()))
        {
            var meshRef = node.Mesh;
            if (meshRef == null)
                continue;
            var gpu = GetMesh(meshRef.Mesh);
            if (gpu == null)
                continue;

            var item = new RenderItem
            {
                Node = node,
                Gpu = gpu,
                Materials = meshRef.Materials.Select(MaterialDescription.From).ToArray(),
                Skin = meshRef.Skin,
            };
            var meshBounds = gpu.Data.Bounds;
            item.LocalCenter = meshBounds.IsEmpty ? Vector3.Zero : meshBounds.Center();

            if (item.Skin != null && (gpu.Data.Features & MeshVertexFeatures.Skin) != 0)
            {
                if (item.Skin.Joints.Count <= ShaderFeatureSet.MaxBones)
                {
                    item.Skinned = true;
                    item.SkinMatrices = new Matrix4x4[item.Skin.Joints.Count];
                    item.BoneFloats = new float[item.Skin.Joints.Count * ScenePose.FloatsPerBone];
                }
                else
                {
                    _ctx.Log($"Skin has {item.Skin.Joints.Count} joints; the viewer supports {ShaderFeatureSet.MaxBones}. Drawing it unskinned.");
                }
                foreach (var joint in item.Skin.Joints)
                    _joints.Add(joint);
            }

            _items.Add(item);

            if (!meshBounds.IsEmpty)
            {
                // glTF skinned meshes are expressed in the space the joint matrices map into, so their node transform does not apply.
                bounds = bounds.Merge(item.Skinned ? meshBounds : meshBounds.Transform(_pose.GetWorld(node)));
            }
        }
        Bounds = bounds;
    }

    private GpuMesh? GetMesh(IMesh mesh)
    {
        if (_meshes.TryGetValue(mesh, out var existing))
            return existing;
        GpuMesh? gpu = null;
        try
        {
            gpu = new GpuMesh(_ctx, MeshVertexData.Build(mesh));
        }
        catch (Exception e)
        {
            _ctx.Log($"Mesh {mesh.Name ?? "<unnamed>"} skipped: {e.Message}");
        }
        _meshes[mesh] = gpu;
        return gpu;
    }

    private ShaderProgram? GetProgram(ShaderFeature features)
    {
        if (_programs.TryGetValue(features, out var existing))
            return existing;
        ShaderProgram? program = null;
        try
        {
            _vertexBody ??= ShaderSource.LoadEmbedded("mesh.vert.glsl");
            _fragmentBody ??= ShaderSource.LoadEmbedded("mesh.frag.glsl");
            program = new ShaderProgram(_ctx, _vertexBody, _fragmentBody, ShaderFeatureSet.ToDefines(features), AttributeLocation.MeshAttributes);
        }
        catch (Exception e)
        {
            _ctx.Log($"Shader variant {features} failed: {e.Message}");
        }
        _programs[features] = program;
        return program;
    }

    public void Render(RenderFrame frame)
    {
        var gl = _ctx.Gl;
        gl.Viewport(0, 0, (uint)Math.Max(1, frame.Width), (uint)Math.Max(1, frame.Height));
        gl.ClearColor(frame.ClearColor.X, frame.ClearColor.Y, frame.ClearColor.Z, frame.ClearColor.W);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(true);
        gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));

        var viewProjection = frame.View * frame.Projection;
        if (frame.Backdrop != null)
            _backdrops.Draw(frame.Backdrop, frame.View, frame.Projection, frame.Width, frame.Height);
        if (_pose != null)
        {
            _pose.Update();
            BuildCommands(frame);

            gl.Disable(EnableCap.Blend);
            foreach (var cmd in _opaque)
                Draw(cmd, frame, viewProjection);

            DrawOverlay(frame.Grid, frame, viewProjection);

            if (_blended.Count > 0)
            {
                gl.Enable(EnableCap.Blend);
                gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                gl.DepthMask(false);
                foreach (var cmd in _blended)
                    Draw(cmd, frame, viewProjection);
                gl.DepthMask(true);
                gl.Disable(EnableCap.Blend);
            }

            gl.BindVertexArray(0);
            if (frame.ShowBones)
                DrawBones(viewProjection);
        }
        else
        {
            DrawOverlay(frame.Grid, frame, viewProjection);
        }

        if (frame.Overlays is { Count: > 0 } layers)
        {
            foreach (var layer in layers)
                if (layer.DepthTest)
                    DrawOverlay(layer, frame, viewProjection);
            foreach (var layer in layers)
                if (!layer.DepthTest)
                    DrawOverlay(layer, frame, viewProjection);
        }

        if (frame.OverlayLines is { Count: > 0 } overlay)
        {
            foreach (var line in overlay)
                _lines.Add(line.From, line.To, line.Color);
            _lines.Flush(viewProjection);
        }

        if (frame.ShowAxes)
            DrawAxisGizmo(frame);

        _ctx.CheckError("SceneRenderer.Render");
        _ctx.ResetState();
    }

    private void DrawOverlay(OverlayLayer? layer, RenderFrame frame, in Matrix4x4 viewProjection)
    {
        if (layer != null)
            _overlays.Draw(layer, viewProjection, frame.CameraPosition, frame.Width, frame.Height, frame.PixelScale);
    }

    /// <summary>Draws the X/Y/Z orientation hint into a small square in the top-right corner of the viewport.</summary>
    private void DrawAxisGizmo(RenderFrame frame)
    {
        var gl = _ctx.Gl;
        int size = (int)(96 * frame.PixelScale);
        int margin = (int)(8 * frame.PixelScale);
        size = Math.Min(size, Math.Min(frame.Width, frame.Height));
        if (size < 16)
            return;

        // GL's origin is the bottom-left corner, so this is the top-right of the viewport.
        gl.Viewport(Math.Max(0, frame.Width - size - margin), Math.Max(0, frame.Height - size - margin), (uint)size, (uint)size);
        foreach (var s in AxisGizmo.Build(frame.View, frame.GizmoAxes ?? AxisGizmo.DefaultAxes))
            _lines.Add(s.From, s.To, s.Color);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _lines.Flush(AxisGizmo.Projection);
        gl.Disable(EnableCap.Blend);
        gl.Viewport(0, 0, (uint)Math.Max(1, frame.Width), (uint)Math.Max(1, frame.Height));
    }

    private void BuildCommands(RenderFrame frame)
    {
        _opaque.Clear();
        _blended.Clear();
        Func<Texture, bool> available = t => _textures.Get(t) != null;

        foreach (var item in _items)
        {
            if (item.Skinned && item.Skin != null)
            {
                _pose!.TryGetSkinMatrices(item.Skin, item.SkinMatrices!);
                ScenePose.PackBoneRows(item.SkinMatrices!, item.BoneFloats!);
            }

            var world = _pose!.GetWorld(item.Node);
            var center = Vector3.Transform(item.LocalCenter, item.Skinned ? Matrix4x4.Identity : world);
            float depth = Vector3.DistanceSquared(center, frame.CameraPosition);

            var draws = item.Gpu.Data.Draws;
            for (int drawIndex = 0; drawIndex < draws.Count; drawIndex++)
            {
                var range = draws[drawIndex];
                var material = range.MaterialIndex >= 0 && range.MaterialIndex < item.Materials.Length
                    ? item.Materials[range.MaterialIndex]
                    : MaterialDescription.Default;
                var vertexFeatures = item.Gpu.Data.Features;
                var features = material.GetFeatures(vertexFeatures, item.Skinned, available);
                if (!GpuMesh.IsTriangles(range.Topology) || (vertexFeatures & MeshVertexFeatures.Normals) == 0)
                    features |= ShaderFeature.Unlit;
                features = ViewModes.Apply(features, frame.ViewMode);

                bool wireframe = frame.ViewMode == ViewMode.Wireframe && GpuMesh.IsTriangles(range.Topology);
                var cmd = new DrawCommand { Item = item, Range = range, DrawIndex = drawIndex, Wireframe = wireframe, Material = material, Features = features, Depth = depth };
                // Edges are drawn opaque: blending lines of a see-through material only makes them harder to read.
                if (material.AlphaMode == AlphaMode.Blend && frame.ViewMode != ViewMode.Wireframe)
                    _blended.Add(cmd);
                else
                    _opaque.Add(cmd);
            }
        }

        _blended.Sort((a, b) => b.Depth.CompareTo(a.Depth));
    }

    private void Draw(in DrawCommand cmd, RenderFrame frame, in Matrix4x4 viewProjection)
    {
        var program = GetProgram(cmd.Features);
        if (program == null)
            return;

        var gl = _ctx.Gl;
        var item = cmd.Item;
        var material = cmd.Material;

        // Meshes that several nodes share are re-uploaded when the next node has different weights.
        item.Gpu.ApplyMorphWeights(item.Node.MorphWeights);

        if (frame.BackfaceCulling && !material.DoubleSided && !cmd.Wireframe)
        {
            gl.Enable(EnableCap.CullFace);
            gl.CullFace(TriangleFace.Back);
        }
        else
        {
            gl.Disable(EnableCap.CullFace);
        }

        program.Use();
        program.Set("uViewProj", viewProjection);
        program.Set("uModel", item.Skinned ? Matrix4x4.Identity : _pose!.GetWorld(item.Node));
        program.Set("uCamPos", frame.CameraPosition);
        program.Set("uLightVec", frame.Light.Vector);
        program.Set("uLightColor", frame.Light.Color);
        program.Set("uPointAtten", frame.Light.PointAttenuation);
        program.Set("uAmbientSky", frame.AmbientSky);
        program.Set("uAmbientGround", frame.AmbientGround);

        program.Set("uBaseColor", material.BaseColor);
        program.Set("uEmissive", material.Emissive);
        program.Set("uMetallic", material.Metallic);
        program.Set("uRoughness", material.Roughness);
        program.Set("uNormalScale", material.NormalScale);
        program.Set("uAlphaCutoff", material.AlphaCutoff);

        BindTexture(program, cmd.Features, ShaderFeature.BaseColorTexture, material.BaseColorTexture, "uBaseTex", 0);
        BindTexture(program, cmd.Features, ShaderFeature.NormalMap, material.NormalTexture, "uNormalTex", 1);
        BindTexture(program, cmd.Features, ShaderFeature.EmissiveTexture, material.EmissiveTexture, "uEmissiveTex", 2);
        BindTexture(program, cmd.Features, ShaderFeature.MetallicRoughnessTexture, material.MetallicRoughnessTexture, "uMRTex", 3);
        BindTexture(program, cmd.Features, ShaderFeature.Lightmap, material.LightmapTexture, "uLightTex", 4);

        if (item.Skinned && item.BoneFloats != null)
            program.SetVec4Array("uBones", item.BoneFloats, item.SkinMatrices!.Length * 3);

        item.Gpu.Bind();
        if (cmd.Wireframe)
            item.Gpu.DrawWireframe(cmd.DrawIndex);
        else
            item.Gpu.Draw(cmd.Range);
    }

    private void BindTexture(ShaderProgram program, ShaderFeature features, ShaderFeature flag, Texture? texture, string uniform, int unit)
    {
        if ((features & flag) == 0 || texture == null)
            return;
        var gpu = _textures.Get(texture);
        if (gpu == null)
            return;
        gpu.Bind(unit);
        program.Set(uniform, unit);
    }

    private void DrawBones(in Matrix4x4 viewProjection)
    {
        foreach (var joint in _joints)
        {
            if (joint.Parent == null || !_joints.Contains(joint.Parent))
                continue;
            var from = _pose!.GetWorld(joint.Parent).Translation;
            var to = _pose.GetWorld(joint).Translation;
            _lines.Add(from, to, new Vector4(1f, 0.85f, 0.2f, 1f));
        }
        _lines.Flush(viewProjection);
    }

    public void Dispose()
    {
        foreach (var m in _meshes.Values)
            m?.Dispose();
        _meshes.Clear();
        foreach (var p in _programs.Values)
            p?.Dispose();
        _programs.Clear();
        _textures.Dispose();
        _lines.Dispose();
        _overlays.Dispose();
        _backdrops.Dispose();
    }
}
