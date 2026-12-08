using System;
using System.Collections.Generic;
using System.Numerics;

namespace MeshTopologyToolkit.Operators
{
    public class ContentOperatorBase : IContentOperator
    {
        Dictionary<Texture, Texture> _visitedTextures = new Dictionary<Texture, Texture>();

        Dictionary<IMesh, IMesh> _visitedMeshes = new Dictionary<IMesh, IMesh>();

        Dictionary<Material, Material> _visitedMaterials = new Dictionary<Material, Material>();

        Dictionary<Skin, Skin> _visitedSkins = new Dictionary<Skin, Skin>();

        Dictionary<Node, Node> _visitedNodes = new Dictionary<Node, Node>();

        List<(MeshReference Result, Skin Source)> _pendingSkins = new List<(MeshReference, Skin)>();

        public ContentOperatorBase()
        {
        }

        /// <summary>
        /// Gets the result node for a source node that was already transformed, or the node itself if it was not visited.
        /// </summary>
        protected Node? MapNode(Node? source)
        {
            if (source == null)
                return null;
            return _visitedNodes.TryGetValue(source, out var result) ? result : source;
        }

        public FileContainer Transform(FileContainer container)
        {
            var result = new FileContainer() { FileToGltfTransform = container.FileToGltfTransform };
            foreach (var asset in container.Textures)
            {
                result.Add(Visit(asset));
            }

            foreach (var asset in container.Materials)
            {
                result.Add(Visit(asset));
            }

            foreach (var asset in container.Meshes)
            {
                result.Add(Visit(asset));
            }

            foreach (var asset in container.Scenes)
            {
                result.Add(Transform(asset));
            }

            // Skins refer to nodes, so they can only be resolved when all the scenes are transformed.
            foreach (var asset in container.Skins)
            {
                result.Add(Visit(asset));
            }

            foreach (var pending in _pendingSkins)
            {
                pending.Result.Skin = Visit(pending.Source);
                result.Add(pending.Result.Skin);
            }
            _pendingSkins.Clear();

            foreach (var asset in container.Animations)
            {
                result.Add(Transform(asset));
            }

            // Physics instances refer to nodes, so they are transformed after the scenes.
            var bodies = new Dictionary<(PhysicsModel, RigidBody), RigidBody>();
            var models = new Dictionary<PhysicsModel, PhysicsModel>();
            foreach (var asset in container.PhysicsModels)
            {
                var model = Transform(asset, bodies);
                models[asset] = model;
                result.Add(model);
            }

            foreach (var instance in container.PhysicsInstances)
            {
                if (!models.TryGetValue(instance.Model, out var model) || !bodies.TryGetValue((instance.Model, instance.Body), out var body))
                    continue;
                var target = MapNode(instance.Target);
                if (target != null)
                    result.Add(new InstanceRigidBody(model, body, target));
            }

            return result;
        }

        private PhysicsModel Transform(PhysicsModel model, Dictionary<(PhysicsModel, RigidBody), RigidBody> bodies)
        {
            var result = new PhysicsModel(model.Name);
            foreach (var body in model.RigidBodies)
            {
                var copy = new RigidBody(body.Name)
                {
                    Dynamic = body.Dynamic,
                    // Mass is a physical quantity: a transform moves and turns the body, it doesn't make it heavier.
                    Mass = body.Mass,
                };
                var massFrame = Transform(new TRSTransform(body.MassFrameTranslation, body.MassFrameRotation)).ToTRS();
                copy.MassFrameTranslation = massFrame.Translation;
                copy.MassFrameRotation = massFrame.Rotation;
                copy.Inertia = TransformInertia(body.Inertia, body.MassFrameRotation, massFrame.Rotation);
                foreach (var shape in body.Shapes)
                {
                    copy.Shapes.Add(new PhysicsShape
                    {
                        ConvexMesh = shape.ConvexMesh != null ? Visit(shape.ConvexMesh) : null,
                        Transform = Transform(shape.Transform),
                        Mass = shape.Mass,
                        Density = shape.Density,
                        Material = shape.Material,
                    });
                }
                bodies[(model, body)] = copy;
                result.RigidBodies.Add(copy);
            }
            return result;
        }

