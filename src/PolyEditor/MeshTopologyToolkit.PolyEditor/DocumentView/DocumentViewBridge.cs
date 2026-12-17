using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Controls;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.DocumentView;

/// <summary>Shows the document in the viewport: the objects as the scene, the selection as white edges drawn over it.</summary>
internal sealed class DocumentViewBridge
{
    private static readonly Vector4 SelectionColor = new(1f, 1f, 1f, 1f);

    private readonly PolyDocument _document;
    private static readonly Vector4 EdgedColor = new(0.1f, 0.1f, 0.12f, 0.9f);

    private OverlayLayer? _selectionLayer;
    private OverlayLayer? _edgedLayer;
    private IReadOnlyList<OverlayLayer> _subLayers = Array.Empty<OverlayLayer>();
    private bool _edgedFaces;
    private bool _showChecker;
    private Texture? _checker;
    private Texture? _trimChecker;
    private string? _trimCheckerKey;
    private IReadOnlyList<OverlayLayer> _toolLayers = Array.Empty<OverlayLayer>();
    private OverlayLayer? _uvLayer;
    private readonly SceneViewerControl _viewer;
    private bool _posed;
    private int _weightBone = -1;
    private OverlayLayer? _weightLayer;
    private Dictionary<int, Vector3[]> _deformed = new();

    /// <summary>Show the skinned meshes in the pose of the rig (display only).</summary>
    public bool Posed
    {
        get => _posed;
        set
        {
            if (_posed == value)
                return;
            _posed = value;
            Refresh();
        }
    }

    /// <summary>The bone whose weights are shown as a heat map on the skinned meshes, or -1 for none.</summary>
    public int WeightBone
    {
        get => _weightBone;
        set
        {
            if (_weightBone == value)
                return;
            _weightBone = value;
            RefreshSelection();
        }
    }

    public DocumentViewBridge(PolyDocument document, SceneViewerControl viewer)
    {
        _document = document;
        _viewer = viewer;
        document.Changed += Refresh;
        document.SelectionChanged += RefreshSelection;
        document.SubObjectChanged += RefreshSelection;
        Refresh();
    }

    /// <summary>
    /// Shows the corners selected in the UV editor as orange points on the object (null or an empty set clears them).
    /// </summary>
    public void SetUvHighlight(SceneObject? o, PolyMesh? mesh, IReadOnlyCollection<(int Face, int Corner)>? corners)
    {
        if (o == null || mesh == null || corners == null || corners.Count == 0)
            _uvLayer = null;
        else
        {
            var layer = new OverlayLayer { DepthTest = true, DepthBias = 0.0025f };
            var matrix = o.LocalToWorld;
            var seen = new HashSet<int>();
            foreach (var (face, corner) in corners)
            {
                if (face >= mesh.Faces.Count || corner >= mesh.Faces[face].Count)
                    continue;
                int vertex = mesh.Faces[face].Vertices[corner];
                if (seen.Add(vertex))
                    layer.Points.Add(new OverlayPoint(Vector3.Transform(mesh.Positions[vertex], matrix), new Vector4(1f, 0.6f, 0.1f, 1f), 8f));
            }
            _uvLayer = layer;
        }
        ApplyOverlays();
    }

    /// <summary>Layers of the active tool (gizmo) drawn after the selection edges.</summary>
    public IReadOnlyList<OverlayLayer> ToolLayers
    {
        get => _toolLayers;
        set
        {
            _toolLayers = value;
            ApplyOverlays();
        }
    }

    /// <summary>Draws the edges of every object over the shaded surface (3ds Max's Edged Faces).</summary>
    public bool EdgedFaces
    {
        get => _edgedFaces;
        set
        {
            if (_edgedFaces == value)
                return;
            _edgedFaces = value;
            RefreshSelection();
        }
    }

    /// <summary>Shows a checker texture on every material (viewport only), to judge the UVs.</summary>
    public bool ShowChecker
    {
        get => _showChecker;
        set
        {
            if (_showChecker == value)
                return;
            _showChecker = value;
            Refresh();
        }
    }

    private void ApplyOverlays()
    {
        var layers = new List<OverlayLayer>();
        if (_edgedLayer != null && !_edgedLayer.IsEmpty)
            layers.Add(_edgedLayer);
        if (_selectionLayer != null && !_selectionLayer.IsEmpty)
            layers.Add(_selectionLayer);
        if (_weightLayer != null && !_weightLayer.IsEmpty)
            layers.Add(_weightLayer);
        layers.AddRange(_subLayers.Where(l => !l.IsEmpty));
        if (_uvLayer != null && !_uvLayer.IsEmpty)
            layers.Add(_uvLayer);
        layers.AddRange(_toolLayers.Where(l => !l.IsEmpty));
        _viewer.Overlays = layers.Count == 0 ? null : layers;
    }

    /// <summary>The bounds of everything in the document in world space; empty when nothing is shown.</summary>
    public BoundingBox3 Bounds
    {
        get
        {
            var box = default(BoundingBox3);
            bool first = true;
            foreach (var o in _document.Objects)
            {
                var b = o.WorldBounds;
                if (b.IsEmpty)
                    continue;
                box = first ? b : box.Merge(b.Min).Merge(b.Max);
                first = false;
            }
            return box;
        }
    }

    private void Refresh()
    {
        _deformed = new Dictionary<int, Vector3[]>();
        if (_posed && _document.Rig is { IsPosed: true } rig)
            foreach (var o in _document.Objects)
                if (_document.ValidSkin(o.Id) is { } skin)
                    _deformed[o.Id] = RigOps.Deform(o.Mesh, o.LocalToWorld, skin, rig);
        _viewer.Content = _document.Objects.Any(o => o.Mesh.Faces.Count > 0) ? SceneBuilder.ToContainer(_document, null, includeHidden: false, baseTexture: _showChecker ? (_checker ??= CheckerTexture.Create()) : null, trimPlaceholder: TrimPlaceholder(), deformed: _deformed) : null;
        RefreshSelection();
    }

