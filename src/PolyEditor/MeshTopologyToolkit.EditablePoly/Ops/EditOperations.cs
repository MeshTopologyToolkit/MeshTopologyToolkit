namespace MeshTopologyToolkit.EditablePoly;

public enum OpParamKind { Float, Int, Bool, Choice }

/// <summary>A number (or switch, or choice) an operation takes; the editor builds its fields from these.</summary>
public sealed record OpParam(string Id, string Name, float Default, float Min, float Max, float Step, OpParamKind Kind = OpParamKind.Float, IReadOnlyList<string>? Choices = null);

/// <summary>An editing operation of an Editable Poly at some sub-object levels.</summary>
public sealed class EditOperation
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required IReadOnlyList<SubLevel> Levels { get; init; }

    public IReadOnlyList<OpParam> Parameters { get; init; } = Array.Empty<OpParam>();

    public required Func<PolyMesh, SubLevel, SubSelection, IReadOnlyDictionary<string, float>, OpResult> Run { get; init; }

    /// <summary>Optional: an operation that needs the transform of the object (a world space plane). Used instead of <see cref="Run"/> when the object is known.</summary>
    public Func<PolyMesh, SubLevel, SubSelection, IReadOnlyDictionary<string, float>, System.Numerics.Matrix4x4, OpResult>? RunInObject { get; init; }

    /// <summary>Optional: the values an operation starts with for this object and selection (instead of the defaults).</summary>
    public Func<PolyMesh, SubLevel, SubSelection, System.Numerics.Matrix4x4, IReadOnlyDictionary<string, float>>? Seed { get; init; }

    public OpResult RunFor(PolyMesh mesh, SubLevel level, SubSelection selection, IReadOnlyDictionary<string, float> values, System.Numerics.Matrix4x4 objectToWorld) =>
        RunInObject != null ? RunInObject(mesh, level, selection, values, objectToWorld) : Run(mesh, level, selection, values);

    public bool AppliesTo(SubLevel level) => Levels.Contains(level);

    public IReadOnlyDictionary<string, float> Defaults => Parameters.ToDictionary(p => p.Id, p => p.Default);

    public OpResult Run0(PolyMesh mesh, SubLevel level, SubSelection selection) => Run(mesh, level, selection, Defaults);
}

/// <summary>All editing operations. The editor builds its buttons, commands and caddy panel from this list.</summary>
public static class EditOperations
{
    private static readonly SubLevel[] AllSub = { SubLevel.Vertex, SubLevel.Edge, SubLevel.Border, SubLevel.Polygon, SubLevel.Element };
    private static readonly SubLevel[] FaceLevels = { SubLevel.Polygon, SubLevel.Element };

    private static float V(IReadOnlyDictionary<string, float> values, string id, float fallback) => values.TryGetValue(id, out var v) ? v : fallback;

    private static OpParam[] MappingParameters() => new[]
    {
        new OpParam("axis", "Axis", 2f, 0f, 2f, 1f, OpParamKind.Choice, new[] { "X", "Y", "Z" }),
        new OpParam("fit", "Fit", 1f, 0f, 1f, 1f, OpParamKind.Bool),
        new OpParam("tileU", "Tile U", 1f, 0.01f, 1000f, 0.25f),
        new OpParam("tileV", "Tile V", 1f, 0.01f, 1000f, 0.25f),
        new OpParam("offU", "Offset U", 0f, -1000f, 1000f, 0.05f),
        new OpParam("offV", "Offset V", 0f, -1000f, 1000f, 0.05f),
        new OpParam("rotate", "Rotate", 0f, -360f, 360f, 5f),
    };

    private static UvGizmo GizmoOf(PolyMesh m, SubSelection s, IReadOnlyDictionary<string, float> v) =>
        UvGizmo.Around(m, s.Faces.Count > 0 ? s.Faces : null, (int)V(v, "axis", 2f), V(v, "fit", 1f) > 0.5f,
            new System.Numerics.Vector2(V(v, "tileU", 1f), V(v, "tileV", 1f)), new System.Numerics.Vector2(V(v, "offU", 0f), V(v, "offV", 0f)), V(v, "rotate", 0f));

