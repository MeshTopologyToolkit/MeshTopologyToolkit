using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.DocumentView;

/// <summary>Builds what the viewport draws over the object being edited at a sub-object level: its edges, vertices and the selection.</summary>
internal static class SubObjectOverlay
{
    private static readonly Vector4 EdgeColor = new(0.85f, 0.85f, 0.9f, 0.55f);
    private static readonly Vector4 VertexColor = new(0.25f, 0.55f, 1f, 1f);
    private static readonly Vector4 SelectedColor = new(1f, 0.2f, 0.15f, 1f);
    private static readonly Vector4 FaceColor = new(1f, 0.2f, 0.15f, 0.38f);

    public static IReadOnlyList<OverlayLayer> Build(SceneObject o, SubLevel level, SubSelection selection)
    {
        var mesh = o.Mesh;
        var matrix = o.LocalToWorld;
        Vector3 P(int v) => Vector3.Transform(mesh.Positions[v], matrix);
        var topology = mesh.Topology;

        var lines = new OverlayLayer { DepthTest = true, DepthBias = 0.0006f };
        var selectedEdges = new HashSet<EdgeKey>();
        switch (level.KindOf())
        {
            case SubKind.Edges:
                selectedEdges.UnionWith(selection.Edges);
                break;
            case SubKind.Faces:
                foreach (var f in selection.Faces)
                {
                    var vs = mesh.Faces[f].Vertices;
                    for (int i = 0; i < vs.Count; ++i)
                        selectedEdges.Add(new EdgeKey(vs[i], vs[(i + 1) % vs.Count]));
                }
                break;
        }
        foreach (var e in topology.Edges)
            if (!selectedEdges.Contains(e) && mesh.IsEdgeVisible(e))
                lines.Lines.Add(new OverlayLine(P(e.A), P(e.B), EdgeColor));

        // Selected edges are drawn a little closer to the camera than the plain ones so they stay red where lines overlap.
        var selected = new OverlayLayer { DepthTest = true, DepthBias = 0.0012f };
        foreach (var e in selectedEdges)
            selected.Lines.Add(new OverlayLine(P(e.A), P(e.B), SelectedColor));

        var layers = new List<OverlayLayer> { lines, selected };

        if (level.KindOf() == SubKind.Faces && selection.Faces.Count > 0)
        {
            var fill = new OverlayLayer { DepthTest = true, DepthBias = 0.0008f };
            var tri = PolyTriangulation.Of(mesh);
            for (int t = 0; t < tri.TriangleCount; ++t)
                if (selection.Faces.Contains(tri.FaceOfTriangle[t]))
                    fill.Triangles.Add(new OverlayTriangle(P(tri.Indices[t * 3]), P(tri.Indices[t * 3 + 1]), P(tri.Indices[t * 3 + 2]), FaceColor));
            layers.Add(fill);
        }

        if (level == SubLevel.Vertex)
        {
            var points = new OverlayLayer { DepthTest = true, DepthBias = 0.002f };
            for (int v = 0; v < mesh.Positions.Count; ++v)
            {
                if (topology.FacesOfVertex(v).Count == 0 || !mesh.IsVertexVisible(v))
                    continue;
                bool isSelected = selection.Vertices.Contains(v);
                points.Points.Add(new OverlayPoint(P(v), isSelected ? SelectedColor : VertexColor, isSelected ? 7f : 5f));
            }
            layers.Add(points);
        }
        return layers;
    }
}
