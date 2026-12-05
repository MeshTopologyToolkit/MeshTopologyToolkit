using SharpGLTF.Materials;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Numerics;
using GltfMaterial = SharpGLTF.Schema2.Material;
using GltfMesh = SharpGLTF.Schema2.Mesh;
using GltfTexture = SharpGLTF.Schema2.Texture;

namespace MeshTopologyToolkit.Gltf
{
    public class GltfVisitor
    {
        public Material? _defaultMaterial;

        private FileContainer _content;

        private Dictionary<GltfMesh, MeshReference> _visitedMeshes = new Dictionary<GltfMesh, MeshReference>();
        private Dictionary<GltfMaterial, Material> _visitedMaterials = new Dictionary<GltfMaterial, Material>();
        private Dictionary<GltfTexture, Texture> _visitedTextures = new Dictionary<GltfTexture, Texture>();
        private Dictionary<SharpGLTF.Schema2.Node, Node> _visitedNodes = new Dictionary<SharpGLTF.Schema2.Node, Node>();
        private Dictionary<SharpGLTF.Schema2.Skin, Skin> _visitedSkins = new Dictionary<SharpGLTF.Schema2.Skin, Skin>();
        private List<(Node Node, SharpGLTF.Schema2.Skin Skin)> _skinnedNodes = new List<(Node, SharpGLTF.Schema2.Skin)>();

        public GltfVisitor(FileContainer content)
        {
            _content = content;
        }

        public void Visit(SharpGLTF.Schema2.ModelRoot? modelRoot)
        {
            if (modelRoot == null)
                return;

            foreach (var mesh in modelRoot.LogicalMeshes)
            {
                var meshRef = VisitMesh(mesh);
                if (meshRef?.Mesh != null)
                    _content.Add(meshRef.Mesh);
            }

            foreach (var gltfMaterial in modelRoot.LogicalMaterials)
            {
                var material = VisitMaterial(gltfMaterial);
                if (material != null)
                    _content.Add(material);
            }

            foreach (var gltfTextures in modelRoot.LogicalTextures)
            {
                var texture = VisitTexture(gltfTextures);
                if (texture != null)
                    _content.Add(texture);
            }

            foreach (var sourceScene in modelRoot.LogicalScenes)
            {
                var scene = new Scene(sourceScene.Name);
                _content.Add(scene);
                VisitVisualChildren(scene, sourceScene.VisualChildren);
            }

            foreach (var (node, gltfSkin) in _skinnedNodes)
            {
                node.Mesh!.Skin = VisitSkin(gltfSkin);
            }

            foreach (var gltfSkin in modelRoot.LogicalSkins)
            {
                _content.Add(VisitSkin(gltfSkin));
            }

            foreach (var gltfAnimation in modelRoot.LogicalAnimations)
            {
                _content.Add(VisitAnimation(gltfAnimation));
            }
        }

        private void VisitVisualChildren(Node parent, IEnumerable<SharpGLTF.Schema2.Node> visualChildren)
        {
            foreach (var child in visualChildren)
            {
                parent.AddChild(VisitNode(child));
            }
        }

        private Node VisitNode(SharpGLTF.Schema2.Node gltfNode)
        {
            var node = new Node(gltfNode.Name) { Transform = VisitTransform(gltfNode.LocalTransform) };
            _visitedNodes[gltfNode] = node;
            VisitVisualChildren(node, gltfNode.VisualChildren);

            if (gltfNode.Mesh != null)
            {
                node.Mesh = VisitMesh(gltfNode.Mesh);
                if (gltfNode.Skin != null && node.Mesh != null)
                {
                    // The mesh reference is shared between nodes, but a skin belongs to the node.
                    node.Mesh = new MeshReference(node.Mesh.Mesh, node.Mesh.Materials);
                    _skinnedNodes.Add((node, gltfNode.Skin));
                }
            }

            return node;
        }

        /// <summary>
        /// Gets a node that was already visited. Nodes that are not a part of any scene are created on demand.
        /// </summary>
        private Node GetNode(SharpGLTF.Schema2.Node gltfNode)
        {
            if (_visitedNodes.TryGetValue(gltfNode, out var node))
                return node;

            node = new Node(gltfNode.Name) { Transform = VisitTransform(gltfNode.LocalTransform) };
            _visitedNodes[gltfNode] = node;
            if (gltfNode.VisualParent != null)
                GetNode(gltfNode.VisualParent).AddChild(node);
            return node;
        }