        /// <summary>
        /// Expresses the moments of inertia about the axes of the transformed mass frame.
        /// The moment about an axis stays the same physical quantity, so an operator that swaps or flips axes
        /// (like <see cref="SpaceTransformOperator"/>) moves the values to the matching axes. Scale does not change them.
        /// </summary>
        private Vector3? TransformInertia(Vector3? inertia, Quaternion oldFrame, Quaternion newFrame)
        {
            if (inertia == null)
                return null;

            // The linear part of the transform, found by transforming the unit vectors.
            Vector3 Map(Vector3 v) => Transform(new TRSTransform(v)).ToTRS().Translation;
            var x = Map(Vector3.UnitX);
            var y = Map(Vector3.UnitY);
            var z = Map(Vector3.UnitZ);
            var linear = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
            if (!Matrix4x4.Invert(linear, out var inverse))
                return inertia;

            var value = inertia.Value;
            var oldAxes = new[] { Vector3.Transform(Vector3.UnitX, oldFrame), Vector3.Transform(Vector3.UnitY, oldFrame), Vector3.Transform(Vector3.UnitZ, oldFrame) };
            var moments = new[] { value.X, value.Y, value.Z };
            var result = new float[3];
            var newAxes = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
            for (int j = 0; j < 3; ++j)
            {
                // The new axis, as a direction of the old space.
                var axis = Vector3.TransformNormal(Vector3.Transform(newAxes[j], newFrame), inverse);
                var length = axis.Length();
                if (!(length > 1e-6f))
                    return inertia;
                axis /= length;
                for (int k = 0; k < 3; ++k)
                {
                    var along = Vector3.Dot(axis, oldAxes[k]);
                    result[j] += moments[k] * along * along;
                }
            }
            return new Vector3(result[0], result[1], result[2]);
        }

        protected Skin Visit(Skin skin) => Visit(_visitedSkins, skin, Transform);

        public virtual Skin Transform(Skin skin)
        {
            var result = new Skin(skin.Name);
            foreach (var joint in skin.Joints)
            {
                result.Joints.Add(MapNode(joint)!);
            }
            foreach (var matrix in skin.InverseBindMatrices)
            {
                result.InverseBindMatrices.Add(TransformInverseBindMatrix(matrix));
            }
            result.Skeleton = MapNode(skin.Skeleton);
            return result;
        }

        protected virtual Matrix4x4 TransformInverseBindMatrix(Matrix4x4 matrix) => matrix;

        public virtual Animation Transform(Animation animation)
        {
            var result = new Animation(animation.Name);
            foreach (var track in animation.Tracks)
            {
                result.Tracks.Add(Transform(track));
            }
            return result;
        }

        public virtual AnimationTrack Transform(AnimationTrack track)
        {
            return new AnimationTrack(MapNode(track.Target), track.TargetName)
            {
                Translation = track.Translation,
                Rotation = track.Rotation,
                Scale = track.Scale,
                MorphWeights = track.MorphWeights,
            };
        }

        protected Texture Visit(Texture texture) => Visit(_visitedTextures, texture, Transform);

        protected IMesh Visit(IMesh mesh) => Visit(_visitedMeshes, mesh, Transform);

        protected Material Visit(Material material) => Visit(_visitedMaterials, material, Transform);

        private T Visit<T>(Dictionary<T, T> cache, T value, Func<T, T> transform)
        {
            if (value == null)
                return value;

            if (!cache.TryGetValue(value, out var result))
            {
                result = transform(value);
                cache.Add(value, result);
            }
            return result;

        }

        public virtual Texture Transform(Texture texture) => texture;

        public virtual Material Transform(Material material) => material;

        public virtual ITransform Transform(ITransform transform) => transform;

        public virtual MeshReference? Transform(MeshReference? meshReference)
        {
            if (meshReference == null)
                return null;
            var result = new MeshReference(Visit(meshReference.Mesh));
            foreach (var material in meshReference.Materials)
            {
                result.Materials.Add(Visit(material));
            }
            if (meshReference.Skin != null)
            {
                _pendingSkins.Add((result, meshReference.Skin));
            }
            return result;
        }

        public virtual IMesh Transform(IMesh mesh) => mesh;

        public virtual Node Transform(Node node)
        {
            var result = new Node();
            _visitedNodes[node] = result;
            result.Name = node.Name;
            result.Transform = Transform(node.Transform);
            result.Mesh = Transform(node.Mesh);
            result.MorphWeights = (float[]?)node.MorphWeights?.Clone();
            foreach (var child in node.Children)
            {
                result.AddChild(Transform(child));
            }
            return result;
        }

        public virtual Scene Transform(Scene scene)
        {
            var result = new Scene();
            _visitedNodes[scene] = result;
            result.Name = scene.Name;
            // The root can carry a transform and a mesh of its own, like any other node.
            result.Transform = Transform(scene.Transform);
            result.Mesh = Transform(scene.Mesh);
            result.MorphWeights = (float[]?)scene.MorphWeights?.Clone();
            foreach (var child in scene.Children)
            {
                result.AddChild(Transform(child));
            }
            return result;
        }
    }
}
