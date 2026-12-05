using System.Numerics;

namespace MeshTopologyToolkit.Off
{
    /// <summary>Turns the content of an OFF file into a mesh: polygons become triangles, two-vertex faces lines, one-vertex faces points.</summary>
    internal static class OffMeshBuilder
    {
        public static FileContainer Build(OffData data, string name)
        {
            var triVertex = new List<int>();
            var triFace = new List<int>();
            var lineVertex = new List<int>();
            var lineFace = new List<int>();
            var pointVertex = new List<int>();
            var pointFace = new List<int>();

            var tris = new List<int>();
            for (int f = 0; f < data.Faces.Count; ++f)
            {
                var face = data.Faces[f];
                switch (face.Length)
                {
                    case 0:
                        break;
                    case 1:
                        pointVertex.Add(face[0]);
                        pointFace.Add(f);
                        break;
                    case 2:
                        lineVertex.Add(face[0]);
                        lineVertex.Add(face[1]);
                        lineFace.Add(f);
                        lineFace.Add(f);
                        break;
                    default:
                        tris.Clear();
                        PolygonTriangulator.TriangulatePlanar(face.Select(i => data.Positions[i]).ToList(), tris);
                        foreach (var corner in tris)
                        {
                            triVertex.Add(face[corner]);
                            triFace.Add(f);
                        }
                        break;
                }
            }

            // A file without faces is a point cloud.
            if (data.Faces.Count == 0)
            {
                for (int v = 0; v < data.Positions.Count; ++v)
                {
                    pointVertex.Add(v);
                    pointFace.Add(-1);
                }
            }

            var vertices = new List<int>();
            var faces = new List<int>();
            var mesh = new SeparatedIndexedMesh { Name = name };
            int triStart = 0;
            vertices.AddRange(triVertex);
            faces.AddRange(triFace);
            int lineStart = vertices.Count;
            vertices.AddRange(lineVertex);
            faces.AddRange(lineFace);
            int pointStart = vertices.Count;
            vertices.AddRange(pointVertex);
            faces.AddRange(pointFace);

            mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3>(data.Positions), vertices);
            if (data.Normals != null)
                mesh.AddAttribute(MeshAttributeKey.Normal, new ListMeshVertexAttribute<Vector3>(data.Normals), vertices);
            if (data.TexCoords != null)
                mesh.AddAttribute(MeshAttributeKey.TexCoord, new ListMeshVertexAttribute<Vector2>(data.TexCoords), vertices);

            // Colours: the colour of a vertex, replaced by the colour of its face when the face has one.
            bool anyFaceColor = data.FaceColors.Any(c => c.HasValue);
            if (data.VertexColors != null || anyFaceColor)
            {
                var colors = new ListMeshVertexAttribute<Vector4>();
                if (data.VertexColors != null)
                    colors.AddRange(data.VertexColors);
                var faceColorIndex = new Dictionary<int, int>();
                int white = -1;
                var colorIndices = new List<int>(vertices.Count);
                for (int i = 0; i < vertices.Count; ++i)
                {
                    int face = faces[i];
                    if (face >= 0 && data.FaceColors[face].HasValue)
                    {
                        if (!faceColorIndex.TryGetValue(face, out int index))
                        {
                            index = colors.Count;
                            colors.Add(data.FaceColors[face]!.Value);
                            faceColorIndex.Add(face, index);
                        }
                        colorIndices.Add(index);
                    }
                    else if (data.VertexColors != null)
                    {
                        colorIndices.Add(vertices[i]);
                    }
                    else
                    {
                        if (white < 0)
                        {
                            white = colors.Count;
                            colors.Add(Vector4.One);
                        }
                        colorIndices.Add(white);
                    }
                }
                mesh.AddAttribute(MeshAttributeKey.Color, colors, colorIndices);
            }

            if (triVertex.Count > 0)
                mesh.DrawCalls.Add(new MeshDrawCall(0, 0, MeshTopology.TriangleList, triStart, triVertex.Count));
            if (lineVertex.Count > 0)
                mesh.DrawCalls.Add(new MeshDrawCall(0, 0, MeshTopology.LineList, lineStart, lineVertex.Count));
            if (pointVertex.Count > 0)
                mesh.DrawCalls.Add(new MeshDrawCall(0, 0, MeshTopology.Points, pointStart, pointVertex.Count));

            var content = new FileContainer();
            content.Add(mesh);
            var scene = new Scene(name);
            scene.AddChild(new Node(name) { Mesh = new MeshReference(mesh) });
            content.Add(scene);
            return content;
        }
    }
}
