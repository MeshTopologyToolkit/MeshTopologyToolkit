using System.Numerics;
using MeshTopologyToolkit.Csg;
using MeshTopologyToolkit.Destruction;

namespace MeshTopologyToolkit.Tests;

public class DestructionTests
{
    private static IMesh Box(Vector3 center, Vector3 size)
    {
        var options = new ShapeGenerationOptions(Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(center), MeshAttributeMask.All, false);
        return Shapes.BuildBox(options);
    }

    private static IMesh Sphere(float radius, int segments)
    {
        return Shapes.BuildSphere(segments, new ShapeGenerationOptions(Matrix4x4.CreateScale(radius), MeshAttributeMask.All, false));
    }

    private static double Volume(IMesh mesh)
    {
        var unified = mesh.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        double volume = 0;
        foreach (var dc in unified.DrawCalls)
        {
            foreach (var f in dc.GetFaces(unified.Indices))
                volume += Vector3.Dot(positions[f.A], Vector3.Cross(positions[f.B], positions[f.C])) / 6.0;
        }
        return volume;
    }

    private static Vector3 CenterOfMass(IMesh mesh)
    {
        var unified = mesh.AsUnified();
        var positions = unified.GetAttribute<Vector3>(MeshAttributeKey.Position);
        double volume = 0;
        var sum = Vector3.Zero;
        foreach (var dc in unified.DrawCalls)
        {
            foreach (var f in dc.GetFaces(unified.Indices))
            {
                var v = Vector3.Dot(positions[f.A], Vector3.Cross(positions[f.B], positions[f.C])) / 6.0f;
                sum += (positions[f.A] + positions[f.B] + positions[f.C]) * (float)(v * 0.25);
                volume += v;
            }
        }
        return sum / (float)volume;
    }

    private static DestructionOptions Options(int count, int seed = 3) => new DestructionOptions
    {
        PieceCount = count,
        RandomSeed = seed,
        MinPieceVolumeFraction = 0,
    };

    [Fact]
    public void PiecesFillTheMesh()
    {
        var result = Box(Vector3.Zero, Vector3.One).Fracture(Options(8));
        Assert.True(result.Pieces.Count >= 2);
        double total = 0;
        foreach (var piece in result.Pieces)
        {
            Assert.True(piece.Volume > 0);
            Assert.Equal(piece.Volume, Volume(piece.Mesh.Mesh), 3);
            total += piece.Volume;
        }
        Assert.Equal(1.0, total, 3);
        Assert.Equal(8, result.Seeds.Count);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        var box = Box(Vector3.Zero, Vector3.One);
        var a = box.Fracture(Options(6, 11));
        var b = box.Fracture(Options(6, 11));
        Assert.Equal(a.Pieces.Count, b.Pieces.Count);
        for (int i = 0; i < a.Pieces.Count; ++i)
            Assert.Equal(a.Pieces[i].Volume, b.Pieces[i].Volume, 6);
        var c = box.Fracture(Options(6, 12));
        Assert.NotEqual(a.Seeds[0], c.Seeds[0]);
    }

    [Fact]
    public void TwoSeedsSplitTheBoxInHalf()
    {
        var options = Options(2);
        options.Seeds = new[] { new Vector3(-0.25f, 0, 0), new Vector3(0.25f, 0, 0) };
        options.CapUvScale = 0.5f;
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);

