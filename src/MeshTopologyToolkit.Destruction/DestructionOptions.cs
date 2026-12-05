using System.Numerics;
using MeshTopologyToolkit.Csg;

namespace MeshTopologyToolkit.Destruction;

/// <summary>How seed points are spread inside the mesh.</summary>
public sealed class SeedDistribution
{
    private SeedDistribution(bool clustered, Vector3 center, float radius, float falloff)
    {
        IsClustered = clustered;
        Center = center;
        Radius = radius;
        Falloff = falloff;
    }

    /// <summary>True if seeds crowd around <see cref="Center"/>.</summary>
    public bool IsClustered { get; }

    public Vector3 Center { get; }

    /// <summary>Distance of the farthest clustered seed. Zero or less means half of the size of the mesh.</summary>
    public float Radius { get; }

    /// <summary>1 spreads clustered seeds evenly in distance, larger values bring them closer to the center.</summary>
    public float Falloff { get; }

    /// <summary>Seeds are spread evenly through the volume of the mesh.</summary>
    public static SeedDistribution Uniform() => new SeedDistribution(false, Vector3.Zero, 0, 1);

    /// <summary>Seeds crowd around an impact point, so pieces are small there and big far away.</summary>
    public static SeedDistribution Clustered(Vector3 center, float radius = 0, float falloff = 2) => new SeedDistribution(true, center, radius, Math.Max(1f, falloff));
}

/// <summary>What the origin of a piece is.</summary>
public enum DestructionPivot
{
    /// <summary>Center of mass of the piece.</summary>
    CenterOfMass,

    /// <summary>Center of the bounding box of the piece.</summary>
    BoundsCenter,
}

/// <summary>
/// Options of <see cref="MeshDestroyer"/>.
/// </summary>
public class DestructionOptions
{
    /// <summary>Number of seed points, and so of pieces before <see cref="SeparateIslands"/> and sliver removal.</summary>
    public int PieceCount { get; set; } = 16;

    /// <summary>Seed of the random generator. The same options give the same pieces.</summary>
    public int RandomSeed { get; set; } = 1;

    /// <summary>Explicit seed points. If set, <see cref="PieceCount"/>, <see cref="Distribution"/> and <see cref="RelaxationIterations"/> are ignored.</summary>
    public IReadOnlyList<Vector3>? Seeds { get; set; }

    public SeedDistribution Distribution { get; set; } = SeedDistribution.Uniform();

    /// <summary>
    /// Number of Lloyd relaxation steps, which make the pieces more even in size. Every step moves each seed
    /// towards the centroid of the part of its cell inside the mesh, estimated from random points (the same seed gives the same result).
    /// </summary>
    public int RelaxationIterations { get; set; }

    /// <summary>
    /// Material of the new faces. It can be one of the materials of the mesh. If it is not set, a new material is created.
    /// </summary>
    public Material? CapMaterial { get; set; }

    /// <summary>World units per texture tile on the new faces.</summary>
    public float CapUvScale { get; set; } = 1.0f;

    public DestructionPivot Pivot { get; set; } = DestructionPivot.CenterOfMass;

    /// <summary>Split a piece that consists of several separate parts into several pieces.</summary>
    public bool SeparateIslands { get; set; } = true;

    /// <summary>Pieces smaller than this fraction of the volume of the mesh are dropped.</summary>
    public float MinPieceVolumeFraction { get; set; } = 1e-4f;

    /// <summary>Build a convex collision hull and a rigid body for every piece.</summary>
    public bool GenerateCollision { get; set; }

    /// <summary>Prefix of the names of the hull meshes.</summary>
    public string CollisionNamePrefix { get; set; } = "UCX_";

    /// <summary>Mass of a piece is its volume times this density.</summary>
    public float Density { get; set; } = 1.0f;

    /// <summary>Physics material of the collision shapes.</summary>
    public PhysicsMaterial? PhysicsMaterial { get; set; }

    /// <summary>Options of the underlying CSG code (epsilon).</summary>
    public CsgOptions? Csg { get; set; }
}
