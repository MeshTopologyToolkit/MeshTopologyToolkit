using System.Numerics;

namespace MeshTopologyToolkit.Destruction;

/// <summary>One piece of a destroyed mesh.</summary>
public sealed class DestructionPiece
{
    internal DestructionPiece(Node node, MeshReference mesh, int seedIndex, Vector3 center, float volume, float mass)
    {
        Node = node;
        Mesh = mesh;
        SeedIndex = seedIndex;
        Center = center;
        Volume = volume;
        Mass = mass;
    }

    /// <summary>Node of the piece. Its transform moves the centered mesh to the place of the piece.</summary>
    public Node Node { get; }

    /// <summary>Mesh of the piece, centered on its node, with the materials of the source mesh and the cap material.</summary>
    public MeshReference Mesh { get; }

    /// <summary>Index of the seed whose Voronoi cell the piece comes from.</summary>
    public int SeedIndex { get; }

    /// <summary>Position of the origin of the piece in the space of the source mesh.</summary>
    public Vector3 Center { get; }

    public float Volume { get; }

    /// <summary>Volume times density.</summary>
    public float Mass { get; }

    /// <summary>Rigid body of the piece if collision was generated.</summary>
    public RigidBody? RigidBody { get; internal set; }

    /// <summary>Convex hull of the piece if collision was generated.</summary>
    public IMesh? CollisionMesh { get; internal set; }
}

/// <summary>Result of <see cref="MeshDestroyer.Fracture(MeshReference, DestructionOptions)"/>.</summary>
public sealed class DestructionResult
{
    internal DestructionResult(FileContainer container, Scene scene, IReadOnlyList<DestructionPiece> pieces, IReadOnlyList<Vector3> seeds, int capMaterialIndex)
    {
        Container = container;
        Scene = scene;
        Pieces = pieces;
        Seeds = seeds;
        CapMaterialIndex = capMaterialIndex;
    }

    /// <summary>The scene with its meshes and materials, and the physics models if collision was generated.</summary>
    public FileContainer Container { get; }

    /// <summary>The only scene of <see cref="Container"/>: one node per piece.</summary>
    public Scene Scene { get; }

    public IReadOnlyList<DestructionPiece> Pieces { get; }

    /// <summary>The seed points that were used.</summary>
    public IReadOnlyList<Vector3> Seeds { get; }

    /// <summary>Index of the cap material in the materials of the piece meshes.</summary>
    public int CapMaterialIndex { get; }
}
