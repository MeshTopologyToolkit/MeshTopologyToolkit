namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Settings of the automatic detection of surfaces and their mapping to trims.</summary>
    public class UnwrapOptions
    {
        /// <summary>Faces whose normals differ from the normal of the chart by less than this angle (degrees) belong to one flat chart.</summary>
        public float PlanarAngle { get; set; } = 5.0f;

        /// <summary>Neighbouring facets are merged into a curved band only when the angle (degrees) across every shared edge is below this value.</summary>
        public float BandAngle { get; set; } = 35.0f;

        /// <summary>All the normals of a curved band have to be this close (degrees) to perpendicular to the band axis.</summary>
        public float BandAxisTolerance { get; set; } = 8.0f;

        /// <summary>Only narrow facets (short side divided by long side below this value) are merged into curved bands. This keeps big flat faces apart from rounded edges.</summary>
        public float BandMaxAspect { get; set; } = 0.5f;

        /// <summary>Max deviation from the trim scale in percents before a chart is cut at the bevels.</summary>
        public float MaxDeviation { get; set; } = 10.0f;

        /// <summary>Paint every chart with its own color in the vertex colors (for inspection).</summary>
        public bool PaintCharts { get; set; }

        /// <summary>Generate tangents for the result.</summary>
        public bool GenerateTangents { get; set; } = true;
    }
}
