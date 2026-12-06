using System.Numerics;
using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.Blend;

/// <summary>
/// Animation: the active action of every object and of every mesh's shape keys becomes tracks of one <see cref="Animation"/>.
/// Curves are baked to linear keys (Bezier segments are sampled once per frame). NLA strips, drivers and constraints are not evaluated.
/// </summary>
internal sealed partial class BlendSceneReader
{
    private const int StripTypeKeyframe = 0;
    private static readonly Regex BonePath = new Regex(@"^pose\.bones\[""(?<bone>.*)""\]\.(?<prop>\w+)$", RegexOptions.Compiled);
    private static readonly Regex KeyBlockPath = new Regex(@"^key_blocks\[""(?<name>.*)""\]\.value$", RegexOptions.Compiled);

    private sealed class PendingTrack
    {
        public float MinFrame;
        public Func<float, AnimationTrack?> Build = null!;
    }

    /// <summary>The curves of one animated thing (an object, a bone, ...), by property name and component.</summary>
    private sealed class Channels
    {
        public readonly Dictionary<(string Property, int Index), BlendFCurve> Curves = new Dictionary<(string, int), BlendFCurve>();

        public bool Has(string property) => Curves.Keys.Any(k => k.Property == property);

        public float Value(string property, int index, float frame, float fallback) =>
            Curves.TryGetValue((property, index), out var curve) ? curve.Evaluate(frame) : fallback;

        public SortedSet<float> Frames(params string[] properties)
        {
            var frames = new SortedSet<float>();
            foreach (var kv in Curves)
                if (properties.Contains(kv.Key.Property)) kv.Value.AddSampleFrames(frames);
            return frames;
        }
    }

    private readonly List<PendingTrack> _pendingTracks = new List<PendingTrack>();
    private float _framesPerSecond = 24f;
    private float _sceneStartFrame = 1f;
    private string? _firstActionName;
    private readonly HashSet<ulong> _actions = new HashSet<ulong>();

    private void ReadSceneTiming(BlendStruct scene)
    {
        var render = scene.StructAt(0, "r");
        if (!render.HasValue) return;
        var fps = render.Value.GetFloat("frs_sec");
        var baseValue = render.Value.GetFloat("frs_sec_base");
        if (fps > 0f) _framesPerSecond = fps / (baseValue > 0f ? baseValue : 1f);
        _sceneStartFrame = render.Value.GetInt("sfra");
    }

    private Animation? FinishAnimation(string sceneName)
    {
        if (_pendingTracks.Count == 0) return null;
        // Time zero is the start of the scene's frame range, or the first key when animation starts earlier.
        var origin = Math.Min(_sceneStartFrame, _pendingTracks.Min(p => p.MinFrame));
        var animation = new Animation(_actions.Count == 1 && _firstActionName != null ? _firstActionName : sceneName);
        foreach (var pending in _pendingTracks)
        {
            var track = pending.Build(origin);
            if (track != null) animation.Tracks.Add(track);
        }
        return animation.Tracks.Count == 0 ? null : animation;
    }

    private float Time(float frame, float origin) => (frame - origin) / _framesPerSecond;

    // ----- collecting curves -----

