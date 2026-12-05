namespace MeshTopologyToolkit.Csg;

internal sealed class CsgPlane
{
    private const int Coplanar = 0;
    private const int Front = 1;
    private const int Back = 2;
    private const int Spanning = 3;

    public Vector3d Normal;
    public double W;

    public CsgPlane(Vector3d normal, double w)
    {
        Normal = normal;
        W = w;
    }

    public static CsgPlane? FromPoints(Vector3d a, Vector3d b, Vector3d c, double minCrossLength = 1e-12)
    {
        var cross = Vector3d.Cross(b - a, c - a);
        var len = Math.Sqrt(cross.LengthSquared());
        if (!(len > minCrossLength))
            return null;
        var n = cross * (1.0 / len);
        return new CsgPlane(n, Vector3d.Dot(n, a));
    }

    public CsgPlane Clone() => new CsgPlane(Normal, W);

    public void Flip()
    {
        Normal = -Normal;
        W = -W;
    }

    /// <summary>
    /// Splits the polygon by this plane and puts the polygon or its fragments to the matching list.
    /// </summary>
    public void SplitPolygon(CsgPolygon polygon, double epsilon, CsgAttributePool pool,
        List<CsgPolygon> coplanarFront, List<CsgPolygon> coplanarBack, List<CsgPolygon> front, List<CsgPolygon> back)
    {
        var verts = polygon.Vertices;
        int polygonType = 0;
        var types = new int[verts.Count];
        for (int i = 0; i < verts.Count; ++i)
        {
            var t = Vector3d.Dot(Normal, verts[i].Position) - W;
            var type = t < -epsilon ? Back : t > epsilon ? Front : Coplanar;
            polygonType |= type;
            types[i] = type;
        }

        switch (polygonType)
        {
            case Coplanar:
                (Vector3d.Dot(Normal, polygon.Plane.Normal) > 0 ? coplanarFront : coplanarBack).Add(polygon);
                break;
            case Front:
                front.Add(polygon);
                break;
            case Back:
                back.Add(polygon);
                break;
            default:
                {
                    var f = new List<CsgVertex>();
                    var b = new List<CsgVertex>();
                    for (int i = 0; i < verts.Count; ++i)
                    {
                        int j = (i + 1) % verts.Count;
                        int ti = types[i], tj = types[j];
                        var vi = verts[i];
                        var vj = verts[j];
                        if (ti != Back) f.Add(vi);
                        if (ti != Front) b.Add(vi);
                        if ((ti | tj) == Spanning)
                        {
                            var t = (W - Vector3d.Dot(Normal, vi.Position)) / Vector3d.Dot(Normal, vj.Position - vi.Position);
                            var pos = vi.Position + (vj.Position - vi.Position) * t;
                            var v = new CsgVertex(pos, pool.Lerp(vi.Index, vj.Index, (float)t));
                            f.Add(v);
                            b.Add(v);
                        }
                    }
                    if (f.Count >= 3) front.Add(new CsgPolygon(f, polygon.Plane.Clone(), polygon.MaterialIndex, polygon.Flipped));
                    if (b.Count >= 3) back.Add(new CsgPolygon(b, polygon.Plane.Clone(), polygon.MaterialIndex, polygon.Flipped));
                    break;
                }
        }
    }
}