    private static OpResult SliceByValues(PolyMesh m, SubLevel l, SubSelection s, IReadOnlyDictionary<string, float> v, System.Numerics.Matrix4x4 toWorld)
    {
        var point = new System.Numerics.Vector3(V(v, "px", 0f), V(v, "py", 0f), V(v, "pz", 0f));
        var normal = new System.Numerics.Vector3(V(v, "nx", 0f), V(v, "ny", 1f), V(v, "nz", 0f));
        if (V(v, "space", 0f) < 0.5f)
        {
            // World space plane: bring it into the object's space (normals use the transposed matrix).
            if (!System.Numerics.Matrix4x4.Invert(toWorld, out var inverse))
                return OpResult.Fail(m, s, "The object has no valid transform.");
            point = System.Numerics.Vector3.Transform(point, inverse);
            normal = System.Numerics.Vector3.TransformNormal(normal, System.Numerics.Matrix4x4.Transpose(toWorld));
        }
        if (!(normal.Length() > 1e-6f))
            return OpResult.Fail(m, s, "The slice plane needs a normal.");
        normal = System.Numerics.Vector3.Normalize(normal);
        var only = (l == SubLevel.Polygon || l == SubLevel.Element) && s.Faces.Count > 0 ? s.Faces : null;
        return SliceOps.Slice(m, normal, System.Numerics.Vector3.Dot(normal, point), only);
    }

    private static OpResult Mapped(PolyMesh m, SubSelection s, PolyMesh mapped) => new(mapped, s);