    /// <summary>The generated trim checker shown on the trim sheet material while the sheet has no texture of its own.</summary>
    private Texture? TrimPlaceholder()
    {
        if (_document.TrimSheet is not { } sheet || !string.IsNullOrEmpty(sheet.Albedo))
            return null;
        var key = $"{sheet.Width}:{string.Join(",", sheet.TrimHeights)}";
        if (_trimChecker == null || _trimCheckerKey != key)
        {
            var args = sheet.ToArguments();
            _trimChecker = new Texture(UltimateTrim.TrimTextures.BuildCheckerPng(args.WidthInPixels, args.HeightInPixels, 4, args.TrimRecepies[0].HeightInPixels, 0));
            _trimCheckerKey = key;
        }
        return _trimChecker;
    }

    private void RefreshSelection()
    {
        var layer = new OverlayLayer { DepthTest = true, DepthBias = 0.0005f };
        int editing = _document.Level == SubLevel.Object ? -1 : _document.EditObjectId;
        foreach (var o in _document.SelectedObjects.Where(o => o.Id != editing))
        {
            var matrix = o.LocalToWorld;
            var positions = PositionsOf(o);
            foreach (var edge in o.Mesh.Topology.Edges)
            {
                layer.Lines.Add(new OverlayLine(
                    Vector3.Transform(positions[edge.A], matrix), Vector3.Transform(positions[edge.B], matrix), SelectionColor));
            }
        }
        _selectionLayer = layer;

        _subLayers = _document.EditObject is { } edited ? SubObjectOverlay.Build(edited, _document.Level, _document.SubSelection) : Array.Empty<OverlayLayer>();

        OverlayLayer? edgedLayer = null;
        if (_edgedFaces)
        {
            edgedLayer = new OverlayLayer { DepthTest = true, DepthBias = 0.0004f };
            foreach (var o in _document.Objects.Where(o => o.Id != editing))
            {
                var matrix = o.LocalToWorld;
                var positions = PositionsOf(o);
                foreach (var edge in o.Mesh.Topology.Edges)
                    edgedLayer.Lines.Add(new OverlayLine(Vector3.Transform(positions[edge.A], matrix), Vector3.Transform(positions[edge.B], matrix), EdgedColor));
            }
        }
        _edgedLayer = edgedLayer;
        _weightLayer = BuildWeightLayer();
        ApplyOverlays();
    }

    private IReadOnlyList<Vector3> PositionsOf(SceneObject o) => _deformed.TryGetValue(o.Id, out var p) ? p : o.Mesh.Positions;

    /// <summary>Blue (no weight) to red (full weight) colors of the selected bone on the skinned objects: points on the vertices and faces colored by their corners.</summary>
    private OverlayLayer? BuildWeightLayer()
    {
        if (_weightBone < 0 || _document.Rig?.Find(_weightBone) == null)
            return null;
        var layer = new OverlayLayer { DepthTest = true, DepthBias = 0.0008f };
        var objects = _document.SelectedObjects.Count > 0 ? _document.SelectedObjects : _document.Objects;
        foreach (var o in objects)
        {
            if (_document.ValidSkin(o.Id) is not { } skin)
                continue;
            var positions = PositionsOf(o);
            var matrix = o.LocalToWorld;
            var weight = new float[o.Mesh.Positions.Count];
            for (int v = 0; v < weight.Length; ++v)
                for (int k = 0; k < ObjectSkin.Influences; ++k)
                    if (skin.Joints[v * 4 + k] == _weightBone)
                        weight[v] += skin.Weights[v * 4 + k];
            foreach (var face in o.Mesh.Faces)
            {
                if (face.Hidden)
                    continue;
                var corners = face.Vertices;
                var cornerPositions = corners.Select(v => positions[v]).ToList();
                var local = new List<int>();
                PolygonTriangulator.TriangulatePlanar(cornerPositions, local);
                for (int t = 0; t + 2 < local.Count; t += 3)
                {
                    float w = (weight[corners[local[t]]] + weight[corners[local[t + 1]]] + weight[corners[local[t + 2]]]) / 3f;
                    layer.Triangles.Add(new OverlayTriangle(
                        Vector3.Transform(cornerPositions[local[t]], matrix), Vector3.Transform(cornerPositions[local[t + 1]], matrix), Vector3.Transform(cornerPositions[local[t + 2]], matrix), HeatColor(w, 0.85f)));
                }
            }
            for (int v = 0; v < weight.Length; ++v)
                layer.Points.Add(new OverlayPoint(Vector3.Transform(positions[v], matrix), HeatColor(weight[v], 1f), 7f));
        }
        return layer.IsEmpty ? null : layer;
    }

    /// <summary>0 = blue, 0.25 = cyan, 0.5 = green, 0.75 = yellow, 1 = red.</summary>
    public static Vector4 HeatColor(float w, float alpha)
    {
        w = Math.Clamp(w, 0f, 1f);
        float h = (1f - w) * 4f;
        int i = (int)MathF.Floor(h);
        float f = h - i;
        return (i switch
        {
            0 => new Vector3(1f, f, 0f),
            1 => new Vector3(1f - f, 1f, 0f),
            2 => new Vector3(0f, 1f, f),
            3 => new Vector3(0f, 1f - f, 1f),
            _ => new Vector3(0f, 0f, 1f),
        }) is var c ? new Vector4(c, alpha) : default;
    }
}
