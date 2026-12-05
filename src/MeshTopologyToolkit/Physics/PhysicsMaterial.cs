namespace MeshTopologyToolkit
{
    /// <summary>
    /// Surface properties of a physics shape (COLLADA <c>physics_material</c>).
    /// </summary>
    public class PhysicsMaterial
    {
        public PhysicsMaterial(string? name = null)
        {
            Name = name;
        }

        public string? Name { get; set; }

        public float StaticFriction { get; set; } = 0.5f;

        public float DynamicFriction { get; set; } = 0.5f;

        /// <summary>Bounciness: 0 absorbs all energy of an impact, 1 keeps all of it.</summary>
        public float Restitution { get; set; }
    }
}
