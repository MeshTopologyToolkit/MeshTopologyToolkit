using System;

namespace MeshTopologyToolkit
{
    /// <summary>
    /// Binds a rigid body to a scene node: the node follows the body (COLLADA <c>instance_rigid_body</c>).
    /// </summary>
    public class InstanceRigidBody
    {
        public InstanceRigidBody(PhysicsModel model, RigidBody body, Node target)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Body = body ?? throw new ArgumentNullException(nameof(body));
            Target = target ?? throw new ArgumentNullException(nameof(target));
        }

        public PhysicsModel Model { get; }

        public RigidBody Body { get; }

        public Node Target { get; }
    }
}
