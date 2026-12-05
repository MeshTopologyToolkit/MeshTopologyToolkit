namespace MeshTopologyToolkit.Csg;

/// <summary>
/// Convex polygon with its plane, the source material and a flag telling that its orientation was inverted.
/// </summary>
internal sealed class CsgPolygon
{
    public List<CsgVertex> Vertices;
    public CsgPlane Plane;
    public int MaterialIndex;
    public bool Flipped;

    public CsgPolygon(List<CsgVertex> vertices, CsgPlane plane, int materialIndex, bool flipped)
    {
        Vertices = vertices;
        Plane = plane;
        MaterialIndex = materialIndex;
        Flipped = flipped;
    }

    public CsgPolygon Clone() => new CsgPolygon(new List<CsgVertex>(Vertices), Plane.Clone(), MaterialIndex, Flipped);

    public void Flip()
    {
        Vertices.Reverse();
        Plane.Flip();
        Flipped = !Flipped;
    }
}
