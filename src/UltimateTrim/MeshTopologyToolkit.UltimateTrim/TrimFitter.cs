using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Picks the orientation and the trim for an unfolded chart.</summary>
    internal static class TrimFitter
    {
        /// <summary>Fills angle, trim, size and fill of the chart mapping from its unfolded layout.</summary>
        public static void Fit(ChartMapping mapping, UnfoldResult layout, float chartArea, TrimGenerationArguments args)
        {
            var rect = OrientedRect2.MinArea(layout.Coords);
            var u = rect.AxisU;
            var v = rect.AxisV;
            var sizeU = rect.SizeU;
            var sizeV = rect.SizeV;

            var up = layout.Up;
            bool hasUp = up.LengthSquared() > 1e-12f;
            if (hasUp)
                up = Vector2.Normalize(up);

            // The trim runs along the long side. For nearly square charts the trim is horizontal in the world instead.
            bool squareish = MathF.Min(sizeU, sizeV) > 0.9f * MathF.Max(sizeU, sizeV);
            bool swap = sizeV > sizeU;
            if (squareish && hasUp)
                swap = MathF.Abs(Vector2.Dot(up, u)) > MathF.Abs(Vector2.Dot(up, v));
            if (swap)
            {
                (u, v) = (v, -u);
                (sizeU, sizeV) = (sizeV, sizeU);
            }

            // Turn the chart by 180 degrees when it would be upside down.
            if (hasUp)
            {
                var dv = Vector2.Dot(up, v);
                var du = Vector2.Dot(up, u);
                bool flip = MathF.Abs(dv) >= MathF.Abs(du) ? dv < 0 : du < 0;
                if (flip)
                {
                    u = -u;
                    v = -v;
                }
            }

            mapping.Angle = MathF.Atan2(u.Y, u.X) * 180.0f / MathF.PI;
            mapping.Width = sizeU;
            mapping.Height = sizeV;
            mapping.Fill = sizeU * sizeV > 1e-18f ? Math.Min(1.0f, chartArea / (sizeU * sizeV)) : 1.0f;
            mapping.Trim = IndexOf(args, args.FindMatchingRecepie(sizeV));
        }

        private static int IndexOf(TrimGenerationArguments args, TrimRecepie recepie)
        {
            for (int i = 0; i < args.TrimRecepies.Count; ++i)
                if (ReferenceEquals(args.TrimRecepies[i], recepie))
                    return i;
            return 0;
        }
    }
}
