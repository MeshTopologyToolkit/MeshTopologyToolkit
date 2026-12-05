using System.Numerics;
using static MeshTopologyToolkit.Bsp.SourceMdlReader;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Reads the sequences of a Source model as clips: for every sequence the first blend (an animation) is decoded into a translation and a rotation
/// curve per bone. The animation data is in the .mdl, in the sections of long animations, or in the .ani file next to the model; sequences of the
/// models it includes (the shared player animations) are added too, their bones matched to the skeleton by name.
/// Additive (delta) animations and the frame-by-frame storage are listed as sequences but get no clip.
/// </summary>
internal static class SourceAnimations
{
    private const int AnimDescSize = 100;
    private const int SeqDescSize = 212;
    private const int EventSize = 80;
    private const int FlagLooping = 0x0001;
    private const int FlagDelta = 0x0004;
    private const int FlagAllZeros = 0x0020;
    private const int FlagFrameAnim = 0x0040;

    private const int AnimRawPos = 0x01, AnimRawRot = 0x02, AnimPos = 0x04, AnimRot = 0x08, AnimDelta = 0x10, AnimRawRot2 = 0x20;

    private sealed class ModelSource
    {
        public byte[] Data = Array.Empty<byte>();
        public List<SourceBone> Bones = new List<SourceBone>();
        public Func<byte[]?> Ani = () => null;
        public byte[]? LoadedAni;
        public bool AniLoaded;
        public readonly Dictionary<int, List<BoneCurves>?> Decoded = new Dictionary<int, List<BoneCurves>?>();
        public readonly Dictionary<(int, int), List<Entry>> Chains = new Dictionary<(int, int), List<Entry>>();

        public byte[]? GetAni()
        {
            if (!AniLoaded)
            {
                AniLoaded = true;
                LoadedAni = Ani();
            }
            return LoadedAni;
        }
    }

    private sealed class BoneCurves
    {
        public int MainBone;
        public AnimationCurve<Vector3>? Translation;
        public AnimationCurve<Quaternion>? Rotation;
    }

    /// <summary>One bone's data in a chain of mstudioanim_t.</summary>
    private struct Entry
    {
        public int Bone, Flags, Data;
    }

    public static void Read(byte[] main, List<SourceBone> mainBones, GameModelReadOptions options, SourceFiles files, FileContainer content, GameModel result, string stem)
    {
        var mainIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < mainBones.Count; ++i) mainIndex[mainBones[i].Name] = i;

