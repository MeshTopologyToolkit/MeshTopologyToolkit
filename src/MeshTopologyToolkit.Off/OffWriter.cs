using System.Globalization;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Off
{
    /// <summary>Writes the meshes of a scene as one ASCII OFF mesh, with their node transforms applied.</summary>
    internal static class OffWriter
    {
        public static bool TryWrite(Stream stream, FileContainer content)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Vector4>();
            var faces = new List<int[]>();
            bool hasNormals = false, hasUvs = false, hasColors = false;

            var instances = new List<(IMesh Mesh, Matrix4x4 World)>();
            if (content.Scenes.Count > 0)
            {
                foreach (var node in content.Scenes[0].VisitAllChildren())
                    if (node.Mesh?.Mesh != null)
                        instances.Add((node.Mesh.Mesh, node.GetWorldSpaceTransform().ToMatrix()));
            }
            else
            {
                foreach (var mesh in content.Meshes)
                    instances.Add((mesh, Matrix4x4.Identity));
            }

            foreach (var (source, world) in instances)
            {
                var mesh = source.AsUnified();
                if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var meshPositions))
                    continue;
                int count = meshPositions.Count;
                int offset = positions.Count;

                bool hasN = mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var meshNormals) && meshNormals.Count == count;
                bool hasT = mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var meshUvs) && meshUvs.Count == count;
                bool hasC = mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Color, out var meshColors) && meshColors.Count == count;
                hasNormals |= hasN;
                hasUvs |= hasT;
                hasColors |= hasC;

                Matrix4x4 normalMatrix = Matrix4x4.Identity;
                if (Matrix4x4.Invert(world, out var inverse))
                    normalMatrix = Matrix4x4.Transpose(inverse);

                for (int i = 0; i < count; ++i)
                {
                    positions.Add(Vector3.Transform(meshPositions[i], world));
                    normals.Add(hasN ? Vector3.TransformNormal(meshNormals![i], normalMatrix).NormalizedOrDefault(Vector3.UnitY) : Vector3.UnitY);
                    uvs.Add(hasT ? meshUvs![i] : Vector2.Zero);
                    colors.Add(hasC ? meshColors![i] : Vector4.One);
                }

                var indices = mesh.Indices;
                foreach (var drawCall in mesh.DrawCalls)
                {
                    int end = drawCall.StartIndex + drawCall.NumIndices;
                    switch (drawCall.Type)
                    {
                        case MeshTopology.TriangleList:
                        case MeshTopology.TriangleStrip:
                        case MeshTopology.TriangleFan:
                            foreach (var face in drawCall.GetFaces())
                                faces.Add(new[] { offset + indices[face.A], offset + indices[face.B], offset + indices[face.C] });
                            break;
                        case MeshTopology.LineList:
                            for (int i = drawCall.StartIndex; i + 1 < end; i += 2)
                                faces.Add(new[] { offset + indices[i], offset + indices[i + 1] });
                            break;
                        case MeshTopology.LineStrip:
                            for (int i = drawCall.StartIndex; i + 1 < end; ++i)
                                faces.Add(new[] { offset + indices[i], offset + indices[i + 1] });
                            break;
                        case MeshTopology.LineLoop:
                            for (int i = drawCall.StartIndex; i < end; ++i)
                            {
                                int next = i + 1 < end ? i + 1 : drawCall.StartIndex;
                                if (next != i)
                                    faces.Add(new[] { offset + indices[i], offset + indices[next] });
                            }
                            break;
                        case MeshTopology.Points:
                            for (int i = drawCall.StartIndex; i < end; ++i)
                                faces.Add(new[] { offset + indices[i] });
                            break;
                    }
                }
            }

            if (positions.Count == 0)
                return false;

            var inv = CultureInfo.InvariantCulture;
            string F(float value) => value.ToString("R", inv);

            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { NewLine = "\n" })
            {
                writer.WriteLine((hasUvs ? "ST" : "") + (hasColors ? "C" : "") + (hasNormals ? "N" : "") + "OFF");
                writer.WriteLine(positions.Count.ToString(inv) + " " + faces.Count.ToString(inv) + " 0");
                for (int i = 0; i < positions.Count; ++i)
                {
                    var sb = new StringBuilder();
                    sb.Append(F(positions[i].X)).Append(' ').Append(F(positions[i].Y)).Append(' ').Append(F(positions[i].Z));
                    if (hasNormals)
                        sb.Append(' ').Append(F(normals[i].X)).Append(' ').Append(F(normals[i].Y)).Append(' ').Append(F(normals[i].Z));
                    if (hasColors)
                        sb.Append(' ').Append(F(colors[i].X)).Append(' ').Append(F(colors[i].Y)).Append(' ').Append(F(colors[i].Z)).Append(' ').Append(F(colors[i].W));
                    if (hasUvs)
                        sb.Append(' ').Append(F(uvs[i].X)).Append(' ').Append(F(uvs[i].Y));
                    writer.WriteLine(sb.ToString());
                }
                foreach (var face in faces)
                    writer.WriteLine(face.Length.ToString(inv) + " " + string.Join(" ", face.Select(i => i.ToString(inv))));
            }
            return true;
        }
    }
}
