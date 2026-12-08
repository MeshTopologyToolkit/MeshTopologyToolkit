using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MeshTopologyToolkit.Fbx
{
    internal sealed partial class FbxSceneReader
    {
        /// <summary>The blend shape channels of a geometry in file order (target i of the mesh is channel i) and their default weights.</summary>
        private sealed class GeometryMorphs
        {
            public readonly List<FbxObject> Channels = new List<FbxObject>();
            public float[] Defaults = Array.Empty<float>();
            /// <summary>The nodes that hold the mesh: they get the default weights and the animation tracks.</summary>
            public readonly List<Node> Nodes = new List<Node>();
        }

        private readonly Dictionary<FbxObject, GeometryMorphs> _morphs = new Dictionary<FbxObject, GeometryMorphs>();
        private readonly Dictionary<FbxObject, (GeometryMorphs Morphs, int Index)> _morphChannels = new Dictionary<FbxObject, (GeometryMorphs, int)>();

        /// <summary>
        /// Reads the blend shapes of a geometry (Deformer BlendShape -> Deformer BlendShapeChannel -> Geometry Shape) into <see cref="IMesh.MorphTargets"/>.
        /// The deltas follow the elements of the mesh's attributes: one position delta per control point, one normal delta per element of the normal layer.
        /// A channel with in-between shapes gives its full-weight shape. Values are taken as they are (a file can hold NaN: the consumer decides what to do with it).
        /// </summary>
        private void ReadBlendShapes(FbxObject geometry, FbxMeshData data)
        {
            var channels = new List<FbxObject>();
            foreach (var link in geometry.ChildLinks)
            {
                if (link.Property != null || !link.Child.Is("Deformer", "BlendShape"))
                    continue;
                foreach (var channelLink in link.Child.ChildLinks)
                    if (channelLink.Property == null && channelLink.Child.Is("Deformer", "BlendShapeChannel"))
                        channels.Add(channelLink.Child);
            }
            if (channels.Count == 0)
                return;

            var shapes = new List<FbxObject?>(channels.Count);
            foreach (var channel in channels)
                shapes.Add(FullWeightShape(channel));

            // Where each element of the normal layer comes from: its control point. Normal deltas are only needed when a shape has them.
            int[]? normalElementControlPoint = null;
            int normalElementCount = 0;
            if (shapes.Any(s => s?.Node.Child("Normals") != null)
                && data.Mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals)
                && data.Mesh.TryGetAttributeIndices(MeshAttributeKey.Normal, out var normalIndices))
            {
                normalElementCount = normals.Count;
                normalElementControlPoint = Enumerable.Repeat(-1, normalElementCount).ToArray();
                bool shared = false;
                for (int k = 0; k < normalIndices.Count && !shared; ++k)
                {
                    int element = normalIndices[k], controlPoint = data.CornerControlPoints[k];
                    if (normalElementControlPoint[element] < 0)
                        normalElementControlPoint[element] = controlPoint;
                    else if (normalElementControlPoint[element] != controlPoint)
                        shared = true;
                }
                if (shared)
                {
                    // An element used by several control points (indexed normals shared across a seam): one element per corner instead.
                    var perCorner = new ListMeshVertexAttribute<Vector3>(normalIndices.Count);
                    var identity = new List<int>(normalIndices.Count);
                    normalElementControlPoint = new int[normalIndices.Count];
                    for (int k = 0; k < normalIndices.Count; ++k)
                    {
                        perCorner.Add(normals[normalIndices[k]]);
                        identity.Add(k);
                        normalElementControlPoint[k] = data.CornerControlPoints[k];
                    }
                    data.Mesh.SetAttribute(MeshAttributeKey.Normal, perCorner, identity);
                    normalElementCount = perCorner.Count;
                }
            }

            var state = new GeometryMorphs { Defaults = new float[channels.Count] };
            for (int i = 0; i < channels.Count; ++i)
            {
                var target = new MorphTarget(channels[i].Name);
                var shape = shapes[i];
                if (shape != null)
                {
                    target.PositionDeltas = ReadDeltas(shape.Node, "Vertices", data.ControlPointCount, null);
                    if (normalElementControlPoint != null)
                        target.NormalDeltas = ReadDeltas(shape.Node, "Normals", normalElementCount, normalElementControlPoint);
                }
                data.Mesh.MorphTargets.Add(target);
                state.Channels.Add(channels[i]);
                state.Defaults[i] = (float)(channels[i].Props.GetDouble("DeformPercent", 0.0) / 100.0);
                _morphChannels[channels[i]] = (state, i);
            }
            _morphs[geometry] = state;
        }

        /// <summary>The shape of a channel at its full weight: the only one, or the one with the highest entry of FullWeights.</summary>
        private static FbxObject? FullWeightShape(FbxObject channel)
        {
            var shapes = channel.ChildLinks.Where(l => l.Property == null && l.Child.Is("Geometry", "Shape")).Select(l => l.Child).ToList();
            if (shapes.Count == 0)
                return null;
            if (shapes.Count == 1)
                return shapes[0];
            var fullWeights = channel.Node.Child("FullWeights")?.GetDoubles();
            if (fullWeights == null || fullWeights.Length != shapes.Count)
                return shapes[shapes.Count - 1];
            int best = 0;
            for (int i = 1; i < fullWeights.Length; ++i)
                if (fullWeights[i] > fullWeights[best])
                    best = i;
            return shapes[best];
        }

        /// <summary>
        /// The deltas of a shape (<c>Indexes</c> and 3 values each in <paramref name="valuesName"/>) as a dense list of <paramref name="count"/> vectors.
        /// With <paramref name="elementControlPoint"/> the shape's values belong to control points and are spread to the elements of the layer; null: the indices are the elements.
        /// Null when the shape has no such values.
        /// </summary>
        private static IMeshVertexAttribute<Vector3>? ReadDeltas(FbxNode shape, string valuesName, int count, int[]? elementControlPoint)
        {
            var values = shape.Child(valuesName)?.GetDoubles();
            var indexes = shape.Child("Indexes")?.GetInts();
            if (values == null || indexes == null)
                return null;

            int controlPoints = elementControlPoint == null ? count : (elementControlPoint.Length == 0 ? 0 : elementControlPoint.Max() + 1);
            var byControlPoint = new Vector3[Math.Max(controlPoints, 0)];
            int n = Math.Min(indexes.Length, values.Length / 3);
            for (int i = 0; i < n; ++i)
            {
                int index = indexes[i];
                if (index >= 0 && index < byControlPoint.Length)
                    byControlPoint[index] = new Vector3((float)values[i * 3], (float)values[i * 3 + 1], (float)values[i * 3 + 2]);
            }
            if (elementControlPoint == null)
                return new ListMeshVertexAttribute<Vector3>(byControlPoint);

            var result = new ListMeshVertexAttribute<Vector3>(count);
            for (int e = 0; e < count; ++e)
            {
                int controlPoint = elementControlPoint[e];
                result.Add(controlPoint >= 0 && controlPoint < byControlPoint.Length ? byControlPoint[controlPoint] : Vector3.Zero);
            }
            return result;
        }

        /// <summary>The animation of one blend shape channel in one animation layer (DeformPercent, 0 to 100).</summary>
        private sealed class MorphLayerChannel
        {
            public double Weight = 1.0;
            public bool Additive;
            public FbxCurve? Curve;
            public double Default;
        }

        private void AddMorphLayer(Dictionary<FbxObject, List<MorphLayerChannel>> layers, FbxObject channel, FbxObject curveNode, double weight, bool additive)
        {
            var layer = new MorphLayerChannel { Weight = weight, Additive = additive, Default = curveNode.Props.GetDouble("d|DeformPercent", 0.0) };
            var curveLink = curveNode.ChildLinks.FirstOrDefault(l => l.Child.Class == "AnimationCurve" && l.Property == "d|DeformPercent");
            if (curveLink != null)
                layer.Curve = curveLink.Child.Curve ?? FbxCurve.Read(curveLink.Child.Node, !_graph.Document.IsBinary && _graph.Document.EffectiveVersion >= 7200);
            if (!layers.TryGetValue(channel, out var list))
                layers[channel] = list = new List<MorphLayerChannel>();
            list.Add(layer);
        }

        private static double EvaluateMorph(List<MorphLayerChannel> layers, double baseValue, double time)
        {
            double value = baseValue;
            foreach (var layer in layers)
            {
                double layerValue = layer.Curve?.Evaluate(time) ?? layer.Default;
                value = layer.Additive ? value + layerValue * layer.Weight : value + (layerValue - value) * layer.Weight;
            }
            return value;
        }

        /// <summary>One track per node that holds a mesh with animated blend shape channels: the weights (0 to 1) of all its channels over time.</summary>
        private void AddMorphTracks(Animation animation, Dictionary<FbxObject, List<MorphLayerChannel>> layers)
        {
            foreach (var group in layers.Where(kv => _morphChannels.ContainsKey(kv.Key)).GroupBy(kv => _morphChannels[kv.Key].Morphs))
            {
                var morphs = group.Key;
                var animated = group.Select(kv => (Index: _morphChannels[kv.Key].Index, Layers: kv.Value)).ToList();
                var curves = animated.SelectMany(a => a.Layers).Select(l => l.Curve).Where(c => c != null).Select(c => c!).ToList();
                if (curves.Count == 0 || morphs.Nodes.Count == 0)
                    continue;

                // The same sampling as for transforms: the key times, extra samples where a segment is a spline, an extra key just before a step.
                bool allConstant = curves.All(c => c.IsAllConstant);
                var times = new SortedSet<double>();
                foreach (var curve in curves)
                    for (int i = 0; i < curve.KeyCount; ++i)
                        times.Add(curve.GetTime(i));
                if (!allConstant)
                {
                    var keyTimes = times.ToList();
                    for (int i = 0; i + 1 < keyTimes.Count; ++i)
                    {
                        double t0 = keyTimes[i], t1 = keyTimes[i + 1], dt = t1 - t0;
                        if (dt <= 1e-6)
                            continue;
                        if (curves.Any(c => c.IsCubicAt(t0)))
                        {
                            int subdivisions = Math.Min(Math.Max((int)Math.Ceiling(dt * 30.0), 1), 128);
                            for (int s = 1; s < subdivisions; ++s)
                                times.Add(t0 + dt * s / subdivisions);
                        }
                        if (dt > 2e-4 && curves.Any(c => c.IsConstantAt(t0)))
                            times.Add(t1 - 1e-4);
                    }
                }

                var curveOut = new MorphWeightCurve { Interpolation = allConstant ? AnimationInterpolation.Step : AnimationInterpolation.Linear };
                foreach (var time in times)
                {
                    var weights = (float[])morphs.Defaults.Clone();
                    foreach (var (index, channelLayers) in animated)
                        weights[index] = (float)(EvaluateMorph(channelLayers, morphs.Defaults[index] * 100.0, time) / 100.0);
                    curveOut.Add((float)time, weights);
                }

                foreach (var node in morphs.Nodes)
                    animation.Tracks.Add(new AnimationTrack(node, node.Name) { MorphWeights = curveOut });
            }
        }

        /// <summary>Puts the default weights of a geometry's channels on the node that holds its mesh, when any is not zero.</summary>
        private void ApplyMorphDefaults(FbxObject geometry, Node holder)
        {
            if (!_morphs.TryGetValue(geometry, out var state))
                return;
            state.Nodes.Add(holder);
            if (state.Defaults.Any(w => w != 0.0f))
                holder.MorphWeights = (float[])state.Defaults.Clone();
        }
    }
}