        Assert.Equal(2, result.Pieces.Count);
        foreach (var piece in result.Pieces)
        {
            Assert.Equal(0.5, piece.Volume, 3);
            // The piece is centered on its node.
            Assert.Equal(0.0, CenterOfMass(piece.Mesh.Mesh).Length(), 3);

            var mesh = piece.Mesh.Mesh.AsUnified();
            var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
            var normals = mesh.GetAttribute<Vector3>(MeshAttributeKey.Normal);
            var uvs = mesh.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
            var capCall = Assert.Single(mesh.DrawCalls, d => d.MaterialIndex == result.CapMaterialIndex);
            var capVertices = capCall.GetFaces(mesh.Indices).SelectMany(f => new[] { f.A, f.B, f.C }).Distinct().ToList();
            Assert.True(capVertices.Count >= 4);

            // The cap lies on the bisector plane (x = 0 in world space) and faces the other piece.
            var towardsOther = piece.Center.X < 0 ? 1f : -1f;
            float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
            foreach (var v in capVertices)
            {
                Assert.Equal(0.0, positions[v].X + piece.Center.X, 3);
                Assert.Equal(towardsOther, normals[v].X, 3);
                minU = Math.Min(minU, uvs[v].X); maxU = Math.Max(maxU, uvs[v].X);
                minV = Math.Min(minV, uvs[v].Y); maxV = Math.Max(maxV, uvs[v].Y);
            }
            // A 1x1 face with half a unit per tile spans two tiles in both directions.
            Assert.Equal(2.0, maxU - minU, 3);
            Assert.Equal(2.0, maxV - minV, 3);
        }
        Assert.Equal(-0.25, result.Pieces[0].Center.X, 3);
        Assert.Equal(0.25, result.Pieces[1].Center.X, 3);
    }

    [Fact]
    public void CapMaterialMatchingAMeshMaterialIsReused()
    {
        var material = new Material("stone");
        var options = Options(4);
        options.CapMaterial = material;
        var result = Fracture(new MeshReference(Box(Vector3.Zero, Vector3.One), material), options);
        Assert.Equal(0, result.CapMaterialIndex);
        Assert.Single(result.Pieces[0].Mesh.Materials);
        Assert.Single(result.Container.Materials);
    }

    [Fact]
    public void NewCapMaterialIsAppended()
    {
        var stone = new Material("stone");
        var inside = new Material("inside");
        var options = Options(4);
        options.CapMaterial = inside;
        var result = Fracture(new MeshReference(Box(Vector3.Zero, Vector3.One), stone), options);
        Assert.Equal(1, result.CapMaterialIndex);
        Assert.Equal(new[] { stone, inside }, result.Pieces[0].Mesh.Materials);
        Assert.Equal(2, result.Container.Materials.Count);
    }

    [Fact]
    public void SourceMaterialsAreKeptOnTheOutside()
    {
        var a = new Material("a");
        var b = new Material("b");
        var left = new MeshReference(Box(new Vector3(-0.5f, 0, 0), Vector3.One), a);
        var right = new MeshReference(Box(new Vector3(0.5f, 0, 0), Vector3.One), b);
        var both = left.Union(right);
        var result = Fracture(both, Options(5));
        var used = result.Pieces.SelectMany(p => p.Mesh.Mesh.DrawCalls.Select(d => d.MaterialIndex)).ToHashSet();
        Assert.Contains(0, used);
        Assert.Contains(1, used);
        Assert.Contains(result.CapMaterialIndex, used);
    }

    [Fact]
    public void NonConvexMeshIsFilledExactly()
    {
        // An L shape of volume 3.
        var l = Box(new Vector3(0.5f, 0, 0), new Vector3(2, 1, 1)).Union(Box(new Vector3(0, 0.5f, 0), new Vector3(1, 2, 1)));
        Assert.Equal(3.0, Volume(l), 3);
        var result = l.Fracture(Options(7));
        Assert.Equal(3.0, result.Pieces.Sum(p => p.Volume), 2);
        Assert.All(result.Pieces, p => Assert.True(p.Volume > 0));
    }

    [Fact]
    public void DisconnectedPartsBecomeSeparatePieces()
    {
        // A U shape: a base with two arms. A seed in the gap owns the tops of both arms.
        var u = Box(Vector3.Zero, new Vector3(3, 1, 1))
            .Union(Box(new Vector3(-1, 1, 0), new Vector3(1, 2, 1)))
            .Union(Box(new Vector3(1, 1, 0), new Vector3(1, 2, 1)));
        Assert.Equal(6.0, Volume(u), 3);

        var options = Options(2);
        options.Seeds = new[] { new Vector3(0, -0.4f, 0), new Vector3(0, 1.5f, 0) };
        var separated = u.Fracture(options);
        Assert.Equal(3, separated.Pieces.Count);
        Assert.Equal(6.0, separated.Pieces.Sum(p => p.Volume), 2);

        options.SeparateIslands = false;
        var joined = u.Fracture(options);
        Assert.Equal(2, joined.Pieces.Count);
        Assert.Equal(6.0, joined.Pieces.Sum(p => p.Volume), 2);
    }

    [Fact]
    public void ClusteredSeedsStayNearTheImpact()
    {
        var options = Options(20);
        options.Distribution = SeedDistribution.Clustered(new Vector3(0.4f, 0.4f, 0.4f), 0.5f, 3);
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);
        Assert.All(result.Seeds, s => Assert.True(Vector3.Distance(s, new Vector3(0.4f, 0.4f, 0.4f)) <= 0.5f + 1e-3f));
    }

    private static double VolumeSpread(DestructionResult result)
    {
        var volumes = result.Pieces.Select(p => (double)p.Volume).ToList();
        var mean = volumes.Average();
        return Math.Sqrt(volumes.Sum(v => (v - mean) * (v - mean)) / volumes.Count) / mean;
    }

    [Fact]
    public void RelaxationEvensOutPiecesOfAThinPlate()
    {
        // Most seeds of a thin plate are close to its surface, which the old bounding box based centroid couldn't handle.
        var plate = Box(Vector3.Zero, new Vector3(2, 0.2f, 2));
        var plain = plate.Fracture(Options(14, 5));
        var options = Options(14, 5);
        options.RelaxationIterations = 5;
        var relaxed = plate.Fracture(options);

        Assert.Equal(0.8, relaxed.Pieces.Sum(p => p.Volume), 3);
        Assert.True(VolumeSpread(relaxed) < VolumeSpread(plain) * 0.8, $"{VolumeSpread(relaxed)} vs {VolumeSpread(plain)}");
        for (int i = 0; i < plain.Seeds.Count; ++i)
            Assert.Contains(relaxed.Seeds, s => Vector3.Distance(s, plain.Seeds[i]) > 1e-3f);
    }

    [Fact]
    public void RelaxationIsDeterministic()
    {
        var options = Options(8, 9);
        options.RelaxationIterations = 3;
        var a = Box(Vector3.Zero, Vector3.One).Fracture(options);
        var b = Box(Vector3.Zero, Vector3.One).Fracture(options);
        Assert.Equal(a.Seeds, b.Seeds);
    }

    [Fact]
    public void RelaxationKeepsTheVolume()
    {
        var options = Options(8);
        options.RelaxationIterations = 2;
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);
        Assert.Equal(1.0, result.Pieces.Sum(p => p.Volume), 3);
    }

    [Fact]
    public void PivotCanBeTheBoundsCenter()
    {
        var options = Options(5);
        options.Pivot = DestructionPivot.BoundsCenter;
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);
        foreach (var piece in result.Pieces)
        {
            var positions = piece.Mesh.Mesh.AsUnified().GetAttribute<Vector3>(MeshAttributeKey.Position);
            var bounds = new BoundingBox3(positions);
            Assert.Equal(0.0, bounds.Center().Length(), 3);
            Assert.Equal(piece.Center, ((TRSTransform)piece.Node.Transform).Translation);
        }
    }

    [Fact]
    public void WorldSpacePiecesRebuildTheSurface()
    {
        var result = Box(Vector3.Zero, Vector3.One).Fracture(Options(6));
        // Every vertex of every piece, moved to world space, is inside the box or on the cut walls.
        foreach (var piece in result.Pieces)
        {
            var transform = piece.Node.Transform;
            foreach (var p in piece.Mesh.Mesh.AsUnified().GetAttribute<Vector3>(MeshAttributeKey.Position))
            {
                var w = transform.TransformPosition(p);
                Assert.InRange(w.X, -0.5001f, 0.5001f);
                Assert.InRange(w.Y, -0.5001f, 0.5001f);
                Assert.InRange(w.Z, -0.5001f, 0.5001f);
            }
        }
    }

    [Fact]
    public void ContainerHoldsTheScene()
    {
        var result = Box(Vector3.Zero, Vector3.One).Fracture(Options(5));
        var scene = Assert.Single(result.Container.Scenes);
        Assert.Same(result.Scene, scene);
        Assert.Equal(result.Pieces.Count, scene.Children.Count);
        Assert.Equal(result.Pieces.Count, result.Container.Meshes.Count);
        Assert.Empty(result.Container.PhysicsModels);
        for (int i = 0; i < result.Pieces.Count; ++i)
            Assert.Same(result.Pieces[i].Node, scene.Children[i]);
    }

    [Fact]
    public void CollisionHullsContainThePieces()
    {
        var options = Options(6);
        options.GenerateCollision = true;
        options.Density = 2.0f;
        options.PhysicsMaterial = new PhysicsMaterial("rubble") { Restitution = 0.3f };
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);

        var model = Assert.Single(result.Container.PhysicsModels);
        Assert.Equal(result.Pieces.Count, model.RigidBodies.Count);
        Assert.Equal(result.Pieces.Count, result.Container.PhysicsInstances.Count);

        foreach (var piece in result.Pieces)
        {
            var body = Assert.IsType<RigidBody>(piece.RigidBody);
            Assert.Equal(piece.Volume * 2.0, body.Mass!.Value, 3);
            Assert.Contains(body, model.RigidBodies);
            var instance = Assert.Single(result.Container.PhysicsInstances, i => i.Body == body);
            Assert.Same(piece.Node, instance.Target);
            Assert.Same(model, instance.Model);

            var shape = Assert.Single(body.Shapes);
            Assert.Same(shape.ConvexMesh, piece.CollisionMesh);
            Assert.Equal("rubble", shape.Material!.Name);
            Assert.StartsWith("UCX_", shape.ConvexMesh!.Name);

            // Every vertex of the piece is behind every face plane of the hull.
            var hull = shape.ConvexMesh!.AsUnified();
            var hullPositions = hull.GetAttribute<Vector3>(MeshAttributeKey.Position);
            var planes = hull.DrawCalls.SelectMany(d => d.GetFaces(hull.Indices)).Select(f =>
            {
                var n = Vector3.Normalize(Vector3.Cross(hullPositions[f.B] - hullPositions[f.A], hullPositions[f.C] - hullPositions[f.A]));
                return (n, w: Vector3.Dot(n, hullPositions[f.A]));
            }).ToList();
            Assert.True(Volume(hull) > 0);
            foreach (var p in piece.Mesh.Mesh.AsUnified().GetAttribute<Vector3>(MeshAttributeKey.Position))
                Assert.All(planes, plane => Assert.True(Vector3.Dot(plane.n, p) - plane.w <= 1e-4f));
        }
    }

    [Fact]
    public void FlatPointsGetABoxHull()
    {
        var points = new List<Vector3> { new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0), new(0.5f, 0.5f, 0) };
        var hull = ConvexCollision.BuildHull(points, "flat");
        Assert.Equal("flat", hull.Name);
        Assert.True(Volume(hull) > 0);
        var positions = hull.AsUnified().GetAttribute<Vector3>(MeshAttributeKey.Position);
        var bounds = new BoundingBox3(positions);
        Assert.Equal(1.0, bounds.Size().X, 3);
        Assert.Equal(1.0, bounds.Size().Y, 3);
    }

    [Fact]
    public void SphereIntoManyPieces()
    {
        var sphere = Sphere(1.0f, 12);
        var options = Options(24);
        options.RelaxationIterations = 1;
        var result = sphere.Fracture(options);
        Assert.Equal(Volume(sphere), result.Pieces.Sum(p => p.Volume), 2);
        Assert.True(result.Pieces.Count >= 10);
    }

    [Fact]
    public void DenseSphereIntoManyPiecesIsFastEnough()
    {
        var sphere = Sphere(1.0f, 16);
        var options = Options(64);
        options.GenerateCollision = true;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = sphere.Fracture(options);
        watch.Stop();
        Assert.Equal(Volume(sphere), result.Pieces.Sum(p => p.Volume), 2);
        Assert.All(result.Pieces, p => Assert.NotNull(p.RigidBody));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"Took {watch.Elapsed}");
    }

    [Fact]
    public void CoincidentSeedsDoNotDuplicatePieces()
    {
        var options = Options(3);
        options.Seeds = new[] { new Vector3(-0.25f, 0, 0), new Vector3(-0.25f, 0, 0), new Vector3(0.25f, 0, 0) };
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);
        Assert.Equal(2, result.Seeds.Count);
        Assert.Equal(2, result.Pieces.Count);
        Assert.Equal(1.0, result.Pieces.Sum(p => p.Volume), 3);
    }

    [Fact]
    public void NoPiecesMeansNoPhysicsModel()
    {
        var options = Options(4);
        options.GenerateCollision = true;
        options.MinPieceVolumeFraction = 10f; // Every piece is a sliver.
        var result = Box(Vector3.Zero, Vector3.One).Fracture(options);
        Assert.Empty(result.Pieces);
        Assert.Empty(result.Container.PhysicsModels);
        Assert.Empty(result.Container.PhysicsInstances);
    }

    [Fact]
    public void RayTestDoesNotDependOnTheScaleOfTheMesh()
    {
        foreach (var scale in new[] { 1e-4f, 1f, 1e4f })
        {
            var result = Box(Vector3.Zero, new Vector3(scale)).Fracture(Options(5));
            Assert.InRange(result.Pieces.Sum(p => p.Volume) / (scale * scale * scale), 0.999, 1.001);
        }
    }

    private static DestructionResult Fracture(MeshReference source, DestructionOptions options) => MeshDestroyer.Fracture(source, options);
}
