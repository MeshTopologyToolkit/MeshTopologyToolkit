using System.Collections.Generic;
using System.Numerics;

namespace MeshTopologyToolkit
{
    /// <summary>
    /// Rigid body made of collision shapes (COLLADA <c>rigid_body</c>). It is placed in the scene by an <see cref="InstanceRigidBody"/>.
    /// </summary>
    public class RigidBody
    {
        public RigidBody(string? name = null)
        {
            Name = name;
        }

        /// <summary>
        /// Name of the body, unique inside its <see cref="PhysicsModel"/> (COLLADA <c>sid</c>).
        /// </summary>
        public string? Name { get; set; }

        /// <summary>
        /// A dynamic body is moved by the simulation, a static one is not.
        /// </summary>
        public bool Dynamic { get; set; } = true;

        /// <summary>
        /// Total mass of the body. If null, the mass comes from the shapes.
        /// </summary>
        public float? Mass { get; set; }

        /// <summary>
        /// Position of the center of mass in the space of the body.
        /// </summary>
        public Vector3 MassFrameTranslation { get; set; }

        /// <summary>
        /// Orientation of the principal axes of inertia in the space of the body.
        /// </summary>
        public Quaternion MassFrameRotation { get; set; } = Quaternion.Identity;

        /// <summary>
        /// Moments of inertia along the axes of the mass frame. If null, they are computed from the shapes.
        /// Operators that turn or mirror the space move them to the matching axes, scale does not change them (nor <see cref="Mass"/>).
        /// </summary>
        public Vector3? Inertia { get; set; }

        public IList<PhysicsShape> Shapes { get; } = new List<PhysicsShape>();
    }
}
