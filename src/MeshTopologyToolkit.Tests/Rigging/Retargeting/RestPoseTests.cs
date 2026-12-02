using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Tests.Rigging.Retargeting;

// Port of the capture_bind_pose_rest_transforms cases of src/retarget/RetargetUtils.test.ts.
public class RestPoseTests
{
    private static float Angle(Quaternion a, Quaternion b)
        => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)))));

    // Two bone chain bound under a scaled, offset parent, the way a loaded model usually sits.
    private sealed class BoundChain
    {
        public Node Parent = new Node { Name = "parent" };
        public Node Mesh = new Node { Name = "mesh" };
        public Node Root = new Node { Name = "root" };
        public Node Child = new Node { Name = "child" };
        public Skin Skin = new Skin();
        public Matrix4x4 MeshWorldAtBind;

        public BoundChain()
        {
            Parent.Transform = new TRSTransform(new Vector3(1, 2, 3), Quaternion.Identity, new Vector3(0.5f));
            Root.Transform = new TRSTransform(new Vector3(0, 1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4));
            Child.Transform = new TRSTransform(new Vector3(0, 0.5f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6));
            Root.AddChild(Child);
            Mesh.AddChild(Root);
            Parent.AddChild(Mesh);

            Skin.Joints.Add(Root);
            Skin.Joints.Add(Child);
            foreach (var joint in Skin.Joints)
            {
                Assert.True(Matrix4x4.Invert(joint.GetWorldSpaceTransform().ToMatrix(), out var inverse));
                Skin.InverseBindMatrices.Add(inverse);
            }
            MeshWorldAtBind = Mesh.GetWorldSpaceTransform().ToMatrix();
        }
    }

    [Fact]
    public void CaptureFromBindPose_RecoversRestPoseAfterBonesAreAnimated()
    {
        var chain = new BoundChain();
        var expected = RestPose.Capture(chain.Skin.Joints.ToList());

        // Pose the skeleton like an animation would.
        chain.Root.Transform = new TRSTransform(new Vector3(0.3f, 0.2f, 0.1f), chain.Root.Transform.ToTRS().Rotation);
        chain.Child.Transform = new TRSTransform(new Vector3(0, 0.5f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1.2f));

        var recovered = RestPose.CaptureFromBindPose(chain.Skin);

        for (int i = 0; i < recovered.Length; ++i)
        {
            Assert.True(Vector3.Distance(recovered[i].Position, expected[i].Position) < 1e-5f);
            Assert.True(Angle(recovered[i].Rotation, expected[i].Rotation) < 1e-3f);
            Assert.True(Vector3.Distance(recovered[i].Scale, expected[i].Scale) < 1e-5f);
        }
    }

    [Fact]
    public void CaptureFromBindPose_StillRecoversLocalsWhenTheModelWasMovedAfterBinding()
    {
        var chain = new BoundChain();
        var expected = RestPose.Capture(chain.Skin.Joints.ToList());

        chain.Parent.Transform = new TRSTransform(new Vector3(-4, 0, 7), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 2f), new Vector3(0.5f));
        var meshNow = chain.Mesh.GetWorldSpaceTransform().ToMatrix();
        Assert.True(Matrix4x4.Invert(chain.MeshWorldAtBind, out var bindInverse));

        var recovered = RestPose.CaptureFromBindPose(chain.Skin, bindInverse * meshNow);

        for (int i = 0; i < recovered.Length; ++i)
        {
            Assert.True(Vector3.Distance(recovered[i].Position, expected[i].Position) < 1e-5f);
            Assert.True(Angle(recovered[i].Rotation, expected[i].Rotation) < 1e-3f);
        }
    }

    [Fact]
    public void SkeletonPose_SamplesAnimationWithoutMutatingNodes()
    {
        var chain = new BoundChain();
        var pose = new SkeletonPose(chain.Skin.Joints.ToList());
        var animation = new Animation("a");
        animation.Tracks.Add(new AnimationTrack(null, "root")
        {
            Translation = AnimationCurve.CreateVector3().Add(0, new Vector3(0, 1, 0)).Add(1, new Vector3(2, 1, 0)),
        });
        var restWorld = pose.World(0).Position;

        pose.Sample(animation, 0.5f);

        // Parent has uniform scale 0.5 and no rotation: local +1 in x becomes +0.5 in world.
        Assert.True(Vector3.Distance(pose.World(0).Position - restWorld, new Vector3(0.5f, 0, 0)) < 1e-5f);
        Assert.Equal(new Vector3(0, 1, 0), chain.Root.Transform.ToTRS().Translation);

        pose.ResetToRest();
        Assert.True(Vector3.Distance(pose.World(0).Position, restWorld) < 1e-6f);
    }

    [Fact]
    public void CloneSkeleton_IsIndependentAndRestoresRest()
    {
        var chain = new BoundChain();
        var pose = new SkeletonPose(chain.Skin.Joints.ToList());
        var clone = RestPose.CloneSkeleton(pose);

        clone.SetLocal(0, RigTransform.Identity);
        clone.UpdateWorld();

        Assert.NotEqual(clone.World(0).Position, pose.World(0).Position);
        Assert.True(Vector3.Distance(clone.RootOffset.Position, pose.RootOffset.Position) < 1e-6f);
        Assert.Throws<ArgumentException>(() => RestPose.CloneSkeleton(pose, new BoneRestTransform[1]));
    }
}
