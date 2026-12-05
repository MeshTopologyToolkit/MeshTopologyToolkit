using System.Numerics;
using MeshTopologyToolkit.Csg;

namespace MeshTopologyToolkit.Destruction;

/// <summary>
/// Breaks a closed mesh into pieces along a 3D Voronoi diagram.
/// </summary>
public static class MeshDestroyer
{
    /// <summary>Breaks a mesh without materials into pieces. See <see cref="Fracture(MeshReference, DestructionOptions)"/>.</summary>
    public static DestructionResult Fracture(this IMesh mesh, DestructionOptions? options = null)
        => Fracture(new MeshReference(mesh), options ?? new DestructionOptions());

    /// <summary>
    /// Breaks a closed mesh into pieces. Seeds are generated (or taken from the options), a Voronoi cell is built for every seed,
    /// and the surface and the inside of the mesh are cut along the cell walls. The new faces use <see cref="DestructionOptions.CapMaterial"/>.
    /// </summary>
    /// <param name="source">The mesh to break, with its materials. It should be closed and wound counter-clockwise.</param>
    /// <param name="options">Options of the destruction.</param>
    public static DestructionResult Fracture(MeshReference source, DestructionOptions options)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));
        if (options == null)
            throw new ArgumentNullException(nameof(options));

        var csgOptions = options.Csg ?? new CsgOptions();
        var solid = CsgSolid.FromMesh(source.Mesh, csgOptions);
        if (solid.PolygonCount == 0)
            throw new ArgumentException("The mesh has no triangles.", nameof(source));

        var pool = solid.Pool;
        pool.Retain(key => key.Name == MeshAttributeNames.Normal || key.Name == MeshAttributeNames.Tangent
            || key.Name == MeshAttributeNames.TexCoord || key.Name == MeshAttributeNames.Color);
        var sourcePolygons = solid.Polygons;
        var eps = solid.AbsoluteEpsilon;

        GetBounds(sourcePolygons, out var min, out var max);
        var size = max - min;
        var margin = Math.Max(Math.Max(size.X, size.Y), size.Z) * 0.1 + eps * 10;
        var boxMin = min - new Vector3d(margin, margin, margin);
        var boxMax = max + new Vector3d(margin, margin, margin);

        // Seeds.
        var query = new SolidQuery(sourcePolygons);
        List<Vector3d> seeds;
        if (options.Seeds != null)
        {
            seeds = options.Seeds.Select(s => new Vector3d(s)).ToList();
        }
        else
        {
            seeds = SeedGenerator.Generate(options, query, min, max);
            for (int i = 0; i < options.RelaxationIterations; ++i)
                SeedGenerator.Relax(seeds, query, boxMin, boxMax, eps, new Random(unchecked(options.RandomSeed * 31 + 17 + i)));
        }
        RemoveCoincidentSeeds(seeds, Math.Max(eps * 10, 1e-9));
        if (seeds.Count == 0)
            throw new ArgumentException("No seeds.", nameof(options));

        // Materials: the ones of the mesh and the cap material.
        var materials = source.Materials.ToList();
        // Faces may refer to materials the reference doesn't list (a mesh without materials uses index 0), and the cap material must not take their index.
        int maxMaterialIndex = sourcePolygons.Max(p => p.MaterialIndex);
        if (materials.Count <= maxMaterialIndex)
        {
            var defaultMaterial = new Material("Default");
            while (materials.Count <= maxMaterialIndex)
                materials.Add(defaultMaterial);
        }
        var capMaterial = options.CapMaterial ?? new Material("DestructionCap");
        int capIndex = materials.IndexOf(capMaterial);
        if (capIndex < 0)
        {
            capIndex = materials.Count;
            materials.Add(capMaterial);
        }

        // The cap faces are cut out of the cell walls: only the part inside the mesh is kept, which is what the inverted tree does.
        var insideTree = new CsgNode(pool, eps, sourcePolygons.Select(p => p.Clone()).ToList());
        insideTree.Invert();

        var minVolume = Math.Abs(Volume(sourcePolygons, min)) * options.MinPieceVolumeFraction;
        var weldTolerance = Math.Max(eps * 10, solid.Extent * 1e-6);

        var pieces = new List<DestructionPiece>();
        for (int i = 0; i < seeds.Count; ++i)
        {
            var cell = VoronoiCell.Build(i, seeds, boxMin, boxMax, eps);
            var polygons = ClipSurface(sourcePolygons, cell, pool, eps);
            var caps = BuildCaps(cell, pool, capIndex, options.CapUvScale);
            if (caps.Count > 0)
                polygons.AddRange(insideTree.ClipPolygons(caps));
            if (polygons.Count == 0)
                continue;

            var groups = options.SeparateIslands ? SplitIslands(polygons, weldTolerance) : new List<List<CsgPolygon>> { polygons };
            foreach (var group in groups)
            {
                var piece = BuildPiece(group, i, pieces.Count, pool, csgOptions, solid.Extent, materials, options, minVolume);
                if (piece != null)
                    pieces.Add(piece);
            }
        }

        return BuildResult(source, pieces, seeds, materials, capIndex, options);
    }

    /// <summary>
    /// Removes seeds that are closer than the tolerance to an earlier seed. Coincident seeds would get the same cell,
    /// and so duplicate pieces.
    /// </summary>
    private static void RemoveCoincidentSeeds(List<Vector3d> seeds, double tolerance)
    {
        var limit = tolerance * tolerance;
        for (int i = seeds.Count - 1; i >= 0; --i)
        {
            bool valid = !double.IsNaN(seeds[i].X + seeds[i].Y + seeds[i].Z) && !double.IsInfinity(seeds[i].X + seeds[i].Y + seeds[i].Z);
            for (int j = 0; valid && j < i; ++j)
                valid = Vector3d.DistanceSquared(seeds[i], seeds[j]) > limit;
            if (!valid)
                seeds.RemoveAt(i);
        }
    }

    private static DestructionResult BuildResult(MeshReference source, List<DestructionPiece> pieces, List<Vector3d> seeds,
        List<Material> materials, int capIndex, DestructionOptions options)
    {
        var container = new FileContainer();
        var scene = new Scene(source.Mesh.Name ?? "Destruction");
        foreach (var piece in pieces)
        {
            container.Add(piece.Mesh.Mesh);
            scene.AddChild(piece.Node);
        }
        container.Add(scene);
        foreach (var material in materials)
        {
            container.Add(material);
            foreach (var texture in material.TextureParams)
                container.Add(texture.Value);
        }

        var bodies = pieces.Where(p => p.RigidBody != null).ToList();
        if (options.GenerateCollision && bodies.Count > 0)
        {
            var model = new PhysicsModel("destruction");
            foreach (var piece in bodies)
                model.RigidBodies.Add(piece.RigidBody!);
            container.Add(model);
            foreach (var piece in bodies)
                container.Add(new InstanceRigidBody(model, piece.RigidBody!, piece.Node));
        }

        return new DestructionResult(container, scene, pieces, seeds.Select(s => s.ToVector3()).ToList(), capIndex);
    }

    private static DestructionPiece? BuildPiece(List<CsgPolygon> polygons, int seedIndex, int pieceIndex, CsgAttributePool pool,
        CsgOptions csgOptions, double extent, List<Material> materials, DestructionOptions options, double minVolume)
    {
        var mesh = CsgSolid.FromPolygons(pool, polygons, csgOptions, extent).ToMesh().AsUnified();
        if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions) || mesh.Indices.Count < 3)
            return null;

        var points = positions.Select(p => new Vector3d(p)).ToList();
        var reference = points[0];
        double volume = 0;
        var weighted = new Vector3d(0, 0, 0);
        var boundsMin = new Vector3d(double.MaxValue, double.MaxValue, double.MaxValue);
        var boundsMax = new Vector3d(double.MinValue, double.MinValue, double.MinValue);
        foreach (var p in points)
        {
            boundsMin = new Vector3d(Math.Min(boundsMin.X, p.X), Math.Min(boundsMin.Y, p.Y), Math.Min(boundsMin.Z, p.Z));
            boundsMax = new Vector3d(Math.Max(boundsMax.X, p.X), Math.Max(boundsMax.Y, p.Y), Math.Max(boundsMax.Z, p.Z));
        }
        for (int i = 0; i + 2 < mesh.Indices.Count; i += 3)
        {
            var a = points[mesh.Indices[i]] - reference;
            var b = points[mesh.Indices[i + 1]] - reference;
            var c = points[mesh.Indices[i + 2]] - reference;
            var v = Vector3d.Dot(a, Vector3d.Cross(b, c)) / 6.0;
            volume += v;
            weighted += (a + b + c) * (v * 0.25);
        }
        if (volume <= minVolume || volume <= 0)
            return null;

        var centerOfMass = reference + weighted * (1.0 / volume);
        var boundsCenter = (boundsMin + boundsMax) * 0.5;
        var pivot = (options.Pivot == DestructionPivot.CenterOfMass ? centerOfMass : boundsCenter).ToVector3();

        var name = $"piece_{pieceIndex:000}";
        var local = new ListMeshVertexAttribute<Vector3>(positions.Select(p => p - pivot));
        mesh.SetAttribute(MeshAttributeKey.Position, local);
        mesh.Name = name;

        var node = new Node(name) { Transform = new TRSTransform(pivot) };
        var meshReference = new MeshReference(mesh, materials);
        node.Mesh = meshReference;
        var mass = (float)(volume * options.Density);
        var piece = new DestructionPiece(node, meshReference, seedIndex, pivot, (float)volume, mass);

        if (options.GenerateCollision)
        {
            var hull = ConvexCollision.BuildHull(local, options.CollisionNamePrefix + name);
            var body = new RigidBody(name)
            {
                Mass = mass,
                MassFrameTranslation = centerOfMass.ToVector3() - pivot,
            };
            body.Shapes.Add(new PhysicsShape
            {
                ConvexMesh = hull,
                Density = options.Density,
                Material = options.PhysicsMaterial,
            });
            piece.RigidBody = body;
            piece.CollisionMesh = hull;
        }
        return piece;
    }

    /// <summary>The part of the source surface that is inside the cell.</summary>
    private static List<CsgPolygon> ClipSurface(List<CsgPolygon> polygons, VoronoiCell cell, CsgAttributePool pool, double eps)
    {
        var planes = cell.Faces.Select(f => new CsgPlane(f.Normal, f.W)).ToList();
        var result = new List<CsgPolygon>();
        var front = new List<CsgPolygon>();
        var back = new List<CsgPolygon>();
        foreach (var polygon in polygons)
        {
            if (!Overlaps(polygon, cell, eps))
                continue;
            var current = polygon;
            foreach (var plane in planes)
            {
                front.Clear();
                back.Clear();
                // Polygons lying on the wall stay with the cell on both sides of it.
                plane.SplitPolygon(current, eps, pool, back, back, front, back);
                if (back.Count == 0)
                {
                    current = null!;
                    break;
                }
                current = back[0];
            }
            if (current != null)
                result.Add(current);
        }
        return result;
    }

    private static bool Overlaps(CsgPolygon polygon, VoronoiCell cell, double eps)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var v in polygon.Vertices)
        {
            minX = Math.Min(minX, v.Position.X); maxX = Math.Max(maxX, v.Position.X);
            minY = Math.Min(minY, v.Position.Y); maxY = Math.Max(maxY, v.Position.Y);
            minZ = Math.Min(minZ, v.Position.Z); maxZ = Math.Max(maxZ, v.Position.Z);
        }
        return maxX >= cell.Min.X - eps && minX <= cell.Max.X + eps
            && maxY >= cell.Min.Y - eps && minY <= cell.Max.Y + eps
            && maxZ >= cell.Min.Z - eps && minZ <= cell.Max.Z + eps;
    }

    /// <summary>The walls the cell shares with other cells, as polygons with the cap material and generated attributes.</summary>
    private static List<CsgPolygon> BuildCaps(VoronoiCell cell, CsgAttributePool pool, int capIndex, double uvScale)
    {
        var caps = new List<CsgPolygon>();
        foreach (var face in cell.Faces)
        {
            if (face.Neighbor < 0 || face.Vertices.Count < 3)
                continue;
            var vertices = new List<CsgVertex>(face.Vertices.Count);
            foreach (var p in face.Vertices)
                vertices.Add(new CsgVertex(p, pool.AddVertex(CapMapping.Values(p, face.Normal, uvScale))));
            caps.Add(new CsgPolygon(vertices, new CsgPlane(face.Normal, face.W), capIndex, false));
        }
        return caps;
    }

    /// <summary>Groups polygons that touch each other (share a vertex position).</summary>
    private static List<List<CsgPolygon>> SplitIslands(List<CsgPolygon> polygons, double tolerance)
    {
        var grid = new Dictionary<(long, long, long), List<int>>();
        var points = new List<Vector3d>();
        var parent = new List<int>();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        int PointId(Vector3d p)
        {
            var cx = (long)Math.Floor(p.X / tolerance);
            var cy = (long)Math.Floor(p.Y / tolerance);
            var cz = (long)Math.Floor(p.Z / tolerance);
            for (long dx = -1; dx <= 1; ++dx)
            for (long dy = -1; dy <= 1; ++dy)
            for (long dz = -1; dz <= 1; ++dz)
            {
                if (!grid.TryGetValue((cx + dx, cy + dy, cz + dz), out var ids))
                    continue;
                foreach (var id in ids)
                {
                    if (Vector3d.DistanceSquared(points[id], p) <= tolerance * tolerance)
                        return id;
                }
            }
            var created = points.Count;
            points.Add(p);
            parent.Add(created);
            if (!grid.TryGetValue((cx, cy, cz), out var list))
            {
                list = new List<int>();
                grid.Add((cx, cy, cz), list);
            }
            list.Add(created);
            return created;
        }

        var firstPoint = new int[polygons.Count];
        for (int i = 0; i < polygons.Count; ++i)
        {
            int first = -1;
            foreach (var v in polygons[i].Vertices)
            {
                var id = PointId(v.Position);
                if (first < 0)
                    first = id;
                else
                    parent[Find(id)] = Find(first);
            }
            firstPoint[i] = first;
        }

        var groups = new Dictionary<int, List<CsgPolygon>>();
        var order = new List<List<CsgPolygon>>();
        for (int i = 0; i < polygons.Count; ++i)
        {
            var root = Find(firstPoint[i]);
            if (!groups.TryGetValue(root, out var group))
            {
                group = new List<CsgPolygon>();
                groups.Add(root, group);
                order.Add(group);
            }
            group.Add(polygons[i]);
        }
        return order;
    }

    private static void GetBounds(List<CsgPolygon> polygons, out Vector3d min, out Vector3d max)
    {
        min = new Vector3d(double.MaxValue, double.MaxValue, double.MaxValue);
        max = new Vector3d(double.MinValue, double.MinValue, double.MinValue);
        foreach (var polygon in polygons)
        {
            foreach (var v in polygon.Vertices)
            {
                var p = v.Position;
                min = new Vector3d(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Vector3d(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }
        }
    }

    private static double Volume(List<CsgPolygon> polygons, Vector3d reference)
    {
        double volume = 0;
        foreach (var polygon in polygons)
        {
            var vertices = polygon.Vertices;
            var a = vertices[0].Position - reference;
            for (int i = 1; i + 1 < vertices.Count; ++i)
            {
                var b = vertices[i].Position - reference;
                var c = vertices[i + 1].Position - reference;
                volume += Vector3d.Dot(a, Vector3d.Cross(b, c)) / 6.0;
            }
        }
        return volume;
    }
}
