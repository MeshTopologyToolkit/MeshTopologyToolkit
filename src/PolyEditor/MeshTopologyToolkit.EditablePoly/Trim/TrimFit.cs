using System.Numerics;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>How a chart sits on the trim: its size in the layout, the trim row and where it may be cut.</summary>
internal sealed class TrimPlan
{
    public required int Group { get; init; }
    public required IReadOnlyList<int> Faces { get; init; }
    public required IReadOnlyDictionary<int, Vector2[]> Local { get; init; }
    public required float Width { get; init; }
    public required float Height { get; init; }
    public required int Row { get; init; }
    public required TrimRecepie Recipe { get; init; }
    public required AxisMap MapX { get; init; }
    public required AxisMap MapY { get; init; }

    /// <summary>For flat charts: the plane <c>dot(p, YNormal) + YConstant = y</c> gives the local y of a point.</summary>
    public Vector3? YNormal { get; init; }
    public float YConstant { get; init; }

    /// <summary>The local y where the chart is cut at the bevels, or -1 when it needs no cut.</summary>
    public float Break => MapY.Break;
}

/// <summary>Fits charts to trim rows and writes their UVs.</summary>
public static class TrimFit
{
    public const float DefaultDeviation = 10f;

    /// <summary>Refits every chart that contains one of the polygons (all charts when null).</summary>
    public static PolyMesh Apply(PolyMesh mesh, IEnumerable<int>? faces, TrimSheet sheet, float maxDeviation = DefaultDeviation)
    {
        var args = sheet.ToArguments();
        var result = mesh.Faces.ToArray();
        foreach (var chart in TrimCharts.Charts(mesh, faces))
        {
            var plan = Plan(mesh, chart, args, maxDeviation);
            foreach (var f in chart.Faces)
                result[f] = result[f].WithUv(CornerUvs(plan, f));
        }
        return new PolyMesh(mesh.Positions, result);
    }

    internal static TrimPlan Plan(PolyMesh mesh, TrimChart chart, TrimGenerationArguments args, float maxDeviation = DefaultDeviation, bool? forceCut = null)
    {
        var a = mesh.Faces[chart.Faces[0]].Trim ?? new TrimAssignment(chart.Group);
        bool cut = forceCut ?? a.CutBevels;
        var layout = TrimCharts.Unroll(mesh, chart.Faces);
        var all = chart.Faces.SelectMany(f => layout.Corners[f]).ToList();

        var fit = new ChartMapping();
        TrimFitter.Fit(fit, new UnfoldResult { Coords = all.ToArray(), Up = layout.Up }, layout.Area, args);

        float angle = (fit.Angle + 90f * a.Rotation) * MathF.PI / 180f;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        Vector2 Rotate(Vector2 p)
        {
            var q = new Vector2(p.X * cos + p.Y * sin, -p.X * sin + p.Y * cos);
            if (a.FlipU)
                q.X = -q.X;
            if (a.FlipV)
                q.Y = -q.Y;
            return q;
        }
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var p in all)
        {
            var q = Rotate(p);
            min = Vector2.Min(min, q);
            max = Vector2.Max(max, q);
        }
        if (all.Count == 0)
            min = max = Vector2.Zero;
        var local = chart.Faces.ToDictionary(f => f, f => layout.Corners[f].Select(p => Rotate(p) - min).ToArray());
        float w = Math.Max(max.X - min.X, 1e-9f), h = Math.Max(max.Y - min.Y, 1e-9f);

        int row = Math.Clamp(a.Trim >= 0 ? a.Trim : fit.Trim, 0, args.TrimRecepies.Count - 1);
        var recipe = args.TrimRecepies[row];
        float scale = a.Scale > 0 ? a.Scale : 1f;
        float uvLeft = recipe.TexCoord.X, uvTop = recipe.TexCoord.Y, uvBottom = recipe.TexCoord.Y + recipe.TexCoordSize.Y;

        var mapX = AxisMap.Linear(uvLeft + a.OffsetU * recipe.TexCoordSize.X, args.UnitsToUV.X * scale);
        AxisMap mapY = AxisMap.Stretch(h, uvBottom, uvTop);
        if (cut)
        {
            float request = h * args.UnitsToUV.Y * scale;
            if (request > recipe.TexCoordSize.Y)
                request = recipe.TexCoordSize.Y;
            var (bottom, top) = TrimSlicer.GetSliceFactors(request, recipe.TexCoordSize.Y, recipe.BevelSize.Y, maxDeviation);
            if (top != 0 && bottom != 0)
                mapY = AxisMap.Sliced(h, uvBottom, uvTop, -request / h, top * h);
        }

        Vector3? yNormal = null;
        float yConstant = 0;
        if (layout.Flat)
        {
            // local y as a linear function of the seed layout (dot(p, SeedX), dot(p, SeedY)).
            float y0 = Rotate(Vector2.Zero).Y - min.Y;
            float ya = Rotate(Vector2.UnitX).Y - min.Y - y0;
            float yb = Rotate(Vector2.UnitY).Y - min.Y - y0;
            yNormal = layout.SeedX * ya + layout.SeedY * yb;
            yConstant = y0;
        }
        return new TrimPlan { Group = chart.Group, Faces = chart.Faces, Local = local, Width = w, Height = h, Row = row, Recipe = recipe, MapX = mapX, MapY = mapY, YNormal = yNormal, YConstant = yConstant };
    }

    internal static Vector2[] CornerUvs(TrimPlan plan, int face)
    {
        var corners = plan.Local[face];
        int side = plan.Break >= 0 && corners.Average(c => c.Y) >= plan.Break ? 1 : 0;
        return corners.Select(c => new Vector2(plan.MapX.Evaluate(c.X, side), plan.MapY.Evaluate(c.Y, side))).ToArray();
    }
}
