using System.Numerics;
using MeshTopologyToolkit.Operators;

namespace MeshTopologyToolkit.Tests;

public class PhysicsTypesTests
{
    private static FileContainer BuildContainer(out Node node, out RigidBody body, out PhysicsModel model)
    {
        var container = new FileContainer();
        var scene = new Scene("scene");
        node = new Node("crate");
        scene.AddChild(node);
        container.Add(scene);

        body = new RigidBody("crate")
        {
            Mass = 4,
            MassFrameTranslation = new Vector3(1, 2, 3),
        };
        body.Shapes.Add(new PhysicsShape
        {
            ConvexMesh = Shapes.BuildBox(),
            Transform = new TRSTransform(new Vector3(4, 5, 6)),
            Material = new PhysicsMaterial("wood"),
        });
        model = new PhysicsModel("model");
        model.RigidBodies.Add(body);
        container.Add(model);
        container.Add(new InstanceRigidBody(model, body, node));
        return container;
    }

    [Fact]
    public void ContainerKeepsPhysicsModels()
    {
        var container = BuildContainer(out var node, out var body, out var model);
        Assert.Same(model, Assert.Single(container.PhysicsModels));
        var instance = Assert.Single(container.PhysicsInstances);
        Assert.Same(node, instance.Target);
        Assert.Same(body, instance.Body);
        Assert.False(container.Add(model));
    }

    [Fact]
    public void AddingAnInstanceAddsItsModel()
    {
        var container = new FileContainer();
        var node = new Node("n");
        var model = new PhysicsModel("m");
        var body = new RigidBody("b");
        model.RigidBodies.Add(body);
        container.Add(new InstanceRigidBody(model, body, node));
        Assert.Same(model, Assert.Single(container.PhysicsModels));
    }

    [Fact]
    public void MergeOperatorDropsPhysics()
    {
        var container = BuildContainer(out var node, out _, out _);
        node.Mesh = new MeshReference(Shapes.BuildBox());
        var merged = new MergeOperator().Transform(container);
        Assert.Empty(merged.PhysicsModels);
        Assert.Empty(merged.PhysicsInstances);
    }

    [Fact]
    public void OperatorKeepsPhysicsAndRemapsNodes()
    {
        var container = BuildContainer(out var node, out _, out _);
        var result = new ContentOperatorBase().Transform(container);

        var model = Assert.Single(result.PhysicsModels);
        Assert.Equal("model", model.Name);
        var body = Assert.Single(model.RigidBodies);
        Assert.Equal(4f, body.Mass);
        Assert.Equal("wood", Assert.Single(body.Shapes).Material!.Name);

        var instance = Assert.Single(result.PhysicsInstances);
        Assert.Same(model, instance.Model);
        Assert.Same(body, instance.Body);
        Assert.NotSame(node, instance.Target);
        Assert.Same(result.Scenes[0].Children[0], instance.Target);
    }

    private sealed class ScaleOperator : ContentOperatorBase
    {
        public override ITransform Transform(ITransform transform)
        {
            var trs = transform.ToTRS();
            return new TRSTransform(trs.Translation * 2, trs.Rotation, trs.Scale * 2);
        }
    }

    private sealed class RotateOperator : ContentOperatorBase
    {
        private readonly Quaternion _rotation;

        public RotateOperator(Quaternion rotation)
        {
            _rotation = rotation;
        }

        // A change of basis: positions are turned, rotations are conjugated.
        public override ITransform Transform(ITransform transform)
        {
            var trs = transform.ToTRS();
            return new TRSTransform(Vector3.Transform(trs.Translation, _rotation), _rotation * trs.Rotation * Quaternion.Inverse(_rotation), trs.Scale);
        }
    }

    [Fact]
    public void ScaleKeepsMassAndInertia()
    {
        var container = BuildContainer(out _, out var body, out _);
        body.Inertia = new Vector3(1, 2, 3);
        var result = new ScaleOperator().Transform(container);

        var copy = Assert.Single(Assert.Single(result.PhysicsModels).RigidBodies);
        Assert.Equal(4f, copy.Mass);
        Assert.Equal(new Vector3(1, 2, 3), copy.Inertia);
        Assert.Equal(new Vector3(2, 4, 6), copy.MassFrameTranslation);
    }

    [Fact]
    public void SwappingAxesMovesInertiaToTheMatchingAxes()
    {
        var container = BuildContainer(out _, out var body, out _);
        body.Inertia = new Vector3(1, 2, 3);
        // Y and Z swap places.
        var result = new SpaceTransformOperator(new SpaceTransform(SpaceTransform.XZY)).Transform(container);

        var copy = Assert.Single(Assert.Single(result.PhysicsModels).RigidBodies);
        Assert.Equal(4f, copy.Mass);
        var inertia = copy.Inertia!.Value;
        Assert.Equal(1f, inertia.X, 4);
        Assert.Equal(3f, inertia.Y, 4);
        Assert.Equal(2f, inertia.Z, 4);
    }

    [Fact]
    public void RotatingTheSpaceTurnsInertia()
    {
        var container = BuildContainer(out _, out var body, out _);
        body.Inertia = new Vector3(1, 2, 3);
        // A quarter turn about Z: the old Y axis becomes the new X axis.
        var result = new RotateOperator(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2)).Transform(container);

        var inertia = Assert.Single(Assert.Single(result.PhysicsModels).RigidBodies).Inertia!.Value;
        Assert.Equal(2f, inertia.X, 4);
        Assert.Equal(1f, inertia.Y, 4);
        Assert.Equal(3f, inertia.Z, 4);
    }

    [Fact]
    public void BodySharedByTwoModelsKeepsItsModel()
    {
        var container = BuildContainer(out var node, out var body, out var first);
        var second = new PhysicsModel("second");
        second.RigidBodies.Add(body);
        container.Add(second);
        var other = new Node("other");
        container.Scenes[0].AddChild(other);
        container.Add(new InstanceRigidBody(second, body, other));

        var result = new ContentOperatorBase().Transform(container);
        Assert.Equal(2, result.PhysicsInstances.Count);
        Assert.All(result.PhysicsInstances, i => Assert.Contains(i.Body, i.Model.RigidBodies));
        Assert.NotSame(result.PhysicsInstances[0].Body, result.PhysicsInstances[1].Body);
    }

    [Fact]
    public void SpaceTransformMovesPhysicsData()
    {
        var container = BuildContainer(out _, out _, out _);
        // Y and Z swap places.
        var result = new SpaceTransformOperator(new SpaceTransform(SpaceTransform.XZY)).Transform(container);

        var body = Assert.Single(Assert.Single(result.PhysicsModels).RigidBodies);
        Assert.Equal(new Vector3(1, 3, 2), body.MassFrameTranslation);
        var shape = Assert.Single(body.Shapes);
        Assert.Equal(new Vector3(4, 6, 5), shape.Transform.ToTRS().Translation);
    }
}
