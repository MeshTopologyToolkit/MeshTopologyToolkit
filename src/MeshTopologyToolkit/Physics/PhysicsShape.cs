namespace MeshTopologyToolkit
{
    /// <summary>
    /// Collision shape of a <see cref="RigidBody"/> (COLLADA <c>shape</c> with a <c>convex_mesh</c> geometry).
    /// </summary>
    public class PhysicsShape
    {
        /// <summary>
        /// Convex hull of the shape. The mesh is not part of the visual scene.
        /// </summary>
        public IMesh? ConvexMesh { get; set; }

        /// <summary>
        /// Transform of the shape relative to the rigid body.
        /// </summary>
        public ITransform Transform { get; set; } = TRSTransform.Identity;

        /// <summary>
        /// Mass of the shape. Mass and <see cref="Density"/> are alternatives.
        /// </summary>
        public float? Mass { get; set; }

        /// <summary>
        /// Density of the shape. Mass and <see cref="Density"/> are alternatives.
        /// </summary>
        public float? Density { get; set; }

        public PhysicsMaterial? Material { get; set; }
    }
}
