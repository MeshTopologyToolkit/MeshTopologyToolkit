using System.Numerics;

namespace MeshTopologyToolkit.Ase;

/// <summary>A triangle of an ASE mesh: three vertex indices, the smoothing group and the sub-material id.</summary>
public struct AseFace
{
    public AseFace(int a, int b, int c, int smoothing = 0, int materialId = 0)
    {
        A = a;
        B = b;
        C = c;
        Smoothing = smoothing;
        MaterialId = materialId;
    }

    public int A;
    public int B;
    public int C;

    /// <summary>The first smoothing group of the face (<c>*MESH_SMOOTHING</c>), 0 when it has none.</summary>
    public int Smoothing;

    /// <summary>The index of the sub-material (<c>*MESH_MTLID</c>).</summary>
    public int MaterialId;
}

/// <summary>Three indices into a texture vertex or color vertex list (<c>*MESH_TFACE</c>, <c>*MESH_CFACE</c>).</summary>
public struct AseTriangle
{
    public AseTriangle(int a, int b, int c)
    {
        A = a;
        B = b;
        C = c;
    }

    public int A;
    public int B;
    public int C;
}

/// <summary>The mesh of an ASE geometry object. Vertices and normals are in world space, as 3ds Max exports them.</summary>
public sealed class AseMesh
{
    public List<Vector3> Vertices { get; } = new List<Vector3>();

    public List<AseFace> Faces { get; } = new List<AseFace>();

    /// <summary>Texture coordinates (U, V, W); V points up.</summary>
    public List<Vector3> TVertices { get; } = new List<Vector3>();

    /// <summary>One entry per face, indexing <see cref="TVertices"/>; empty when the mesh has no texture coordinates.</summary>
    public List<AseTriangle> TFaces { get; } = new List<AseTriangle>();

    /// <summary>Vertex colors (red, green, blue).</summary>
    public List<Vector3> CVertices { get; } = new List<Vector3>();

    /// <summary>One entry per face, indexing <see cref="CVertices"/>; empty when the mesh has no vertex colors.</summary>
    public List<AseTriangle> CFaces { get; } = new List<AseTriangle>();

    /// <summary>One normal per face; empty when the file has none.</summary>
    public List<Vector3> FaceNormals { get; } = new List<Vector3>();

    /// <summary>Three normals per face, one for each corner in the order A, B, C; empty when the file has none.</summary>
    public List<Vector3> VertexNormals { get; } = new List<Vector3>();
}

/// <summary>A geometry object (<c>*GEOMOBJECT</c>) of an ASE file.</summary>
public sealed class AseGeomObject
{
    public AseGeomObject(string nodeName)
    {
        NodeName = nodeName;
    }

    public string NodeName { get; set; }

    /// <summary>The name of the parent node (<c>*NODE_PARENT</c>), null for a root.</summary>
    public string? ParentName { get; set; }

    /// <summary>Index into <see cref="AseScene.Materials"/>, -1 when the object has no material.</summary>
    public int MaterialRef { get; set; } = -1;

    /// <summary>
    /// The world transform of the node (<c>*NODE_TM</c>) with the row-vector convention of System.Numerics: a point in node space times this matrix
    /// is the world position. The mesh stores world space positions, so the matrix only says where the node's pivot and axes are.
    /// </summary>
    public Matrix4x4 Transform { get; set; } = Matrix4x4.Identity;

    public AseMesh Mesh { get; set; } = new AseMesh();
}

/// <summary>A material of an ASE file; a multi/sub-object material has <see cref="SubMaterials"/>.</summary>
public sealed class AseMaterial
{
    public string Name { get; set; } = "";

    /// <summary>The material class, for example "Standard" or "Multi/Sub-Object".</summary>
    public string Class { get; set; } = "Standard";

    public Vector3 Ambient { get; set; } = new Vector3(0.588f);

    public Vector3 Diffuse { get; set; } = new Vector3(0.588f);

    public Vector3 Specular { get; set; } = new Vector3(0.9f);

    public float Shine { get; set; } = 0.1f;

    public float ShineStrength { get; set; } = 0.1f;

    /// <summary>0 is opaque, 1 is fully transparent.</summary>
    public float Transparency { get; set; }

    /// <summary>The bitmap of the diffuse map (<c>*BITMAP</c>), exactly as the file stores it (often an absolute path of the artist's machine).</summary>
    public string? DiffuseBitmap { get; set; }

    public float UOffset { get; set; }

    public float VOffset { get; set; }

    public float UTiling { get; set; } = 1f;

    public float VTiling { get; set; } = 1f;

    public List<AseMaterial> SubMaterials { get; } = new List<AseMaterial>();
}

/// <summary>The content of an Autodesk ASCII Scene Export (.ase) file.</summary>
public sealed class AseScene
{
    public int FirstFrame { get; set; }

    public int LastFrame { get; set; }

    public int FrameSpeed { get; set; } = 30;

    public int TicksPerFrame { get; set; } = 160;

    public string? FileName { get; set; }

    public List<AseMaterial> Materials { get; } = new List<AseMaterial>();

    public List<AseGeomObject> GeomObjects { get; } = new List<AseGeomObject>();
}
