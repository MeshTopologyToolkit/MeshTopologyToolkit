using System.Numerics;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Rigging.Fitting;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Rigging.Fitting;

public class SkeletonFitterTests
{
    private const string HumanSmallResource = "MeshTopologyToolkit.Tests.samples.rigging.human-small.glb";
    private const string TripoResource = "MeshTopologyToolkit.Tests.samples.rigging.tripo-apose.glb";

    private readonly ITestOutputHelper _output;
    public SkeletonFitterTests(ITestOutputHelper output) => _output = output;

    private static FileContainer Read(string resource)
    {
        Assert.True(new GltfFileFormat().TryRead(StreamFileSystemEntry.FromEmbeddedResource(typeof(SkeletonFitterTests).Assembly, resource), out var content));
        return content;
    }

    // ---------- A figure of boxes with known joints (1.8 tall, facing +Z before it is turned about the vertical axis).

    private sealed class Figure
    {
        public SkinGeometry Geometry = null!;
        public float Height = 1.8f;
        public float ArmEnd;
        public float ArmEndY;
    }

    private static Figure BuildFigure(bool aPose, float yawDegrees)
    {
        var positions = new List<Vector3>();
        var triangles = new List<int>();
        void Box(Vector3 center, Vector3 size, Quaternion? rotation = null)
        {
            var matrix = Matrix4x4.CreateScale(size)
                * (rotation != null ? Matrix4x4.CreateFromQuaternion(rotation.Value) : Matrix4x4.Identity)
                * Matrix4x4.CreateTranslation(center);
            var geometry = SkinGeometry.FromMesh(Shapes.BuildBox(new ShapeGenerationOptions(matrix, MeshAttributeMask.All, false)), Matrix4x4.Identity);
            int offset = positions.Count;
            positions.AddRange(geometry.Positions);
            triangles.AddRange(geometry.TriangleIndices.Select(_ => _ + offset));
        }

        foreach (int s in new[] { 1, -1 })
        {
            Box(new Vector3(s * 0.10f, 0.03f, 0.07f), new Vector3(0.10f, 0.06f, 0.26f));   // foot, toes forward
            Box(new Vector3(s * 0.10f, 0.28f, 0f), new Vector3(0.09f, 0.44f, 0.09f));      // shin
            Box(new Vector3(s * 0.10f, 0.69f, 0f), new Vector3(0.11f, 0.38f, 0.12f));      // thigh, ends at the crotch (0.88)
        }
        Box(new Vector3(0f, 0.99f, 0f), new Vector3(0.32f, 0.22f, 0.18f));                  // pelvis
        Box(new Vector3(0f, 1.34f, 0f), new Vector3(0.36f, 0.48f, 0.20f));                  // torso
        Box(new Vector3(0f, 1.615f, 0f), new Vector3(0.08f, 0.07f, 0.08f));                 // neck
        Box(new Vector3(0f, 1.725f, 0.01f), new Vector3(0.17f, 0.15f, 0.20f));              // head

        float angle = aPose ? MathF.PI / 6f : 0f;
        const float armLength = 0.62f;
        const float shoulderY = 1.52f;
        foreach (int s in new[] { 1, -1 })
        {
            var dir = new Vector3(s * MathF.Cos(angle), -MathF.Sin(angle), 0f);
            var start = new Vector3(s * 0.20f, shoulderY, 0f);
            var rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, s * -angle);
            Box(start + dir * (armLength * 0.5f), new Vector3(armLength, 0.08f, 0.08f), rotation);
        }