    private void ReadAnimations(Dictionary<ulong, BlendStruct> objects, Dictionary<ulong, Node> nodes, Dictionary<ulong, ArmatureInfo> armatures)
    {
        var doneMeshes = new HashSet<ulong>();
        foreach (var kv in objects)
        {
            var ob = kv.Value;
            var node = nodes[kv.Key];

            var curves = ReadCurves(ob.Deref("adt"));
            if (curves.Count > 0)
            {
                var objectChannels = new Channels();
                var boneChannels = new Dictionary<string, Channels>();
                foreach (var curve in curves)
                {
                    var bone = BonePath.Match(curve.Path);
                    if (bone.Success)
                    {
                        if (!boneChannels.TryGetValue(bone.Groups["bone"].Value, out var bc)) boneChannels[bone.Groups["bone"].Value] = bc = new Channels();
                        bc.Curves[(bone.Groups["prop"].Value, curve.Index)] = curve;
                    }
                    else
                    {
                        objectChannels.Curves[(curve.Path, curve.Index)] = curve;
                    }
                }
                if (objectChannels.Curves.Count > 0) AddObjectTrack(ob, node, objectChannels);
                if (armatures.TryGetValue(kv.Key, out var armature))
                    foreach (var bc in boneChannels)
                        if (armature.ByName.TryGetValue(bc.Key, out var index)) AddBoneTrack(armature.Bones[index], bc.Value);
            }

            if (ob.GetInt("type") == ObjectTypeMesh && node.Mesh != null)
            {
                var mesh = ob.Deref("data");
                if (mesh.HasValue && doneMeshes.Add(mesh.Value.Block.OldPointer))
                    AddShapeKeyTracks(mesh.Value, nodes.Values.Where(n => n.Mesh != null && ReferenceEquals(n.Mesh.Mesh, node.Mesh.Mesh)).ToList());
            }
        }
    }

    /// <summary>All F-curves that animate the ID of <paramref name="animData"/> in its active action (legacy action or layered action slot).</summary>
    private List<BlendFCurve> ReadCurves(BlendStruct? animData)
    {
        var result = new List<BlendFCurve>();
        var action = animData?.Deref("action");
        if (!action.HasValue) return result;

        var fcurves = new List<BlendStruct>();
        fcurves.AddRange(action.Value.List("curves")); // up to 4.3

        // 4.4+: layers -> strips -> keyframe data -> channelbag of the slot this ID uses -> F-curves.
        var slot = animData!.Value.GetInt("slot_handle");
        foreach (var layer in action.Value.DerefPointerArray(action.Value.GetInt("layer_array_num"), "layer_array"))
        {
            foreach (var strip in layer.DerefPointerArray(layer.GetInt("strip_array_num"), "strip_array"))
            {
                if (strip.GetInt("strip_type") != StripTypeKeyframe) continue;
                var data = action.Value.DerefPointerAt(strip.GetInt("data_index"), "strip_keyframe_data_array");
                if (!data.HasValue) continue;
                foreach (var bag in data.Value.DerefPointerArray(data.Value.GetInt("channelbag_array_num"), "channelbag_array"))
                {
                    if (bag.GetInt("slot_handle") != slot) continue;
                    fcurves.AddRange(bag.DerefPointerArray(bag.GetInt("fcurve_array_num"), "fcurve_array"));
                }
            }
        }

        foreach (var fcurve in fcurves)
        {
            var curve = BlendFCurve.Read(fcurve);
            if (curve != null) result.Add(curve);
        }
        if (result.Count > 0)
        {
            _actions.Add(action.Value.Block.OldPointer);
            _firstActionName ??= action.Value.IdName;
        }
        return result;
    }

    // ----- objects -----

