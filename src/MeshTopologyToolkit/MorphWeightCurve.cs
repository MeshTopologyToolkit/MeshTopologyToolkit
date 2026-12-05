using System;
using System.Collections.Generic;

namespace MeshTopologyToolkit
{
    /// <summary>A set of morph target weights at a moment in time.</summary>
    public sealed class MorphWeightKey
    {
        public MorphWeightKey(float time, float[] weights)
        {
            Time = time;
            Weights = weights;
        }

        public float Time { get; set; }

        /// <summary>One weight per morph target of the mesh.</summary>
        public float[] Weights { get; }
    }

    /// <summary>
    /// The weights of all morph targets of a node's mesh over time. Keys are expected to be sorted by time.
    /// (<see cref="AnimationCurve{T}"/> only holds value types, and a glTF weights channel has one sampler for all the targets of a mesh.)
    /// </summary>
    public sealed class MorphWeightCurve
    {
        /// <summary>Step or Linear; cubic spline curves are not supported and evaluate as linear.</summary>
        public AnimationInterpolation Interpolation { get; set; } = AnimationInterpolation.Linear;

        public List<MorphWeightKey> Keys { get; } = new List<MorphWeightKey>();

        public float StartTime => Keys.Count > 0 ? Keys[0].Time : 0.0f;

        public float EndTime => Keys.Count > 0 ? Keys[Keys.Count - 1].Time : 0.0f;

        /// <summary>The number of weights of the first key, 0 for an empty curve.</summary>
        public int WeightCount => Keys.Count > 0 ? Keys[0].Weights.Length : 0;

        public MorphWeightCurve Add(float time, params float[] weights)
        {
            Keys.Add(new MorphWeightKey(time, weights));
            return this;
        }

        /// <summary>Evaluates the curve into <paramref name="destination"/>; times outside the key range are clamped. Weights the destination has no room for are dropped, extra room is zeroed.</summary>
        public void Evaluate(float time, Span<float> destination)
        {
            destination.Clear();
            if (Keys.Count == 0)
                return;

            var first = Keys[0];
            var last = Keys[Keys.Count - 1];
            if (Keys.Count == 1 || time <= first.Time)
            {
                Copy(first.Weights, destination);
                return;
            }
            if (time >= last.Time)
            {
                Copy(last.Weights, destination);
                return;
            }

            int lo = 0, hi = Keys.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (Keys[mid].Time <= time)
                    lo = mid;
                else
                    hi = mid;
            }

            var a = Keys[lo];
            var b = Keys[hi];
            if (Interpolation == AnimationInterpolation.Step)
            {
                Copy(a.Weights, destination);
                return;
            }

            float t = (time - a.Time) / (b.Time - a.Time);
            int count = Math.Min(destination.Length, Math.Min(a.Weights.Length, b.Weights.Length));
            for (int i = 0; i < count; ++i)
                destination[i] = a.Weights[i] + (b.Weights[i] - a.Weights[i]) * t;
        }

        private static void Copy(float[] source, Span<float> destination)
        {
            int count = Math.Min(destination.Length, source.Length);
            for (int i = 0; i < count; ++i)
                destination[i] = source[i];
        }
    }
}
