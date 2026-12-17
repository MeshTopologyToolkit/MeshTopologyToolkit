using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The axes a transform is expressed in (3ds Max's Reference Coordinate System).</summary>
public enum RefCoordSystem { View, Screen, World, Local }

/// <summary>Position, rotation and scale of an object, in canonical space.</summary>
public readonly record struct ObjectTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public static ObjectTransform Of(SceneObject o) => new(o.Position, o.Rotation, o.Scale);
}

/// <summary>The maths of moving, rotating and scaling objects and of dragging gizmo handles. No UI.</summary>
public static class TransformOps
{
    // ---- frames ----

    private static readonly Vector3[] CanonicalAxes = { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };

    /// <summary>The three unit axes of a reference coordinate system in world space, for the canonical X, Y and Z.</summary>
    public static Vector3[] FrameAxes(RefCoordSystem system, Quaternion localRotation, Vector3 cameraRight, Vector3 cameraUp, Vector3 cameraForward, bool orthographic) =>
        FrameAxes(system, CanonicalAxes, localRotation, cameraRight, cameraUp, cameraForward, orthographic);

    /// <summary>
    /// The axes of a reference coordinate system. <paramref name="worldAxes"/> are the three axes World means (the display axes of the
    /// convention, so that a gizmo's X, Y and Z are the user's X, Y and Z); Local turns them with <paramref name="localRotation"/>
    /// (the first selected object); Screen is the camera's right, up and back; View is Screen in orthographic views and World otherwise.
    /// </summary>
    public static Vector3[] FrameAxes(RefCoordSystem system, IReadOnlyList<Vector3> worldAxes, Quaternion localRotation, Vector3 cameraRight, Vector3 cameraUp, Vector3 cameraForward, bool orthographic)
    {
        if (system == RefCoordSystem.View)
            system = orthographic ? RefCoordSystem.Screen : RefCoordSystem.World;
        switch (system)
        {
            case RefCoordSystem.Screen:
                return new[] { Vector3.Normalize(cameraRight), Vector3.Normalize(cameraUp), -Vector3.Normalize(cameraForward) };
            case RefCoordSystem.Local:
                return worldAxes.Select(a => Vector3.Normalize(Vector3.Transform(a, localRotation))).ToArray();
            default:
                return worldAxes.Select(Vector3.Normalize).ToArray();
        }
    }

