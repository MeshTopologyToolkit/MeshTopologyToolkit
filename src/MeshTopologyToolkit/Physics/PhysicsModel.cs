using System.Collections.Generic;

namespace MeshTopologyToolkit
{
    /// <summary>
    /// A set of rigid bodies (COLLADA <c>physics_model</c>).
    /// </summary>
    public class PhysicsModel
    {
        public PhysicsModel(string? name = null)
        {
            Name = name;
        }

        public string? Name { get; set; }

        public IList<RigidBody> RigidBodies { get; } = new List<RigidBody>();
    }
}
