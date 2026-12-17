using System.Numerics;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Editing the Ultimate Trim assignment of polygons. All operations refit the UVs of the charts they touch.</summary>
public static class TrimOps
{
    private static IReadOnlyList<int> Targets(PolyMesh mesh, IEnumerable<int>? faces) =>
        (faces ?? Enumerable.Range(0, mesh.Faces.Count)).Where(f => f >= 0 && f < mesh.Faces.Count && !mesh.Faces[f].Hidden).Distinct().ToList();

    private static PolyMesh Replace(PolyMesh mesh, Func<int, PolyFace, PolyFace> change, IEnumerable<int> faces)
    {
        var result = mesh.Faces.ToArray();
        foreach (var f in faces)
            result[f] = change(f, result[f]);
        return new PolyMesh(mesh.Positions, result);
    }

    /// <summary>Gives the polygons one new chart with the settings (the group number is chosen here) and fits it.</summary>
    public static OpResult Assign(PolyMesh mesh, IEnumerable<int>? faces, TrimAssignment settings, TrimSheet sheet, SubSelection selection)
    {
        var targets = Targets(mesh, faces);
        if (targets.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons first.");
        int group = TrimCharts.NextGroup(mesh);
        var assigned = Replace(mesh, (_, f) => f.WithTrim(settings with { Group = group }), targets);
        return new OpResult(TrimFit.Apply(assigned, targets, sheet), selection);
    }

    /// <summary>Changes the settings of the assigned polygons (keeping their charts) and refits.</summary>
    public static OpResult Modify(PolyMesh mesh, IEnumerable<int>? faces, Func<TrimAssignment, TrimAssignment> change, TrimSheet sheet, SubSelection selection)
    {
        var targets = Targets(mesh, faces).Where(f => mesh.Faces[f].Trim != null).ToList();
        if (targets.Count == 0)
            return OpResult.Fail(mesh, selection, "The polygons have no trim yet. Use Auto Trim or pick a row first.");
        // The settings belong to whole charts.
        var chartFaces = TrimCharts.Charts(mesh, targets).SelectMany(c => c.Faces).ToList();
        var changed = Replace(mesh, (_, f) => f.WithTrim(change(f.Trim!.Value) with { Group = f.Trim!.Value.Group }), chartFaces);
        return new OpResult(TrimFit.Apply(changed, chartFaces, sheet), selection);
    }

    public static OpResult Refit(PolyMesh mesh, IEnumerable<int>? faces, TrimSheet sheet, SubSelection selection)
    {
        var targets = Targets(mesh, faces).Where(f => mesh.Faces[f].Trim != null).ToList();
        if (targets.Count == 0)
            return OpResult.Fail(mesh, selection, "The polygons have no trim.");
        return new OpResult(TrimFit.Apply(mesh, targets, sheet), selection);
    }

    public static OpResult Clear(PolyMesh mesh, IEnumerable<int>? faces, SubSelection selection)
    {
        var targets = Targets(mesh, faces).Where(f => mesh.Faces[f].Trim != null).ToList();
        if (targets.Count == 0)
            return OpResult.Fail(mesh, selection, "The polygons have no trim.");
        return new OpResult(Replace(mesh, (_, f) => f.WithTrim(null), targets), selection);
    }

    /// <summary>Splits the polygons into charts (flat regions and curved bands) like the Ultimate Trim tool does, gives each a row and fits it.</summary>
    public static OpResult Auto(PolyMesh mesh, IEnumerable<int>? faces, TrimSheet sheet, UnwrapOptions? options, SubSelection selection)
    {
        options ??= new UnwrapOptions();
        var targets = Targets(mesh, faces);
        if (targets.Count == 0)
            return OpResult.Fail(mesh, selection, "Nothing to map.");
        var set = targets.ToHashSet();
        var topology = mesh.Topology;
        var group = new Dictionary<int, int>();
        int next = TrimCharts.NextGroup(mesh);

        Vector3 NormalOf(int f) => MeshEdit.SafeNormalize(topology.FaceNormalVector(f), Vector3.UnitY);
        float Aspect(int f)
        {
            var vs = mesh.Faces[f].Vertices;
            var lengths = Enumerable.Range(0, vs.Count).Select(i => Vector3.Distance(mesh.Positions[vs[i]], mesh.Positions[vs[(i + 1) % vs.Count]])).ToList();
            return lengths.Max() > 1e-9f ? lengths.Min() / lengths.Max() : 1f;
        }
        IEnumerable<int> Neighbours(int f)
        {
            var vs = mesh.Faces[f].Vertices;
            for (int i = 0; i < vs.Count; ++i)
                foreach (var g in topology.FacesOfEdge(new EdgeKey(vs[i], vs[(i + 1) % vs.Count])))
                    if (g != f && set.Contains(g))
                        yield return g;
        }

        // Curved bands first: narrow polygons joined across soft edges whose normals are all perpendicular to one axis.
        float bandCos = MathF.Cos(options.BandAngle * MathF.PI / 180f);
        float axisSin = MathF.Sin(options.BandAxisTolerance * MathF.PI / 180f);
        foreach (var start in targets)
        {
            if (group.ContainsKey(start) || Aspect(start) >= options.BandMaxAspect)
                continue;
            var comp = new List<int> { start };
            var seen = new HashSet<int> { start };
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int f = stack.Pop();
                foreach (var g in Neighbours(f))
                    if (!group.ContainsKey(g) && !seen.Contains(g) && Aspect(g) < options.BandMaxAspect && Vector3.Dot(NormalOf(f), NormalOf(g)) >= bandCos)
                    {
                        seen.Add(g);
                        comp.Add(g);
                        stack.Push(g);
                    }
            }
            if (comp.Count < 3)
                continue;
            var n0 = NormalOf(comp[0]);
            var axis = comp.Select(f => Vector3.Cross(n0, NormalOf(f))).OrderByDescending(c => c.LengthSquared()).First();
            if (axis.Length() < 1e-3f)
                continue;
            axis = Vector3.Normalize(axis);
            if (comp.Any(f => MathF.Abs(Vector3.Dot(NormalOf(f), axis)) > axisSin))
                continue;
            foreach (var f in comp)
                group[f] = next;
            ++next;
        }

        // Flat regions: polygons within the planar angle of the normal of the chart.
        float planarCos = MathF.Cos(options.PlanarAngle * MathF.PI / 180f);
        foreach (var start in targets)
        {
            if (group.ContainsKey(start))
                continue;
            var n = NormalOf(start);
            group[start] = next;
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int f = stack.Pop();
                foreach (var g in Neighbours(f))
                    if (!group.ContainsKey(g) && Vector3.Dot(n, NormalOf(g)) >= planarCos)
                    {
                        group[g] = next;
                        stack.Push(g);
                    }
            }
            ++next;
        }

