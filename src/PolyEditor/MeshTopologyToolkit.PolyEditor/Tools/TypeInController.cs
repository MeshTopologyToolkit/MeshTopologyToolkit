using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

internal enum TransformKind { Move, Rotate, Scale }

/// <summary>
/// Reads and applies typed transform values for the selection, in the display convention: positions in display axes and units, rotations in
/// degrees in the convention's Euler order, scales in percent. Shared by the status bar, the Transform Type-In window and the Modify panel.
/// </summary>
internal sealed class TypeInController
{
    private readonly PolyDocument _document;
    private readonly Func<CoordinateConvention> _convention;

    public TypeInController(PolyDocument document, Func<CoordinateConvention> convention)
    {
        _document = document;
        _convention = convention;
    }

    private CoordinateConvention Convention => _convention();

    private IReadOnlyList<SceneObject> Selected => _document.SelectedObjects;

    public Vector3 SelectionCenter => Selected.Count == 0 ? Vector3.Zero : Selected.Aggregate(Vector3.Zero, (s, o) => s + o.Position) / Selected.Count;

    /// <summary>Whether values can be typed: absolute rotation and scale need exactly one object, everything else needs a selection.</summary>
    public bool CanApply(TransformKind kind, bool absolute)
    {
        // At a sub-object level the target is the selected vertices, edges or polygons; only a position has an absolute value.
        if (_document.Level != SubLevel.Object)
            return SubObjectTarget.Of(_document) != null && (!absolute || kind == TransformKind.Move);
        return Selected.Count > 0 && (!absolute || kind == TransformKind.Move || Selected.Count == 1);
    }

    /// <summary>The values to show in the fields.</summary>
    public Vector3 Current(TransformKind kind, bool absolute)
    {
        if (_document.Level != SubLevel.Object)
        {
            if (SubObjectTarget.Of(_document) is not { } target)
                return kind == TransformKind.Scale ? new Vector3(100f) : Vector3.Zero;
            return kind switch
            {
                TransformKind.Move => absolute ? Convention.ToDisplayPosition(target.WorldCenter) : Vector3.Zero,
                TransformKind.Rotate => Vector3.Zero,
                _ => new Vector3(100f),
            };
        }
        var selected = Selected;
        if (selected.Count == 0)
            return Vector3.Zero;
        switch (kind)
        {
            case TransformKind.Move:
                return absolute ? Convention.ToDisplayPosition(SelectionCenter) : Vector3.Zero;
            case TransformKind.Rotate:
                return absolute && selected.Count == 1 ? Convention.ToDisplayEuler(selected[0].Rotation) : Vector3.Zero;
            default:
                return absolute && selected.Count == 1 ? Convention.ToDisplayScale(selected[0].Scale) * 100f : new Vector3(100f);
        }
    }

    public void Apply(TransformKind kind, bool absolute, Vector3 values)
    {
        if (!CanApply(kind, absolute) || !(float.IsFinite(values.X) && float.IsFinite(values.Y) && float.IsFinite(values.Z)))
            return;
        if (_document.Level != SubLevel.Object)
        {
            ApplyToSubObjects(kind, absolute, values);
            return;
        }
        var selected = Selected;
        var convention = Convention;
        var changes = new List<(int, ObjectTransform)>();
        var displayAxes = new[] { convention.AxisDirection(0), convention.AxisDirection(1), convention.AxisDirection(2) };

        foreach (var o in selected)
        {
            var t = ObjectTransform.Of(o);
            switch (kind)
            {
                case TransformKind.Move:
                    var delta = absolute ? convention.FromDisplayPosition(values) - SelectionCenter : convention.FromDisplayPosition(values);
                    t = TransformOps.Move(t, delta);
                    break;
                case TransformKind.Rotate:
                    if (absolute)
                    {
                        t = t with { Rotation = convention.FromDisplayEuler(values) };
                    }
                    else
                    {
                        var q = convention.FromDisplayEuler(values);
                        float w = Math.Clamp(q.W, -1f, 1f);
                        float angle = 2f * MathF.Acos(w);
                        float s = MathF.Sqrt(Math.Max(0f, 1f - w * w));
                        if (angle > 1e-6f && s > 1e-6f)
                            t = TransformOps.RotateAbout(t, t.Position, new Vector3(q.X, q.Y, q.Z) / s, angle);
                    }
                    break;
                default:
                    var factors = Vector3.Max(values / 100f, new Vector3(0.001f));
                    if (absolute)
                        t = t with { Scale = Vector3.Max(convention.FromDisplayScale(factors), new Vector3(0.001f)) };
                    else
                        t = TransformOps.ScaleAbout(t, t.Position, factors, displayAxes);
                    break;
            }
            changes.Add((o.Id, t));
        }
        _document.SetTransforms(changes, kind.ToString());
    }

    private void ApplyToSubObjects(TransformKind kind, bool absolute, Vector3 values)
    {
        if (SubObjectTarget.Of(_document) is not { } target || !Matrix4x4.Invert(target.Object.LocalToWorld, out var worldToLocal))
            return;
        var convention = Convention;
        var center = target.WorldCenter;
        Func<Vector3, Vector3> op;
        switch (kind)
        {
            case TransformKind.Move:
                var move = absolute ? convention.FromDisplayPosition(values) - center : convention.FromDisplayPosition(values);
                op = p => p + move;
                break;
            case TransformKind.Rotate:
                var q = convention.FromDisplayEuler(values);
                op = p => center + Vector3.Transform(p - center, q);
                break;
            default:
                var factors = Vector3.Max(values / 100f, new Vector3(0.001f));
                var axes = new[] { convention.AxisDirection(0), convention.AxisDirection(1), convention.AxisDirection(2) };
                op = p => TransformOps.ScalePoint(p, center, factors, axes);
                break;
        }
        var positions = target.Vertices.ToDictionary(v => v, v => Vector3.Transform(op(target.ToWorld(v)), worldToLocal));
        _document.SetVertexPositions(target.Object.Id, positions, kind.ToString());
    }
}
