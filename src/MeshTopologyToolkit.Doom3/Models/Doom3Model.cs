using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>One surface of a model: triangles that share a material.</summary>
public sealed class Doom3Surface
{
    public Doom3Surface(string material)
    {
        Material = material;
    }

    /// <summary>Name of the material declaration, for example "textures/base_wall/lfwall27d".</summary>
    public string Material { get; }

    public List<Vector3> Positions { get; } = new List<Vector3>();

    public List<Vector3> Normals { get; } = new List<Vector3>();

    public List<Vector2> TexCoords { get; } = new List<Vector2>();

    public List<int> Indices { get; } = new List<int>();

    public bool HasGeometry => Indices.Count >= 3 && Positions.Count > 0;
}

/// <summary>A static model in map units (Z-up, one unit is an inch): the world area of a map, a brush model of an entity, a LWO or ASE file, an MD5 mesh in bind pose.</summary>
public sealed class Doom3Model
{
    public Doom3Model(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public List<Doom3Surface> Surfaces { get; } = new List<Doom3Surface>();

    public bool HasGeometry => Surfaces.Any(s => s.HasGeometry);
}