        private Skin VisitSkin(SharpGLTF.Schema2.Skin gltfSkin)
        {
            if (_visitedSkins.TryGetValue(gltfSkin, out var skin))
                return skin;

            skin = new Skin(gltfSkin.Name);
            for (int i = 0; i < gltfSkin.JointsCount; ++i)
            {
                var (joint, inverseBindMatrix) = gltfSkin.GetJoint(i);
                skin.Joints.Add(GetNode(joint));
                skin.InverseBindMatrices.Add(inverseBindMatrix);
            }
            if (gltfSkin.Skeleton != null)
                skin.Skeleton = GetNode(gltfSkin.Skeleton);
            _visitedSkins.Add(gltfSkin, skin);
            return skin;
        }

        private Animation VisitAnimation(SharpGLTF.Schema2.Animation gltfAnimation)
        {
            var animation = new Animation(gltfAnimation.Name);
            // Animation pointer channels are not supported and are skipped.
            var targets = gltfAnimation.Channels
                .Where(c => c.TargetNode != null && (c.TargetNodePath == PropertyPath.translation || c.TargetNodePath == PropertyPath.rotation || c.TargetNodePath == PropertyPath.scale || c.TargetNodePath == PropertyPath.weights))
                .Select(c => c.TargetNode)
                .Distinct();
            foreach (var gltfNode in targets)
            {
                var samplers = gltfNode.GetCurveSamplers(gltfAnimation);
                var track = new AnimationTrack(GetNode(gltfNode))
                {
                    Translation = VisitCurve(samplers.Translation, AnimationCurve.CreateVector3),
                    Rotation = VisitCurve(samplers.Rotation, AnimationCurve.CreateQuaternion),
                    Scale = VisitCurve(samplers.Scale, AnimationCurve.CreateVector3),
                    MorphWeights = VisitMorphWeights(samplers.GetMorphingSampler<float[]>()),
                };
                if (track.Translation != null || track.Rotation != null || track.Scale != null || track.MorphWeights != null)
                    animation.Tracks.Add(track);
            }
            return animation;
        }

        private static MorphWeightCurve? VisitMorphWeights(IAnimationSampler<float[]>? sampler)
        {
            if (sampler == null)
                return null;

            var curve = new MorphWeightCurve();
            switch (sampler.InterpolationMode)
            {
                case AnimationInterpolationMode.STEP:
                    curve.Interpolation = AnimationInterpolation.Step;
                    foreach (var (time, value) in sampler.GetLinearKeys())
                        curve.Add(time, (float[])value.Clone());
                    break;
                case AnimationInterpolationMode.CUBICSPLINE:
                    // Cubic spline weights are read as their values at the keys and played back linearly.
                    foreach (var (time, (_, value, _)) in sampler.GetCubicKeys())
                        curve.Add(time, (float[])value.Clone());
                    break;
                default:
                    foreach (var (time, value) in sampler.GetLinearKeys())
                        curve.Add(time, (float[])value.Clone());
                    break;
            }
            return curve.Keys.Count > 0 ? curve : null;
        }

        private AnimationCurve<T>? VisitCurve<T>(IAnimationSampler<T>? sampler, Func<AnimationInterpolation, AnimationCurve<T>> createCurve) where T : struct
        {
            if (sampler == null)
                return null;

            AnimationCurve<T> curve;
            switch (sampler.InterpolationMode)
            {
                case AnimationInterpolationMode.STEP:
                    curve = createCurve(AnimationInterpolation.Step);
                    foreach (var (time, value) in sampler.GetLinearKeys())
                        curve.Add(time, value);
                    break;
                case AnimationInterpolationMode.CUBICSPLINE:
                    curve = createCurve(AnimationInterpolation.CubicSpline);
                    foreach (var (time, (inTangent, value, outTangent)) in sampler.GetCubicKeys())
                        curve.Add(time, value, inTangent, outTangent);
                    break;
                default:
                    curve = createCurve(AnimationInterpolation.Linear);
                    foreach (var (time, value) in sampler.GetLinearKeys())
                        curve.Add(time, value);
                    break;
            }
            return curve.Keys.Count > 0 ? curve : null;
        }

        private ITransform VisitTransform(AffineTransform localTransform)
        {
            if (localTransform.IsSRT)
                return new TRSTransform(localTransform.Translation, localTransform.Rotation, localTransform.Scale);
            if (localTransform.IsMatrix)
                return new MatrixTransform(localTransform.Matrix);
            throw new NotImplementedException();
        }

