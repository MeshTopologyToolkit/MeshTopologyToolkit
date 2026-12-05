using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    /// <summary>
    /// Writes a <see cref="FileContainer"/> as a COLLADA 1.4.1 document: geometries (triangles and lines, with positions, normals, texture coordinates and
    /// colours), materials as common profile effects with their textures, node hierarchies, skins, morph targets and animations.
    /// The content is written as it is, in the space the format was told to use.
    /// </summary>
    internal sealed class ColladaWriter
    {
        private static readonly XNamespace Ns = "http://www.collada.org/2005/11/COLLADASchema";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private readonly FileContainer _content;
        private readonly ColladaUpAxis _upAxis;
        private readonly IFileSystemEntry _entry;

        private readonly HashSet<string> _ids = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<IMesh, GeometryRecord?> _geometries = new Dictionary<IMesh, GeometryRecord?>(ReferenceComparer<IMesh>.Instance);
        private readonly Dictionary<Material, string> _materialIds = new Dictionary<Material, string>(ReferenceComparer<Material>.Instance);
        private readonly Dictionary<Texture, string?> _imageIds = new Dictionary<Texture, string?>(ReferenceComparer<Texture>.Instance);
        private readonly HashSet<string> _imageFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Node, string> _nodeIds = new Dictionary<Node, string>(ReferenceComparer<Node>.Instance);
        private readonly HashSet<Node> _joints = new HashSet<Node>(ReferenceComparer<Node>.Instance);
        private readonly Dictionary<Node, string> _morphControllers = new Dictionary<Node, string>(ReferenceComparer<Node>.Instance);

        private readonly List<XElement> _images = new List<XElement>();
        private readonly List<XElement> _effects = new List<XElement>();
        private readonly List<XElement> _materials = new List<XElement>();
        private readonly List<XElement> _geometryElements = new List<XElement>();
        private readonly List<XElement> _controllers = new List<XElement>();

        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();
            public bool Equals(T? x, T? y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        /// <summary>A geometry that was written: its id, the mesh it came from (a unified copy for skinned and morphed meshes) and the material indices its draw calls use.</summary>
        private sealed class GeometryRecord
        {
            public string Id = "";
            public IMesh Mesh = null!;
            public int[] MaterialIndices = Array.Empty<int>();
        }

        public ColladaWriter(FileContainer content, ColladaUpAxis upAxis, IFileSystemEntry entry)
        {
            _content = content;
            _upAxis = upAxis;
            _entry = entry;
        }

        public XDocument Build()
        {
            var scenes = _content.Scenes.ToList();
            if (scenes.Count == 0 && _content.Meshes.Count > 0)
            {
                // Meshes without a scene are put on nodes of their own.
                var scene = new Scene("Scene");
                foreach (var mesh in _content.Meshes)
                    scene.AddChild(new Node(mesh.Name) { Mesh = new MeshReference(mesh, _content.Materials) });
                scenes.Add(scene);
            }

            foreach (var scene in scenes)
                RegisterNodes(scene, true);
            foreach (var scene in scenes)
                foreach (var node in scene.VisitAllChildren())
                    if (node.Mesh?.Skin != null)
                        foreach (var joint in node.Mesh.Skin.Joints)
                            _joints.Add(joint);

            var visualScenes = new List<XElement>();
            foreach (var scene in scenes)
            {
                visualScenes.Add(new XElement(Ns + "visual_scene",
                    new XAttribute("id", _nodeIds[scene]),
                    new XAttribute("name", scene.Name ?? "Scene"),
                    scene.Children.Select(WriteNode)));
            }

            var animations = new List<XElement>();
            var clips = new List<XElement>();
            foreach (var animation in _content.Animations)
                WriteAnimation(animation, scenes, animations, clips);

            string up = _upAxis == ColladaUpAxis.X ? "X_UP" : _upAxis == ColladaUpAxis.Z ? "Z_UP" : "Y_UP";
            var now = DateTime.UtcNow.ToString("s", Inv) + "Z";
            var root = new XElement(Ns + "COLLADA", new XAttribute("version", "1.4.1"),
                new XElement(Ns + "asset",
                    new XElement(Ns + "contributor", new XElement(Ns + "authoring_tool", "MeshTopologyToolkit.Collada")),
                    new XElement(Ns + "created", now),
                    new XElement(Ns + "modified", now),
                    new XElement(Ns + "unit", new XAttribute("name", "meter"), new XAttribute("meter", "1")),
                    new XElement(Ns + "up_axis", up)));
            AddLibrary(root, "library_animations", animations);
            AddLibrary(root, "library_animation_clips", clips);
            AddLibrary(root, "library_controllers", _controllers);
            AddLibrary(root, "library_effects", _effects);
            AddLibrary(root, "library_geometries", _geometryElements);
            AddLibrary(root, "library_images", _images);
            AddLibrary(root, "library_materials", _materials);
            AddLibrary(root, "library_visual_scenes", visualScenes);
            if (visualScenes.Count > 0)
                root.Add(new XElement(Ns + "scene", new XElement(Ns + "instance_visual_scene", new XAttribute("url", "#" + _nodeIds[scenes[0]]))));
            return new XDocument(new XDeclaration("1.0", "utf-8", "no"), root);
        }

        private static void AddLibrary(XElement root, string name, List<XElement> items)
        {
            if (items.Count > 0)
                root.Add(new XElement(Ns + name, items));
        }

        #region Ids and formatting

        private string NewId(string? name, string fallback)
        {
            var baseId = ColladaFileFormat.ToColladaId(string.IsNullOrWhiteSpace(name) ? fallback : name);
            var id = baseId;
            for (int n = 2; !_ids.Add(id); ++n)
                id = baseId + "_" + n.ToString(Inv);
            return id;
        }

        private void RegisterNodes(Node node, bool isScene)
        {
            _nodeIds[node] = NewId(node.Name, isScene ? "Scene" : "Node");
            foreach (var child in node.Children)
                RegisterNodes(child, false);
        }

        private static string F(float value) => value.ToString("R", Inv);

        private static string Floats(IEnumerable<float> values)
        {
            var sb = new StringBuilder();
            bool first = true;
            foreach (var v in values)
            {
                if (!first) sb.Append(' ');
                sb.Append(F(v));
                first = false;
            }
            return sb.ToString();
        }

        private static string Ints(IEnumerable<int> values)
        {
            var sb = new StringBuilder();
            bool first = true;
            foreach (var v in values)
            {
                if (!first) sb.Append(' ');
                sb.Append(v.ToString(Inv));
                first = false;
            }
            return sb.ToString();
        }

        /// <summary>The 16 values of a matrix for row vectors as COLLADA wants them: row by row, for column vectors.</summary>
        private static IEnumerable<float> MatrixValues(Matrix4x4 m)
        {
            m = Matrix4x4.Transpose(m);
            yield return m.M11; yield return m.M12; yield return m.M13; yield return m.M14;
            yield return m.M21; yield return m.M22; yield return m.M23; yield return m.M24;
            yield return m.M31; yield return m.M32; yield return m.M33; yield return m.M34;
            yield return m.M41; yield return m.M42; yield return m.M43; yield return m.M44;
        }

        private XElement FloatSource(string id, IReadOnlyList<float> values, int stride, params (string Name, string Type)[] parameters)
        {
            int count = values.Count / stride;
            var accessor = new XElement(Ns + "accessor", new XAttribute("source", "#" + id + "-array"), new XAttribute("count", count), new XAttribute("stride", stride));
            foreach (var p in parameters)
                accessor.Add(new XElement(Ns + "param", new XAttribute("name", p.Name), new XAttribute("type", p.Type)));
            return new XElement(Ns + "source", new XAttribute("id", id),
                new XElement(Ns + "float_array", new XAttribute("id", id + "-array"), new XAttribute("count", values.Count), Floats(values)),
                new XElement(Ns + "technique_common", accessor));
        }

        private XElement NameSource(string id, IReadOnlyList<string> names, string paramName, string elementName = "Name_array")
        {
            return new XElement(Ns + "source", new XAttribute("id", id),
                new XElement(Ns + elementName, new XAttribute("id", id + "-array"), new XAttribute("count", names.Count), string.Join(" ", names)),
                new XElement(Ns + "technique_common",
                    new XElement(Ns + "accessor", new XAttribute("source", "#" + id + "-array"), new XAttribute("count", names.Count), new XAttribute("stride", 1),
                        new XElement(Ns + "param", new XAttribute("name", paramName), new XAttribute("type", elementName == "IDREF_array" ? "IDREF" : "name")))));
        }

        #endregion

        #region Materials

        private string? GetMaterialId(Material? material)
        {
            if (material == null)
                return null;
            if (_materialIds.TryGetValue(material, out var existing))
                return existing;

            var id = NewId(material.Name, "Material");
            _materialIds.Add(material, id);
            var effectId = NewId(id + "-effect", "effect");
            _effects.Add(WriteEffect(effectId, material));
            _materials.Add(new XElement(Ns + "material", new XAttribute("id", id), new XAttribute("name", material.Name ?? id),
                new XElement(Ns + "instance_effect", new XAttribute("url", "#" + effectId))));
            return id;
        }

        private XElement WriteEffect(string effectId, Material material)
        {
            var parameters = new List<XElement>();

            XElement? TextureElement(string slot)
            {
                if (!material.TextureParams.TryGetValue(slot, out var texture))
                    return null;
                var imageId = GetImageId(texture);
                if (imageId == null)
                    return null;
                var surface = NewId(imageId + "-surface", "surface");
                var sampler = NewId(imageId + "-sampler", "sampler");
                var samplerElement = new XElement(Ns + "sampler2D",
                    new XElement(Ns + "source", surface),
                    new XElement(Ns + "wrap_s", WrapName(texture.WrapU)),
                    new XElement(Ns + "wrap_t", WrapName(texture.WrapV)));
                if (texture.Filter == TextureFilter.Nearest)
                {
                    samplerElement.Add(new XElement(Ns + "minfilter", "NEAREST"));
                    samplerElement.Add(new XElement(Ns + "magfilter", "NEAREST"));
                }
                parameters.Add(new XElement(Ns + "newparam", new XAttribute("sid", surface),
                    new XElement(Ns + "surface", new XAttribute("type", "2D"), new XElement(Ns + "init_from", imageId))));
                parameters.Add(new XElement(Ns + "newparam", new XAttribute("sid", sampler), samplerElement));
                int set = material.TexCoordParams.TryGetValue(slot, out var s) ? s : 0;
                return new XElement(Ns + "texture", new XAttribute("texture", sampler), new XAttribute("texcoord", "UV" + set.ToString(Inv)));
            }

            XElement Color(Vector4 c) => new XElement(Ns + "color", Floats(new[] { c.X, c.Y, c.Z, c.W }));

            var baseColor = material.Vector4Params.TryGetValue(MaterialParam.BaseColor, out var bc) ? bc : Vector4.One;
            bool blend = material.AlphaMode == AlphaMode.Blend;
            var diffuseTexture = TextureElement(MaterialParam.BaseColor);
            var emissiveTexture = TextureElement(MaterialParam.Emissive);
            var normalTexture = TextureElement(MaterialParam.Normal);

            float roughness = material.ScalarParams.TryGetValue(MaterialParam.RoughnessFactor, out var r) ? r : 1f;
            bool glossy = roughness < 0.999f || material.Vector4Params.ContainsKey(MaterialParam.SpecularColor);
            var shader = new XElement(Ns + (glossy ? "phong" : "lambert"));

            if (material.Vector4Params.TryGetValue(MaterialParam.Emissive, out var emissive) || emissiveTexture != null)
                shader.Add(new XElement(Ns + "emission", (object?)emissiveTexture ?? Color(new Vector4(emissive.X, emissive.Y, emissive.Z, 1f))));
            shader.Add(new XElement(Ns + "diffuse", (object?)diffuseTexture ?? Color(new Vector4(baseColor.X, baseColor.Y, baseColor.Z, 1f))));
            if (glossy)
            {
                var specular = material.Vector4Params.TryGetValue(MaterialParam.SpecularColor, out var sc) ? sc : Vector4.One;
                shader.Add(new XElement(Ns + "specular", Color(specular)));
                float shininess = Math.Max(0f, 2f / Math.Max(roughness * roughness, 1e-4f) - 2f);
                shader.Add(new XElement(Ns + "shininess", new XElement(Ns + "float", F(shininess))));
            }
            if (blend)
            {
                shader.Add(new XElement(Ns + "transparent", new XAttribute("opaque", "A_ONE"), Color(Vector4.One)));
                shader.Add(new XElement(Ns + "transparency", new XElement(Ns + "float", F(baseColor.W))));
            }

            var technique = new XElement(Ns + "technique", new XAttribute("sid", "common"), shader);
            var extra = new XElement(Ns + "technique", new XAttribute("profile", "MAX3D"));
            if (material.DoubleSided)
                extra.Add(new XElement(Ns + "double_sided", 1));
            if (normalTexture != null)
                extra.Add(new XElement(Ns + "bump", normalTexture));
            if (extra.HasElements)
                technique.Add(new XElement(Ns + "extra", extra));

            var profile = new XElement(Ns + "profile_COMMON", parameters, technique);
            return new XElement(Ns + "effect", new XAttribute("id", effectId), new XAttribute("name", effectId), profile);
        }

        private static string WrapName(TextureWrap wrap)
        {
            switch (wrap)
            {
                case TextureWrap.Clamp: return "CLAMP";
                case TextureWrap.Mirror: return "MIRROR";
                default: return "WRAP";
            }
        }

        /// <summary>Writes the image of a texture next to the document (or inside it as a data URI when there is no folder to write to) and returns its id.</summary>
        private string? GetImageId(Texture texture)
        {
            if (_imageIds.TryGetValue(texture, out var existing))
                return existing;
            string? id = null;
            _imageIds.Add(texture, null);

            var source = texture.FileSystemEntry;
            if (source != null)
            {
                byte[]? bytes = null;
                try
                {
                    bytes = source.ReadAllBytes();
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException)
                {
                }
                if (bytes != null && bytes.Length > 0)
                {
                    var leaf = (source.Name ?? "texture").Replace('\\', '/');
                    leaf = leaf.Substring(leaf.LastIndexOf('/') + 1);
                    if (leaf.Length == 0)
                        leaf = "texture";
                    var extension = Path.GetExtension(leaf);
                    var stem = Path.GetFileNameWithoutExtension(leaf);
                    var fileName = leaf;
                    for (int n = 2; !_imageFiles.Add(fileName); ++n)
                        fileName = stem + "_" + n.ToString(Inv) + extension;

                    string uri;
                    try
                    {
                        var neighbour = _entry.GetNeigbourEntry(fileName);
                        using (var stream = neighbour.OpenWrite())
                            stream.Write(bytes, 0, bytes.Length);
                        uri = Uri.EscapeDataString(fileName);
                    }
                    catch (Exception e) when (e is IOException || e is NotSupportedException || e is NotImplementedException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
                    {
                        var mime = extension.TrimStart('.').ToLowerInvariant();
                        uri = "data:image/" + (mime == "jpg" ? "jpeg" : mime) + ";base64," + Convert.ToBase64String(bytes);
                    }
                    id = NewId(Path.GetFileNameWithoutExtension(fileName) + "-image", "image");
                    _images.Add(new XElement(Ns + "image", new XAttribute("id", id), new XAttribute("name", fileName), new XElement(Ns + "init_from", uri)));
                }
            }
            _imageIds[texture] = id;
            return id;
        }

        #endregion

        #region Geometry

        private sealed class IndexGroup
        {
            public IReadOnlyList<int> Indices = Array.Empty<int>();
            public List<(string Semantic, int? Set, string Source)> Inputs = new List<(string, int?, string)>();
            public int Offset;
        }

        /// <summary>Writes the geometry of a mesh once. Skinned and morphed meshes are written with a vertex per element (a unified mesh).</summary>
        private GeometryRecord? GetGeometry(IMesh mesh, bool vertexPerElement)
        {
            if (_geometries.TryGetValue(mesh, out var cached))
                return cached;
            var source = vertexPerElement ? mesh.AsUnified() : mesh;
            var record = WriteGeometry(source, mesh.Name, null, positionsOnly: false);
            _geometries.Add(mesh, record);
            return record;
        }

        private GeometryRecord? WriteGeometry(IMesh mesh, string? name, IReadOnlyList<Vector3>? positionsOverride, bool positionsOnly)
        {
            if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions) || positions.Count == 0
                || !mesh.TryGetAttributeIndices(MeshAttributeKey.Position, out var positionIndices))
                return null;

            var drawCalls = mesh.DrawCalls.Where(d => d.LodLevel == 0 && d.NumIndices > 0
                && (d.Type == MeshTopology.TriangleList || d.Type == MeshTopology.TriangleStrip || d.Type == MeshTopology.TriangleFan
                    || d.Type == MeshTopology.LineList || d.Type == MeshTopology.LineStrip || d.Type == MeshTopology.LineLoop)).ToList();
            if (drawCalls.Count == 0)
                return null;

            var id = NewId(name, "Mesh");
            var meshElement = new XElement(Ns + "mesh");
            var groups = new List<IndexGroup>();

            IndexGroup GroupFor(IReadOnlyList<int> indices)
            {
                foreach (var g in groups)
                    if (ReferenceEquals(g.Indices, indices) || g.Indices.SequenceEqual(indices))
                        return g;
                var group = new IndexGroup { Indices = indices, Offset = groups.Count };
                groups.Add(group);
                return group;
            }

            // Positions.
            var positionValues = new List<float>(positions.Count * 3);
            for (int i = 0; i < positions.Count; ++i)
            {
                var p = positionsOverride != null ? positionsOverride[i] : positions[i];
                positionValues.Add(p.X); positionValues.Add(p.Y); positionValues.Add(p.Z);
            }
            var positionSource = NewId(id + "-positions", "positions");
            meshElement.Add(FloatSource(positionSource, positionValues, 3, ("X", "float"), ("Y", "float"), ("Z", "float")));
            var verticesId = NewId(id + "-vertices", "vertices");
            meshElement.Add(new XElement(Ns + "vertices", new XAttribute("id", verticesId),
                new XElement(Ns + "input", new XAttribute("semantic", "POSITION"), new XAttribute("source", "#" + positionSource))));
            GroupFor(positionIndices).Inputs.Add(("VERTEX", null, verticesId));

            if (!positionsOnly)
            {
                foreach (var key in mesh.GetAttributeKeys())
                {
                    if (key == MeshAttributeKey.Position || !mesh.TryGetAttributeIndices(key, out var indices))
                        continue;
                    string? semantic = null;
                    XElement? sourceElement = null;
                    var sourceId = NewId(id + "-" + key.Name.ToLowerInvariant() + (key.Channel > 0 ? key.Channel.ToString(Inv) : ""), key.Name);
                    int? set = null;
                    switch (key.Name)
                    {
                        case MeshAttributeNames.Normal:
                            if (mesh.TryGetAttribute<Vector3>(key, out var normals))
                            {
                                semantic = "NORMAL";
                                sourceElement = FloatSource(sourceId, normals.SelectMany(v => new[] { v.X, v.Y, v.Z }).ToList(), 3, ("X", "float"), ("Y", "float"), ("Z", "float"));
                            }
                            break;
                        case MeshAttributeNames.TexCoord:
                            if (mesh.TryGetAttribute<Vector2>(key, out var uvs))
                            {
                                semantic = "TEXCOORD";
                                set = key.Channel;
                                sourceElement = FloatSource(sourceId, uvs.SelectMany(v => new[] { v.X, v.Y }).ToList(), 2, ("S", "float"), ("T", "float"));
                            }
                            break;
                        case MeshAttributeNames.Color:
                            if (mesh.TryGetAttribute<Vector4>(key, out var colors))
                            {
                                semantic = "COLOR";
                                set = key.Channel;
                                sourceElement = FloatSource(sourceId, colors.SelectMany(v => new[] { v.X, v.Y, v.Z, v.W }).ToList(), 4, ("R", "float"), ("G", "float"), ("B", "float"), ("A", "float"));
                            }
                            break;
                    }
                    if (semantic == null || sourceElement == null)
                    {
                        _ids.Remove(sourceId);
                        continue;
                    }
                    meshElement.Add(sourceElement);
                    GroupFor(indices).Inputs.Add((semantic, set, "#" + sourceId));
                }
            }
            // The VERTEX input refers to <vertices>.
            foreach (var group in groups)
                for (int i = 0; i < group.Inputs.Count; ++i)
                    if (group.Inputs[i].Semantic == "VERTEX")
                        group.Inputs[i] = ("VERTEX", null, "#" + verticesId);

            var materialIndices = new SortedSet<int>();
            foreach (var drawCall in drawCalls)
            {
                bool triangles = drawCall.Type == MeshTopology.TriangleList || drawCall.Type == MeshTopology.TriangleStrip || drawCall.Type == MeshTopology.TriangleFan;
                var corners = new List<int>();
                if (triangles)
                {
                    foreach (var face in drawCall.GetFaces())
                    {
                        corners.Add(face.A); corners.Add(face.B); corners.Add(face.C);
                    }
                }
                else
                {
                    int start = drawCall.StartIndex, end = drawCall.StartIndex + drawCall.NumIndices;
                    if (drawCall.Type == MeshTopology.LineList)
                    {
                        for (int i = start; i + 1 < end; i += 2) { corners.Add(i); corners.Add(i + 1); }
                    }
                    else
                    {
                        for (int i = start; i + 1 < end; ++i) { corners.Add(i); corners.Add(i + 1); }
                        if (drawCall.Type == MeshTopology.LineLoop && end - start > 2) { corners.Add(end - 1); corners.Add(start); }
                    }
                }
                if (corners.Count == 0)
                    continue;

                materialIndices.Add(drawCall.MaterialIndex);
                var primitive = new XElement(Ns + (triangles ? "triangles" : "lines"),
                    new XAttribute("count", corners.Count / (triangles ? 3 : 2)),
                    new XAttribute("material", MaterialSymbol(drawCall.MaterialIndex)));
                foreach (var group in groups)
                    foreach (var input in group.Inputs)
                    {
                        var element = new XElement(Ns + "input", new XAttribute("semantic", input.Semantic), new XAttribute("source", input.Source), new XAttribute("offset", group.Offset));
                        if (input.Set.HasValue)
                            element.Add(new XAttribute("set", input.Set.Value));
                        primitive.Add(element);
                    }

                var sb = new StringBuilder();
                foreach (var corner in corners)
                {
                    foreach (var group in groups)
                    {
                        if (sb.Length > 0) sb.Append(' ');
                        sb.Append(group.Indices[corner].ToString(Inv));
                    }
                }
                primitive.Add(new XElement(Ns + "p", sb.ToString()));
                meshElement.Add(primitive);
            }

            _geometryElements.Add(new XElement(Ns + "geometry", new XAttribute("id", id), new XAttribute("name", name ?? id), meshElement));
            return new GeometryRecord { Id = id, Mesh = mesh, MaterialIndices = materialIndices.ToArray() };
        }

        private static string MaterialSymbol(int index) => "material" + index.ToString(Inv);

        #endregion

        #region Nodes and controllers

        private XElement WriteNode(Node node)
        {
            var id = _nodeIds[node];
            var element = new XElement(Ns + "node", new XAttribute("id", id), new XAttribute("name", node.Name ?? id));
            if (_joints.Contains(node))
            {
                element.Add(new XAttribute("sid", id));
                element.Add(new XAttribute("type", "JOINT"));
            }
            else
            {
                element.Add(new XAttribute("type", "NODE"));
            }
            element.Add(new XElement(Ns + "matrix", new XAttribute("sid", "transform"), Floats(MatrixValues(node.Transform.ToMatrix()))));

            var instance = WriteMeshInstance(node);
            if (instance != null)
                element.Add(instance);
            foreach (var child in node.Children)
                element.Add(WriteNode(child));
            return element;
        }

        private XElement? WriteMeshInstance(Node node)
        {
            var reference = node.Mesh;
            if (reference?.Mesh == null)
                return null;
            var mesh = reference.Mesh;

            bool skinned = reference.Skin != null && reference.Skin.Joints.Count > 0
                && mesh.HasAttribute(MeshAttributeKey.Joints) && mesh.HasAttribute(MeshAttributeKey.Weights);
            bool morphed = mesh.MorphTargets.Count > 0 && mesh.MorphTargets.Any(t => t.PositionDeltas != null);

            var geometry = GetGeometry(mesh, skinned && !SkinAlignedWithPositions(mesh));
            if (geometry == null)
                return null;

            string url = "#" + geometry.Id;
            if (skinned || morphed)
            {
                var unified = geometry.Mesh;
                if (morphed)
                {
                    var morphId = WriteMorph(node, mesh, unified, geometry);
                    if (morphId != null)
                        url = "#" + morphId;
                }
                if (skinned)
                    url = "#" + WriteSkin(reference.Skin!, unified, url.Substring(1), geometry.Id);

                var instance = new XElement(Ns + "instance_controller", new XAttribute("url", url));
                if (skinned)
                {
                    foreach (var root in reference.Skin!.Joints.Select(TopNode).Distinct().ToList())
                        if (_nodeIds.TryGetValue(root, out var rootId))
                            instance.Add(new XElement(Ns + "skeleton", "#" + rootId));
                }
                AddMaterialBindings(instance, reference, geometry);
                return instance;
            }

            var geometryInstance = new XElement(Ns + "instance_geometry", new XAttribute("url", url));
            AddMaterialBindings(geometryInstance, reference, geometry);
            return geometryInstance;
        }

        /// <summary>True when the joints and weights have one element per position and are indexed like the positions (always so for a unified mesh).</summary>
        private static bool SkinAlignedWithPositions(IMesh mesh)
        {
            if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions)
                || !mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints)
                || !mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights)
                || joints.Count != positions.Count || weights.Count != positions.Count)
                return false;
            return mesh.TryGetAttributeIndices(MeshAttributeKey.Position, out var positionIndices)
                && mesh.TryGetAttributeIndices(MeshAttributeKey.Joints, out var jointIndices)
                && mesh.TryGetAttributeIndices(MeshAttributeKey.Weights, out var weightIndices)
                && (ReferenceEquals(positionIndices, jointIndices) || positionIndices.SequenceEqual(jointIndices))
                && (ReferenceEquals(positionIndices, weightIndices) || positionIndices.SequenceEqual(weightIndices));
        }

        /// <summary>The top of the hierarchy a node is in, below the scene.</summary>
        private static Node TopNode(Node node)
        {
            var current = node;
            while (current.Parent != null && !(current.Parent is Scene))
                current = current.Parent;
            return current;
        }

        private void AddMaterialBindings(XElement instance, MeshReference reference, GeometryRecord geometry)
        {
            var technique = new XElement(Ns + "technique_common");
            foreach (var index in geometry.MaterialIndices)
            {
                if (index < 0 || index >= reference.Materials.Count)
                    continue;
                var material = reference.Materials[index];
                var materialId = GetMaterialId(material);
                if (materialId == null)
                    continue;
                var bound = new XElement(Ns + "instance_material", new XAttribute("symbol", MaterialSymbol(index)), new XAttribute("target", "#" + materialId));
                var sets = new SortedSet<int>();
                foreach (var slot in material.TextureParams.Keys)
                    sets.Add(material.TexCoordParams.TryGetValue(slot, out var s) ? s : 0);
                foreach (var set in sets)
                    bound.Add(new XElement(Ns + "bind_vertex_input", new XAttribute("semantic", "UV" + set.ToString(Inv)), new XAttribute("input_semantic", "TEXCOORD"), new XAttribute("input_set", set)));
                technique.Add(bound);
            }
            if (technique.HasElements)
                instance.Add(new XElement(Ns + "bind_material", technique));
        }

        private string WriteSkin(Skin skin, IMesh mesh, string sourceId, string geometryId)
        {
            var id = NewId(geometryId + "-skin", "skin");
            mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints);
            mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights);

            var jointNames = skin.Joints.Select(j => _nodeIds.TryGetValue(j, out var jid) ? jid : j.Name ?? "joint").ToList();
            var bindValues = new List<float>();
            for (int i = 0; i < skin.Joints.Count; ++i)
                bindValues.AddRange(MatrixValues(i < skin.InverseBindMatrices.Count ? skin.InverseBindMatrices[i] : Matrix4x4.Identity));

            var weightValues = new List<float>();
            var vcount = new List<int>();
            var v = new List<int>();
            int vertexCount = joints.Count;
            for (int vertex = 0; vertex < vertexCount; ++vertex)
            {
                int n = 0;
                var j = joints[vertex];
                var w = weights[vertex];
                for (int k = 0; k < 4; ++k)
                {
                    float weight = k == 0 ? w.X : k == 1 ? w.Y : k == 2 ? w.Z : w.W;
                    float joint = k == 0 ? j.X : k == 1 ? j.Y : k == 2 ? j.Z : j.W;
                    if (weight <= 0f)
                        continue;
                    v.Add((int)joint);
                    v.Add(weightValues.Count);
                    weightValues.Add(weight);
                    ++n;
                }
                vcount.Add(n);
            }
            if (weightValues.Count == 0)
                weightValues.Add(1f);

            var jointsSource = id + "-joints";
            var bindSource = id + "-bind-poses";
            var weightsSource = id + "-weights";
            var skinElement = new XElement(Ns + "skin", new XAttribute("source", "#" + sourceId),
                new XElement(Ns + "bind_shape_matrix", Floats(MatrixValues(Matrix4x4.Identity))),
                NameSource(jointsSource, jointNames, "JOINT"),
                FloatSource(bindSource, bindValues, 16, ("TRANSFORM", "float4x4")),
                FloatSource(weightsSource, weightValues, 1, ("WEIGHT", "float")),
                new XElement(Ns + "joints",
                    new XElement(Ns + "input", new XAttribute("semantic", "JOINT"), new XAttribute("source", "#" + jointsSource)),
                    new XElement(Ns + "input", new XAttribute("semantic", "INV_BIND_MATRIX"), new XAttribute("source", "#" + bindSource))),
                new XElement(Ns + "vertex_weights", new XAttribute("count", vertexCount),
                    new XElement(Ns + "input", new XAttribute("semantic", "JOINT"), new XAttribute("source", "#" + jointsSource), new XAttribute("offset", 0)),
                    new XElement(Ns + "input", new XAttribute("semantic", "WEIGHT"), new XAttribute("source", "#" + weightsSource), new XAttribute("offset", 1)),
                    new XElement(Ns + "vcount", Ints(vcount)),
                    new XElement(Ns + "v", Ints(v))));
            _controllers.Add(new XElement(Ns + "controller", new XAttribute("id", id), new XAttribute("name", skin.Name ?? id), skinElement));
            return id;
        }

        /// <summary>Morph targets are geometries with the positions of the target; the controller gives their default weights.</summary>
        private string? WriteMorph(Node node, IMesh original, IMesh unified, GeometryRecord geometry)
        {
            if (!unified.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var basePositions))
                return null;

            var targetIds = new List<string>();
            var weights = new List<float>();
            for (int t = 0; t < original.MorphTargets.Count; ++t)
            {
                var target = original.MorphTargets[t];
                var deltas = target.PositionDeltas;
                if (deltas == null || deltas.Count != basePositions.Count)
                    continue;
                var positions = new List<Vector3>(basePositions.Count);
                for (int i = 0; i < basePositions.Count; ++i)
                    positions.Add(basePositions[i] + deltas[i]);
                var written = WriteGeometry(unified, target.Name ?? (geometry.Id + "-target" + t.ToString(Inv)), positions, positionsOnly: true);
                if (written == null)
                    continue;
                targetIds.Add(written.Id);
                weights.Add(node.MorphWeights != null && t < node.MorphWeights.Length ? node.MorphWeights[t] : 0f);
            }
            if (targetIds.Count == 0)
                return null;

            var id = NewId(geometry.Id + "-morph", "morph");
            var targetSource = id + "-targets";
            var weightSource = id + "-weights";
            var morph = new XElement(Ns + "morph", new XAttribute("source", "#" + geometry.Id), new XAttribute("method", "NORMALIZED"),
                NameSource(targetSource, targetIds, "IDREF", "IDREF_array"),
                FloatSource(weightSource, weights, 1, ("MORPH_WEIGHT", "float")),
                new XElement(Ns + "targets",
                    new XElement(Ns + "input", new XAttribute("semantic", "MORPH_TARGET"), new XAttribute("source", "#" + targetSource)),
                    new XElement(Ns + "input", new XAttribute("semantic", "MORPH_WEIGHT"), new XAttribute("source", "#" + weightSource))));
            _controllers.Add(new XElement(Ns + "controller", new XAttribute("id", id), new XAttribute("name", id), morph));
            _morphControllers[node] = id;
            return id;
        }

        #endregion

        #region Animations

        private void WriteAnimation(Animation animation, List<Scene> scenes, List<XElement> animations, List<XElement> clips)
        {
            var id = NewId(animation.Name, "Animation");
            var element = new XElement(Ns + "animation", new XAttribute("id", id), new XAttribute("name", animation.Name ?? id));
            int channelIndex = 0;

            foreach (var track in animation.Tracks)
            {
                var node = track.Target ?? FindNode(scenes, track.TargetName);
                if (node == null || !_nodeIds.TryGetValue(node, out var nodeId))
                    continue;

                if (track.Translation != null || track.Rotation != null || track.Scale != null)
                {
                    var times = new SortedSet<float>();
                    foreach (var key in track.Translation?.Keys ?? new List<AnimationKey<Vector3>>()) times.Add(key.Time);
                    foreach (var key in track.Rotation?.Keys ?? new List<AnimationKey<Quaternion>>()) times.Add(key.Time);
                    foreach (var key in track.Scale?.Keys ?? new List<AnimationKey<Vector3>>()) times.Add(key.Time);
                    if (times.Count > 0)
                    {
                        var rest = node.Transform.ToTRS();
                        var values = new List<float>();
                        foreach (var time in times)
                        {
                            var t = track.Translation != null ? track.Translation.Evaluate(time) : rest.Translation;
                            var r = track.Rotation != null ? track.Rotation.Evaluate(time) : rest.Rotation;
                            var s = track.Scale != null ? track.Scale.Evaluate(time) : rest.Scale;
                            var m = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(r)) * Matrix4x4.CreateTranslation(t);
                            values.AddRange(MatrixValues(m));
                        }
                        bool step = new[] { track.Translation?.Interpolation, track.Rotation?.Interpolation, track.Scale?.Interpolation }
                            .Where(i => i.HasValue).All(i => i == AnimationInterpolation.Step);
                        AddChannel(element, id, ref channelIndex, times.ToList(), values, 16, "float4x4", "TRANSFORM", step, nodeId + "/transform");
                    }
                }

                if (track.MorphWeights != null && track.MorphWeights.Keys.Count > 0 && _morphControllers.TryGetValue(node, out var morphId))
                {
                    var keys = track.MorphWeights.Keys;
                    int count = track.MorphWeights.WeightCount;
                    for (int target = 0; target < count; ++target)
                    {
                        var weightTimes = keys.Select(k => k.Time).ToList();
                        var weightValues = keys.Select(k => target < k.Weights.Length ? k.Weights[target] : 0f).ToList();
                        AddChannel(element, id, ref channelIndex, weightTimes, weightValues, 1, "float", "WEIGHT", track.MorphWeights.Interpolation == AnimationInterpolation.Step,
                            morphId + "/morph-weights(" + target.ToString(Inv) + ")");
                    }
                }
            }

            if (channelIndex == 0)
            {
                _ids.Remove(id);
                return;
            }
            animations.Add(element);
            clips.Add(new XElement(Ns + "animation_clip", new XAttribute("id", id + "-clip"), new XAttribute("name", animation.Name ?? id),
                new XElement(Ns + "instance_animation", new XAttribute("url", "#" + id))));
        }

        private void AddChannel(XElement animation, string animationId, ref int index, IReadOnlyList<float> times, IReadOnlyList<float> values, int stride, string type, string outputName, bool step, string target)
        {
            var prefix = animationId + "-" + (index++).ToString(Inv);
            var interpolation = Enumerable.Repeat(step ? "STEP" : "LINEAR", times.Count).ToList();
            animation.Add(
                FloatSource(prefix + "-time", times, 1, ("TIME", "float")),
                FloatSource(prefix + "-output", values, stride, (outputName, type)),
                NameSource(prefix + "-interpolation", interpolation, "INTERPOLATION"),
                new XElement(Ns + "sampler", new XAttribute("id", prefix + "-sampler"),
                    new XElement(Ns + "input", new XAttribute("semantic", "INPUT"), new XAttribute("source", "#" + prefix + "-time")),
                    new XElement(Ns + "input", new XAttribute("semantic", "OUTPUT"), new XAttribute("source", "#" + prefix + "-output")),
                    new XElement(Ns + "input", new XAttribute("semantic", "INTERPOLATION"), new XAttribute("source", "#" + prefix + "-interpolation"))),
                new XElement(Ns + "channel", new XAttribute("source", "#" + prefix + "-sampler"), new XAttribute("target", target)));
        }

        private static Node? FindNode(List<Scene> scenes, string? name)
        {
            if (name == null)
                return null;
            foreach (var scene in scenes)
                foreach (var node in scene.VisitAllChildren())
                    if (node.Name == name)
                        return node;
            return null;
        }

        #endregion
    }
}
