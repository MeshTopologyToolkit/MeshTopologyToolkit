using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>The 9-slice logic of the trims: how far a surface of a given size is stretched on a trim and where it is cut at the bevels.</summary>
    public static class TrimSlicer
    {
        /// <summary>
        /// Splits a surface of <paramref name="requestedSize"/> (in UV units) over a trim of <paramref name="actualSize"/> into two parts
        /// so that the bevels of the trim end up at the borders of the surface. Returns the shares of the two parts; (1, 0) means no split is needed.
        /// </summary>
        public static (float, float) GetSliceFactors(float requestedSize, float actualSize, float bevelSize, float maxDeviation)
        {
            var scale = requestedSize / actualSize;
            if (scale < 0)
                scale = 1.0f / scale;

            var deviation = MathF.Abs(1.0f - scale) * 100.0f;
            if (deviation < maxDeviation)
                return (1.0f, 0.0f);

            if (requestedSize < actualSize)
            {
                var bevelFactor = MathF.Min(2.0f * bevelSize / requestedSize, 0.5f);
                return (1.0f - bevelFactor, bevelFactor);
            }
            else
            {
                var fullWidthA = Math.Max(actualSize - 2.0f * bevelSize, bevelSize);
                var fullWidthB = requestedSize - fullWidthA;
                return (fullWidthA / requestedSize, fullWidthB / requestedSize);
            }
        }
    }

    /// <summary>Piecewise linear mapping of a coordinate along one axis of a chart to a coordinate of the trim texture.</summary>
    internal sealed class AxisMap
    {
        private readonly float _length;
        private readonly float _start;
        private readonly float _end;
        private readonly float _slope;
        private readonly bool _stretch;

        /// <summary>The position where the chart is cut, or a negative value when there is no cut.</summary>
        public float Break { get; }

        public static AxisMap Stretch(float length, float start, float end) => new AxisMap(length, start, end, 0, true, -1);

        public static AxisMap Linear(float start, float slope) => new AxisMap(1, start, start, slope, false, -1);

        public static AxisMap Sliced(float length, float start, float end, float slope, float breakAt) => new AxisMap(length, start, end, slope, false, breakAt);

        private AxisMap(float length, float start, float end, float slope, bool stretch, float breakAt)
        {
            _length = length;
            _start = start;
            _end = end;
            _slope = slope;
            _stretch = stretch;
            Break = breakAt;
        }

        /// <param name="side">0 for the part before the cut, 1 for the part after it.</param>
        public float Evaluate(float x, int side)
        {
            if (_stretch)
                return _start + (_end - _start) * (x / _length);
            if (Break < 0)
                return _start + _slope * x;
            return side == 0 ? _start + _slope * x : _end - _slope * (_length - x);
        }
    }
}
