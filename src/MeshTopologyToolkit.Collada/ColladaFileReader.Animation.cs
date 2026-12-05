using System.Numerics;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    public partial class ColladaFileReader
    {
        private const float BezierSampleRate = 30f;

        /// <summary>The animation of a part of a node transform element (or of the morph weights of a controller): keys of one to sixteen values.</summary>
        private sealed class AnimChannel
        {
            public XElement Element = null!;
            public Node? Node;
            public int ElementIndex;
            public string? MorphControllerId;
            /// <summary>The slots of the transform element (or the morph targets) the values go to.</summary>
            public int[] Slots = Array.Empty<int>();
            public float[] Times = Array.Empty<float>();
            public float[][] Values = Array.Empty<float[]>();
            public string[] Interpolation = Array.Empty<string>();
            public float[]? InTangents;
            public float[]? OutTangents;
            public int TangentStride;

            public bool IsStep => Interpolation.Length > 0 && Interpolation.All(i => i == "STEP");
            public bool HasBezier => Interpolation.Any(i => i == "BEZIER");

            public float[] Sample(float time)
            {
                int n = Times.Length;
                if (n == 0)
                    return new float[Slots.Length];
                if (time <= Times[0])
                    return (float[])Values[0].Clone();
                if (time >= Times[n - 1])
                    return (float[])Values[n - 1].Clone();

                int k = Array.BinarySearch(Times, time);
                if (k >= 0)
                    return (float[])Values[k].Clone();
                k = ~k - 1;
                float t0 = Times[k], t1 = Times[k + 1];
                var a = Values[k];
                var b = Values[k + 1];
                var result = new float[a.Length];
                var mode = Interpolation.Length > k ? Interpolation[k] : "LINEAR";
                if (mode == "STEP")
                    return (float[])a.Clone();
                float s = (time - t0) / (t1 - t0);
                if (mode == "BEZIER" && InTangents != null && OutTangents != null && TangentStride >= 2 * a.Length)
                {
                    for (int c = 0; c < a.Length; ++c)
                        result[c] = SampleBezier(k, c, a[c], b[c], t0, t1, time);
                    return result;
                }
                for (int c = 0; c < a.Length; ++c)
                    result[c] = a[c] + (b[c] - a[c]) * s;
                return result;
            }

            private float SampleBezier(int k, int component, float v0, float v1, float t0, float t1, float time)
            {
                // Control points of the segment: the out tangent of the key, the in tangent of the next one (time and value pairs).
                float p1x = OutTangents![k * TangentStride + component * 2], p1y = OutTangents[k * TangentStride + component * 2 + 1];
                float p2x = InTangents![(k + 1) * TangentStride + component * 2], p2y = InTangents[(k + 1) * TangentStride + component * 2 + 1];
                float lo = 0f, hi = 1f;
                for (int i = 0; i < 24; ++i)
                {
                    float mid = (lo + hi) * 0.5f;
                    float x = Bezier(t0, p1x, p2x, t1, mid);
                    if (x < time) lo = mid; else hi = mid;
                }
                return Bezier(v0, p1y, p2y, v1, (lo + hi) * 0.5f);
            }

            private static float Bezier(float a, float b, float c, float d, float s)
            {
                float u = 1f - s;
                return u * u * u * a + 3f * u * u * s * b + 3f * u * s * s * c + s * s * s * d;
            }
        }

        private void ParseLibraryAnimations()
        {
            var channels = new List<AnimChannel>();
            foreach (var animation in _d.Library("library_animations", "animation"))
                CollectChannels(animation, channels, 0);
            if (channels.Count == 0)
                return;

            // Animation clips group the animations; without them everything is one animation.
            var clips = _d.Library("library_animation_clips", "animation_clip").ToList();
            var usedChannels = new HashSet<AnimChannel>();
            foreach (var clip in clips)
            {
                var members = new List<XElement>();
                foreach (var instance in clip.Elements(_d.N("instance_animation")))
                    if (_d.Find(instance) is XElement a)
                        members.Add(a);
                var clipChannels = channels.Where(c => members.Any(m => c.Element.Ancestors().Any(x => ReferenceEquals(x, m)))).ToList();
                if (clipChannels.Count == 0)
                    continue;
                foreach (var c in clipChannels)
                    usedChannels.Add(c);
                AddAnimation(ColladaDocument.Name(clip) ?? "animation", clipChannels);
            }

            var rest = channels.Where(c => !usedChannels.Contains(c)).ToList();
            if (rest.Count > 0)
                AddAnimation(clips.Count == 0 ? "animation" : "animation_unclipped", rest);
        }

        private void CollectChannels(XElement animation, List<AnimChannel> channels, int depth)
        {
            if (depth > 64)
                throw new FormatException("The animations are nested too deeply.");
            foreach (var channel in animation.Elements(_d.N("channel")))
            {
                var sampler = _d.Find(channel.Attribute("source")?.Value);
                var target = channel.Attribute("target")?.Value;
                if (sampler == null || sampler.Name.LocalName != "sampler" || string.IsNullOrEmpty(target))
                    continue;
                var parsed = TryReadChannel(channel, sampler, target!);
                if (parsed != null)
                    channels.Add(parsed);
            }
            foreach (var child in animation.Elements(_d.N("animation")))
                CollectChannels(child, channels, depth + 1);
        }

        private AnimChannel? TryReadChannel(XElement channelElement, XElement sampler, string target)
        {
            // "node/sid", "node/sid.X", "node/sid(3)(2)": the node, the transform element, and the part of it.
            int slash = target.IndexOf('/');
            if (slash <= 0)
                return null;
            var targetId = target.Substring(0, slash);
            var path = target.Substring(slash + 1);
            int cut = path.IndexOfAny(new[] { '.', '(' });
            var sidPath = cut >= 0 ? path.Substring(0, cut) : path;
            var member = cut >= 0 ? path.Substring(cut) : "";
            var sid = sidPath.Contains('/') ? sidPath.Substring(sidPath.LastIndexOf('/') + 1) : sidPath;

            XElement? Input(string semantic) => sampler.Elements(_d.N("input")).FirstOrDefault(i => i.Attribute("semantic")?.Value == semantic);
            var timeSource = _d.Find(Input("INPUT")?.Attribute("source")?.Value);
            var outputSource = _d.Find(Input("OUTPUT")?.Attribute("source")?.Value);
            if (timeSource == null || outputSource == null)
                return null;
            var times = ReadSource(timeSource).GetFloats();
            var output = ReadSource(outputSource);
            var outputValues = output.GetFloats();
            int components = Math.Max(1, output.Components);
            int keyCount = Math.Min(times.Length, outputValues.Length / components);
            if (keyCount == 0)
                return null;

            var channel = new AnimChannel { Element = channelElement };
            channel.Times = times.Take(keyCount).ToArray();
            channel.Values = new float[keyCount][];
            for (int k = 0; k < keyCount; ++k)
            {
                channel.Values[k] = new float[components];
                Array.Copy(outputValues, k * components, channel.Values[k], 0, components);
            }
            var interpolation = _d.Find(Input("INTERPOLATION")?.Attribute("source")?.Value);
            channel.Interpolation = interpolation != null ? ReadSource(interpolation).GetNames() : Array.Empty<string>();
            if (channel.Interpolation.Any(i => i == "BEZIER"))
            {
                var inTangent = _d.Find(Input("IN_TANGENT")?.Attribute("source")?.Value);
                var outTangent = _d.Find(Input("OUT_TANGENT")?.Attribute("source")?.Value);
                if (inTangent != null && outTangent != null)
                {
                    var a = ReadSource(inTangent);
                    var b = ReadSource(outTangent);
                    channel.InTangents = a.GetFloats();
                    channel.OutTangents = b.GetFloats();
                    channel.TangentStride = a.Components;
                    if (b.Components != a.Components || a.Components < 2 * components || channel.InTangents.Length < keyCount * a.Components || channel.OutTangents.Length < keyCount * a.Components)
                    {
                        channel.InTangents = null;
                        channel.OutTangents = null;
                    }
                }
            }

            var targetElement = _d.Find("#" + targetId);
            if (targetElement == null)
                return null;

            // Morph weights: the target is a controller; the member selects one weight, or all of them.
            if (targetElement.Name.LocalName == "controller")
            {
                channel.MorphControllerId = targetId;
                var indices = ParseMemberIndices(member);
                channel.Slots = indices.Length > 0 ? new[] { indices[0] } : Enumerable.Range(0, components).ToArray();
                return channel;
            }

            if (targetElement.Name.LocalName != "node" || !_nodes.TryGetValue(targetElement, out var node) || !_stacks.TryGetValue(targetElement, out var stack))
                return null;
            int elementIndex = stack.FindIndex(e => e.Sid == sid);
            if (elementIndex < 0)
                return null;
            var element = stack[elementIndex];
            channel.Node = node;
            channel.ElementIndex = elementIndex;
            channel.Slots = GetSlots(element.Kind, member, components);
            if (channel.Slots.Length == 0)
                return null;
            return channel;
        }

        private static int[] ParseMemberIndices(string member)
        {
            var result = new List<int>();
            int i = 0;
            while ((i = member.IndexOf('(', i)) >= 0)
            {
                int end = member.IndexOf(')', i);
                if (end < 0)
                    break;
                result.Add(ColladaDocument.ParseInt(member.Substring(i + 1, end - i - 1)));
                i = end + 1;
            }
            return result.ToArray();
        }

        /// <summary>The values of a transform element an animated target covers.</summary>
        private static int[] GetSlots(string kind, string member, int components)
        {
            int count;
            switch (kind)
            {
                case "matrix": count = 16; break;
                case "rotate": count = 4; break;
                case "translate":
                case "scale": count = 3; break;
                case "lookat": count = 9; break;
                default: return Array.Empty<int>();
            }

            if (member.StartsWith("(", StringComparison.Ordinal))
            {
                var indices = ParseMemberIndices(member);
                if (kind == "matrix" && indices.Length == 2)
                    return new[] { indices[0] * 4 + indices[1] };
                if (indices.Length == 1)
                    return new[] { indices[0] };
                return Array.Empty<int>();
            }
            if (member.StartsWith(".", StringComparison.Ordinal))
            {
                switch (member.Substring(1))
                {
                    case "X": return new[] { 0 };
                    case "Y": return new[] { 1 };
                    case "Z": return new[] { 2 };
                    case "W":
                    case "ANGLE": return new[] { kind == "rotate" ? 3 : 3 };
                    default: return Array.Empty<int>();
                }
            }
            return Enumerable.Range(0, Math.Min(count, components)).ToArray();
        }

        private void AddAnimation(string name, List<AnimChannel> channels)
        {
            var animation = new Animation(name);

            foreach (var group in channels.Where(c => c.Node != null).GroupBy(c => c.Node!))
            {
                var track = BuildTransformTrack(group.Key, group.ToList());
                if (track != null)
                    animation.Tracks.Add(track);
            }
            foreach (var group in channels.Where(c => c.MorphControllerId != null).GroupBy(c => c.MorphControllerId!))
            {
                if (!_morphNodes.TryGetValue(group.Key, out var node) || node.MorphWeights == null)
                    continue;
                var track = new AnimationTrack(node, node.Name) { MorphWeights = BuildMorphCurve(node.MorphWeights, group.ToList()) };
                animation.Tracks.Add(track);
            }

            if (animation.Tracks.Count > 0)
                _content.Add(animation);
        }

        /// <summary>The key times of the channels, and, for Bezier segments, samples in between so the curve survives as linear keys.</summary>
        private static List<float> CollectTimes(IEnumerable<AnimChannel> channels)
        {
            var all = new SortedSet<float>();
            foreach (var channel in channels)
            {
                for (int k = 0; k < channel.Times.Length; ++k)
                {
                    all.Add(channel.Times[k]);
                    if (k + 1 < channel.Times.Length && k < channel.Interpolation.Length && channel.Interpolation[k] == "BEZIER" && channel.InTangents != null)
                    {
                        float dt = channel.Times[k + 1] - channel.Times[k];
                        int steps = (int)Math.Ceiling(dt * BezierSampleRate);
                        for (int s = 1; s < steps; ++s)
                            all.Add(channel.Times[k] + dt * s / steps);
                    }
                }
            }
            var result = new List<float>();
            foreach (var t in all)
                if (result.Count == 0 || t - result[result.Count - 1] > 1e-6f)
                    result.Add(t);
            return result;
        }

        private AnimationTrack? BuildTransformTrack(Node node, List<AnimChannel> channels)
        {
            var element = _nodes.First(p => ReferenceEquals(p.Value, node)).Key;
            var stack = _stacks[element];
            var times = CollectTimes(channels);
            if (times.Count == 0)
                return null;

            var translations = new List<Vector3>(times.Count);
            var rotations = new List<Quaternion>(times.Count);
            var scales = new List<Vector3>(times.Count);
            var previous = Quaternion.Identity;
            var values = new float[stack.Count][];
            foreach (var time in times)
            {
                for (int i = 0; i < stack.Count; ++i)
                    values[i] = (float[])stack[i].Values.Clone();
                foreach (var channel in channels)
                {
                    var sample = channel.Sample(time);
                    var target = values[channel.ElementIndex];
                    for (int s = 0; s < channel.Slots.Length && s < sample.Length; ++s)
                        if (channel.Slots[s] < target.Length)
                            target[channel.Slots[s]] = sample[s];
                }
                var matrix = Compose(stack, values);
                if (!Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var translation))
                {
                    translation = new Vector3(matrix.M41, matrix.M42, matrix.M43);
                    scale = Vector3.One;
                    rotation = previous;
                }
                rotation = Quaternion.Normalize(rotation);
                if (translations.Count > 0 && Quaternion.Dot(previous, rotation) < 0)
                    rotation = new Quaternion(-rotation.X, -rotation.Y, -rotation.Z, -rotation.W);
                previous = rotation;
                translations.Add(translation);
                rotations.Add(rotation);
                scales.Add(scale);
            }

            var rest = node.Transform.ToTRS();
            var interpolation = channels.All(c => c.IsStep) ? AnimationInterpolation.Step : AnimationInterpolation.Linear;
            var track = new AnimationTrack(node, node.Name);

            // A part of the transform that does not move and equals the node's own transform is left out.
            if (translations.Any(t => Vector3.DistanceSquared(t, translations[0]) > 1e-12f) || Vector3.DistanceSquared(translations[0], rest.Translation) > 1e-10f)
            {
                var curve = AnimationCurve.CreateVector3(interpolation);
                for (int i = 0; i < times.Count; ++i)
                    curve.Add(times[i], translations[i]);
                track.Translation = curve;
            }
            if (rotations.Any(r => MathF.Abs(Quaternion.Dot(r, rotations[0])) < 1f - 1e-7f) || MathF.Abs(Quaternion.Dot(rotations[0], rest.Rotation)) < 1f - 1e-7f)
            {
                var curve = AnimationCurve.CreateQuaternion(interpolation);
                for (int i = 0; i < times.Count; ++i)
                    curve.Add(times[i], rotations[i]);
                track.Rotation = curve;
            }
            if (scales.Any(s => Vector3.DistanceSquared(s, scales[0]) > 1e-12f) || Vector3.DistanceSquared(scales[0], rest.Scale) > 1e-10f)
            {
                var curve = AnimationCurve.CreateVector3(interpolation);
                for (int i = 0; i < times.Count; ++i)
                    curve.Add(times[i], scales[i]);
                track.Scale = curve;
            }
            return track.Translation != null || track.Rotation != null || track.Scale != null ? track : null;
        }

        private static MorphWeightCurve BuildMorphCurve(float[] defaults, List<AnimChannel> channels)
        {
            var curve = new MorphWeightCurve { Interpolation = channels.All(c => c.IsStep) ? AnimationInterpolation.Step : AnimationInterpolation.Linear };
            foreach (var time in CollectTimes(channels))
            {
                var weights = (float[])defaults.Clone();
                foreach (var channel in channels)
                {
                    var sample = channel.Sample(time);
                    for (int s = 0; s < channel.Slots.Length && s < sample.Length; ++s)
                        if (channel.Slots[s] < weights.Length)
                            weights[channel.Slots[s]] = sample[s];
                }
                curve.Add(time, weights);
            }
            return curve;
        }
    }
}
