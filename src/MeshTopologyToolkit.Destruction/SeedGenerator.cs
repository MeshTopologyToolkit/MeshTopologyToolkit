namespace MeshTopologyToolkit.Destruction;

internal static class SeedGenerator
{
    private const int AttemptsPerSeed = 200;

    /// <summary>Random seeds inside the solid. If a seed can't be placed inside, it falls back to a point of the bounding box.</summary>
    public static List<Vector3d> Generate(DestructionOptions options, SolidQuery solid, Vector3d min, Vector3d max)
    {
        var random = new Random(options.RandomSeed);
        var seeds = new List<Vector3d>();
        int count = Math.Max(1, options.PieceCount);
        var distribution = options.Distribution ?? SeedDistribution.Uniform();
        var size = max - min;
        var diagonal = Math.Sqrt(size.LengthSquared());
        var center = new Vector3d(distribution.Center);
        var radius = distribution.Radius > 0 ? distribution.Radius : diagonal * 0.5;

        for (int i = 0; i < count; ++i)
        {
            var candidate = RandomPoint(random, distribution, min, size, center, radius);
            for (int attempt = 0; attempt < AttemptsPerSeed && !solid.Contains(candidate); ++attempt)
                candidate = RandomPoint(random, distribution, min, size, center, radius);
            seeds.Add(candidate);
        }
        return seeds;
    }

    private static Vector3d RandomPoint(Random random, SeedDistribution distribution, Vector3d min, Vector3d size, Vector3d center, double radius)
    {
        if (!distribution.IsClustered)
            return new Vector3d(min.X + random.NextDouble() * size.X, min.Y + random.NextDouble() * size.Y, min.Z + random.NextDouble() * size.Z);

        // A random direction (normalized gaussian) at a distance that is denser near the center for a falloff above 1.
        var direction = new Vector3d(Gauss(random), Gauss(random), Gauss(random));
        var length = Math.Sqrt(direction.LengthSquared());
        if (length < 1e-12)
            return center;
        var distance = radius * Math.Pow(random.NextDouble(), distribution.Falloff);
        return center + direction * (distance / length);
    }

    private static double Gauss(Random random)
    {
        var u1 = 1.0 - random.NextDouble();
        var u2 = random.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    private const int RelaxationSamples = 256;

    /// <summary>
    /// One step of Lloyd relaxation: moves every seed to the centroid of the part of its cell that is inside the solid.
    /// The centroid is estimated from random points, so cells at the surface aren't pulled outwards by the box around the mesh.
    /// If the centroid is outside a non-convex solid, the seed moves as far towards it as it can stay inside.
    /// </summary>
    public static void Relax(List<Vector3d> seeds, SolidQuery solid, Vector3d boxMin, Vector3d boxMax, double eps, Random random)
    {
        var moved = new Vector3d[seeds.Count];
        for (int i = 0; i < seeds.Count; ++i)
        {
            var seed = seeds[i];
            var cell = VoronoiCell.Build(i, seeds, boxMin, boxMax, eps);
            var size = cell.Max - cell.Min;
            var sum = new Vector3d(0, 0, 0);
            int count = 0;
            Vector3d? anyInside = null;
            for (int s = 0; s < RelaxationSamples; ++s)
            {
                var p = new Vector3d(cell.Min.X + random.NextDouble() * size.X, cell.Min.Y + random.NextDouble() * size.Y, cell.Min.Z + random.NextDouble() * size.Z);
                if (!InsideCell(cell, p) || !solid.Contains(p))
                    continue;
                sum += p;
                ++count;
                anyInside ??= p;
            }
            if (count == 0)
            {
                moved[i] = seed;
                continue;
            }

            var centroid = sum * (1.0 / count);
            if (solid.Contains(centroid))
            {
                moved[i] = centroid;
            }
            else if (solid.Contains(seed))
            {
                double inside = 0, outside = 1;
                for (int step = 0; step < 8; ++step)
                {
                    var middle = (inside + outside) * 0.5;
                    if (solid.Contains(seed + (centroid - seed) * middle))
                        inside = middle;
                    else
                        outside = middle;
                }
                moved[i] = seed + (centroid - seed) * inside;
            }
            else
            {
                moved[i] = anyInside!.Value;
            }
        }
        for (int i = 0; i < seeds.Count; ++i)
            seeds[i] = moved[i];
    }

    private static bool InsideCell(VoronoiCell cell, Vector3d point)
    {
        foreach (var face in cell.Faces)
        {
            if (Vector3d.Dot(face.Normal, point) > face.W)
                return false;
        }
        return true;
    }
}
