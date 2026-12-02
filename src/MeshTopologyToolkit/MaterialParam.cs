namespace MeshTopologyToolkit
{
    public static class MaterialParam
    {
        public const string BaseColor = "BaseColor";
        public const string SpecularColor = "SpecularColor";
        public const string SpecularFactor = "SpecularFactor";
        public const string MetallicRoughness = "MetallicRoughness";
        public const string MetallicFactor = "MetallicFactor";
        public const string RoughnessFactor = "RoughnessFactor";
        public const string Normal = "Normal";
        public const string NormalScale = "NormalScale";
        public const string Occlusion = "Occlusion";
        public const string OcclusionStrength = "OcclusionStrength";
        public const string Emissive = "Emissive";
        public const string EmissiveStrength = "EmissiveStrength";
        /// <summary>Baked light texture that multiplies the base color. Usually paired with <see cref="Material.SetTexCoord"/> channel 1.</summary>
        public const string Lightmap = "Lightmap";
    }
}