    public static IReadOnlyList<EditOperation> All { get; } = new List<EditOperation>
    {
        new() { Id = "delete", Name = "Delete", Levels = AllSub, Run = (m, l, s, _) => DeleteOps.Delete(m, l, s) },
        new()
        {
            Id = "remove", Name = "Remove",
            Levels = new[] { SubLevel.Vertex, SubLevel.Edge, SubLevel.Border },
            Run = (m, l, s, _) => l == SubLevel.Vertex ? RemoveOps.RemoveVertices(m, s) : RemoveOps.RemoveEdges(m, s),
        },
        new()
        {
            Id = "weld", Name = "Weld", Levels = new[] { SubLevel.Vertex },
            Parameters = new[] { new OpParam("threshold", "Threshold", 0.01f, 0f, 1000f, 0.01f) },
            Run = (m, l, s, v) => WeldOps.Weld(m, s, V(v, "threshold", 0.01f)),
        },
        new()
        {
            Id = "collapse", Name = "Collapse",
            Levels = new[] { SubLevel.Vertex, SubLevel.Edge, SubLevel.Border, SubLevel.Polygon, SubLevel.Element },
            Run = (m, l, s, _) => WeldOps.Collapse(m, l, s),
        },
        new()
        {
            Id = "extrude", Name = "Extrude", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("height", "Height", 0.2f, -1000f, 1000f, 0.05f),
                new OpParam("mode", "Type", 0f, 0f, 2f, 1f, OpParamKind.Choice, new[] { "Group", "Local Normal", "By Polygon" }),
            },
            Run = (m, l, s, v) => ExtrudeOps.ExtrudeFaces(m, s, V(v, "height", 0.2f), 0f, (ExtrudeMode)(int)V(v, "mode", 0f)),
        },
        new()
        {
            Id = "inset", Name = "Inset", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("amount", "Amount", 0.1f, -1000f, 1000f, 0.02f),
                new OpParam("byPolygon", "By Polygon", 0f, 0f, 1f, 1f, OpParamKind.Bool),
            },
            Run = (m, l, s, v) => ExtrudeOps.Inset(m, s, V(v, "amount", 0.1f), V(v, "byPolygon", 0f) > 0.5f),
        },
        new()
        {
            Id = "bevel", Name = "Bevel", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("height", "Height", 0.1f, -1000f, 1000f, 0.05f),
                new OpParam("outline", "Outline", 0.1f, -1000f, 1000f, 0.02f),
                new OpParam("mode", "Type", 0f, 0f, 2f, 1f, OpParamKind.Choice, new[] { "Group", "Local Normal", "By Polygon" }),
            },
            Run = (m, l, s, v) => ExtrudeOps.ExtrudeFaces(m, s, V(v, "height", 0.1f), V(v, "outline", 0.1f), (ExtrudeMode)(int)V(v, "mode", 0f)),
        },
        new()
        {
            Id = "extrudeBorder", Name = "Extrude Border", Levels = new[] { SubLevel.Border },
            Parameters = new[]
            {
                new OpParam("height", "Height", 0.2f, -1000f, 1000f, 0.05f),
                new OpParam("width", "Width", 0f, -1000f, 1000f, 0.05f),
            },
            Run = (m, l, s, v) => ExtrudeOps.ExtrudeBorder(m, s, V(v, "height", 0.2f), V(v, "width", 0f)),
        },
        new()
        {
            Id = "chamfer", Name = "Chamfer", Levels = new[] { SubLevel.Vertex, SubLevel.Edge },
            Parameters = new[]
            {
                new OpParam("amount", "Amount", 0.1f, 0.0001f, 1000f, 0.02f),
                new OpParam("segments", "Segments", 1f, 1f, 16f, 1f, OpParamKind.Int),
                new OpParam("round", "Round", 0f, 0f, 1f, 0.1f),
            },
            Run = (m, l, s, v) => l == SubLevel.Vertex
                ? ChamferOps.ChamferVertices(m, s, V(v, "amount", 0.1f), (int)V(v, "segments", 1f), V(v, "round", 0f))
                : ChamferOps.ChamferEdges(m, s, V(v, "amount", 0.1f), (int)V(v, "segments", 1f), V(v, "round", 0f)),
        },
        new()
        {
            Id = "connect", Name = "Connect", Levels = new[] { SubLevel.Vertex, SubLevel.Edge },
            Parameters = new[] { new OpParam("segments", "Segments", 1f, 1f, 64f, 1f, OpParamKind.Int) },
            Run = (m, l, s, v) => l == SubLevel.Vertex ? ConnectOps.ConnectVertices(m, s) : ConnectOps.ConnectEdges(m, s, (int)V(v, "segments", 1f)),
        },
        new()
        {
            Id = "bridge", Name = "Bridge", Levels = new[] { SubLevel.Edge, SubLevel.Border, SubLevel.Polygon, SubLevel.Element },
            Parameters = new[]
            {
                new OpParam("segments", "Segments", 1f, 1f, 32f, 1f, OpParamKind.Int),
                new OpParam("twist", "Twist", 0f, -64f, 64f, 1f, OpParamKind.Int),
            },
            Run = (m, l, s, v) => BridgeOps.Bridge(m, l, s, (int)V(v, "segments", 1f), (int)V(v, "twist", 0f)),
        },
        new()
        {
            Id = "slice", Name = "Slice Plane", Levels = AllSub,
            Parameters = new[]
            {
                new OpParam("space", "Space", 0f, 0f, 1f, 1f, OpParamKind.Choice, new[] { "World", "Local" }),
                new OpParam("px", "Position X", 0f, -1e5f, 1e5f, 0.05f),
                new OpParam("py", "Position Y", 0f, -1e5f, 1e5f, 0.05f),
                new OpParam("pz", "Position Z", 0f, -1e5f, 1e5f, 0.05f),
                new OpParam("nx", "Normal X", 0f, -1f, 1f, 0.05f),
                new OpParam("ny", "Normal Y", 1f, -1f, 1f, 0.05f),
                new OpParam("nz", "Normal Z", 0f, -1f, 1f, 0.05f),
            },
            Seed = (m, l, s, toWorld) =>
            {
                var c = System.Numerics.Vector3.Transform(SliceOps.SliceCenter(m, l, s), toWorld);
                return new Dictionary<string, float> { ["space"] = 0f, ["px"] = c.X, ["py"] = c.Y, ["pz"] = c.Z, ["nx"] = 0f, ["ny"] = 1f, ["nz"] = 0f };
            },
            Run = (m, l, s, v) => SliceByValues(m, l, s, v, System.Numerics.Matrix4x4.Identity),
            RunInObject = SliceByValues,
        },
        new() { Id = "mergePolygons", Name = "Merge Polygons", Levels = FaceLevels, Run = (m, l, s, _) => MergePolygonsOps.Merge(m, s) },
        new() { Id = "break", Name = "Break", Levels = new[] { SubLevel.Vertex }, Run = (m, l, s, _) => BreakOps.Break(m, s) },
        new() { Id = "hide", Name = "Hide", Levels = FaceLevels, Run = (m, l, s, _) => HideOps.HideSelected(m, s) },
        new() { Id = "hideUnselected", Name = "Hide Unselected", Levels = FaceLevels, Run = (m, l, s, _) => HideOps.HideUnselected(m, s) },
        new() { Id = "unhideAll", Name = "Unhide All", Levels = AllSub, Run = (m, l, s, _) => HideOps.UnhideAll(m, s) },
        new()
        {
            Id = "setMaterialId", Name = "Set Material ID", Levels = FaceLevels,
            Parameters = new[] { new OpParam("id", "ID", 1f, 1f, 999f, 1f, OpParamKind.Int) },
            Run = (m, l, s, v) => MaterialOps.SetMaterialId(m, s.Faces, (int)V(v, "id", 1f), s),
        },
        new()
        {
            Id = "selectMaterialId", Name = "Select by Material ID", Levels = FaceLevels,
            Parameters = new[] { new OpParam("id", "ID", 1f, 1f, 999f, 1f, OpParamKind.Int) },
            Run = (m, l, s, v) => MaterialOps.SelectByMaterial(m, (int)V(v, "id", 1f), s),
        },
        new()
        {
            Id = "smoothAuto", Name = "Auto Smooth", Levels = FaceLevels,
            Parameters = new[] { new OpParam("angle", "Angle", 45f, 0f, 180f, 5f) },
            Run = (m, l, s, v) => SmoothingOps.AutoSmooth(m, s.Faces.Count > 0 ? s.Faces : null, V(v, "angle", 45f), s),
        },
        new() { Id = "smoothClear", Name = "Clear Smoothing", Levels = FaceLevels, Run = (m, l, s, _) => SmoothingOps.Clear(m, s.Faces.Count > 0 ? s.Faces : null, s) },
        new() { Id = "uvPlanar", Name = "Planar Map", Levels = FaceLevels, Parameters = MappingParameters(), Run = (m, l, s, v) => Mapped(m, s, UvMapping.Planar(m, s.Faces.Count > 0 ? s.Faces : null, GizmoOf(m, s, v))) },
        new() { Id = "uvBox", Name = "Box Map", Levels = FaceLevels, Parameters = MappingParameters(), Run = (m, l, s, v) => Mapped(m, s, UvMapping.Box(m, s.Faces.Count > 0 ? s.Faces : null, GizmoOf(m, s, v))) },
        new() { Id = "uvCylindrical", Name = "Cylindrical Map", Levels = FaceLevels, Parameters = MappingParameters(), Run = (m, l, s, v) => Mapped(m, s, UvMapping.Cylindrical(m, s.Faces.Count > 0 ? s.Faces : null, GizmoOf(m, s, v))) },
        new() { Id = "uvSpherical", Name = "Spherical Map", Levels = FaceLevels, Parameters = MappingParameters(), Run = (m, l, s, v) => Mapped(m, s, UvMapping.Spherical(m, s.Faces.Count > 0 ? s.Faces : null, GizmoOf(m, s, v))) },
        new()
        {
            Id = "uvFlatten", Name = "Flatten Map", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("angle", "Angle", 45f, 0f, 180f, 5f),
                new OpParam("spacing", "Spacing", 0.01f, 0f, 0.2f, 0.005f),
            },
            Run = (m, l, s, v) => Mapped(m, s, UvFlatten.Flatten(m, s.Faces.Count > 0 ? s.Faces : null, V(v, "angle", 45f), null, V(v, "spacing", 0.01f)).Mesh),
        },
        new()
        {
            Id = "uvUnfold", Name = "Unfold (LSCM)", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("spacing", "Spacing", 0.01f, 0f, 0.2f, 0.005f),
                new OpParam("islands", "Use UV Islands", 0f, 0f, 1f, 1f, OpParamKind.Bool),
                new OpParam("rotate", "Allow Rotate", 1f, 0f, 1f, 1f, OpParamKind.Bool),
            },
            Run = (m, l, s, v) => Mapped(m, s, UvUnfold.Unfold(m, s.Faces.Count > 0 ? s.Faces : null, null, V(v, "islands", 0f) > 0.5f, V(v, "spacing", 0.01f), V(v, "rotate", 1f) > 0.5f).Mesh),
        },
        new()
        {
            Id = "uvPack", Name = "Pack UVs", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("padding", "Padding", 0.01f, 0f, 0.2f, 0.005f),
                new OpParam("rotate", "Allow Rotate", 1f, 0f, 1f, 1f, OpParamKind.Bool),
            },
            Run = (m, l, s, v) => Mapped(m, s, UvPack.Pack(m, UvPack.Islands(m, s.Faces.Count > 0 ? s.Faces : null), V(v, "padding", 0.01f), V(v, "rotate", 1f) > 0.5f)),
        },
        new()
        {
            Id = "uvNormalize", Name = "Normalize Density", Levels = FaceLevels,
            Parameters = new[]
            {
                new OpParam("padding", "Padding", 0.01f, 0f, 0.2f, 0.005f),
                new OpParam("rotate", "Allow Rotate", 1f, 0f, 1f, 1f, OpParamKind.Bool),
            },
            Run = (m, l, s, v) => Mapped(m, s, UvPack.NormalizeDensity(m, UvPack.Islands(m, s.Faces.Count > 0 ? s.Faces : null), V(v, "padding", 0.01f), V(v, "rotate", 1f) > 0.5f)),
        },
        new() { Id = "cap", Name = "Cap", Levels = new[] { SubLevel.Border }, Run = (m, l, s, _) => CapOps.CapBorders(m, s) },
        new() { Id = "flip", Name = "Flip", Levels = FaceLevels, Run = (m, l, s, _) => FlipOps.Flip(m, s) },
    };

    public static EditOperation? Find(string id) => All.FirstOrDefault(o => o.Id == id);

    public static IEnumerable<EditOperation> For(SubLevel level) => All.Where(o => o.AppliesTo(level));

    /// <summary>The command id of an operation, e.g. <c>sub.op.extrude</c>.</summary>
    public static string CommandId(string operationId) => "sub.op." + operationId;
}
