using System.Numerics;
using MeshTopologyToolkit.Blend;
using MeshTopologyToolkit.Gltf;

namespace MeshTopologyToolkit.Tests.Blend;

public class BlendFileFormatTests
{
    private static FileContainer Load(string resource, bool gltfSpace = false)
    {
        var entry = StreamFileSystemEntry.FromEmbeddedResource("MeshTopologyToolkit.Tests.samples." + resource);
        var format = new FileFormatCollection(gltfSpace, new BlendFileFormat());
        Assert.True(format.TryRead(entry, out var content), "Failed to read " + resource);
        return content;
    }

    private static Node FindNode(Node root, string name) =>
        root.VisitAllChildren().First(n => n.Name == name);

    [Theory]
    [InlineData("blend.ngon_materials.blend")]
    [InlineData("blend.ngon_materials_compressed.blend")]
    public void ReadsMeshWithNgonsAndMaterialSlots(string resource)
    {
        var content = Load(resource);
        var scene = Assert.Single(content.Scenes);
        var main = FindNode(scene, "Main");
        var mesh = main.Mesh!.Mesh;

        // 6 quads -> 12 triangles in slot 0, 1 pentagon -> 3 triangles in slot 1.
        Assert.Equal(2, mesh.DrawCalls.Count);
        Assert.Equal(0, mesh.DrawCalls[0].MaterialIndex);
        Assert.Equal(36, mesh.DrawCalls[0].NumIndices);
        Assert.Equal(1, mesh.DrawCalls[1].MaterialIndex);
        Assert.Equal(9, mesh.DrawCalls[1].NumIndices);

        Assert.Equal(13, mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Count);
        Assert.Equal(45, mesh.GetAttributeIndices(MeshAttributeKey.Position).Count);

        var materials = main.Mesh.Materials;
        Assert.Equal(new[] { "Red", "Green" }, materials.Select(m => m.Name).ToArray());
        Assert.Equal(new Vector4(1, 0, 0, 1), materials[0].Vector4Params[MaterialParam.BaseColor]);
        Assert.Equal(new Vector4(0, 1, 0, 1), materials[1].Vector4Params[MaterialParam.BaseColor]);
    }

