using System.Numerics;
using Avalonia;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>
/// Creating a primitive like in 3ds Max: press and drag to size the base (a corner to corner rectangle, or a circle from its center),
/// release and move the mouse to set the height, click to confirm. Right click or Esc cancels. Primitives without a height are done
/// when the button is released.
/// </summary>
internal sealed partial class ViewportTools
{
    private sealed class Creation
    {
        public required string Kind { get; init; }
        public required PrimitiveParams Prototype { get; init; }
        public required Vector3 Normal { get; init; }
        public required Vector3 Start { get; init; }
        public required Point StartPixel { get; init; }
        public Vector3 End { get; set; }
        public bool HeightPhase { get; set; }
        public bool Confirming { get; set; }
        public Point HeightOrigin { get; set; }
        public float Height { get; set; }
    }

    private Creation? _creation;

    /// <summary>Raised with the id of the object a drag just created.</summary>
    public event Action<int>? PrimitiveCreated;

    /// <summary>Raised when the user starts dragging the next primitive.</summary>
    public event Action? CreationStarted;

    /// <summary>True while a primitive is being sized.</summary>
    public bool IsCreating => _creation != null;

    private static bool IsRectangular(PrimitiveParams p) => p is BoxParams or PlaneParams or PyramidParams;

    private static bool HasHeight(PrimitiveParams p) => p is BoxParams or CylinderParams or ConeParams or TubeParams or PyramidParams;

    private Vector3 CreationNormal() => GridBuilder.PlaneForView(_viewer.Camera.CurrentView) switch
    {
        GridPlane.XY => Vector3.UnitZ,
        GridPlane.ZY => Vector3.UnitX,
        _ => Vector3.UnitY,
    };

    private Vector3? PlaneHit(Point point, Vector3 normal) =>
        _viewer.TryGetPickRay(point, out var origin, out var direction)
            ? CreationPlane.Intersect(origin, direction, normal, _state.Snap3D ? _viewer.GridSpacing : 0f)
            : null;

    private bool BeginCreation(Point point)
    {
        if (_state.CreateKind is not { } kind || PrimitiveParams.CreateDefault(kind) is not { } prototype)
            return false;
        var normal = CreationNormal();
        if (PlaneHit(point, normal) is not { } hit)
            return false;
        CreationStarted?.Invoke();
        _creation = new Creation { Kind = kind, Prototype = prototype, Normal = normal, Start = hit, StartPixel = point, End = hit };
        Prompt?.Invoke(IsRectangular(prototype)
            ? $"{prototype.DisplayName}: drag to the opposite corner of the base."
            : $"{prototype.DisplayName}: drag to set the radius.");
        Refresh();
        return true;
    }

    private bool CreationDragStarting(Point point)
    {
        if (_creation is { HeightPhase: true } creation)
        {
            // The click that confirms the height.
            creation.Confirming = true;
            return true;
        }
        return BeginCreation(point);
    }

    private void CreationBaseMoved(Point point)
    {
        if (_creation is not { HeightPhase: false } creation)
            return;
        if (PlaneHit(point, creation.Normal) is { } hit)
            creation.End = hit;
        Refresh();
    }

    private void CreationHover(Point point)
    {
        if (_creation is not { HeightPhase: true } creation)
            return;
        var (center, _, _) = BaseOf(creation);
        float perPixel = _viewer.WorldSizeOfPixels(center, 1f);
        float height = (float)(creation.HeightOrigin.Y - point.Y) * perPixel;
        if (_state.Snap3D)
            height = TransformOps.Snap(height, _viewer.GridSpacing);
        creation.Height = height;
        Refresh();
    }

