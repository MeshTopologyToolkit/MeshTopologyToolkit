using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class PrimitiveTests
{
    public static IEnumerable<object[]> AllPrimitives => PrimitiveParams.Defaults.Select(p => new object[] { p });

    private static PolyMesh Build(PrimitiveParams p) => PrimitiveBuilder.Build(p);

    [Theory]
    [MemberData(nameof(AllPrimitives))]
    public void EveryDefaultPrimitiveIsValid(PrimitiveParams p)
    {
        var mesh = Build(p);
        Assert.Empty(mesh.Validate());
        Assert.True(mesh.Faces.Count > 0);
    }

    [Theory]
    [InlineData("box", 2)]
    [InlineData("cylinder", 2)]
    [InlineData("cone", 2)]
    [InlineData("sphere", 2)]
    [InlineData("geosphere", 2)]
    [InlineData("tube", 0)]
    [InlineData("torus", 0)]
    [InlineData("pyramid", 2)]
    public void ClosedShapesHaveTheExpectedEulerCharacteristic(string kind, int expected)
    {
        var mesh = Build(PrimitiveParams.CreateDefault(kind)!);
        Assert.True(mesh.Topology.IsClosed, kind);
        Assert.Equal(expected, mesh.Topology.EulerCharacteristic);
        Assert.Equal(1, mesh.Topology.ElementCount);
    }

    [Fact]
    public void ThePlaneIsOpen()
    {
        var mesh = Build(new PlaneParams { WidthSegs = 3, DepthSegs = 2 });
        Assert.False(mesh.Topology.IsClosed);
        Assert.Equal(6, mesh.Faces.Count);
        Assert.Equal(2 * (3 + 2), mesh.Topology.BoundaryEdges.Count);
        Assert.Equal(1, mesh.Topology.EulerCharacteristic);
    }

    [Fact]
    public void ADefaultBoxHasEightVerticesTwelveEdgesSixFaces()
    {
        var mesh = Build(new BoxParams());
        Assert.Equal(8, mesh.Positions.Count);
        Assert.Equal(12, mesh.Topology.Edges.Count);
        Assert.Equal(6, mesh.Faces.Count);
    }

    [Fact]
    public void BoxSegmentsSubdivideTheFaces()
    {
        var mesh = Build(new BoxParams { WidthSegs = 2, DepthSegs = 3, HeightSegs = 4 });
        Assert.Equal(2 * (2 * 3 + 2 * 4 + 3 * 4), mesh.Faces.Count);
        Assert.Empty(mesh.Validate());
        Assert.Equal(2, mesh.Topology.EulerCharacteristic);
    }

    [Fact]
    public void BoxMaterialIdsFollow3dsMax()
    {
        var mesh = Build(new BoxParams());
        var ids = new Dictionary<int, Vector3>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
            ids[mesh.Faces[f].MaterialId] = mesh.Topology.FaceNormal(f);
        Assert.Equal(6, ids.Count);
        Assert.Equal(-Vector3.UnitY, ids[1]);
        Assert.Equal(Vector3.UnitY, ids[2]);
        Assert.Equal(Vector3.UnitZ, ids[3]);
        Assert.Equal(Vector3.UnitX, ids[4]);
        Assert.Equal(-Vector3.UnitZ, ids[5]);
        Assert.Equal(-Vector3.UnitX, ids[6]);
    }

    [Fact]
    public void ACylinderHasNGonCapsAndQuadSides()
    {
        var mesh = Build(new CylinderParams { Sides = 12 });
        Assert.Equal(14, mesh.Faces.Count);
        Assert.Equal(2, mesh.Faces.Count(f => f.Count == 12));
        Assert.Equal(12, mesh.Faces.Count(f => f.Count == 4));
        Assert.Equal(24, mesh.Positions.Count);
        Assert.Equal(new[] { 1, 2, 3 }, mesh.Faces.Select(f => f.MaterialId).Distinct().OrderBy(x => x));
    }

    [Fact]
    public void CapSegmentsAddRings()
    {
        var mesh = Build(new CylinderParams { Sides = 8, CapSegs = 2 });
        Assert.Empty(mesh.Validate());
        Assert.Equal(2, mesh.Topology.EulerCharacteristic);
        // Each cap: 8 triangles at the center + 8 quads.
        Assert.Equal(2 * 8, mesh.Faces.Count(f => f.Count == 3));
    }

    [Fact]
    public void AConeEndsInAnApex()
    {
        var mesh = Build(new ConeParams { Sides = 6 });
        Assert.Equal(6, mesh.Faces.Count(f => f.Count == 3));
        Assert.Equal(1, mesh.Faces.Count(f => f.Count == 6));
        Assert.Equal(7, mesh.Positions.Count);
    }

    [Fact]
    public void ASphereHasTrianglesAtThePolesAndStandsOnThePlane()
    {
        var mesh = Build(new SphereParams { Radius = 1, Segments = 8 });
        Assert.Equal(8 * 2, mesh.Faces.Count(f => f.Count == 3));
        var bounds = mesh.Bounds;
        Assert.Equal(0f, bounds.Min.Y, 4);
        Assert.Equal(2f, bounds.Max.Y, 4);
    }

    [Fact]
    public void AGeoSphereWithNSegmentsHas20NSquaredTriangles()
    {
        foreach (int n in new[] { 1, 2, 3 })
        {
            var mesh = Build(new GeoSphereParams { Segments = n });
            Assert.Equal(20 * n * n, mesh.Faces.Count);
            Assert.All(mesh.Faces, f => Assert.Equal(3, f.Count));
            Assert.Equal(10 * n * n + 2, mesh.Positions.Count);
        }
    }

    [Fact]
    public void ATubeHasInnerAndOuterWalls()
    {
        var mesh = Build(new TubeParams { Sides = 10 });
        Assert.Equal(4, mesh.Faces.Select(f => f.MaterialId).Distinct().Count());
        // Inner wall faces point toward the axis.
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (mesh.Faces[f].MaterialId != 4)
                continue;
            var center = mesh.Faces[f].Vertices.Aggregate(Vector3.Zero, (s, v) => s + mesh.Positions[v]) / mesh.Faces[f].Count;
            var radial = new Vector3(center.X, 0, center.Z);
            Assert.True(Vector3.Dot(mesh.Topology.FaceNormal(f), radial) < 0);
        }
    }

    [Fact]
    public void ATorusLiesOnThePlane()
    {
        var mesh = Build(new TorusParams { Radius1 = 1, Radius2 = 0.25f, Segments = 16, Sides = 8 });
        Assert.Equal(16 * 8, mesh.Faces.Count);
        Assert.Equal(16 * 8, mesh.Positions.Count);
        Assert.Equal(0f, mesh.Bounds.Min.Y, 4);
        Assert.Equal(0.5f, mesh.Bounds.Max.Y, 4);
    }

    [Theory]
    [MemberData(nameof(AllPrimitives))]
    public void ClosedConvexFacesPointOutward(PrimitiveParams p)
    {
        if (p is PlaneParams or TubeParams or TorusParams)
            return;
        var mesh = Build(p);
        var center = mesh.Bounds.Center();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var faceCenter = mesh.Faces[f].Vertices.Aggregate(Vector3.Zero, (s, v) => s + mesh.Positions[v]) / mesh.Faces[f].Count;
            Assert.True(Vector3.Dot(mesh.Topology.FaceNormal(f), faceCenter - center) > 0, $"{p.Kind} face {f} points inward");
        }
    }

    [Fact]
    public void TorusFacesPointAwayFromTheTubeCenter()
    {
        var p = new TorusParams { Radius1 = 1, Radius2 = 0.25f, Segments = 12, Sides = 8 };
        var mesh = Build(p);
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var c = mesh.Faces[f].Vertices.Aggregate(Vector3.Zero, (s, v) => s + mesh.Positions[v]) / mesh.Faces[f].Count;
            var ring = Vector3.Normalize(new Vector3(c.X, 0, c.Z)) * p.Radius1;
            var tubeCenter = ring + new Vector3(0, p.Radius2, 0);
            Assert.True(Vector3.Dot(mesh.Topology.FaceNormal(f), c - tubeCenter) > 0);
        }
    }

    [Theory]
    [MemberData(nameof(AllPrimitives))]
    public void PrimitivesStandOnThePlane(PrimitiveParams p)
    {
        var bounds = Build(p).Bounds;
        Assert.Equal(0f, bounds.Min.Y, 4);
        Assert.Equal(0f, (bounds.Min.X + bounds.Max.X) / 2, 4);
        Assert.Equal(0f, (bounds.Min.Z + bounds.Max.Z) / 2, 4);
    }

    [Fact]
    public void BoundsMatchTheSize()
    {
        var size = Build(new BoxParams { Width = 2, Depth = 3, Height = 4 }).Bounds.Size();
        Assert.Equal(new Vector3(2, 4, 3), size);
    }

    [Fact]
    public void ChangingAParameterRebuildsTheShape()
    {
        var p = new CylinderParams();
        var changed = (CylinderParams)p.WithValue("Sides", 20).WithValue("Height", 3);
        Assert.Equal(20, changed.Sides);
        Assert.Equal(3f, changed.Height);
        Assert.Equal(12, p.Sides);
        Assert.Equal(22, Build(changed).Faces.Count);
    }

    [Fact]
    public void ValuesAreClampedToTheirRange()
    {
        Assert.Equal(3, ((CylinderParams)new CylinderParams().WithValue("Sides", 1)).Sides);
        Assert.Equal(200, ((CylinderParams)new CylinderParams().WithValue("Sides", 5000)).Sides);
        Assert.Equal(3, ((CylinderParams)new CylinderParams().WithValue("Sides", double.NaN)).Sides);
    }

    [Fact]
    public void BooleanParametersAreZeroOrOne()
    {
        var p = (CylinderParams)new CylinderParams().WithValue("Smooth", 0);
        Assert.False(p.Smooth);
        Assert.Equal(0.0, p.GetValue("Smooth"));
        Assert.All(Build(p).Faces, f => Assert.Equal(0u, f.SmoothingGroups));
    }

    [Fact]
    public void SmoothCylinderSidesAndCapsUseDifferentGroups()
    {
        var mesh = Build(new CylinderParams());
        Assert.All(mesh.Faces.Where(f => f.MaterialId == 1), f => Assert.Equal(1u, f.SmoothingGroups));
        Assert.All(mesh.Faces.Where(f => f.MaterialId != 1), f => Assert.Equal(2u, f.SmoothingGroups));
    }

    [Theory]
    [MemberData(nameof(AllPrimitives))]
    public void DescribeListsTheParameters(PrimitiveParams p)
    {
        var described = p.Describe();
        Assert.NotEmpty(described);
        foreach (var d in described)
        {
            double value = p.GetValue(d.Name);
            Assert.InRange(value, d.Min, d.Max);
        }
    }

    [Theory]
    [MemberData(nameof(AllPrimitives))]
    public void ValuesRoundTripThroughFromValues(PrimitiveParams p)
    {
        Assert.Equal(p, PrimitiveParams.FromValues(p.Kind, p.Values));
    }

    [Fact]
    public void FromValuesIgnoresUnknownNamesAndKinds()
    {
        var p = PrimitiveParams.FromValues("box", new Dictionary<string, double> { ["Width"] = 5, ["Bogus"] = 1 });
        Assert.Equal(5f, ((BoxParams)p!).Width);
        Assert.Null(PrimitiveParams.FromValues("teapot", new Dictionary<string, double>()));
    }

    [Fact]
    public void UnknownParameterNamesThrow()
    {
        Assert.Throws<ArgumentException>(() => new BoxParams().WithValue("Radius", 1));
    }

    [Fact]
    public void UvsAreInTheZeroToOneRangeForBoxesAndCylinders()
    {
        foreach (PrimitiveParams p in new PrimitiveParams[] { new BoxParams(), new CylinderParams() })
            foreach (var face in Build(p).Faces)
                foreach (var uv in face.Uv)
                {
                    Assert.InRange(uv.X, -1e-4f, 1 + 1e-4f);
                    Assert.InRange(uv.Y, -1e-4f, 1 + 1e-4f);
                }
    }
}