    private void AddObjectTrack(BlendStruct ob, Node node, Channels channels)
    {
        var location = Vec3(ob.GetFloats("loc")) + Vec3(ob.GetFloats("dloc"));
        var scale = (ob.Has("scale") ? Vec3(ob.GetFloats("scale"), Vector3.One) : Vec3(ob.GetFloats("size"), Vector3.One)) * Vec3(ob.GetFloats("dscale"), Vector3.One);
        var rotationMode = ob.GetInt("rotmode");
        var euler = Vec3(ob.GetFloats("rot")) + Vec3(ob.GetFloats("drot"));
        var quaternion = ob.GetFloats("quat");
        var quaternionStatic = quaternion.Length == 4 ? new Quaternion(quaternion[1], quaternion[2], quaternion[3], quaternion[0]) : Quaternion.Identity;
        var rotationProperty = rotationMode == 0 ? "rotation_quaternion" : "rotation_euler";

        Vector3 Location(float f) => new Vector3(channels.Value("location", 0, f, location.X), channels.Value("location", 1, f, location.Y), channels.Value("location", 2, f, location.Z));
        Vector3 Scale(float f) => new Vector3(channels.Value("scale", 0, f, scale.X), channels.Value("scale", 1, f, scale.Y), channels.Value("scale", 2, f, scale.Z));
        Quaternion Rotation(float f)
        {
            if (rotationMode == 0)
            {
                var q = new Quaternion(
                    channels.Value(rotationProperty, 1, f, quaternionStatic.X), channels.Value(rotationProperty, 2, f, quaternionStatic.Y),
                    channels.Value(rotationProperty, 3, f, quaternionStatic.Z), channels.Value(rotationProperty, 0, f, quaternionStatic.W));
                return NormalizeOrIdentity(q);
            }
            if (rotationMode < 0) return ReadRotation(ob);
            return EulerToQuaternion(new Vector3(channels.Value(rotationProperty, 0, f, euler.X), channels.Value(rotationProperty, 1, f, euler.Y), channels.Value(rotationProperty, 2, f, euler.Z)), rotationMode);
        }

        var animated = channels.Frames("location", rotationProperty, "scale");
        if (animated.Count == 0) return;
        var minFrame = animated.Min;

        if (node.Transform is MatrixTransform)
        {
            // A parent inverse matrix is part of the node's transform: animate the whole combined matrix.
            var parentInverse = ToMatrix(ob.GetFloats("parentinv"));
            AddMatrixTrack(node, minFrame, animated, f =>
                new MatrixTransform(Matrix4x4.CreateScale(Scale(f)) * Matrix4x4.CreateFromQuaternion(Rotation(f)) * Matrix4x4.CreateTranslation(Location(f)) * parentInverse).ToTRS());
            return;
        }

        var hasLocation = channels.Has("location");
        var hasRotation = channels.Has(rotationProperty);
        var hasScale = channels.Has("scale");
        _pendingTracks.Add(new PendingTrack
        {
            MinFrame = minFrame,
            Build = origin =>
            {
                var track = new AnimationTrack(node);
                if (hasLocation)
                {
                    track.Translation = AnimationCurve.CreateVector3();
                    foreach (var f in channels.Frames("location")) track.Translation.Add(Time(f, origin), Location(f));
                }
                if (hasRotation)
                {
                    track.Rotation = AnimationCurve.CreateQuaternion();
                    var previous = Quaternion.Identity;
                    foreach (var f in channels.Frames(rotationProperty))
                    {
                        var q = Rotation(f);
                        if (track.Rotation.Keys.Count > 0 && Quaternion.Dot(previous, q) < 0f) q = Quaternion.Negate(q);
                        previous = q;
                        track.Rotation.Add(Time(f, origin), q);
                    }
                }
                if (hasScale)
                {
                    track.Scale = AnimationCurve.CreateVector3();
                    foreach (var f in channels.Frames("scale")) track.Scale.Add(Time(f, origin), Scale(f));
                }
                return track;
            },
        });
    }

    // ----- bones -----

