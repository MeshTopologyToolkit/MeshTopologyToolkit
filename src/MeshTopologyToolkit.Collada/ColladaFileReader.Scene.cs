using System.Numerics;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    public partial class ColladaFileReader
    {
        private const int MaxNodeDepth = 512;

        /// <summary>One element of the transform stack of a node (matrix, translate, rotate, scale, lookat, skew).</summary>
        private sealed class TransformElement
        {
            public string Kind = "";
            public string? Sid;
            public float[] Values = Array.Empty<float>();
        }

        /// <summary>A mesh instance whose controller (skin or morph) is applied after all the nodes exist.</summary>
        private sealed class PendingController
        {
            public Node Node = null!;
            public XElement Instance = null!;
        }

        private static readonly HashSet<string> TransformNames = new HashSet<string> { "matrix", "translate", "rotate", "scale", "lookat", "skew" };

        private void ParseLibraryVisualScenes()
        {
            var scenes = _d.Library("library_visual_scenes", "visual_scene").ToList();
            // The scene the document instantiates comes first.
            var primary = _d.Find(_d.Root.Element(_d.N("scene"))?.Element(_d.N("instance_visual_scene")));
            if (primary != null && scenes.Remove(primary))
                scenes.Insert(0, primary);

            foreach (var visualScene in scenes)
            {
                var scene = new Scene(ColladaDocument.Name(visualScene));
                BuildChildren(visualScene, scene, 0);
                _content.Add(scene);
            }

            foreach (var pending in _pending)
                ApplyController(pending);
        }

        private void BuildChildren(XElement parentElement, Node parent, int depth)
        {
            foreach (var nodeElement in parentElement.Elements(_d.N("node")))
                BuildNode(nodeElement, parent, depth + 1);
        }

        private Node BuildNode(XElement element, Node parent, int depth)
        {
            if (depth > MaxNodeDepth)
                throw new FormatException("The node hierarchy is too deep or refers to itself.");

            var node = new Node(element.Attribute("name")?.Value ?? element.Attribute("sid")?.Value ?? element.Attribute("id")?.Value);
            var stack = ReadTransformStack(element);
            node.Transform = ToTransform(Compose(stack, null));
            if (!_nodes.ContainsKey(element))
            {
                _nodes.Add(element, node);
                _stacks.Add(element, stack);
                var id = element.Attribute("id")?.Value;
                if (id != null && !_nodesById.ContainsKey(id))
                    _nodesById.Add(id, node);
            }
            parent.AddChild(node);

            foreach (var child in element.Elements())
            {
                switch (child.Name.LocalName)
                {
                    case "instance_geometry":
                        AttachGeometry(node, child);
                        break;
                    case "instance_controller":
                        _pending.Add(new PendingController { Node = node, Instance = child });
                        break;
                    case "instance_node":
                        {
                            var target = _d.Find(child);
                            if (target != null && target.Name.LocalName == "node")
                                BuildNode(target, node, depth + 1);
                            break;
                        }
                    case "node":
                        BuildNode(child, node, depth + 1);
                        break;
                }
            }
            return node;
        }

        private List<TransformElement> ReadTransformStack(XElement node)
        {
            var stack = new List<TransformElement>();
            foreach (var e in node.Elements())
            {
                if (!TransformNames.Contains(e.Name.LocalName))
                    continue;
                stack.Add(new TransformElement { Kind = e.Name.LocalName, Sid = e.Attribute("sid")?.Value, Values = ColladaDocument.ParseFloats(e.Value) });
            }
            return stack;
        }

        /// <summary>The matrix (for row vectors) of a transform stack. COLLADA applies the first element last (column vectors), so every element is multiplied in front.</summary>
        private static Matrix4x4 Compose(IReadOnlyList<TransformElement> stack, IReadOnlyList<float[]>? values)
        {
            var result = Matrix4x4.Identity;
            for (int i = 0; i < stack.Count; ++i)
            {
                var v = values != null ? values[i] : stack[i].Values;
                Matrix4x4 m;
                switch (stack[i].Kind)
                {
                    case "translate":
                        m = v.Length >= 3 ? Matrix4x4.CreateTranslation(v[0], v[1], v[2]) : Matrix4x4.Identity;
                        break;
                    case "rotate":
                        {
                            var axis = v.Length >= 4 ? new Vector3(v[0], v[1], v[2]) : Vector3.Zero;
                            m = axis.LengthSquared() > 1e-12f ? Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(axis), v[3] * MathF.PI / 180f) : Matrix4x4.Identity;
                            break;
                        }
                    case "scale":
                        m = v.Length >= 3 ? Matrix4x4.CreateScale(v[0], v[1], v[2]) : Matrix4x4.Identity;
                        break;
                    case "matrix":
                        m = v.Length >= 16 ? ColladaDocument.ToMatrix(v) : Matrix4x4.Identity;
                        break;
                    case "lookat":
                        m = v.Length >= 9 ? Matrix4x4.CreateLookAt(new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], v[5]), new Vector3(v[6], v[7], v[8])) : Matrix4x4.Identity;
                        break;
                    default:
                        m = Matrix4x4.Identity;
                        break;
                }
                result = m * result;
            }
            return result;
        }

        /// <summary>A translation, rotation and scale when the matrix is made of just those; the matrix otherwise.</summary>
        private static ITransform ToTransform(Matrix4x4 matrix)
        {
            if (matrix.IsIdentity)
                return TRSTransform.Identity;
            if (Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var translation)
                && IsFinite(scale) && IsFinite(translation) && scale.X != 0 && scale.Y != 0 && scale.Z != 0)
            {
                var back = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(translation);
                if (IsClose(back, matrix))
                    return new TRSTransform(translation, rotation, scale);
            }
            return new MatrixTransform(matrix);
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

        private static bool IsClose(Matrix4x4 a, Matrix4x4 b)
        {
            float tolerance = 1e-4f;
            return MathF.Abs(a.M11 - b.M11) < tolerance && MathF.Abs(a.M12 - b.M12) < tolerance && MathF.Abs(a.M13 - b.M13) < tolerance
                && MathF.Abs(a.M21 - b.M21) < tolerance && MathF.Abs(a.M22 - b.M22) < tolerance && MathF.Abs(a.M23 - b.M23) < tolerance
                && MathF.Abs(a.M31 - b.M31) < tolerance && MathF.Abs(a.M32 - b.M32) < tolerance && MathF.Abs(a.M33 - b.M33) < tolerance
                && MathF.Abs(a.M41 - b.M41) < tolerance * Math.Max(1f, MathF.Abs(b.M41)) && MathF.Abs(a.M42 - b.M42) < tolerance * Math.Max(1f, MathF.Abs(b.M42))
                && MathF.Abs(a.M43 - b.M43) < tolerance * Math.Max(1f, MathF.Abs(b.M43));
        }

        /// <summary>Puts a mesh reference on a node; a node that already has a mesh gets a child node for it.</summary>
        private static void AssignMesh(Node node, MeshReference reference, string? name)
        {
            if (node.Mesh == null)
            {
                node.Mesh = reference;
                return;
            }
            node.AddChild(new Node(name ?? node.Name) { Mesh = reference });
        }

        private void AttachGeometry(Node node, XElement instance)
        {
            var geometryElement = _d.Find(instance);
            var id = geometryElement?.Attribute("id")?.Value;
            if (id == null || !_geometries.TryGetValue(id, out var geometry))
                return;
            _usedGeometries.Add(id);
            var reference = new MeshReference(geometry.Mesh, ReadBoundMaterials(instance, geometry.Symbols));
            AssignMesh(node, reference, geometry.Name);
        }

        /// <summary>The materials for the symbols of a mesh, as <c>bind_material</c> of an instance maps them. Nothing when the instance binds none.</summary>
        private List<Material> ReadBoundMaterials(XElement instance, IReadOnlyList<string> symbols)
        {
            var result = new List<Material>();
            var technique = instance.Element(_d.N("bind_material"))?.Element(_d.N("technique_common"));
            if (technique == null)
                return result;
            var instances = technique.Elements(_d.N("instance_material")).ToList();
            if (instances.Count == 0)
                return result;

            foreach (var symbol in symbols)
            {
                var bound = instances.FirstOrDefault(i => i.Attribute("symbol")?.Value == symbol);
                Material? material = null;
                if (bound != null)
                {
                    var binds = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var bind in bound.Elements(_d.N("bind_vertex_input")))
                    {
                        var semantic = bind.Attribute("semantic")?.Value;
                        if (semantic != null && bind.Attribute("input_semantic")?.Value == "TEXCOORD")
                            binds[semantic] = ColladaDocument.ParseInt(bind.Attribute("input_set")?.Value);
                    }
                    material = GetMaterial(bound.Attribute("target")?.Value?.TrimStart('#'), binds);
                }
                if (material == null)
                {
                    material = new Material(string.IsNullOrEmpty(symbol) ? "material" : symbol, new Vector4(0.8f, 0.8f, 0.8f, 1f));
                    _content.Add(material);
                }
                result.Add(material);
            }
            return result;
        }

        #region Controllers

        /// <summary>The mesh a controller produces, with the skin and the default morph weights.</summary>
        private sealed class ControllerResult
        {
            public SeparatedIndexedMesh Mesh = null!;
            public List<string> Symbols = new List<string>();
            public Skin? Skin;
            public float[]? MorphWeights;
            public string? MorphControllerId;
        }

        private void ApplyController(PendingController pending)
        {
            var controller = _d.Find(pending.Instance);
            if (controller == null)
                return;

            var roots = new List<XElement>();
            foreach (var skeleton in pending.Instance.Elements(_d.N("skeleton")))
            {
                var root = _d.Find(skeleton.Value.Trim());
                if (root != null)
                    roots.Add(root);
            }

            var result = BuildController(controller, roots, 0);
            if (result == null)
                return;

            _content.Add(result.Mesh);
            var reference = new MeshReference(result.Mesh, ReadBoundMaterials(pending.Instance, result.Symbols)) { Skin = result.Skin };
            AssignMesh(pending.Node, reference, result.Mesh.Name);
            if (result.MorphWeights != null)
            {
                // The weights belong to the node that owns the mesh.
                var owner = ReferenceEquals(pending.Node.Mesh, reference) ? pending.Node : pending.Node.Children.Last();
                owner.MorphWeights = result.MorphWeights;
                if (result.MorphControllerId != null)
                    _morphNodes[result.MorphControllerId] = owner;
            }
        }

        private ControllerResult? BuildController(XElement controller, List<XElement> roots, int depth)
        {
            if (depth > 16)
                throw new FormatException("The controllers are nested too deeply.");

            var skin = controller.Element(_d.N("skin"));
            var morph = controller.Element(_d.N("morph"));
            var definition = skin ?? morph;
            if (definition == null)
                return null;

            var sourceElement = _d.Find(definition.Attribute("source")?.Value);
            if (sourceElement == null)
                return null;

            ControllerResult? result;
            if (sourceElement.Name.LocalName == "controller")
            {
                result = BuildController(sourceElement, roots, depth + 1);
            }
            else if (sourceElement.Name.LocalName == "geometry" && sourceElement.Attribute("id")?.Value is string geometryId && _geometries.TryGetValue(geometryId, out var geometry))
            {
                // The controller changes the mesh, so it gets its own copy.
                _consumedGeometries.Add(geometryId);
                var copy = (SeparatedIndexedMesh)geometry.Mesh.DeepCopy();
                copy.Name = ColladaDocument.Name(controller) ?? geometry.Name;
                result = new ControllerResult { Mesh = copy, Symbols = new List<string>(geometry.Symbols) };
            }
            else
            {
                return null;
            }
            if (result == null)
                return null;

            if (skin != null)
                ApplySkin(result, skin, roots, ColladaDocument.Name(controller));
            else
                ApplyMorph(result, morph!, controller.Attribute("id")?.Value);
            return result;
        }

        private void ApplySkin(ControllerResult result, XElement skin, List<XElement> roots, string? name)
        {
            var mesh = result.Mesh;
            if (!mesh.TryGetAttributeIndices(MeshAttributeKey.Position, out var positionIndices)
                || !mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions))
                return;

            // Joints and their inverse bind matrices.
            var jointsElement = skin.Element(_d.N("joints"));
            XElement? JointsInput(string semantic) => jointsElement?.Elements(_d.N("input")).FirstOrDefault(i => i.Attribute("semantic")?.Value == semantic);
            var jointSource = _d.Find(JointsInput("JOINT")?.Attribute("source")?.Value);
            var bindSource = _d.Find(JointsInput("INV_BIND_MATRIX")?.Attribute("source")?.Value);
            if (jointSource == null)
                return;
            var jointSourceData = ReadSource(jointSource);
            var jointNames = jointSourceData.GetNames();
            bool byId = jointSource.Element(_d.N("IDREF_array")) != null;
            float[]? bindValues = bindSource != null ? ReadSource(bindSource).GetFloats() : null;

            var bindShape = skin.Element(_d.N("bind_shape_matrix")) is XElement bsm
                ? ColladaDocument.ToMatrix(ColladaDocument.ParseFloats(bsm.Value))
                : Matrix4x4.Identity;

            var skinObject = new Skin(name);
            for (int i = 0; i < jointNames.Length; ++i)
            {
                var node = FindJoint(jointNames[i], byId, roots) ?? new Node(jointNames[i]);
                skinObject.Joints.Add(node);
                // The skin matrix of the toolkit takes a vertex of the mesh to the bone: first the bind shape, then the inverse bind matrix.
                var inverseBind = bindValues != null && bindValues.Length >= (i + 1) * 16 ? ColladaDocument.ToMatrix(bindValues, i * 16) : Matrix4x4.Identity;
                skinObject.InverseBindMatrices.Add(bindShape * inverseBind);
            }
            skinObject.Skeleton = FindCommonAncestor(skinObject.Joints);

            // Weights: for every vertex (an element of the position source) the joints that move it.
            var weightsElement = skin.Element(_d.N("vertex_weights"));
            if (weightsElement == null)
                return;
            XElement? WeightInput(string semantic) => weightsElement.Elements(_d.N("input")).FirstOrDefault(i => i.Attribute("semantic")?.Value == semantic);
            var jointInput = WeightInput("JOINT");
            var weightInput = WeightInput("WEIGHT");
            var weightSource = _d.Find(weightInput?.Attribute("source")?.Value);
            if (jointInput == null || weightInput == null || weightSource == null)
                return;
            int jointOffset = ColladaDocument.ParseInt(jointInput.Attribute("offset")?.Value);
            int weightOffset = ColladaDocument.ParseInt(weightInput.Attribute("offset")?.Value);
            int stride = Math.Max(jointOffset, weightOffset) + 1;
            var weightValues = ReadSource(weightSource).GetFloats();
            var vcount = ColladaDocument.ParseInts(weightsElement.Element(_d.N("vcount"))?.Value);
            var v = ColladaDocument.ParseInts(weightsElement.Element(_d.N("v"))?.Value);

            int vertexCount = positions.Count;
            var jointAttribute = new ListMeshVertexAttribute<Vector4>(vertexCount);
            var weightAttribute = new ListMeshVertexAttribute<Vector4>(vertexCount);
            int cursor = 0;
            for (int vertex = 0; vertex < vertexCount; ++vertex)
            {
                var influences = new List<(int Joint, float Weight)>();
                if (vertex < vcount.Length)
                {
                    int n = vcount[vertex];
                    for (int k = 0; k < n; ++k, cursor += stride)
                    {
                        if (cursor + stride > v.Length)
                            throw new FormatException("The vertex weights have less data than the counts say.");
                        int joint = v[cursor + jointOffset];
                        int weightIndex = v[cursor + weightOffset];
                        if (joint < 0 || joint >= skinObject.Joints.Count || weightIndex < 0 || weightIndex >= weightValues.Length)
                            continue;
                        if (weightValues[weightIndex] > 0f)
                            influences.Add((joint, weightValues[weightIndex]));
                    }
                }
                influences.Sort((a, b) => b.Weight.CompareTo(a.Weight));
                var j = new float[4];
                var w = new float[4];
                int count = Math.Min(4, influences.Count);
                float sum = 0;
                for (int k = 0; k < count; ++k)
                    sum += influences[k].Weight;
                if (count == 0 || sum <= 0f)
                {
                    w[0] = 1f;
                }
                else
                {
                    for (int k = 0; k < count; ++k)
                    {
                        j[k] = influences[k].Joint;
                        w[k] = influences[k].Weight / sum;
                    }
                }
                jointAttribute.Add(new Vector4(j[0], j[1], j[2], j[3]));
                weightAttribute.Add(new Vector4(w[0], w[1], w[2], w[3]));
            }

            mesh.SetAttribute(MeshAttributeKey.Joints, jointAttribute, positionIndices);
            mesh.SetAttribute(MeshAttributeKey.Weights, weightAttribute, positionIndices);
            _content.Add(skinObject);
            result.Skin = skinObject;
        }

        private Node? FindJoint(string name, bool byId, List<XElement> roots)
        {
            if (byId)
                return _nodesById.TryGetValue(name, out var byIdNode) ? byIdNode : null;

            // A sid is looked up below the skeleton roots first, then in the whole document. A path of sids ("a/b") is resolved by its last sid.
            var sid = name.Contains('/') ? name.Substring(name.LastIndexOf('/') + 1) : name;
            foreach (var root in roots)
            {
                foreach (var e in root.DescendantsAndSelf(_d.N("node")))
                    if (e.Attribute("sid")?.Value == sid && _nodes.TryGetValue(e, out var found))
                        return found;
            }
            foreach (var pair in _nodes)
                if (pair.Key.Attribute("sid")?.Value == sid)
                    return pair.Value;
            if (_nodesById.TryGetValue(sid, out var byName))
                return byName;
            return null;
        }

        private static Node? FindCommonAncestor(IList<Node> joints)
        {
            if (joints.Count == 0)
                return null;
            Node? candidate = joints[0];
            foreach (var joint in joints.Skip(1))
            {
                var ancestors = new HashSet<Node>();
                for (var n = joint; n != null; n = n.Parent)
                    ancestors.Add(n);
                while (candidate != null && !ancestors.Contains(candidate))
                    candidate = candidate.Parent;
                if (candidate == null)
                    return null;
            }
            return candidate is Scene ? null : candidate;
        }

        private void ApplyMorph(ControllerResult result, XElement morph, string? controllerId)
        {
            var mesh = result.Mesh;
            if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var basePositions))
                return;
            bool relative = string.Equals(morph.Attribute("method")?.Value, "RELATIVE", StringComparison.OrdinalIgnoreCase);

            var targets = morph.Element(_d.N("targets"));
            XElement? TargetInput(string semantic) => targets?.Elements(_d.N("input")).FirstOrDefault(i => i.Attribute("semantic")?.Value == semantic);
            var targetSource = _d.Find(TargetInput("MORPH_TARGET")?.Attribute("source")?.Value);
            var weightSource = _d.Find(TargetInput("MORPH_WEIGHT")?.Attribute("source")?.Value);
            if (targetSource == null)
                return;
            var targetIds = ReadSource(targetSource).GetNames();
            var weights = weightSource != null ? ReadSource(weightSource).GetFloats() : new float[targetIds.Length];

            var weightList = new List<float>();
            for (int t = 0; t < targetIds.Length; ++t)
            {
                if (!_geometries.TryGetValue(targetIds[t], out var target)
                    || !target.Mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var targetPositions)
                    || targetPositions.Count != basePositions.Count)
                    continue;
                _consumedGeometries.Add(targetIds[t]);
                var deltas = new ListMeshVertexAttribute<Vector3>(basePositions.Count);
                for (int i = 0; i < basePositions.Count; ++i)
                    deltas.Add(relative ? targetPositions[i] : targetPositions[i] - basePositions[i]);
                mesh.MorphTargets.Add(new MorphTarget(target.Name) { PositionDeltas = deltas });
                weightList.Add(t < weights.Length ? weights[t] : 0f);
            }
            if (mesh.MorphTargets.Count > 0)
            {
                result.MorphWeights = weightList.ToArray();
                result.MorphControllerId = controllerId;
            }
        }

        #endregion
    }
}