        var turn = Matrix4x4.CreateRotationY(yawDegrees * MathF.PI / 180f);
        var turned = positions.Select(_ => Vector3.Transform(_, turn)).ToArray();
        return new Figure
        {
            Geometry = new SkinGeometry(turned, triangles.ToArray()),
            ArmEnd = 0.20f + armLength * MathF.Cos(angle),
            ArmEndY = shoulderY - armLength * MathF.Sin(angle),
        };
    }

    [Theory]
    [InlineData(true, 0f)]
    [InlineData(true, 90f)]
    [InlineData(true, 200f)]
    [InlineData(true, 37f)]
    [InlineData(false, 0f)]
    [InlineData(false, 123f)]
    public void FindsTheJointsOfASyntheticFigureWhicheverWayItFaces(bool aPose, float yaw)
    {
        var figure = BuildFigure(aPose, yaw);
        var result = new SkeletonFitter().Fit(figure.Geometry);
        foreach (var warning in result.Warnings)
            _output.WriteLine("warning: " + warning);
        foreach (var landmark in result.Landmarks.OrderByDescending(_ => _.Value.Y))
            _output.WriteLine($"{landmark.Key,-14} {result.Frame.ToCanonical(landmark.Value)}");

        // The frame: the figure was turned about the vertical axis, so forward is +Z turned the same way.
        var expectedForward = Vector3.Transform(Vector3.UnitZ, Matrix4x4.CreateRotationY(yaw * MathF.PI / 180f));
        Assert.True(Vector3.Dot(result.Frame.Forward, expectedForward) > 0.99f, $"forward {result.Frame.Forward}, expected {expectedForward}");
        Assert.True(Vector3.Dot(result.Frame.Up, Vector3.UnitY) > 0.999f);

        // The landmarks, seen in the figure's own frame.
        Vector3 At(string name) => result.Frame.ToCanonical(result.Landmarks[name]);
        float tolerance = 0.03f * figureHeight(figure);
        Assert.InRange(At("crotch").Y, 0.88f - tolerance, 0.88f + tolerance);
        Assert.InRange(At("head_leaf").Y, 1.8f - tolerance, 1.8f + tolerance);
        Assert.InRange(At("root").Y, -tolerance, tolerance);
        Assert.InRange(At("neck_min").Y, 1.615f - tolerance, 1.615f + tolerance);
        Assert.Equal(figure.ArmEnd, At("tip_l").X, 1);
        Assert.Equal(-figure.ArmEnd, At("tip_r").X, 1);
        Assert.InRange(At("tip_l").Y, figure.ArmEndY - 2 * tolerance, figure.ArmEndY + 2 * tolerance);

        // Left is +X and right is -X, and the chains run in order.
        foreach (var part in new[] { "thigh", "calf", "foot", "ball", "clavicle", "upperarm", "lowerarm", "hand" })
        {
            Assert.True(At(part + "_l").X > 0f, part + "_l");
            Assert.True(At(part + "_r").X < 0f, part + "_r");
            Assert.InRange(At(part + "_l").X + At(part + "_r").X, -0.05f * 1.8f, 0.05f * 1.8f);
        }
        Assert.True(At("thigh_l").Y > At("calf_l").Y && At("calf_l").Y > At("foot_l").Y);
        Assert.True(At("pelvis").Y < At("spine_01").Y && At("spine_01").Y < At("spine_02").Y && At("spine_02").Y < At("spine_03").Y && At("spine_03").Y < At("neck_01").Y && At("neck_01").Y < At("head").Y);
        Assert.True(At("ball_l").Z > At("foot_l").Z, "the toes are in front of the ankle");
        Assert.Equal(FingerMode.None, result.Fingers);
    }

    private static float figureHeight(Figure figure) => figure.Height;

    [Fact]
    public void BoneWorldPositionsAreTheLandmarksInMeshSpace()
    {
        var figure = BuildFigure(true, 70f);
        var result = new SkeletonFitter().Fit(figure.Geometry);

        // The armature carries the turn from the template frame to the mesh space, so the posed bones are where the landmarks say in the mesh.
        var bones = BoneUtilities.BoneListFromHierarchy(result.Root);
        foreach (var bone in bones)
        {
            if (!result.Landmarks.TryGetValue(bone.Name!, out var expected))
                continue;
            var actual = BoneUtilities.WorldPosition(bone);
            Assert.True(Vector3.Distance(actual, expected) < 1e-3f, $"{bone.Name}: {actual} vs {expected}");
        }
    }

    [Fact]
    public void WithoutFingersTheTemplateHasOneBonePerHand()
    {
        var result = new SkeletonFitter(new FitOptions { Fingers = FingerMode.None }).Fit(BuildFigure(false, 0f).Geometry);
        var names = BoneUtilities.BoneListFromHierarchy(result.Root).Select(_ => _.Name!).ToList();

        Assert.Contains("hand_l", names);
        Assert.DoesNotContain("index_01_l", names);
        Assert.DoesNotContain("thumb_01_r", names);
        Assert.Equal(26, names.Count);
    }

    [Fact]
    public void FullFingersKeepsTheWholeTemplate()
    {
        var result = new SkeletonFitter(new FitOptions { Fingers = FingerMode.Full }).Fit(BuildFigure(false, 0f).Geometry);
        var names = BoneUtilities.BoneListFromHierarchy(result.Root).Select(_ => _.Name!).ToList();

        Assert.Equal(66, names.Count);
        Assert.Equal(FingerMode.Full, result.Fingers);
    }

    [Fact]
    public void FingersOfTheTemplateAreScaledIntoTheHand()
    {
        var result = new SkeletonFitter(new FitOptions { Fingers = FingerMode.Full }).Fit(BuildFigure(false, 0f).Geometry);
        var bones = BoneUtilities.BoneListFromHierarchy(result.Root).ToDictionary(_ => _.Name!);

        // The tip of the middle finger is the tip of the arm, where the hand ends.
        var tip = BoneUtilities.WorldPosition(bones["middle_04_leaf_l"]);
        Assert.True(Vector3.Distance(tip, result.Landmarks["tip_l"]) < 0.05f * 1.8f, $"{tip} vs {result.Landmarks["tip_l"]}");
    }

    [Fact]
    public void OnlyTheHumanTemplateIsFitted()
    {
        // The fitter has no skeleton type to choose: the human template is the only one with landmarks to match.
        var result = new SkeletonFitter().Fit(BuildFigure(false, 0f).Geometry);
        Assert.Equal("root", result.Root.Name);
        Assert.Equal("Armature", result.Armature.Name);
        Assert.Null(result.Armature.Parent);
    }

    [Fact]
    public void FlatOrEmptyMeshIsRefused()
    {
        Assert.ThrowsAny<Exception>(() => new SkeletonFitter().Fit(new SkinGeometry(Array.Empty<Vector3>(), Array.Empty<int>())));
    }

    // ---------- Real meshes.

    [Theory]
    [InlineData(HumanSmallResource)]
    [InlineData(TripoResource)]
    public void RigsARealMesh(string resource)
    {
        var content = Read(resource);
        var rig = AutoRig.Rig(content);
        foreach (var warning in rig.Fit.Warnings)
            _output.WriteLine("warning: " + warning);

        var skin = Assert.Single(rig.Skins);
        Assert.Same(skin, content.Skins.Single());
        Assert.True(skin.Joints.Count >= 26);
        Assert.Contains(rig.Fit.Armature, content.Scenes[0].Children);

        var meshNode = content.Scenes.SelectMany(_ => _.VisitAllChildren()).First(_ => _.Mesh != null && _.Mesh.Mesh.HasAttribute(MeshAttributeKey.Joints));
        var mesh = meshNode.Mesh!.Mesh;
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var meshToWorld = meshNode.GetWorldSpaceTransform().ToMatrix();
        float height = positions.Max(_ => Vector3.Transform(_, meshToWorld).Y) - positions.Min(_ => Vector3.Transform(_, meshToWorld).Y);

        // The bind pose reproduces the mesh.
        var bind = SkinnedPositions(mesh, skin);
        for (int i = 0; i < bind.Length; ++i)
            Assert.True(Vector3.Distance(bind[i], Vector3.Transform(positions[i], meshToWorld)) < 1e-3f * height, $"vertex {i}");

        // Landmarks that any humanoid has: where the legs join, the top of the head, the arms out to the sides.
        float Rel(string name) => (rig.Fit.Landmarks[name].Y - (rig.Fit.Landmarks["root"].Y)) / height;
        Assert.InRange(Rel("crotch"), 0.4f, 0.55f);
        Assert.InRange(Rel("head_leaf"), 0.97f, 1.0f);
        Assert.InRange(Rel("neck_min"), 0.78f, 0.9f);
        var canonical = rig.Fit.Frame;
        Assert.True(canonical.ToCanonical(rig.Fit.Landmarks["tip_l"]).X > 0.35f * height);
        Assert.True(canonical.ToCanonical(rig.Fit.Landmarks["tip_r"]).X < -0.35f * height);

        // Turning the left upper arm moves vertices of the left arm and shoulder only.
        var frame = rig.Fit.Frame;
        var crotchY = rig.Fit.Landmarks["crotch"].Y;
        var upperArm = skin.Joints.First(_ => _.Name == "upperarm_l");
        var t = upperArm.Transform.ToTRS();
        upperArm.Transform = new TRSTransform(t.Translation, t.Rotation * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f), t.Scale);
        var moved = SkinnedPositions(mesh, skin);
        int movedCount = 0;
        for (int i = 0; i < moved.Length; ++i)
        {
            float distance = Vector3.Distance(moved[i], bind[i]);
            float side = frame.ToCanonical(bind[i]).X;
            if (distance > 1e-4f * height)
            {
                ++movedCount;
                Assert.True(side > -0.02f * height, $"vertex {i} on the right side moved by {distance}");
                Assert.True(bind[i].Y > crotchY, $"vertex {i} below the crotch moved by {distance}");
            }
        }
        _output.WriteLine($"{movedCount} of {moved.Length} vertices follow the left upper arm");
        Assert.InRange(movedCount, 50, moved.Length / 2);
    }

    [Fact]
    public void TripoCharacterFacesPlusXAndKeepsItsFingers()
    {
        var content = Read(TripoResource);
        var result = new SkeletonFitter().Fit(content.Scenes.SelectMany(_ => _.VisitAllChildren()).Where(_ => _.Mesh != null));

        // The generator's model faces +X with its arms along Z: the fitter turns it into the template frame and keeps the turn in the armature.
        Assert.True(Vector3.Dot(result.Frame.Forward, Vector3.UnitX) > 0.99f, $"forward {result.Frame.Forward}");
        Assert.True(Vector3.Dot(result.Frame.Left, -Vector3.UnitZ) > 0.99f, $"left {result.Frame.Left}");
        Assert.Equal(FingerMode.Full, result.Fingers);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void WritesAGlbWithTheSkeletonShapes()
    {
        var content = Read(TripoResource);
        var rig = AutoRig.Rig(content);
        var path = Path.Combine(Path.GetTempPath(), $"fit-{Guid.NewGuid():N}.glb");
        try
        {
            FitDebug.WriteGlb(path, content, rig.Fit);

            Assert.True(new FileInfo(path).Length > 0);
            Assert.True(new GltfFileFormat().TryRead(new FileSystemEntry(path), out var back));
            Assert.Single(back.Skins);
            Assert.Contains(back.Scenes[0].VisitAllChildren(), _ => _.Name == "head_joint" || _.Name == "head");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Linear blend skinning in the current pose.</summary>
    private static Vector3[] SkinnedPositions(IMesh mesh, Skin skin)
    {
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var joints = mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var weights = mesh.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        var skinMatrices = new Matrix4x4[skin.Joints.Count];
        for (int j = 0; j < skinMatrices.Length; ++j)
            skinMatrices[j] = skin.InverseBindMatrices[j] * skin.Joints[j].GetWorldSpaceTransform().ToMatrix();

        var result = new Vector3[positions.Count];
        for (int i = 0; i < result.Length; ++i)
        {
            var j = joints[i];
            var w = weights[i];
            var jointIndices = new[] { (int)j.X, (int)j.Y, (int)j.Z, (int)j.W };
            var jointWeights = new[] { w.X, w.Y, w.Z, w.W };
            var sum = Vector3.Zero;
            for (int k = 0; k < 4; ++k)
            {
                if (jointWeights[k] > 0f)
                    sum += Vector3.Transform(positions[i], skinMatrices[jointIndices[k]]) * jointWeights[k];
            }
            result[i] = sum;
        }
        return result;
    }

    // ---------- The pose helper.

    [Theory]
    [InlineData(1f, 0f, 0f, 0f, 1f, 0f)]
    [InlineData(0f, 1f, 0f, 0f, 0f, 1f)]
    [InlineData(1f, 2f, 3f, -3f, 1f, 2f)]
    [InlineData(0f, 1f, 0f, 0f, -1f, 0f)]
    [InlineData(1f, 0f, 0f, 1f, 0f, 0f)]
    public void ArcTurnsOneDirectionIntoAnother(float ax, float ay, float az, float bx, float by, float bz)
    {
        var from = Vector3.Normalize(new Vector3(ax, ay, az));
        var to = Vector3.Normalize(new Vector3(bx, by, bz));

        var turned = Vector3.TransformNormal(from, TemplatePoser.Arc(from, to));

        Assert.True(Vector3.Distance(turned, to) < 1e-4f, $"{turned} vs {to}");
    }

    [Fact]
    public void TwistTurnsAboutItsAxis()
    {
        var axis = Vector3.UnitX;
        var turned = Vector3.TransformNormal(Vector3.UnitZ, TemplatePoser.Twist(axis, MathF.PI / 2f));

        // Right-handed, like the arc and System.Numerics quaternions.
        Assert.True(Vector3.Distance(turned, Vector3.Transform(Vector3.UnitZ, Quaternion.CreateFromAxisAngle(axis, MathF.PI / 2f))) < 1e-5f);
        Assert.True(Math.Abs(Vector3.Dot(turned, axis)) < 1e-5f);
    }

    [Fact]
    public void PosedTemplateKeepsItsBoneLayout()
    {
        var scene = RigTemplates.LoadSkeleton(SkeletonType.Human);
        var root = scene.VisitAllChildren().First(_ => _.Name == "root");
        var before = BoneUtilities.BoneListFromHierarchy(root).Select(_ => _.Name).ToList();
        var restPositions = BoneUtilities.BoneListFromHierarchy(root).ToDictionary(_ => _.Name!, BoneUtilities.WorldPosition);

        // Targets that are the rest positions leave the skeleton where it was.
        var targets = new Dictionary<string, Vector3> { ["pelvis"] = restPositions["pelvis"], ["spine_01"] = restPositions["spine_01"], ["thigh_l"] = restPositions["thigh_l"], ["calf_l"] = restPositions["calf_l"] };
        TemplatePoser.Pose(root, targets, new Dictionary<string, (Matrix4x4, float)>());

        Assert.Equal(before, BoneUtilities.BoneListFromHierarchy(root).Select(_ => _.Name).ToList());
        foreach (var bone in BoneUtilities.BoneListFromHierarchy(root))
            Assert.True(Vector3.Distance(BoneUtilities.WorldPosition(bone), restPositions[bone.Name!]) < 1e-3f, bone.Name);
    }
}