    /// <summary>
    /// The normal based frame of a sub-object selection in world space: Z is the average normal of the faces around it,
    /// X the longest selected edge (or the first edge of a face) projected into that plane, Y completes the frame.
    /// </summary>
    public static Vector3[]? NormalFrame(PolyMesh mesh, SubSelection selection, Matrix4x4 localToWorld)
    {
        var faces = new HashSet<int>(selection.Faces);
        if (faces.Count == 0)
        {
            var topology = mesh.Topology;
            foreach (var edge in selection.Edges)
                foreach (var f in topology.FacesOfEdge(edge))
                    faces.Add(f);
            if (faces.Count == 0 && selection.Vertices.Count > 0)
                for (int f = 0; f < mesh.Faces.Count; ++f)
                    if (mesh.Faces[f].Vertices.Any(selection.Vertices.Contains))
                        faces.Add(f);
        }
        if (faces.Count == 0)
            return null;
        var normal = Vector3.Zero;
        foreach (var f in faces)
            normal += mesh.Topology.FaceNormalVector(f);
        if (normal.LengthSquared() < 1e-18f || !Matrix4x4.Invert(localToWorld, out var inverse))
            return null;
        // Normals turn with the inverse transpose.
        normal = Vector3.Normalize(Vector3.TransformNormal(normal, Matrix4x4.Transpose(inverse)));

        Vector3 edgeDir = Vector3.Zero;
        float longest = 0f;
        void Consider(int a, int b)
        {
            var e = Vector3.TransformNormal(mesh.Positions[b] - mesh.Positions[a], localToWorld);
            e -= normal * Vector3.Dot(e, normal);
            float l = e.LengthSquared();
            if (l > longest)
            {
                longest = l;
                edgeDir = e;
            }
        }
        foreach (var edge in selection.Edges)
            Consider(edge.A, edge.B);
        if (longest < 1e-18f)
            foreach (var f in faces)
            {
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                    Consider(vs[i], vs[(i + 1) % vs.Count]);
            }
        Vector3 x = longest > 1e-18f ? Vector3.Normalize(edgeDir)
            : (MathF.Abs(normal.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, normal)) : Vector3.UnitX);
        var y = Vector3.Cross(normal, x);
        return new[] { x, y, normal };
    }

    // ---- applying ----

    // ---- points (the vertices of a sub-object selection, in world space) ----

    public static Vector3 MovePoint(Vector3 point, Vector3 delta) => point + delta;

    public static Vector3 RotatePoint(Vector3 point, Vector3 pivot, Vector3 worldAxis, float angle) =>
        pivot + Vector3.Transform(point - pivot, Quaternion.CreateFromAxisAngle(Vector3.Normalize(worldAxis), angle));

    /// <summary>Scales a point about a pivot along the three (orthonormal) axes of a frame.</summary>
    public static Vector3 ScalePoint(Vector3 point, Vector3 pivot, Vector3 factors, IReadOnlyList<Vector3> frame)
    {
        var v = point - pivot;
        var result = Vector3.Zero;
        for (int i = 0; i < 3; ++i)
            result += frame[i] * (Vector3.Dot(v, frame[i]) * (i == 0 ? factors.X : i == 1 ? factors.Y : factors.Z));
        return pivot + result;
    }

    public static ObjectTransform Move(ObjectTransform t, Vector3 delta) => t with { Position = t.Position + delta };

    /// <summary>Rotates about a world axis through <paramref name="pivot"/>; the object turns and orbits the pivot.</summary>
    public static ObjectTransform RotateAbout(ObjectTransform t, Vector3 pivot, Vector3 worldAxis, float angle)
    {
        var q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(worldAxis), angle);
        return t with
        {
            Position = pivot + Vector3.Transform(t.Position - pivot, q),
            // Concatenate(a, b) is "a, then b", so the world rotation comes after the existing one.
            Rotation = Quaternion.Normalize(Quaternion.Concatenate(t.Rotation, q)),
        };
    }

    /// <summary>
    /// Scales about <paramref name="pivot"/> along the frame axes by <paramref name="factors"/> (one per axis). The object's own scale stays a
    /// vector in its local axes, so no shear appears: each local axis gets the factors of the frame axes it lines up with.
    /// </summary>
    public static ObjectTransform ScaleAbout(ObjectTransform t, Vector3 pivot, Vector3 factors, IReadOnlyList<Vector3> frame)
    {
        var offset = t.Position - pivot;
        var scaled = Vector3.Zero;
        for (int i = 0; i < 3; ++i)
            scaled += frame[i] * (Vector3.Dot(offset, frame[i]) * Component(factors, i));

        var local = new[]
        {
            Vector3.Transform(Vector3.UnitX, t.Rotation), Vector3.Transform(Vector3.UnitY, t.Rotation), Vector3.Transform(Vector3.UnitZ, t.Rotation),
        };
        var scale = t.Scale;
        for (int j = 0; j < 3; ++j)
        {
            float factor = 0f;
            for (int i = 0; i < 3; ++i)
            {
                float alignment = Vector3.Dot(local[j], frame[i]);
                factor += Component(factors, i) * alignment * alignment;
            }
            scale = WithComponent(scale, j, Component(scale, j) * factor);
        }
        return t with { Position = pivot + scaled, Scale = scale };
    }

    private static float Component(Vector3 v, int i) => i == 0 ? v.X : i == 1 ? v.Y : v.Z;

    private static Vector3 WithComponent(Vector3 v, int i, float value) => i == 0 ? v with { X = value } : i == 1 ? v with { Y = value } : v with { Z = value };

    // ---- snapping ----

    public static float Snap(float value, float step) => step > 0f ? MathF.Round(value / step) * step : value;

    public static Vector3 SnapPosition(Vector3 v, float spacing) => new(Snap(v.X, spacing), Snap(v.Y, spacing), Snap(v.Z, spacing));

    /// <summary>Rounds an angle (radians) to a multiple of <paramref name="stepDegrees"/>.</summary>
    public static float SnapAngle(float radians, float stepDegrees) => Snap(radians, stepDegrees * MathF.PI / 180f);

    /// <summary>Rounds a scale factor to a multiple of <paramref name="stepPercent"/> percent.</summary>
    public static float SnapPercent(float factor, float stepPercent) => Snap(factor * 100f, stepPercent) / 100f;

    // ---- drag maths ----

    /// <summary>The parameter along the axis (from <paramref name="axisOrigin"/>, in units of the unit direction) of the point nearest to the ray; null when they are parallel.</summary>
    public static float? AxisDrag(Vector3 rayOrigin, Vector3 rayDirection, Vector3 axisOrigin, Vector3 axisDirection)
    {
        var d1 = Vector3.Normalize(axisDirection);
        var d2 = rayDirection;
        var r = axisOrigin - rayOrigin;
        float a = Vector3.Dot(d1, d1), b = Vector3.Dot(d1, d2), c = Vector3.Dot(d2, d2);
        float d = Vector3.Dot(d1, r), e = Vector3.Dot(d2, r);
        float denominator = a * c - b * b;
        if (MathF.Abs(denominator) < 1e-9f)
            return null;
        return (b * e - c * d) / denominator;
    }

    /// <summary>Where the ray meets a plane (even behind the origin, so a drag keeps working), or null when parallel.</summary>
    public static Vector3? PlaneDrag(Vector3 rayOrigin, Vector3 rayDirection, Vector3 planeOrigin, Vector3 planeNormal)
    {
        float denominator = Vector3.Dot(rayDirection, planeNormal);
        if (MathF.Abs(denominator) < 1e-6f)
            return null;
        float t = Vector3.Dot(planeOrigin - rayOrigin, planeNormal) / denominator;
        return rayOrigin + rayDirection * t;
    }

    /// <summary>The signed angle (radians, counter-clockwise about <paramref name="axis"/>) of the point where the ray meets the ring plane, measured from <paramref name="referenceDirection"/>.</summary>
    public static float? AngleOnRing(Vector3 rayOrigin, Vector3 rayDirection, Vector3 center, Vector3 axis, Vector3 referenceDirection)
    {
        var hit = PlaneDrag(rayOrigin, rayDirection, center, axis);
        if (hit == null)
            return null;
        var v = hit.Value - center;
        axis = Vector3.Normalize(axis);
        var reference = Vector3.Normalize(referenceDirection - axis * Vector3.Dot(referenceDirection, axis));
        var side = Vector3.Cross(axis, reference);
        return MathF.Atan2(Vector3.Dot(v, side), Vector3.Dot(v, reference));
    }
}