        var sequences = new List<GameModelSequence>();
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ReadSource(ModelSource source, int depth)
        {
            ReadSequences(source, mainBones, mainIndex, options, content, sequences, usedNames);
            if (depth >= 2 || !options.IncludeSharedAnimations) return;

            var d = source.Data;
            int count = I32(d, 336), index = I32(d, 340);
            if (count <= 0 || count > 64 || index <= 0 || (long)index + (long)count * 8 > d.Length) return;
            for (int i = 0; i < count; ++i)
            {
                var path = Str(d, index + i * 8 + I32(d, index + i * 8 + 4)).Replace('\\', '/');
                if (path.Length == 0 || !visited.Add(path)) continue;
                var data = files.Find(path);
                if (data == null || !IsSource(data)) continue;
                var aniPath = path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) ? path.Substring(0, path.Length - 4) + ".ani" : path + ".ani";
                ReadSource(new ModelSource { Data = data, Bones = ReadBones(data), Ani = () => files.Find(aniPath) }, depth + 1);
            }
        }

        ReadSource(new ModelSource { Data = main, Bones = mainBones, Ani = () => files.Neighbour(stem + ".ani") }, 0);
        result.Sequences = sequences;
    }

    private static void ReadSequences(ModelSource source, List<SourceBone> mainBones, Dictionary<string, int> mainIndex, GameModelReadOptions options,
        FileContainer content, List<GameModelSequence> sequences, HashSet<string> usedNames)
    {
        var d = source.Data;
        int numSeq = I32(d, 188), seqIndex = I32(d, 192), numAnim = I32(d, 180), animIndex = I32(d, 184);
        if (numSeq <= 0 || numSeq > 16384 || numAnim < 0 || numAnim > 32768) return;
        if ((long)seqIndex + (long)numSeq * SeqDescSize > d.Length || (long)animIndex + (long)numAnim * AnimDescSize > d.Length) return;

        var map = source.Bones.Select(b => mainIndex.TryGetValue(b.Name, out var i) ? i : -1).ToArray();

        for (int s = 0; s < numSeq; ++s)
        {
            var so = seqIndex + s * SeqDescSize;
            var label = Str(d, so + I32(d, so + 4));
            if (label.Length == 0) label = "sequence" + s;
            var flags = I32(d, so + 12);

            // The first blend of the sequence is its animation.
            int blendIndex = I32(d, so + 60);
            int anim = blendIndex > 0 && blendIndex + 2 <= d.Length ? I16(d, so + blendIndex) : -1;
            if (anim < 0 || anim >= numAnim) continue;
            var ao = animIndex + anim * AnimDescSize;
            var fps = F32(d, ao + 8);
            if (!(fps > 0)) fps = 30f;
            var animFlags = I32(d, ao + 12);
            var numFrames = Math.Max(1, I32(d, ao + 16));

            var events = new List<GameModelEvent>();
            int numEvents = I32(d, so + 24), eventIndex = I32(d, so + 28);
            if (numEvents > 0 && numEvents < 1024 && eventIndex > 0 && (long)so + eventIndex + (long)numEvents * EventSize <= d.Length)
            {
                for (int e = 0; e < numEvents; ++e)
                {
                    var eo = so + eventIndex + e * EventSize;
                    events.Add(new GameModelEvent((int)MathF.Round(F32(d, eo) * (numFrames - 1)), I32(d, eo + 4), Str(d, eo + 12)));
                }
            }

            var name = label;
            for (int n = 2; !usedNames.Add(name); ++n) name = label + "_" + n;
            var sequence = new GameModelSequence(name, fps, numFrames, (flags & FlagLooping) != 0, 0, Vector3.Zero, events);
            sequences.Add(sequence);
            if (!options.IncludeAnimations || (flags & FlagDelta) != 0) continue;

            if (!source.Decoded.TryGetValue(anim, out var curves))
            {
                curves = DecodeAnimation(source, anim, map);
                source.Decoded[anim] = curves;
            }
            if (curves == null || curves.Count == 0) continue;

            var animation = new Animation(name);
            foreach (var bc in curves)
            {
                var node = mainBones[bc.MainBone].Node;
                animation.Tracks.Add(new AnimationTrack(node, node.Name) { Translation = bc.Translation, Rotation = bc.Rotation });
            }
            content.Add(animation);
            sequence.AnimationName = name;
        }
    }

    /// <summary>Decodes every frame of an animation into curves per bone. Null when the animation has no data of this kind (additive, all zeros, stored per frame).</summary>
    private static List<BoneCurves>? DecodeAnimation(ModelSource source, int anim, int[] map)
    {
        var d = source.Data;
        var ao = I32(d, 184) + anim * AnimDescSize;
        var fps = F32(d, ao + 8);
        if (!(fps > 0)) fps = 30f;
        var flags = I32(d, ao + 12);
        var numFrames = I32(d, ao + 16);
        if ((flags & (FlagDelta | FlagAllZeros | FlagFrameAnim)) != 0 || numFrames <= 0 || numFrames > 100000) return null;

        int block = I32(d, ao + 52), index = I32(d, ao + 56);
        int sectionIndex = I32(d, ao + 80), sectionFrames = I32(d, ao + 84);

        var translations = new Dictionary<int, Vector3[]>();
        var rotations = new Dictionary<int, Quaternion[]>();
        var hasTranslation = new HashSet<int>();
        var hasRotation = new HashSet<int>();

        for (int frame = 0; frame < numFrames; ++frame)
        {
            int dataBlock = block, dataIndex = index, localFrame = frame;
            if (sectionFrames != 0)
            {
                int section;
                if (numFrames > sectionFrames && frame == numFrames - 1)
                {
                    // The last frame of a long animation is stored on its own.
                    localFrame = 0;
                    section = numFrames / sectionFrames + 1;
                }
                else
                {
                    section = frame / sectionFrames;
                    localFrame = frame - section * sectionFrames;
                }
                var so = ao + sectionIndex + section * 8;
                if (sectionIndex <= 0 || so + 8 > d.Length) return null;
                dataBlock = I32(d, so);
                dataIndex = I32(d, so + 4);
            }

            byte[]? array;
            int start;
            if (dataBlock == 0)
            {
                array = d;
                start = ao + dataIndex;
            }
            else
            {
                array = source.GetAni();
                if (array == null) return null;
                int blocks = I32(d, 356);
                int blockEntry = blocks + dataBlock * 8;
                if (blocks <= 0 || dataBlock < 0 || dataBlock >= I32(d, 352) || blockEntry + 8 > d.Length) return null;
                start = I32(d, blockEntry) + dataIndex;
            }
            if (start <= 0 || start >= array.Length) return null;

            var key = (dataBlock, start);
            if (!source.Chains.TryGetValue(key, out var chain))
            {
                chain = ReadChain(array, start);
                source.Chains[key] = chain;
            }

            foreach (var entry in chain)
            {
                if (entry.Bone < 0 || entry.Bone >= source.Bones.Count || map[entry.Bone] < 0) continue;
                var bone = source.Bones[entry.Bone];
                bool hasRot = (entry.Flags & (AnimRawRot | AnimRawRot2 | AnimRot)) != 0;
                bool hasPos = (entry.Flags & (AnimRawPos | AnimPos)) != 0;
                if (!hasRot && !hasPos) continue;

                var mainBone = map[entry.Bone];
                if (!translations.TryGetValue(mainBone, out var ts))
                {
                    ts = new Vector3[numFrames];
                    rotations[mainBone] = new Quaternion[numFrames];
                    Array.Fill(ts, bone.Position);
                    Array.Fill(rotations[mainBone], bone.Rotation);
                    translations[mainBone] = ts;
                }
                if (hasRot)
                {
                    hasRotation.Add(mainBone);
                    rotations[mainBone][frame] = EvaluateRotation(array, entry, bone, localFrame);
                }
                if (hasPos)
                {
                    hasTranslation.Add(mainBone);
                    ts[frame] = EvaluatePosition(array, entry, bone, localFrame);
                }
            }
        }

        var result = new List<BoneCurves>();
        foreach (var pair in translations.OrderBy(p => p.Key))
        {
            var curves = new BoneCurves { MainBone = pair.Key };
            if (hasTranslation.Contains(pair.Key))
            {
                curves.Translation = AnimationCurve.CreateVector3();
                for (int f = 0; f < numFrames; ++f) curves.Translation.Add(f / fps, pair.Value[f]);
            }
            if (hasRotation.Contains(pair.Key))
            {
                curves.Rotation = AnimationCurve.CreateQuaternion();
                var previous = Quaternion.Identity;
                for (int f = 0; f < numFrames; ++f)
                {
                    var q = Quaternion.Normalize(rotations[pair.Key][f]);
                    if (f > 0 && Quaternion.Dot(previous, q) < 0) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
                    previous = q;
                    curves.Rotation.Add(f / fps, q);
                }
            }
            result.Add(curves);
        }
        return result;
    }

    /// <summary>Follows the nextoffset links of the mstudioanim_t that start at <paramref name="start"/>.</summary>
    private static List<Entry> ReadChain(byte[] a, int start)
    {
        var list = new List<Entry>();
        var p = start;
        for (int guard = 0; guard < 1024 && p + 4 <= a.Length; ++guard)
        {
            list.Add(new Entry { Bone = a[p], Flags = a[p + 1], Data = p + 4 });
            int next = I16(a, p + 2);
            if (next <= 0) break;
            p += next;
        }
        return list;
    }

    private static Quaternion EvaluateRotation(byte[] a, Entry e, SourceBone bone, int frame)
    {
        if ((e.Flags & AnimRot) != 0)
        {
            var angles = Vector3.Zero;
            for (int i = 0; i < 3; ++i)
            {
                var offset = I16(a, e.Data + i * 2);
                var value = offset > 0 ? Extract(a, e.Data + offset, frame, i == 0 ? bone.RotationScale.X : i == 1 ? bone.RotationScale.Y : bone.RotationScale.Z) : 0f;
                if (i == 0) angles.X = value; else if (i == 1) angles.Y = value; else angles.Z = value;
            }
            if ((e.Flags & AnimDelta) == 0) angles += bone.Angles;
            return AngleQuaternion(angles);
        }
        if ((e.Flags & AnimRawRot) != 0) return Quaternion48(a, e.Data);
        return Quaternion64(a, e.Data);
    }

    private static Vector3 EvaluatePosition(byte[] a, Entry e, SourceBone bone, int frame)
    {
        if ((e.Flags & AnimPos) != 0)
        {
            var at = e.Data + ((e.Flags & AnimRot) != 0 ? 6 : 0);
            var v = Vector3.Zero;
            for (int i = 0; i < 3; ++i)
            {
                var offset = I16(a, at + i * 2);
                var value = offset > 0 ? Extract(a, at + offset, frame, i == 0 ? bone.PositionScale.X : i == 1 ? bone.PositionScale.Y : bone.PositionScale.Z) : 0f;
                if (i == 0) v.X = value; else if (i == 1) v.Y = value; else v.Z = value;
            }
            if ((e.Flags & AnimDelta) == 0) v += bone.Position;
            return v;
        }
        var raw = e.Data + ((e.Flags & AnimRawRot) != 0 ? 6 : 0) + ((e.Flags & AnimRawRot2) != 0 ? 8 : 0);
        return new Vector3(Half(BitConverter.ToUInt16(a, raw)), Half(BitConverter.ToUInt16(a, raw + 2)), Half(BitConverter.ToUInt16(a, raw + 4)));
    }

    /// <summary>The run length encoded values of one channel (mstudioanimvalue_t): runs of (valid, total) followed by <c>valid</c> shorts.</summary>
    private static float Extract(byte[] a, int position, int frame, float scale)
    {
        int k = frame;
        int p = position;
        for (int guard = 0; guard < 4096; ++guard)
        {
            if (p + 2 > a.Length) return 0f;
            int valid = a[p], total = a[p + 1];
            if (total == 0) return 0f;
            if (total > k)
            {
                var index = valid > k ? k : valid - 1;
                if (index < 0 || p + 2 + index * 2 + 2 > a.Length) return 0f;
                return I16(a, p + 2 + index * 2) * scale;
            }
            k -= total;
            p += (valid + 1) * 2;
        }
        return 0f;
    }

    private static Quaternion Quaternion48(byte[] a, int o)
    {
        int x = BitConverter.ToUInt16(a, o), y = BitConverter.ToUInt16(a, o + 2), zw = BitConverter.ToUInt16(a, o + 4);
        int z = zw & 0x7FFF;
        float fx = (x - 32768) * (1f / 32768f), fy = (y - 32768) * (1f / 32768f), fz = (z - 16384) * (1f / 16384f);
        float w = MathF.Sqrt(MathF.Max(0f, 1f - fx * fx - fy * fy - fz * fz));
        return new Quaternion(fx, fy, fz, (zw & 0x8000) != 0 ? -w : w);
    }

    private static Quaternion Quaternion64(byte[] a, int o)
    {
        ulong v = BitConverter.ToUInt64(a, o);
        int x = (int)(v & 0x1FFFFF), y = (int)((v >> 21) & 0x1FFFFF), z = (int)((v >> 42) & 0x1FFFFF);
        float fx = (x - 1048576) * (1f / 1048576.5f), fy = (y - 1048576) * (1f / 1048576.5f), fz = (z - 1048576) * (1f / 1048576.5f);
        float w = MathF.Sqrt(MathF.Max(0f, 1f - fx * fx - fy * fy - fz * fz));
        return new Quaternion(fx, fy, fz, (v >> 63) != 0 ? -w : w);
    }

    /// <summary>IEEE half precision float.</summary>
    internal static float Half(ushort h)
    {
        int sign = (h >> 15) & 1, exponent = (h >> 10) & 0x1F, mantissa = h & 0x3FF;
        float value;
        if (exponent == 0) value = mantissa * (1f / 16777216f);
        else if (exponent == 31) value = mantissa == 0 ? float.PositiveInfinity : float.NaN;
        else value = (1f + mantissa / 1024f) * MathF.Pow(2f, exponent - 15);
        return sign != 0 ? -value : value;
    }
}
