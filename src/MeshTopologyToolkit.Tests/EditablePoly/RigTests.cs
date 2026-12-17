using System.Numerics;
using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.Rigging.Fitting;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class RigTests
{
    private static SceneObject Box(PolyDocument doc, string name, Vector3 center, Vector3 size, Quaternion? rotation = null)
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams { Width = size.X, Height = size.Y, Depth = size.Z });
        var min = mesh.Positions.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = mesh.Positions.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        return doc.AddMesh(name, mesh, center - (min + max) * 0.5f, rotation);
    }

    /// <summary>A figure of boxes (about 1.8 m tall) in an A pose, facing +Z, one object per body part.</summary>
    private static PolyDocument Figure()
    {
        var doc = new PolyDocument();
        foreach (int s in new[] { 1, -1 })
        {
            Box(doc, "foot", new Vector3(s * 0.10f, 0.03f, 0.07f), new Vector3(0.10f, 0.06f, 0.26f));
            Box(doc, "shin", new Vector3(s * 0.10f, 0.28f, 0f), new Vector3(0.09f, 0.44f, 0.09f));
            Box(doc, "thigh", new Vector3(s * 0.10f, 0.69f, 0f), new Vector3(0.11f, 0.38f, 0.12f));
        }
        Box(doc, "pelvis", new Vector3(0f, 0.99f, 0f), new Vector3(0.32f, 0.22f, 0.18f));
        Box(doc, "torso", new Vector3(0f, 1.34f, 0f), new Vector3(0.36f, 0.48f, 0.20f));
        Box(doc, "neck", new Vector3(0f, 1.615f, 0f), new Vector3(0.08f, 0.07f, 0.08f));
        Box(doc, "head", new Vector3(0f, 1.725f, 0.01f), new Vector3(0.17f, 0.15f, 0.20f));
        float angle = MathF.PI / 6f;
        foreach (int s in new[] { 1, -1 })
        {
            var dir = new Vector3(s * MathF.Cos(angle), -MathF.Sin(angle), 0f);
            Box(doc, "arm", new Vector3(s * 0.20f, 1.52f, 0f) + dir * 0.31f, new Vector3(0.62f, 0.08f, 0.08f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, s * -angle));
        }
        return doc;
    }

    private static Rig SmallRig() => new(new[]
    {
        new RigBone(0, "root", -1, new Vector3(0, 1, 0), Quaternion.Identity),
        new RigBone(1, "spine", 0, new Vector3(0, 0.5f, 0), Quaternion.Identity),
        new RigBone(2, "head", 1, new Vector3(0, 0.5f, 0), Quaternion.Identity),
        new RigBone(3, "arm", 1, new Vector3(0.3f, 0, 0), Quaternion.Identity),
    });

    [Fact]
    public void WorldRestComposesParents()
    {
        var rig = SmallRig();
        Assert.Equal(new Vector3(0, 2, 0), rig.WorldRestPosition(2));
        Assert.Equal(new Vector3(0.3f, 1.5f, 0), rig.WorldRestPosition(3));
    }

    [Fact]
    public void MoveJointKeepsChildrenInPlace()
    {
        var rig = SmallRig().MoveJoint(1, new Vector3(0, 1.6f, 0));
        Assert.Equal(new Vector3(0, 1.6f, 0), rig.WorldRestPosition(1));
        Assert.True(Vector3.Distance(rig.WorldRestPosition(2), new Vector3(0, 2, 0)) < 1e-5f);
        Assert.True(Vector3.Distance(rig.WorldRestPosition(3), new Vector3(0.3f, 1.5f, 0)) < 1e-5f);
    }

    [Fact]
    public void RemoveBoneReparentsChildren()
    {
        var rig = SmallRig().RemoveBone(1);
        Assert.Null(rig.Find(1));
        Assert.Equal(0, rig.Find(2)!.Parent);
        Assert.True(Vector3.Distance(rig.WorldRestPosition(2), new Vector3(0, 2, 0)) < 1e-5f);
    }

    [Fact]
    public void ReparentKeepsWorldPositionAndRejectsCycles()
    {
        var rig = SmallRig().Reparent(3, 0);
        Assert.Equal(0, rig.Find(3)!.Parent);
        Assert.True(Vector3.Distance(rig.WorldRestPosition(3), new Vector3(0.3f, 1.5f, 0)) < 1e-5f);
        Assert.Same(rig, rig.Reparent(0, 3));
    }

    [Fact]
    public void AddAndRename()
    {
        var rig = SmallRig().AddBone("tail", 0, new Vector3(0, 0.5f, -0.4f), out var id).Rename(2, " skull ");
        Assert.Equal(new Vector3(0, 0.5f, -0.4f), rig.WorldRestPosition(id));
        Assert.Equal("skull", rig.Find(2)!.Name);
    }

    [Fact]
    public void RigSurvivesSaveAndLoadWithSkin()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var rig = SmallRig().WithBonePose(1, Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f));
        var skins = RigOps.Skin(new[] { o }, rig);
        doc.SetSkins(skins.ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), rig, true);
        var loaded = PolySceneSerializer.Deserialize(PolySceneSerializer.Serialize(doc));
        Assert.NotNull(loaded.Rig);
        Assert.Equal(4, loaded.Rig!.Bones.Count);
        Assert.True(loaded.Rig.IsPosed);
        Assert.Equal(skins[o.Id].Joints, loaded.Skins![o.Id].Joints);
    }

    [Fact]
    public void FilesWithoutRigLoad()
    {
        var doc = new PolyDocument();
        doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var loaded = PolySceneSerializer.Deserialize(PolySceneSerializer.Serialize(doc));
        Assert.Null(loaded.Rig);
    }

    [Fact]
    public void AutoRigHumanFitsAndSkinsEveryVertex()
    {
        var doc = Figure();
        var result = RigOps.AutoRigHuman(doc.Objects.ToList());
        Assert.True(result.Rig.Bones.Count > 15);
        Assert.NotNull(result.Rig.Bones.FirstOrDefault(b => b.Name == "pelvis"));
        Assert.NotNull(result.Rig.Bones.FirstOrDefault(b => b.Name == "head"));
        Assert.Equal(doc.Objects.Count, result.Skins.Count);
        foreach (var o in doc.Objects)
        {
            var skin = result.Skins[o.Id];
            Assert.Equal(o.Mesh.Positions.Count, skin.VertexCount);
            for (int v = 0; v < skin.VertexCount; ++v)
            {
                float sum = skin.Weights.Skip(v * 4).Take(4).Sum();
                Assert.InRange(sum, 0.99f, 1.01f);
            }
        }
        // The pelvis sits in the middle of the pelvis box.
        var pelvis = result.Rig.WorldRestPosition(result.Rig.Bones.First(b => b.Name == "pelvis").Id);
        Assert.InRange(pelvis.Y, 0.8f, 1.2f);
    }

    [Fact]
    public void AutoRigNeedsMeshes()
    {
        Assert.Throws<ArgumentException>(() => RigOps.AutoRigHuman(Array.Empty<SceneObject>()));
    }

    [Fact]
    public void DeformAtBindPoseReproducesPositions()
    {
        var doc = Figure();
        var result = RigOps.AutoRigHuman(doc.Objects.ToList());
        foreach (var o in doc.Objects)
        {
            var deformed = RigOps.Deform(o.Mesh, o.LocalToWorld, result.Skins[o.Id], result.Rig);
            for (int i = 0; i < deformed.Length; ++i)
                Assert.True(Vector3.Distance(deformed[i], o.Mesh.Positions[i]) < 1e-3f);
        }
    }

    [Fact]
    public void PosingABoneMovesItsVerticesOnly()
    {
        var doc = new PolyDocument();
        var o = Box(doc, "limb", new Vector3(0, 1.5f, 0), new Vector3(0.2f, 3f, 0.2f));
        var rig = new Rig(new[]
        {
            new RigBone(0, "lower", -1, new Vector3(0, 0, 0), Quaternion.Identity),
            new RigBone(1, "upper", 0, new Vector3(0, 1.5f, 0), Quaternion.Identity),
        });
        // Bottom vertices follow bone 0, top vertices follow bone 1.
        var joints = new int[o.Mesh.Positions.Count * 4];
        var weights = new float[joints.Length];
        for (int v = 0; v < o.Mesh.Positions.Count; ++v)
        {
            joints[v * 4] = o.Mesh.Positions[v].Y > 1.5f ? 1 : 0;
            weights[v * 4] = 1f;
        }
        var skin = new ObjectSkin(joints, weights, ObjectSkin.HashOf(o.Mesh));
        var posed = rig.WithBonePose(1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2));
        var deformed = RigOps.Deform(o.Mesh, o.LocalToWorld, skin, posed);
        for (int v = 0; v < deformed.Length; ++v)
        {
            if (joints[v * 4] == 0)
                Assert.True(Vector3.Distance(deformed[v], o.Mesh.Positions[v]) < 1e-4f);
            else
                Assert.True(Vector3.Distance(deformed[v], o.Mesh.Positions[v]) > 0.5f);
        }
    }

    [Theory]
    [InlineData(SkeletonType.Human)]
    [InlineData(SkeletonType.Fox)]
    [InlineData(SkeletonType.Bird)]
    [InlineData(SkeletonType.Dragon)]
    [InlineData(SkeletonType.Kaiju)]
    [InlineData(SkeletonType.Spider)]
    [InlineData(SkeletonType.Snake)]
    [InlineData(SkeletonType.Fish)]
    [InlineData(SkeletonType.Horse)]
    public void EveryTemplatePlacesAndSkins(SkeletonType type)
    {
        var doc = new PolyDocument();
        var o = Box(doc, "body", new Vector3(0, 0.5f, 0), new Vector3(1f, 1f, 2f));
        var bounds = new BoundingBox3(o.Mesh.Positions.Select(p => Vector3.Transform(p, o.LocalToWorld)));
        var rig = RigOps.PlaceTemplate(type, bounds);
        Assert.True(rig.Bones.Count > 3);
        var skins = RigOps.Skin(new[] { o }, rig);
        Assert.Equal(o.Mesh.Positions.Count, skins[o.Id].VertexCount);
        Assert.All(skins[o.Id].Joints, j => Assert.NotNull(rig.Find(j)));
    }

    [Fact]
    public void SkinGoesStaleWhenTopologyChanges()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var rig = SmallRig();
        doc.SetSkins(RigOps.Skin(new[] { o }, rig).ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), rig, true);
        Assert.NotNull(doc.ValidSkin(o.Id));
        doc.SetVertexPositions(o.Id, new Dictionary<int, Vector3> { [0] = new Vector3(5, 5, 5) });
        Assert.NotNull(doc.ValidSkin(o.Id));
        doc.AddMesh("other", o.Mesh);
        var bigger = new PolyMesh(o.Mesh.Positions.Append(Vector3.Zero).ToList(), o.Mesh.Faces);
        Assert.True(doc.Skins[o.Id].IsStale(bigger));
    }

    [Fact]
    public void UndoRestoresRigAndSkins()
    {
        var doc = new PolyDocument();
        var o = doc.AddPrimitive(new BoxParams(), Vector3.Zero);
        var rig = SmallRig();
        doc.SetSkins(RigOps.Skin(new[] { o }, rig).ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), rig, true, "Auto Rig");
        Assert.NotNull(doc.Rig);
        doc.Undo();
        Assert.Null(doc.Rig);
        Assert.Empty(doc.Skins);
        doc.Redo();
        Assert.NotNull(doc.Rig);
        Assert.Single(doc.Skins);
        doc.Remove(new[] { o.Id });
        Assert.Empty(doc.Skins);
    }

    [Fact]
    public void ExportWritesSkinJointsAndWeights()
    {
        var doc = Figure();
        var result = RigOps.AutoRigHuman(doc.Objects.ToList());
        doc.SetSkins(result.Skins.ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), result.Rig, true);
        var container = SceneBuilder.ToExportContainer(doc, new ExportOptions());
        var scene = container.Scenes.First();
        var skinned = scene.VisitAllChildren().Where(n => n.Mesh?.Skin != null).ToList();
        Assert.Equal(doc.Objects.Count, skinned.Count);
        var first = skinned[0].Mesh!;
        Assert.Equal(result.Rig.Bones.Count, first.Skin!.Joints.Count);
        Assert.Equal(result.Rig.Bones.Count, first.Skin.InverseBindMatrices.Count);
        Assert.True(first.Mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints));
        Assert.True(first.Mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights));
        Assert.True(first.Mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
        Assert.Equal(positions!.Count, joints!.Count);
        Assert.Equal(joints.Count, weights!.Count);
    }

    [Fact]
    public void ExportWithoutRigOrMergedHasNoSkin()
    {
        var doc = Figure();
        var result = RigOps.AutoRigHuman(doc.Objects.ToList());
        doc.SetSkins(result.Skins.ToDictionary(p => p.Key, p => (ObjectSkin?)p.Value), result.Rig, true);
        var merged = SceneBuilder.ToExportContainer(doc, new ExportOptions { MergeObjects = true });
        Assert.DoesNotContain(merged.Scenes.First().VisitAllChildren(), n => n.Mesh?.Skin != null);
        Assert.NotEmpty(SceneBuilder.RigExportWarnings(doc, new ExportOptions { MergeObjects = true }));
        var off = SceneBuilder.ToExportContainer(doc, new ExportOptions { IncludeRig = false });
        Assert.DoesNotContain(off.Scenes.First().VisitAllChildren(), n => n.Mesh?.Skin != null);
    }
}