    [Fact]
    public void ReadsUvMapsAndColors()
    {
        var mesh = FindNode(Assert.Single(Load("blend.ngon_materials.blend").Scenes), "Main").Mesh!.Mesh;

        Assert.True(mesh.HasAttribute(MeshAttributeKey.TexCoord));
        Assert.True(mesh.HasAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1)));
        Assert.False(mesh.HasAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 2)));
        var uv0 = mesh.GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        var uv1 = mesh.GetAttribute<Vector2>(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1));
        // The generator writes uv = position.xy * scale * 0.25 + 0.5, with scale 1 and 0.5.
        var position = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var uvIndices0 = mesh.GetAttributeIndices(MeshAttributeKey.TexCoord);
        var uvIndices1 = mesh.GetAttributeIndices(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1));
        for (int i = 0; i < positionIndices.Count; ++i)
        {
            var p = position[positionIndices[i]];
            Assert.Equal(p.X * 0.25f + 0.5f, uv0[uvIndices0[i]].X, 4);
            Assert.Equal(p.Y * 0.25f + 0.5f, uv0[uvIndices0[i]].Y, 4);
            Assert.Equal(p.X * 0.125f + 0.5f, uv1[uvIndices1[i]].X, 4);
        }

        var colors = mesh.GetAttribute<Vector4>(MeshAttributeKey.Color);
        var color = colors[mesh.GetAttributeIndices(MeshAttributeKey.Color)[0]];
        // Blender's Python API takes linear values for byte colors and stores them sRGB encoded; the reader decodes back to linear.
        Assert.Equal(1f, color.X, 2);
        Assert.Equal(0.5f, color.Y, 2);
        Assert.Equal(0.25f, color.Z, 2);
        Assert.Equal(1f, color.W, 2);
    }

    [Fact]
    public void NormalsPointOutwardAndFollowTriangleWinding()
    {
        var mesh = FindNode(Assert.Single(Load("blend.ngon_materials.blend").Scenes), "Main").Mesh!.Mesh;
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var positionIndices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var normals = mesh.GetAttribute<Vector3>(MeshAttributeKey.Normal);
        var normalIndices = mesh.GetAttributeIndices(MeshAttributeKey.Normal);

        Assert.Equal(positionIndices.Count, normalIndices.Count);
        var cubeCenter = Vector3.Zero;
        for (int t = 0; t < 12; ++t) // the 12 cube triangles come first (material slot 0)
        {
            var a = positions[positionIndices[t * 3]];
            var b = positions[positionIndices[t * 3 + 1]];
            var c = positions[positionIndices[t * 3 + 2]];
            var geometric = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            var centroid = (a + b + c) / 3f;
            Assert.True(Vector3.Dot(geometric, centroid - cubeCenter) > 0, "triangle " + t + " faces inward");
            for (int k = 0; k < 3; ++k)
            {
                var n = normals[normalIndices[t * 3 + k]];
                Assert.Equal(1f, n.Length(), 3);
                Assert.True(Vector3.Dot(n, geometric) > 0.99f, "normal of triangle " + t + " disagrees with its winding");
            }
        }
    }

    [Fact]
    public void ReadsNodeHierarchyAndTransforms()
    {
        var scene = Assert.Single(Load("blend.ngon_materials.blend").Scenes);
        var main = FindNode(scene, "Main");
        var child = FindNode(scene, "Child");

        Assert.Same(main, child.Parent);
        var trs = Assert.IsAssignableFrom<ITransform>(main.Transform).ToTRS();
        Assert.Equal(new Vector3(1, 2, 3), trs.Translation);

        var childTrs = child.Transform.ToTRS();
        Assert.Equal(new Vector3(1, 0, 0), childTrs.Translation);
        Assert.Equal(new Vector3(1, 2, 3), childTrs.Scale);
        // 90 degrees about Z turns +X into +Y.
        var rotated = Vector3.Transform(Vector3.UnitX, childTrs.Rotation);
        Assert.Equal(0f, rotated.X, 4);
        Assert.Equal(1f, rotated.Y, 4);
    }

    [Fact]
    public void ConvertsToGltfSpaceWhenRequested()
    {
        var content = Load("blend.ngon_materials.blend", gltfSpace: true);
        var main = FindNode(Assert.Single(content.Scenes), "Main");

        // Blender (x, y, z) = (1, 2, 3) is glTF (x, z, -y) = (1, 3, -2).
        var t = main.Transform.ToTRS().Translation;
        Assert.Equal(1f, t.X, 4);
        Assert.Equal(3f, t.Y, 4);
        Assert.Equal(-2f, t.Z, 4);
    }

    [Fact]
    public void ReadsPrincipledMaterialWithPackedTextures()
    {
        var content = Load("blend.textured_packed.blend");
        var node = FindNode(Assert.Single(content.Scenes), "Quad");
        var material = Assert.Single(node.Mesh!.Materials);

        Assert.Equal("Textured", material.Name);
        Assert.Equal(0.25f, material.ScalarParams[MaterialParam.MetallicFactor], 3);
        Assert.Equal(0.75f, material.ScalarParams[MaterialParam.RoughnessFactor], 3);

        // Base color and normal map both come from the packed PNG.
        var baseColor = material.TextureParams[MaterialParam.BaseColor];
        using (var stream = baseColor.FileSystemEntry!.OpenRead()!)
        {
            var header = new byte[8];
            Assert.Equal(8, stream.Read(header, 0, 8));
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, header);
        }
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.Normal));
        Assert.Equal(Vector4.One, material.Vector4Params[MaterialParam.BaseColor]);
    }

    [Fact]
    public void ReadsShapeKeysAsMorphTargets()
    {
        var node = FindNode(Assert.Single(Load("blend.shape_keys.blend").Scenes), "Keyed");
        var mesh = node.Mesh!.Mesh;

        Assert.Equal(new[] { "Up", "Wide" }, mesh.MorphTargets.Select(t => t.Name).ToArray());
        Assert.Equal(new[] { 0.5f, 0f }, node.MorphWeights);

        // "Up" lifts every vertex to z = 1 (the base plane is z = 0); "Wide" doubles x.
        var up = mesh.MorphTargets[0].PositionDeltas!;
        Assert.Equal(4, up.Count);
        Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(new Vector3(0, 0, 1), up[i]));
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var wide = mesh.MorphTargets[1].PositionDeltas!;
        for (int i = 0; i < 4; ++i)
            Assert.Equal(positions[i].X, wide[i].X, 4);
    }

    [Fact]
    public void ReadsArmatureAsJointHierarchy()
    {
        var scene = Assert.Single(Load("blend.armature_anim.blend").Scenes);
        var rig = FindNode(scene, "Rig");
        var bone = FindNode(rig, "Bone");
        var bone1 = FindNode(rig, "Bone.001");
        var bone2 = FindNode(rig, "Bone.002");

        Assert.Same(rig, bone.Parent);
        Assert.Same(bone, bone1.Parent);
        Assert.Same(bone1, bone2.Parent);
        // Bones are one unit long along their Y axis, so each child sits one unit up its parent's Y axis.
        Assert.Equal(1f, bone1.Transform.ToTRS().Translation.Length(), 4);
        Assert.Equal(1f, bone2.Transform.ToTRS().Translation.Length(), 4);
    }

    [Fact]
    public void BindsMeshToArmatureWithWeightsAndInverseBindMatrices()
    {
        var scene = Assert.Single(Load("blend.armature_anim.blend").Scenes);
        var skinNode = FindNode(scene, "Skin");
        var skin = skinNode.Mesh!.Skin;
        Assert.NotNull(skin);
        Assert.Equal(new[] { "Bone", "Bone.001", "Bone.002" }, skin!.Joints.Select(j => j.Name).ToArray());
        Assert.Equal(3, skin.InverseBindMatrices.Count);

        // The vertex at the head of each bone, in mesh space, is the origin of that bone's space.
        for (int i = 0; i < 3; ++i)
        {
            var head = Vector3.Transform(new Vector3(0, 0, i), skin.InverseBindMatrices[i]);
            Assert.True(head.Length() < 1e-4f, $"joint {i}: bind pose head maps to {head}");
        }

        var mesh = skinNode.Mesh.Mesh;
        var joints = mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var weights = mesh.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        Assert.Equal(16, joints.Count);
        Assert.Equal(16, weights.Count);
        for (int v = 0; v < 16; ++v)
            Assert.Equal(1f, weights[v].X + weights[v].Y + weights[v].Z + weights[v].W, 4);

        // Ring z = 0 belongs to the first bone only, ring z = 3 to the last.
        Assert.Equal(0f, joints[0].X);
        Assert.Equal(1f, weights[0].X, 4);
        Assert.Equal(2f, joints[12].X);
        Assert.Equal(1f, weights[12].X, 4);
        // Ring z = 1 is shared by the first two bones.
        Assert.Equal(0.5f, weights[4].X, 3);
        Assert.Equal(0.5f, weights[4].Y, 3);
        Assert.Equal(new[] { 0f, 1f }, new[] { joints[4].X, joints[4].Y }.OrderBy(x => x).ToArray());
    }

    [Fact]
    public void ReadsShapeKeyAnimationAsMorphWeightTrack()
    {
        var content = Load("blend.shape_keys.blend");
        var animation = Assert.Single(content.Animations);
        var track = Assert.Single(animation.Tracks);
        Assert.Equal("Keyed", track.Target!.Name);

        // Frames 1..25 at 24 fps: one second, starting at time zero.
        Assert.Equal(0f, animation.StartTime, 4);
        Assert.Equal(1f, animation.EndTime, 3);

        var weights = new float[2];
        track.MorphWeights!.Evaluate(0f, weights);
        Assert.Equal(new[] { 0.5f, 0f }, weights);
        track.MorphWeights.Evaluate(1f, weights);
        Assert.Equal(0.5f, weights[0], 4);   // "Up" is not animated and keeps its value
        Assert.Equal(1f, weights[1], 3);
        track.MorphWeights.Evaluate(0.5f, weights);
        Assert.Equal(0.5f, weights[1], 2);   // Bezier ease in / out is symmetric
    }

    [Fact]
    public void ReadsObjectAndBoneAnimation()
    {
        var content = Load("blend.armature_anim.blend");
        var animation = Assert.Single(content.Animations);
        Assert.Equal(1f, animation.Duration, 3);

        var rig = animation.Tracks.Single(t => t.Target!.Name == "Rig");
        Assert.Null(rig.Rotation);
        Assert.Null(rig.Scale);
        Assert.Equal(Vector3.Zero, rig.Translation!.Evaluate(0f));
        var end = rig.Translation.Evaluate(1f);
        Assert.Equal(2f, end.X, 3);
        Assert.Equal(0f, end.Y, 3);

        // "Bone.001" turns by 90 degrees about its X axis between frame 1 and frame 25; the rest pose is unrotated.
        var bone = animation.Tracks.Single(t => t.Target!.Name == "Bone.001");
        var start = bone.Rotation!.Evaluate(0f);
        Assert.Equal(1f, Math.Abs(start.W), 3);
        var turned = bone.Rotation.Evaluate(1f);
        Assert.Equal(MathF.Sqrt(0.5f), Math.Abs(turned.W), 3);
        Assert.Equal(MathF.Sqrt(0.5f), Math.Abs(turned.X), 3);
        // Translation is the rest offset of the bone along its parent, unchanged by the rotation.
        Assert.Equal(1f, bone.Translation!.Evaluate(0.5f).Length(), 3);
    }

    [Fact]
    public void AnimationsSurviveConversionToGltfSpace()
    {
        var content = Load("blend.armature_anim.blend", gltfSpace: true);
        var rig = Assert.Single(content.Animations).Tracks.Single(t => t.Target!.Name == "Rig");
        var end = rig.Translation!.Evaluate(1f);
        Assert.Equal(2f, end.X, 3);   // X is shared by Blender and glTF space
        Assert.Equal(0f, end.Y, 3);
        Assert.Equal(0f, end.Z, 3);
    }

    [Fact]
    public void MatchesBlenderOwnGltfExportOfTheSameScene()
    {
        // samples/primitives holds TangentFaces as .blend and as a glb exported by Blender.
        var blend = Load("primitives.TangentFaces.blend", gltfSpace: true);
        var glb = new GltfFileFormat();
        Assert.True(glb.TryRead(StreamFileSystemEntry.FromEmbeddedResource("MeshTopologyToolkit.Tests.samples.primitives.TangentFaces.glb"), out var exported));

        (int Triangles, Vector3 Min, Vector3 Max) Measure(FileContainer content)
        {
            var triangles = 0;
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var node in content.Scenes.SelectMany(s => s.VisitAllChildren()).Where(n => n.Mesh != null))
            {
                var mesh = node.Mesh!.Mesh;
                var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
                var indices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
                triangles += indices.Count / 3;
                var world = node.GetWorldSpaceTransform();
                foreach (var i in indices)
                {
                    var p = world.TransformPosition(positions[i]);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
            }
            return (triangles, min, max);
        }

        var a = Measure(blend);
        var b = Measure(exported);
        Assert.Equal(b.Triangles, a.Triangles);
        Assert.True((a.Min - b.Min).Length() < 1e-3f, $"min {a.Min} vs {b.Min}");
        Assert.True((a.Max - b.Max).Length() < 1e-3f, $"max {a.Max} vs {b.Max}");
    }

    [Theory]
    [InlineData("blend.armature_anim.blend")]
    [InlineData("blend.shape_keys.blend")]
    [InlineData("blend.textured_packed.blend")]
    [InlineData("blend.ngon_materials.blend")]
    public void SurvivesAGltfRoundTrip(string resource)
    {
        var content = Load(resource, gltfSpace: true);
        var path = Path.Combine(Path.GetTempPath(), "blend-roundtrip-" + Guid.NewGuid().ToString("N") + ".glb");
        try
        {
            var glb = new GltfFileFormat();
            Assert.True(glb.TryWrite(new FileSystemEntry(path), content));

            Assert.True(glb.TryRead(new FileSystemEntry(path), out var copy));
            Assert.Equal(content.Meshes.Count, copy.Meshes.Count);
            Assert.Equal(content.Animations.Count, copy.Animations.Count);
            Assert.Equal(content.Skins.Count, copy.Skins.Count);
            // The glTF writer moves skinned meshes into nodes of their own, so compare the meshes placed in the scene, not all nodes.
            Assert.Equal(content.Scenes.Sum(s => s.VisitAllChildren().Count(n => n.Mesh != null)), copy.Scenes.Sum(s => s.VisitAllChildren().Count(n => n.Mesh != null)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ReadsBlender42File()
    {
        var content = Load("primitives.TangentFaces.blend");
        var node = Assert.Single(Assert.Single(content.Scenes).VisitAllChildren(), n => n.Mesh != null);
        var mesh = node.Mesh!.Mesh;
        Assert.True(mesh.DrawCalls.Count > 0);
        Assert.True(mesh.GetAttributeIndices(MeshAttributeKey.Position).Count % 3 == 0);
        Assert.True(mesh.HasAttribute(MeshAttributeKey.Normal));
        Assert.True(mesh.HasAttribute(MeshAttributeKey.TexCoord));
    }
}