        private Material? VisitMaterial(GltfMaterial sourceMaterial)
        {
            if (sourceMaterial == null)
                return null;

            if (_visitedMaterials.TryGetValue(sourceMaterial, out var material))
                return material;

            material = new Material()
            {
                Name = sourceMaterial.Name,
                AlphaMode = VisitAlphaMode(sourceMaterial.Alpha),
                AlphaCutoff = sourceMaterial.AlphaCutoff,
                DoubleSided = sourceMaterial.DoubleSided,
            };

            // Channels and parameters this library has no place for (clear coat, sheen, transmission, volume, IOR, iridescence,
            // the specular-glossiness workflow...) are skipped: the rest of the material is still useful.
            foreach (MaterialChannel channel in sourceMaterial.Channels)
            {
                switch (channel.Key)
                {
                    case "BaseColor":
                        material.SetVector4(MaterialParam.BaseColor, channel.Color);
                        SetTexture(material, MaterialParam.BaseColor, channel);
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "RGBA" && parameter.Value is Vector4 color)
                                material.SetVector4(MaterialParam.BaseColor, color);
                        }
                        break;
                    case "Normal":
                        SetTexture(material, MaterialParam.Normal, channel);
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "NormalScale" && parameter.Value is float normalScale)
                                material.SetScalar(MaterialParam.NormalScale, normalScale);
                        }
                        break;
                    case "MetallicRoughness":
                        SetTexture(material, MaterialParam.MetallicRoughness, channel);
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "MetallicFactor" && parameter.Value is float metallicFactor)
                                material.SetScalar(MaterialParam.MetallicFactor, metallicFactor);
                            else if (parameter.Name == "RoughnessFactor" && parameter.Value is float roughnessFactor)
                                material.SetScalar(MaterialParam.RoughnessFactor, roughnessFactor);
                        }
                        break;
                    case "Occlusion":
                        SetTexture(material, MaterialParam.Occlusion, channel);
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "OcclusionStrength" && parameter.Value is float occlusionStrength)
                                material.SetScalar(MaterialParam.OcclusionStrength, occlusionStrength);
                        }
                        break;
                    case "Emissive":
                        SetTexture(material, MaterialParam.Emissive, channel);
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "RGB" && parameter.Value is Vector3 color)
                                material.SetVector4(MaterialParam.Emissive, new Vector4(color, 1.0f));
                            else if (parameter.Name == "EmissiveStrength" && parameter.Value is float emissiveStrength)
                                material.SetScalar(MaterialParam.EmissiveStrength, emissiveStrength);
                        }
                        break;
                    case "SpecularColor":
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "RGB" && parameter.Value is Vector3 color)
                                material.SetVector4(MaterialParam.SpecularColor, new Vector4(color, 1.0f));
                        }
                        break;
                    case "SpecularFactor":
                        foreach (var parameter in channel.Parameters)
                        {
                            if (parameter.Name == "SpecularFactor" && parameter.Value is float specularFactor)
                                material.SetScalar(MaterialParam.SpecularFactor, specularFactor);
                        }
                        break;
                }
            }

            _visitedMaterials.Add(sourceMaterial, material);
            return material;
        }

        /// <summary>Puts the channel's texture (when it has one) into a slot of the material, with the texture coordinate set it reads.</summary>
        private void SetTexture(Material material, string slot, MaterialChannel channel)
        {
            if (channel.Texture == null)
                return;
            var texture = VisitTexture(channel.Texture);
            if (texture == null)
                return;
            material.SetTexture(slot, texture);
            material.SetTexCoord(slot, channel.TextureCoordinate);
        }

        private static AlphaMode VisitAlphaMode(SharpGLTF.Schema2.AlphaMode mode)
        {
            switch (mode)
            {
                case SharpGLTF.Schema2.AlphaMode.MASK:
                    return AlphaMode.Mask;
                case SharpGLTF.Schema2.AlphaMode.BLEND:
                    return AlphaMode.Blend;
                default:
                    return AlphaMode.Opaque;
            }
        }

        private static TextureWrap VisitWrap(TextureWrapMode? mode)
        {
            switch (mode)
            {
                case TextureWrapMode.CLAMP_TO_EDGE:
                    return TextureWrap.Clamp;
                case TextureWrapMode.MIRRORED_REPEAT:
                    return TextureWrap.Mirror;
                default:
                    return TextureWrap.Repeat;
            }
        }

        private Texture? VisitTexture(GltfTexture gltfTexture)
        {
            if (gltfTexture == null)
                return null;

            if (_visitedTextures.TryGetValue(gltfTexture, out var texture))
                return texture;

            var image = gltfTexture.PrimaryImage;
            if (image == null)
                return null;

            // The entry is named after the image and ends in what the bytes are, so that a reader can tell PNG from JPEG by the name too.
            var content = image.Content;
            string name = !string.IsNullOrEmpty(image.Name) ? image.Name : !string.IsNullOrEmpty(gltfTexture.Name) ? gltfTexture.Name : $"texture{gltfTexture.LogicalIndex}";
            string extension = content.IsPng ? ".png" : content.IsJpg ? ".jpg" : string.Empty;
            if (extension.Length > 0 && !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && !(content.IsJpg && name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)))
                name += extension;

            texture = new Texture(new InMemoryFileSystemEntry(name, content.Content.ToArray()))
            {
                WrapU = VisitWrap(gltfTexture.Sampler?.WrapS),
                WrapV = VisitWrap(gltfTexture.Sampler?.WrapT),
            };

            _visitedTextures.Add(gltfTexture, texture);
            return texture;
        }

        private MeshReference? VisitMesh(GltfMesh? sourceMesh)
        {
            if (sourceMesh == null)
                return null;

            if (_visitedMeshes.TryGetValue(sourceMesh, out var meshRef))
                return meshRef;

            var mesh = new SeparatedIndexedMesh() { Name = sourceMesh.Name };

            meshRef = new MeshReference(mesh);

            Dictionary<string, AccessorAdapter> meshAdapters = new Dictionary<string, AccessorAdapter>();

            int numIndices = 0;

            // Morph target deltas have one element per index, in the order of the primitives' indices, so the position and normal
            // attributes of such a mesh keep one element per index too (they are not welded).
            int numMorphTargets = sourceMesh.Primitives.Max(p => p.MorphTargetsCount);
            var positionDeltas = new List<ListMeshVertexAttribute<Vector3>>();
            var normalDeltas = new List<ListMeshVertexAttribute<Vector3>>();
            for (int t = 0; t < numMorphTargets; t++)
            {
                positionDeltas.Add(new ListMeshVertexAttribute<Vector3>());
                normalDeltas.Add(new ListMeshVertexAttribute<Vector3>());
            }

            for (int primitiveIndex = 0; primitiveIndex < sourceMesh.Primitives.Count; primitiveIndex++)
            {
                MeshPrimitive? prim = sourceMesh.Primitives[primitiveIndex];
                if (prim.Material != null)
                {
                    meshRef.Materials.Add(VisitMaterial(prim.Material)!);
                }
                else
                {
                    meshRef.Materials.Add(VisitDefaultMaterial());
                }
                var topology = VisitTopology(prim.DrawPrimitiveType);

                var primAdapters = new Dictionary<string, AccessorAdapter>();

                foreach (var accessor in prim.VertexAccessors)
                {
                    // Only attributes of two to four components have a place in a mesh; scalar custom attributes are skipped.
                    var dimensions = accessor.Value.Format.Dimensions;
                    if (dimensions != DimensionType.VEC2 && dimensions != DimensionType.VEC3 && dimensions != DimensionType.VEC4)
                        continue;
                    var adapter = new AccessorAdapter(accessor.Key, accessor.Value);
                    primAdapters[adapter.OriginalKey] = adapter;
                    if (meshAdapters.TryGetValue(adapter.OriginalKey, out var existingAdapter))
                    {
                        if (existingAdapter.Accessor.Format != accessor.Value.Format)
                        {
                            throw new NotImplementedException("Inconsistent mesh attributes are not supported yet.");
                        }
                        adapter.MeshVertexAttribute = existingAdapter.MeshVertexAttribute;
                        adapter.MeshVertexAttributeIndices = existingAdapter.MeshVertexAttributeIndices;
                        meshAdapters[adapter.OriginalKey] = adapter;
                    }
                    else
                    {
                        adapter.CreateMeshVertexAttribute(numMorphTargets > 0 && (adapter.OriginalKey == "POSITION" || adapter.OriginalKey == "NORMAL"));
                        // An attribute the earlier primitives did not have: they get its neutral value.
                        adapter.AddDefaultValues(numIndices);
                        mesh.AddAttribute(adapter.AttributeKey, adapter.MeshVertexAttribute!, adapter.MeshVertexAttributeIndices!);
                        meshAdapters[adapter.OriginalKey] = adapter;
                    }
                }

                foreach (var accessor in meshAdapters)
                {
                    if (!primAdapters.ContainsKey(accessor.Key))
                    {
                        accessor.Value.SwitchToDefaultAdapter();
                    }
                }

                int pimStartIndex = numIndices;
                var primIndexAccessor = prim.GetIndexAccessor();
                IReadOnlyList<uint> indexAccessor = (primIndexAccessor != null) ? primIndexAccessor.AsIndicesArray() : Enumerable.Range(0, prim.GetVertexAccessor("POSITION").Count).Select(_ => (uint)_).ToList();
                // The offsets this primitive gives each target; a target it does not have, or does not move positions or normals with, adds zeros.
                var primPositionDeltas = new SharpGLTF.Memory.IAccessorArray<Vector3>?[numMorphTargets];
                var primNormalDeltas = new SharpGLTF.Memory.IAccessorArray<Vector3>?[numMorphTargets];
                for (int t = 0; t < prim.MorphTargetsCount; t++)
                {
                    var targetAccessors = prim.GetMorphTargetAccessors(t);
                    if (targetAccessors.TryGetValue("POSITION", out var positionAccessor))
                        primPositionDeltas[t] = positionAccessor.AsVector3Array();
                    if (targetAccessors.TryGetValue("NORMAL", out var normalAccessor))
                        primNormalDeltas[t] = normalAccessor.AsVector3Array();
                }

                foreach (var primIndex in indexAccessor)
                {
                    foreach (var meshAdapter in meshAdapters)
                    {
                        meshAdapter.Value.AddValueByIndex(primIndex);
                    }
                    for (int t = 0; t < numMorphTargets; t++)
                    {
                        positionDeltas[t].Add(primPositionDeltas[t]?[(int)primIndex] ?? Vector3.Zero);
                        normalDeltas[t].Add(primNormalDeltas[t]?[(int)primIndex] ?? Vector3.Zero);
                    }
                    ++numIndices;

                }
                mesh.DrawCalls.Add(new MeshDrawCall(0, primitiveIndex, topology, pimStartIndex, numIndices - pimStartIndex));

            }

            if (numMorphTargets > 0)
            {
                var names = ReadTargetNames(sourceMesh);
                bool hasNormals = meshAdapters.ContainsKey("NORMAL");
                for (int t = 0; t < numMorphTargets; t++)
                {
                    mesh.MorphTargets.Add(new MorphTarget(t < names.Count ? names[t] : null)
                    {
                        PositionDeltas = positionDeltas[t],
                        NormalDeltas = hasNormals ? normalDeltas[t] : null,
                    });
                }
            }

            _visitedMeshes.Add(sourceMesh, meshRef);
            return meshRef;
        }

        /// <summary>The names of the morph targets of a mesh ("targetNames" in the extras, the convention of Blender and many other tools).</summary>
        private static List<string?> ReadTargetNames(GltfMesh sourceMesh)
        {
            var result = new List<string?>();
            if (sourceMesh.Extras is System.Text.Json.Nodes.JsonObject extras && extras["targetNames"] is System.Text.Json.Nodes.JsonArray names)
            {
                foreach (var item in names)
                {
                    string? name = null;
                    if (item is System.Text.Json.Nodes.JsonValue value)
                        value.TryGetValue(out name);
                    result.Add(string.IsNullOrEmpty(name) ? null : name);
                }
            }
            return result;
        }

        private Material VisitDefaultMaterial()
        {
            if (_defaultMaterial == null)
            {
                _defaultMaterial = new Material("Default");
                _content.Add(_defaultMaterial);
            }

            return _defaultMaterial;
        }

        private MeshTopology VisitTopology(PrimitiveType drawPrimitiveType)
        {
            switch (drawPrimitiveType)
            {
                case PrimitiveType.POINTS:
                    return MeshTopology.Points;
                case PrimitiveType.TRIANGLES:
                    return MeshTopology.TriangleList;
                case PrimitiveType.TRIANGLE_STRIP:
                    return MeshTopology.TriangleStrip;
                case PrimitiveType.TRIANGLE_FAN:
                    return MeshTopology.TriangleFan;
                case PrimitiveType.LINES:
                    return MeshTopology.LineList;
                case PrimitiveType.LINE_LOOP:
                    return MeshTopology.LineLoop;
                case PrimitiveType.LINE_STRIP:
                    return MeshTopology.LineStrip;
                default:
                    throw new NotImplementedException();
            }
        }
    }
}