        var assigned = Replace(mesh, (f, face) => face.WithTrim(new TrimAssignment(group[f])), targets);
        var fitted = TrimFit.Apply(assigned, targets, sheet, options.MaxDeviation);
        return new OpResult(fitted, selection, null);
    }

    /// <summary>
    /// Cuts flat charts at the bevel line of their trim row so the bevels keep their true size, and marks them as cut. Curved charts and charts
    /// that fit the row within the allowed deviation are only marked. The message tells how many were skipped.
    /// </summary>
    public static OpResult CutBevels(PolyMesh mesh, IEnumerable<int>? faces, TrimSheet sheet, SubSelection selection)
    {
        var args = sheet.ToArguments();
        var groups = TrimCharts.Charts(mesh, Targets(mesh, faces)).Select(c => c.Group).Distinct().ToList();
        if (groups.Count == 0)
            return OpResult.Fail(mesh, selection, "The polygons have no trim.");
        int cuts = 0, curved = 0;
        foreach (var group in groups)
        {
            foreach (var chart in TrimCharts.Charts(mesh).Where(c => c.Group == group).ToList())
            {
                var plan = TrimFit.Plan(mesh, chart, args, TrimFit.DefaultDeviation, forceCut: true);
                if (plan.Break >= 0)
                {
                    if (plan.YNormal is not { } normal)
                    {
                        ++curved;
                        continue;
                    }
                    var sliced = SliceOps.Slice(mesh, normal, plan.Break - plan.YConstant, chart.Faces.ToHashSet());
                    if (sliced.Success)
                    {
                        mesh = sliced.Mesh;
                        ++cuts;
                    }
                }
            }
            var members = Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.Faces[f].Trim?.Group == group).ToList();
            mesh = Replace(mesh, (_, f) => f.WithTrim(f.Trim!.Value with { CutBevels = true }), members);
        }
        mesh = TrimFit.Apply(mesh, Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.Faces[f].Trim is { } t && groups.Contains(t.Group)), sheet);
        // Polygon indices may have changed through the cuts; the polygon selection is cleared then.
        var after = cuts > 0 ? SubSelection.Empty : selection;
        return new OpResult(mesh, after, null);
    }
}