    private void CreationDragEnded(Point point)
    {
        if (_creation is not { } creation)
            return;
        if (creation.HeightPhase)
        {
            if (creation.Confirming)
                CommitCreation(creation);
            return;
        }
        if (PlaneHit(point, creation.Normal) is { } hit)
            creation.End = hit;
        var (_, a, _) = BaseOf(creation);
        // A click without a drag does not make an object.
        if (Distance(creation.StartPixel, point) <= ClickSlop || a < 1e-4f)
        {
            _creation = null;
            Prompt?.Invoke("Nothing created: drag to size the object.");
            Refresh();
            return;
        }
        if (HasHeight(creation.Prototype))
        {
            creation.HeightPhase = true;
            creation.HeightOrigin = point;
            creation.Height = 0f;
            Prompt?.Invoke($"{creation.Prototype.DisplayName}: move the mouse to set the height, click to confirm (right click cancels).");
            Refresh();
        }
        else
            CommitCreation(creation);
    }

    private void CommitCreation(Creation creation)
    {
        var (position, parameters) = CreationResult(creation);
        _creation = null;
        var created = _document.AddPrimitive(parameters, position);
        PrimitiveCreated?.Invoke(created.Id);
        Prompt?.Invoke($"{parameters.DisplayName} created. Drag for the next one, right click or Esc ends.");
        Refresh();
    }

    /// <summary>Cancels the running creation. Returns whether there was one.</summary>
    private bool CancelCreation()
    {
        if (_creation == null)
            return false;
        _creation = null;
        Prompt?.Invoke("Creation cancelled.");
        Refresh();
        return true;
    }

    /// <summary>The center of the base and its two sizes: width and depth, or the radius twice.</summary>
    private (Vector3 Center, float A, float B) BaseOf(Creation c)
    {
        var d = c.End - c.Start;
        // In the side views the base is drawn on the view plane: its horizontal extent gives a square or a circle.
        if (c.Normal != Vector3.UnitY)
        {
            float h = c.Normal == Vector3.UnitZ ? d.X : d.Z;
            var axis = c.Normal == Vector3.UnitZ ? Vector3.UnitX : Vector3.UnitZ;
            float size = MathF.Abs(h);
            return IsRectangular(c.Prototype) ? (c.Start + axis * (h * 0.5f), size, size) : (c.Start, size, size);
        }
        return IsRectangular(c.Prototype)
            ? ((c.Start + c.End) * 0.5f, MathF.Abs(d.X), MathF.Abs(d.Z))
            : (c.Start, MathF.Sqrt(d.X * d.X + d.Z * d.Z), 0f);
    }

    private (Vector3 Position, PrimitiveParams Parameters) CreationResult(Creation c)
    {
        var (center, a, b) = BaseOf(c);
        const float Min = 0.001f;
        a = MathF.Max(a, Min);
        b = MathF.Max(b, Min);
        float height = MathF.Max(MathF.Abs(c.Height), Min);
        // Pulling the mouse below the base grows the object downward.
        if (c.Height < 0f)
            center += Vector3.UnitY * c.Height;
        PrimitiveParams parameters = c.Prototype switch
        {
            BoxParams box => box with { Width = a, Depth = b, Height = height },
            PlaneParams plane => plane with { Width = a, Depth = b },
            PyramidParams pyramid => pyramid with { Width = a, Depth = b, Height = height },
            CylinderParams cylinder => cylinder with { Radius = a, Height = height },
            ConeParams cone => cone with { Radius1 = a, Radius2 = 0f, Height = height },
            TubeParams tube => tube with { Radius1 = a, Radius2 = a * 0.7f, Height = height },
            SphereParams sphere => sphere with { Radius = a },
            GeoSphereParams geo => geo with { Radius = a },
            TorusParams torus => torus with { Radius1 = a, Radius2 = a * 0.25f },
            _ => c.Prototype,
        };
        return (center, parameters);
    }

    private void AddCreationLayer(List<OverlayLayer> layers)
    {
        if (_creation is not { } creation)
            return;
        var (position, parameters) = CreationResult(creation);
        PolyMesh mesh;
        try
        {
            mesh = PrimitiveBuilder.Build(parameters);
        }
        catch (ArgumentException)
        {
            return;
        }
        var layer = new OverlayLayer { DepthTest = false };
        foreach (var edge in mesh.Topology.Edges)
            layer.Lines.Add(new OverlayLine(mesh.Positions[edge.A] + position, mesh.Positions[edge.B] + position, ModeColor));
        layers.Add(layer);
    }
}