    private void AddBoneTrack(BoneInfo bone, Channels channels)
    {
        var pose = bone.Pose;
        var location = pose.HasValue ? Vec3(pose.Value.GetFloats("loc")) : Vector3.Zero;
        var scale = pose.HasValue ? Vec3(pose.Value.GetFloats("size"), Vector3.One) : Vector3.One;
        var rotationMode = pose.HasValue ? pose.Value.GetInt("rotmode") : 0;
        var euler = pose.HasValue ? Vec3(pose.Value.GetFloats("eul")) : Vector3.Zero;
        var quat = pose.HasValue ? pose.Value.GetFloats("quat") : Array.Empty<float>();
        var quatStatic = quat.Length == 4 ? new Quaternion(quat[1], quat[2], quat[3], quat[0]) : Quaternion.Identity;
        var rotationProperty = rotationMode == 0 ? "rotation_quaternion" : "rotation_euler";

        Quaternion Rotation(float f)
        {
            if (rotationMode == 0)
                return NormalizeOrIdentity(new Quaternion(
                    channels.Value(rotationProperty, 1, f, quatStatic.X), channels.Value(rotationProperty, 2, f, quatStatic.Y),
                    channels.Value(rotationProperty, 3, f, quatStatic.Z), channels.Value(rotationProperty, 0, f, quatStatic.W)));
            if (rotationMode < 0) return pose.HasValue ? ReadRotation(pose.Value, "eul") : Quaternion.Identity;
            return EulerToQuaternion(new Vector3(channels.Value(rotationProperty, 0, f, euler.X), channels.Value(rotationProperty, 1, f, euler.Y), channels.Value(rotationProperty, 2, f, euler.Z)), rotationMode);
        }

        var frames = channels.Frames("location", rotationProperty, "scale");
        if (frames.Count == 0) return;
        AddMatrixTrack(bone.Node, frames.Min, frames, f =>
        {
            var basis = PoseBasis(
                new Vector3(channels.Value("location", 0, f, location.X), channels.Value("location", 1, f, location.Y), channels.Value("location", 2, f, location.Z)),
                Rotation(f),
                new Vector3(channels.Value("scale", 0, f, scale.X), channels.Value("scale", 1, f, scale.Y), channels.Value("scale", 2, f, scale.Z)));
            return new MatrixTransform(basis * bone.RestLocal).ToTRS();
        });
    }

    /// <summary>A track with translation, rotation and scale sampled together at the given frames.</summary>
    private void AddMatrixTrack(Node node, float minFrame, SortedSet<float> frames, Func<float, TRSTransform> evaluate)
    {
        var sampleFrames = frames.ToList();
        _pendingTracks.Add(new PendingTrack
        {
            MinFrame = minFrame,
            Build = origin =>
            {
                var track = new AnimationTrack(node)
                {
                    Translation = AnimationCurve.CreateVector3(),
                    Rotation = AnimationCurve.CreateQuaternion(),
                    Scale = AnimationCurve.CreateVector3(),
                };
                var previous = Quaternion.Identity;
                foreach (var f in sampleFrames)
                {
                    var trs = evaluate(f);
                    var q = trs.Rotation;
                    if (track.Rotation.Keys.Count > 0 && Quaternion.Dot(previous, q) < 0f) q = Quaternion.Negate(q);
                    previous = q;
                    var t = Time(f, origin);
                    track.Translation.Add(t, trs.Translation);
                    track.Rotation.Add(t, q);
                    track.Scale.Add(t, trs.Scale);
                }
                return track;
            },
        });
    }

    // ----- shape keys -----

    private void AddShapeKeyTracks(BlendStruct mesh, List<Node> targets)
    {
        if (targets.Count == 0 || !_morphs.TryGetValue(mesh.Block.OldPointer, out var infos)) return;
        var key = mesh.Deref("key");
        if (!key.HasValue) return;

        var channels = new Channels();
        foreach (var curve in ReadCurves(key.Value.Deref("adt")))
        {
            var match = KeyBlockPath.Match(curve.Path);
            if (match.Success) channels.Curves[(match.Groups["name"].Value, 0)] = curve;
        }
        if (channels.Curves.Count == 0) return;

        var frames = new SortedSet<float>();
        foreach (var curve in channels.Curves.Values) curve.AddSampleFrames(frames);
        var sampleFrames = frames.ToList();
        foreach (var target in targets)
        {
            _pendingTracks.Add(new PendingTrack
            {
                MinFrame = sampleFrames[0],
                Build = origin =>
                {
                    var track = new AnimationTrack(target) { MorphWeights = new MorphWeightCurve() };
                    foreach (var f in sampleFrames)
                        track.MorphWeights.Add(Time(f, origin), infos.Select(i => channels.Value(i.Name, 0, f, i.Value)).ToArray());
                    return track;
                },
            });
        }
    }
}
