using System.Numerics;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    public partial class ColladaFileReader
    {
        /// <summary>A geometry of the file and the material symbols its draw calls use (draw call material index = index in <see cref="Symbols"/>).</summary>
        private sealed class GeometryInfo
        {
            public string Id = "";
            public string Name = "";
            public SeparatedIndexedMesh Mesh = null!;
            public List<string> Symbols = new List<string>();
        }

        private sealed class InputDef
        {
            public string Semantic = "";
            public int Set;
            public int Offset;
            public string? Source;
        }

        /// <summary>The values and the per-corner indices of one attribute of a mesh that is built from several primitives.</summary>
        private sealed class AttributeBuilder
        {
            public MeshAttributeKey Key;
            public string Kind = "";
            public readonly List<Vector3> Vec3 = new List<Vector3>();
            public readonly List<Vector2> Vec2 = new List<Vector2>();
            public readonly List<Vector4> Vec4 = new List<Vector4>();
            public readonly List<int> Indices = new List<int>();
            public readonly Dictionary<string, int> SourceBase = new Dictionary<string, int>();
            public int Count => Kind == "V3" ? Vec3.Count : Kind == "V2" ? Vec2.Count : Vec4.Count;
        }

        private void ParseLibraryGeometries()
        {
            foreach (var geometry in _d.Library("library_geometries", "geometry"))
            {
                var info = ReadGeometry(geometry);
                if (info != null && !_geometries.ContainsKey(info.Id))
                    _geometries.Add(info.Id, info);
            }
        }

        private GeometryInfo? ReadGeometry(XElement geometry)
        {
            var meshElement = geometry.Element(_d.N("mesh"));
            if (meshElement == null)
                return null;
            string id = ColladaDocument.Id(geometry) ?? "";
            string name = ColladaDocument.Name(geometry) ?? "mesh";

            // <vertices> maps the VERTEX semantic of the primitives to its own inputs.
            var vertexInputs = new List<(string Semantic, string? Source)>();
            string? verticesId = null;
            var vertices = meshElement.Element(_d.N("vertices"));
            if (vertices != null)
            {
                verticesId = ColladaDocument.Id(vertices);
                foreach (var input in vertices.Elements(_d.N("input")))
                    vertexInputs.Add((input.Attribute("semantic")?.Value ?? "", input.Attribute("source")?.Value));
            }

            var builders = new Dictionary<MeshAttributeKey, AttributeBuilder>();
            var builderOrder = new List<AttributeBuilder>();
            var info = new GeometryInfo { Id = id, Name = name };
            var mesh = new SeparatedIndexedMesh(name);
            int totalCorners = 0;

            foreach (var primitive in meshElement.Elements())
            {
                var kind = primitive.Name.LocalName;
                MeshTopology topology;
                switch (kind)
                {
                    case "triangles":
                    case "polylist":
                    case "polygons":
                    case "trifans":
                    case "tristrips":
                        topology = MeshTopology.TriangleList;
                        break;
                    case "lines":
                    case "linestrips":
                        topology = MeshTopology.LineList;
                        break;
                    default:
                        continue;
                }

                // Inputs of the primitive, with VERTEX replaced by the inputs of <vertices>.
                var inputs = new List<InputDef>();
                int vertexOffset = -1;
                foreach (var input in primitive.Elements(_d.N("input")))
                {
                    var semantic = input.Attribute("semantic")?.Value ?? "";
                    int offset = ColladaDocument.ParseInt(input.Attribute("offset")?.Value);
                    int set = ColladaDocument.ParseInt(input.Attribute("set")?.Value);
                    var sourceUrl = input.Attribute("source")?.Value;
                    if (semantic == "VERTEX")
                    {
                        vertexOffset = offset;
                        foreach (var vi in vertexInputs)
                            inputs.Add(new InputDef { Semantic = vi.Semantic, Set = 0, Offset = offset, Source = vi.Source });
                        if (vertexInputs.Count == 0 && sourceUrl != null && sourceUrl.TrimStart('#') != verticesId)
                            inputs.Add(new InputDef { Semantic = "POSITION", Set = 0, Offset = offset, Source = sourceUrl });
                    }
                    else
                    {
                        inputs.Add(new InputDef { Semantic = semantic, Set = set, Offset = offset, Source = sourceUrl });
                    }
                }
                if (inputs.Count == 0)
                    continue;
                int stride = inputs.Max(i => i.Offset) + 1;

                // The indices of all the <p> elements; corners are positions of the first index of a corner in this array.
                var pAll = new List<int>();
                var corners = new List<int>();
                if (!ReadPrimitiveCorners(primitive, kind, stride, pAll, corners, inputs, vertexOffset))
                    continue;
                if (corners.Count == 0)
                    continue;

                int start = totalCorners;
                var handled = new HashSet<MeshAttributeKey>();
                foreach (var input in inputs)
                {
                    var key = GetKey(input.Semantic, input.Set);
                    if (key == null || !handled.Add(key.Value))
                        continue;
                    var sourceElement = _d.Find(input.Source);
                    if (sourceElement == null || sourceElement.Name.LocalName != "source")
                        continue;
                    var source = ReadSource(sourceElement);
                    if (source.IsNames || source.Count == 0)
                        continue;

                    if (!builders.TryGetValue(key.Value, out var builder))
                    {
                        builder = new AttributeBuilder { Key = key.Value, Kind = GetKind(input.Semantic) };
                        // Corners of earlier primitives that did not have this attribute point at its first value.
                        for (int i = 0; i < totalCorners; ++i)
                            builder.Indices.Add(0);
                        builders.Add(key.Value, builder);
                        builderOrder.Add(builder);
                    }
                    var sourceId = sourceElement.Attribute("id")?.Value ?? "";
                    if (!builder.SourceBase.TryGetValue(sourceId, out int baseIndex))
                    {
                        baseIndex = builder.Count;
                        builder.SourceBase.Add(sourceId, baseIndex);
                        switch (builder.Kind)
                        {
                            case "V3": builder.Vec3.AddRange(source.GetVector3()); break;
                            case "V2": builder.Vec2.AddRange(source.GetVector2()); break;
                            default: builder.Vec4.AddRange(source.GetColors()); break;
                        }
                    }
                    foreach (var corner in corners)
                    {
                        int index = pAll[corner + input.Offset];
                        if (index < 0 || index >= source.Count)
                            throw new FormatException($"Index {index} is outside of source \"{sourceId}\" of geometry \"{id}\".");
                        builder.Indices.Add(baseIndex + index);
                    }
                }
                totalCorners += corners.Count;
                foreach (var builder in builderOrder)
                    while (builder.Indices.Count < totalCorners)
                        builder.Indices.Add(0);

                var symbol = primitive.Attribute("material")?.Value ?? "";
                int materialIndex = info.Symbols.IndexOf(symbol);
                if (materialIndex < 0)
                {
                    materialIndex = info.Symbols.Count;
                    info.Symbols.Add(symbol);
                }
                mesh.DrawCalls.Add(new MeshDrawCall(materialIndex, topology, start, corners.Count));
            }

            if (mesh.DrawCalls.Count == 0 || !builders.TryGetValue(MeshAttributeKey.Position, out var positions) || positions.Count == 0)
                return null;

            foreach (var builder in builderOrder)
            {
                switch (builder.Kind)
                {
                    case "V3": mesh.AddAttribute(builder.Key, new ListMeshVertexAttribute<Vector3>(builder.Vec3), builder.Indices); break;
                    case "V2": mesh.AddAttribute(builder.Key, new ListMeshVertexAttribute<Vector2>(builder.Vec2), builder.Indices); break;
                    default: mesh.AddAttribute(builder.Key, new ListMeshVertexAttribute<Vector4>(builder.Vec4), builder.Indices); break;
                }
            }
            info.Mesh = mesh;
            return info;
        }

        private ColladaSource ReadSource(XElement element)
        {
            if (!_sourceCache.TryGetValue(element, out var source))
            {
                source = ColladaSource.Read(element, _d);
                _sourceCache.Add(element, source);
            }
            return source;
        }

        private static MeshAttributeKey? GetKey(string semantic, int set)
        {
            switch (semantic)
            {
                case "POSITION": return new MeshAttributeKey(MeshAttributeNames.Position, set);
                case "NORMAL": return new MeshAttributeKey(MeshAttributeNames.Normal, set);
                case "TEXCOORD": return new MeshAttributeKey(MeshAttributeNames.TexCoord, set);
                case "COLOR": return new MeshAttributeKey(MeshAttributeNames.Color, set);
                default: return null;
            }
        }

        private static string GetKind(string semantic)
        {
            switch (semantic)
            {
                case "TEXCOORD": return "V2";
                case "COLOR": return "V4";
                default: return "V3";
            }
        }

        /// <summary>
        /// Reads the index data of a primitive and lists its corners (triangle corners for polygons, strips and fans, which are triangulated).
        /// </summary>
        private bool ReadPrimitiveCorners(XElement primitive, string kind, int stride, List<int> pAll, List<int> corners, List<InputDef> inputs, int vertexOffset)
        {
            // Positions of the corners, to triangulate polygons in their plane.
            var positionInput = inputs.FirstOrDefault(i => i.Semantic == "POSITION");
            Vector3[]? positionData = null;
            if (positionInput != null && _d.Find(positionInput.Source) is XElement positionSource && positionSource.Name.LocalName == "source")
                positionData = ReadSource(positionSource).GetVector3();

            Vector3 PositionOf(int corner)
            {
                if (positionData == null || positionInput == null) return Vector3.Zero;
                int index = pAll[corner + positionInput.Offset];
                return index >= 0 && index < positionData.Length ? positionData[index] : Vector3.Zero;
            }

            // Appends the indices of one <p> element and returns the first corner and the number of corners.
            (int First, int Count) AddIndices(XElement p)
            {
                var values = ColladaDocument.ParseInts(p.Value);
                int first = pAll.Count;
                pAll.AddRange(values);
                return (first, values.Length / stride);
            }

            switch (kind)
            {
                case "triangles":
                    {
                        var p = primitive.Element(_d.N("p"));
                        if (p == null) return false;
                        var (first, count) = AddIndices(p);
                        int declared = ColladaDocument.ParseInt(primitive.Attribute("count")?.Value, count / 3);
                        count = Math.Min(count, declared * 3) / 3 * 3;
                        for (int i = 0; i < count; ++i)
                            corners.Add(first + i * stride);
                        return true;
                    }
                case "lines":
                    {
                        var p = primitive.Element(_d.N("p"));
                        if (p == null) return false;
                        var (first, count) = AddIndices(p);
                        count = count / 2 * 2;
                        for (int i = 0; i < count; ++i)
                            corners.Add(first + i * stride);
                        return true;
                    }
                case "linestrips":
                    foreach (var p in primitive.Elements(_d.N("p")))
                    {
                        var (first, count) = AddIndices(p);
                        for (int i = 0; i + 1 < count; ++i)
                        {
                            corners.Add(first + i * stride);
                            corners.Add(first + (i + 1) * stride);
                        }
                    }
                    return true;
                case "trifans":
                    foreach (var p in primitive.Elements(_d.N("p")))
                    {
                        var (first, count) = AddIndices(p);
                        for (int i = 1; i + 1 < count; ++i)
                        {
                            corners.Add(first);
                            corners.Add(first + i * stride);
                            corners.Add(first + (i + 1) * stride);
                        }
                    }
                    return true;
                case "tristrips":
                    foreach (var p in primitive.Elements(_d.N("p")))
                    {
                        var (first, count) = AddIndices(p);
                        for (int i = 0; i + 2 < count; ++i)
                        {
                            if ((i & 1) == 0)
                            {
                                corners.Add(first + i * stride);
                                corners.Add(first + (i + 1) * stride);
                            }
                            else
                            {
                                corners.Add(first + (i + 1) * stride);
                                corners.Add(first + i * stride);
                            }
                            corners.Add(first + (i + 2) * stride);
                        }
                    }
                    return true;
                case "polylist":
                    {
                        var p = primitive.Element(_d.N("p"));
                        if (p == null) return false;
                        var (first, count) = AddIndices(p);
                        var vcount = ColladaDocument.ParseInts(primitive.Element(_d.N("vcount"))?.Value);
                        int cursor = 0;
                        foreach (var size in vcount)
                        {
                            if (size < 0 || cursor + size > count)
                                throw new FormatException("The polylist has more vertices than index data.");
                            AddPolygon(first + cursor * stride, size);
                            cursor += size;
                        }
                        return true;
                    }
                case "polygons":
                    foreach (var element in primitive.Elements())
                    {
                        if (element.Name == _d.N("p"))
                        {
                            var (first, count) = AddIndices(element);
                            AddPolygon(first, count);
                        }
                        else if (element.Name == _d.N("ph") && element.Element(_d.N("p")) is XElement outer)
                        {
                            // A polygon with holes: the holes are dropped.
                            var (first, count) = AddIndices(outer);
                            AddPolygon(first, count);
                        }
                    }
                    return true;
            }
            return false;

            void AddPolygon(int first, int size)
            {
                if (size < 3)
                    return;
                if (size == 3)
                {
                    for (int i = 0; i < 3; ++i)
                        corners.Add(first + i * stride);
                    return;
                }
                var polygon = new List<Vector3>(size);
                for (int i = 0; i < size; ++i)
                    polygon.Add(PositionOf(first + i * stride));
                var triangles = new List<int>();
                PolygonTriangulator.TriangulatePlanar(polygon, triangles);
                foreach (var t in triangles)
                    corners.Add(first + t * stride);
            }
        }
    }
}
