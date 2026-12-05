using MeshTopologyToolkit.Collada;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Tests;

public class ColladaReaderTests
{
    private const string Header = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<COLLADA xmlns=\"http://www.collada.org/2005/11/COLLADASchema\" version=\"1.4.1\">\n";

    private static string Source(string id, int stride, string values, params string[] names)
    {
        int count = values.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length / stride;
        var sb = new StringBuilder();
        sb.Append($"<source id=\"{id}\"><float_array id=\"{id}-a\" count=\"{count * stride}\">{values}</float_array><technique_common><accessor source=\"#{id}-a\" count=\"{count}\" stride=\"{stride}\">");
        foreach (var n in names)
            sb.Append($"<param name=\"{n}\" type=\"float\"/>");
        sb.Append("</accessor></technique_common></source>");
        return sb.ToString();
    }

    private static string Positions(string id, string values) => Source(id, 3, values, "X", "Y", "Z");

    private static string Geometry(string id, string positions, string primitives, string extraSources = "", string verticesExtra = "")
        => $"<geometry id=\"{id}\" name=\"{id}\"><mesh>{Positions(id + "-pos", positions)}{extraSources}<vertices id=\"{id}-v\"><input semantic=\"POSITION\" source=\"#{id}-pos\"/>{verticesExtra}</vertices>{primitives}</mesh></geometry>";

    private static string Document(string body, string asset = "<asset><unit meter=\"1\" name=\"meter\"/><up_axis>Y_UP</up_axis></asset>")
        => Header + asset + body + "</COLLADA>";

    private static bool TryRead(string xml, out FileContainer content)
        => new ColladaFileFormat().TryRead(new InMemoryFileSystemEntry("test.dae", Encoding.UTF8.GetBytes(xml)), out content);

    private static FileContainer Read(string xml)
    {
        Assert.True(TryRead(xml, out var content));
        return content;
    }

    private static List<Vector3> CornerPositions(IMesh mesh, MeshDrawCall draw)
    {
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var indices = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        return Enumerable.Range(draw.StartIndex, draw.NumIndices).Select(i => positions[indices[i]]).ToList();
    }

    private const string Quad = "0 0 0  1 0 0  1 1 0  0 1 0";

    [Fact]
    public void PolylistQuadBecomesTwoTriangles()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<polylist count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><vcount>4</vcount><p>0 1 2 3</p></polylist>") + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        var draw = Assert.Single(mesh.DrawCalls);
        Assert.Equal(MeshTopology.TriangleList, draw.Type);
        Assert.Equal(6, draw.NumIndices);
        var corners = CornerPositions(mesh, draw);
        // The winding of the polygon is kept: counter-clockwise seen from +Z.
        for (int i = 0; i < 6; i += 3)
            Assert.True(Vector3.Cross(corners[i + 1] - corners[i], corners[i + 2] - corners[i]).Z > 0);
    }

    [Fact]
    public void ConcavePolygonIsTriangulatedInItsPlane()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", "0 0 0  2 0 0  2 1 0  1 1 0  1 2 0  0 2 0",
            "<polygons count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2 3 4 5</p></polygons>") + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        var corners = CornerPositions(mesh, Assert.Single(mesh.DrawCalls));
        Assert.Equal(12, corners.Count);
        double area = 0;
        for (int i = 0; i < corners.Count; i += 3)
            area += Vector3.Cross(corners[i + 1] - corners[i], corners[i + 2] - corners[i]).Length() * 0.5;
        Assert.Equal(3.0, area, 4);
    }

    [Fact]
    public void TriStripsAndFansAreExpanded()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<tristrips count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 3 2</p></tristrips>" +
            "<trifans count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2 3</p></trifans>") + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        Assert.Equal(2, mesh.DrawCalls.Count);
        Assert.All(mesh.DrawCalls, d => Assert.Equal(6, d.NumIndices));
        // The second triangle of the strip has its winding flipped back: both triangles face +Z.
        var strip = CornerPositions(mesh, mesh.DrawCalls[0]);
        for (int i = 0; i < 6; i += 3)
            Assert.True(Vector3.Cross(strip[i + 1] - strip[i], strip[i + 2] - strip[i]).Z > 0);
    }

    [Fact]
    public void LinesBecomeLineDrawCalls()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<lines count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1</p></lines>" +
            "<linestrips count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>1 2 3</p></linestrips>") + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        Assert.All(mesh.DrawCalls, d => Assert.Equal(MeshTopology.LineList, d.Type));
        Assert.Equal(2 + 4, mesh.DrawCalls.Sum(d => d.NumIndices));
    }

    [Fact]
    public void PrimitivesWithDifferentMaterialsAreSeparateDrawCalls()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\" material=\"a\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2</p></triangles>" +
            "<triangles count=\"1\" material=\"b\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 2 3</p></triangles>" +
            "<triangles count=\"1\" material=\"a\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 3</p></triangles>") + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        Assert.Equal(3, mesh.DrawCalls.Count);
        Assert.Equal(new[] { 0, 1, 0 }, mesh.DrawCalls.Select(d => d.MaterialIndex).ToArray());
        Assert.Equal(new[] { 0, 3, 6 }, mesh.DrawCalls.Select(d => d.StartIndex).ToArray());
    }

    [Fact]
    public void InputsOfVerticesAreExpanded()
    {
        var normals = Source("g-n", 3, "0 0 1  0 0 1  0 0 1  0 0 1", "X", "Y", "Z");
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2</p></triangles>",
            normals, "<input semantic=\"NORMAL\" source=\"#g-n\"/>") + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var n));
        Assert.Equal(Vector3.UnitZ, n[0]);
        Assert.Equal(new[] { 0, 1, 2 }, mesh.GetAttributeIndices(MeshAttributeKey.Normal).ToArray());
    }

    [Fact]
    public void TextureCoordinatesWithThreeComponentsAndColorsAreConverted()
    {
        var uv = Source("g-uv", 3, "0 0 0  1 0 0  1 1 0  0 1 0", "S", "T", "P");
        var color = Source("g-c", 3, "1 0 0  0 1 0  0 0 1  1 1 1", "R", "G", "B");
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><input semantic=\"TEXCOORD\" source=\"#g-uv\" offset=\"1\" set=\"1\"/><input semantic=\"COLOR\" source=\"#g-c\" offset=\"2\"/><p>0 0 0  1 1 1  2 2 2</p></triangles>",
            uv + color) + "</library_geometries>"));
        var mesh = Assert.Single(content.Meshes);
        Assert.True(mesh.TryGetAttribute<Vector2>(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), out var uvs));
        Assert.Equal(new Vector2(1, 1), uvs[2]);
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Color, out var colors));
        Assert.Equal(new Vector4(0, 1, 0, 1), colors[1]);
    }

    [Fact]
    public void ArraysMaySeparateValuesWithTabsAndNewLines()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", "0\t0\t0\n1\t0\t0\r\n0\t1\t0",
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0\t1\n2</p></triangles>") + "</library_geometries>"));
        Assert.Equal(3, Assert.Single(content.Meshes).GetAttribute<Vector3>(MeshAttributeKey.Position).Count);
    }

    [Fact]
    public void GeometryWithoutPrimitivesIsNotAMesh()
    {
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad, "") + "</library_geometries>"));
        Assert.Empty(content.Meshes);
    }

    private static string Scene(string nodes) => $"<library_visual_scenes><visual_scene id=\"s\" name=\"scene\">{nodes}</visual_scene></library_visual_scenes><scene><instance_visual_scene url=\"#s\"/></scene>";

    [Fact]
    public void TransformStackIsComposedInDocumentOrder()
    {
        // Column vectors: scale first, then rotate, then translate (the last element in the file is applied first).
        var content = Read(Document(Scene(
            "<node id=\"a\" name=\"a\"><translate>1 2 3</translate><rotate>0 0 1 90</rotate><scale>2 2 2</scale></node>" +
            "<node id=\"b\" name=\"b\"><matrix>0 -2 0 1  2 0 0 2  0 0 2 3  0 0 0 1</matrix></node>")));
        var scene = Assert.Single(content.Scenes);
        var a = scene.Children[0].Transform.ToMatrix();
        var b = scene.Children[1].Transform.ToMatrix();
        var point = new Vector3(1, 0, 0);
        Assert.True(Vector3.Distance(Vector3.Transform(point, a), new Vector3(1, 4, 3)) < 1e-4f, Vector3.Transform(point, a).ToString());
        Assert.True(Vector3.Distance(Vector3.Transform(point, b), Vector3.Transform(point, a)) < 1e-4f);
    }

    [Fact]
    public void MissingAssetMeansMetersAndYUp()
    {
        var content = Read(Header + "<library_visual_scenes><visual_scene id=\"s\"><node id=\"n\"/></visual_scene></library_visual_scenes></COLLADA>");
        Assert.NotNull(content.FileToGltfTransform);
        Assert.Equal(1f, content.FileToGltfTransform!.Scale);
        Assert.Equal(SpaceTransform.XYZ, content.FileToGltfTransform.Rotation);
    }

    [Fact]
    public void UnitAndUpAxisAreReadSeparately()
    {
        var scaleOnly = Read(Document("", "<asset><unit meter=\"0.01\" name=\"centimeter\"/></asset>"));
        Assert.Equal(0.01f, scaleOnly.FileToGltfTransform!.Scale, 5);
        Assert.Equal(SpaceTransform.XYZ, scaleOnly.FileToGltfTransform.Rotation);

        var axisOnly = Read(Document("", "<asset><up_axis>Z_UP</up_axis></asset>"));
        Assert.Equal(1f, axisOnly.FileToGltfTransform!.Scale);
        Assert.Equal(SpaceTransform.X_ZY, axisOnly.FileToGltfTransform.Rotation);
    }

    [Fact]
    public void TextureCoordinatesAreFlippedWhenConvertedToGltfSpace()
    {
        var uv = Source("g-uv", 2, "0 0  1 0  0 0.25  1 1", "S", "T");
        var content = Read(Document("<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><input semantic=\"TEXCOORD\" source=\"#g-uv\" offset=\"1\"/><p>0 0  1 1  2 2</p></triangles>", uv) + "</library_geometries>"));
        Assert.True(content.FileToGltfTransform!.FlipV);
        var gltf = content.ToGltfSpace();
        var uvs = gltf.Meshes[0].GetAttribute<Vector2>(MeshAttributeKey.TexCoord);
        Assert.Contains(uvs, v => Math.Abs(v.Y - 0.75f) < 1e-5f);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not xml at all")]
    [InlineData("<COLLADA xmlns=\"http://www.collada.org/2005/11/COLLADASchema\"><library_geometries><geometry id=\"g\"><mesh></library_geometries></COLLADA>")]
    [InlineData("<html></html>")]
    public void MalformedDocumentsAreRejected(string xml)
    {
        Assert.False(TryRead(xml, out _));
    }

    [Fact]
    public void BadIndexOrNumberIsRejectedButAMissingOptionalSourceIsIgnored()
    {
        // An attribute whose source does not exist is left out; the mesh is still read.
        Assert.True(TryRead(Document("<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><input semantic=\"NORMAL\" source=\"#nope\" offset=\"1\"/><p>0 0 1 0 2 0</p></triangles>") + "</library_geometries>"), out var content));
        var mesh = Assert.Single(content.Meshes);
        Assert.False(mesh.HasAttribute(MeshAttributeKey.Normal));
        Assert.False(TryRead(Document("<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 99</p></triangles>") + "</library_geometries>"), out _));
        Assert.False(TryRead(Document("<library_geometries>" + Geometry("g", "0 0 x  1 0 0  1 1 0",
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2</p></triangles>") + "</library_geometries>"), out _));
    }

    [Fact]
    public void NodeInstancesAreCopiedAndGeometryIsBoundToMaterials()
    {
        var effects = "<library_effects><effect id=\"e\"><profile_COMMON><technique sid=\"common\"><phong><diffuse><color>1 0 0 1</color></diffuse><specular><color>1 1 1 1</color></specular><shininess><float>32</float></shininess></phong></technique></profile_COMMON></effect></library_effects>" +
            "<library_materials><material id=\"m\" name=\"red\"><instance_effect url=\"#e\"/></material></library_materials>";
        var geometry = "<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\" material=\"sym\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2</p></triangles>") + "</library_geometries>";
        var nodes = "<library_nodes><node id=\"proto\" name=\"proto\"><instance_geometry url=\"#g\"><bind_material><technique_common><instance_material symbol=\"sym\" target=\"#m\"/></technique_common></bind_material></instance_geometry></node></library_nodes>" +
            Scene("<node id=\"i1\" name=\"i1\"><translate>5 0 0</translate><instance_node url=\"#proto\"/></node><node id=\"i2\" name=\"i2\"><instance_node url=\"#proto\"/></node>");
        var content = Read(Document(effects + geometry + nodes));

        var scene = Assert.Single(content.Scenes);
        Assert.Equal(2, scene.Children.Count);
        var inst1 = scene.Children[0].Children.Single();
        var inst2 = scene.Children[1].Children.Single();
        Assert.Equal("proto", inst1.Name);
        Assert.NotNull(inst1.Mesh);
        Assert.NotNull(inst2.Mesh);
        var material = Assert.Single(inst1.Mesh!.Materials);
        Assert.Equal("red", material.Name);
        Assert.Equal(new Vector4(1, 0, 0, 1), material.Vector4Params[MaterialParam.BaseColor]);
        Assert.Single(content.Materials);
        // Shininess 32 gives a smooth surface.
        Assert.True(material.ScalarParams[MaterialParam.RoughnessFactor] < 0.3f);
    }

    [Fact]
    public void TextureThroughSamplerAndSurfaceWithTransparencyAndDoubleSided()
    {
        var png = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 });
        var images = $"<library_images><image id=\"img\" name=\"tex\"><init_from>data:image/png;base64,{png}</init_from></image></library_images>";
        var effects = "<library_effects><effect id=\"e\"><profile_COMMON>" +
            "<newparam sid=\"surf\"><surface type=\"2D\"><init_from>img</init_from></surface></newparam>" +
            "<newparam sid=\"samp\"><sampler2D><source>surf</source><wrap_s>CLAMP</wrap_s><wrap_t>MIRROR</wrap_t><minfilter>NEAREST</minfilter></sampler2D></newparam>" +
            "<technique sid=\"common\"><lambert><diffuse><texture texture=\"samp\" texcoord=\"UV\"/></diffuse><transparent opaque=\"A_ONE\"><color>0 0 0 1</color></transparent><transparency><float>0.5</float></transparency></lambert>" +
            "<extra><technique profile=\"MAX3D\"><double_sided>1</double_sided></technique></extra></technique></profile_COMMON></effect></library_effects>" +
            "<library_materials><material id=\"m\"><instance_effect url=\"#e\"/></material></library_materials>";
        var geometry = "<library_geometries>" + Geometry("g", Quad,
            "<triangles count=\"1\" material=\"sym\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2</p></triangles>") + "</library_geometries>";
        var scene = Scene("<node id=\"n\"><instance_geometry url=\"#g\"><bind_material><technique_common><instance_material symbol=\"sym\" target=\"#m\"><bind_vertex_input semantic=\"UV\" input_semantic=\"TEXCOORD\" input_set=\"1\"/></instance_material></technique_common></bind_material></instance_geometry></node>");
        var content = Read(Document(images + effects + geometry + scene));

        var material = Assert.Single(content.Materials);
        Assert.True(material.DoubleSided);
        Assert.Equal(AlphaMode.Blend, material.AlphaMode);
        Assert.Equal(0.5f, material.Vector4Params[MaterialParam.BaseColor].W, 4);
        var texture = material.TextureParams[MaterialParam.BaseColor];
        Assert.Equal(TextureWrap.Clamp, texture.WrapU);
        Assert.Equal(TextureWrap.Mirror, texture.WrapV);
        Assert.Equal(TextureFilter.Nearest, texture.Filter);
        Assert.Equal(1, material.TexCoordParams[MaterialParam.BaseColor]);
        Assert.Equal(7, texture.FileSystemEntry!.ReadAllBytes().Length);
        Assert.Single(content.Textures);
    }

    private const string SkinParts =
        "<library_controllers><controller id=\"c\" name=\"skin\"><skin source=\"#g\"><bind_shape_matrix>1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1</bind_shape_matrix>" +
        "<source id=\"c-j\"><Name_array id=\"c-j-a\" count=\"2\">j1 j2</Name_array><technique_common><accessor source=\"#c-j-a\" count=\"2\"><param name=\"JOINT\" type=\"name\"/></accessor></technique_common></source>" +
        "<source id=\"c-b\"><float_array id=\"c-b-a\" count=\"32\">1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1  1 0 0 -1 0 1 0 0 0 0 1 0 0 0 0 1</float_array><technique_common><accessor source=\"#c-b-a\" count=\"2\" stride=\"16\"><param name=\"TRANSFORM\" type=\"float4x4\"/></accessor></technique_common></source>" +
        "<source id=\"c-w\"><float_array id=\"c-w-a\" count=\"2\">1 0.5</float_array><technique_common><accessor source=\"#c-w-a\" count=\"2\"><param name=\"WEIGHT\" type=\"float\"/></accessor></technique_common></source>" +
        "<joints><input semantic=\"JOINT\" source=\"#c-j\"/><input semantic=\"INV_BIND_MATRIX\" source=\"#c-b\"/></joints>" +
        "<vertex_weights count=\"3\"><input semantic=\"JOINT\" source=\"#c-j\" offset=\"0\"/><input semantic=\"WEIGHT\" source=\"#c-w\" offset=\"1\"/><vcount>1 2 1</vcount><v>0 0  0 1 1 1  1 0</v></vertex_weights>" +
        "</skin></controller></library_controllers>";

    private static string SkinDocument(string extraNodes = "")
        => Document("<library_geometries>" + Geometry("g", "0 0 0  1 0 0  2 0 0",
            "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#g-v\" offset=\"0\"/><p>0 1 2</p></triangles>") + "</library_geometries>" + SkinParts +
            Scene("<node id=\"root\" name=\"root\"><node id=\"j1\" sid=\"j1\" name=\"j1\" type=\"JOINT\"><node id=\"j2\" sid=\"j2\" name=\"j2\" type=\"JOINT\"><translate>1 0 0</translate></node></node></node>" +
                "<node id=\"mesh\" name=\"mesh\"><instance_controller url=\"#c\"><skeleton>#j1</skeleton></instance_controller></node>" + extraNodes));

    [Fact]
    public void SkinBindsJointsInverseBindMatricesAndWeights()
    {
        var content = Read(SkinDocument());
        var skin = Assert.Single(content.Skins);
        Assert.Equal(new[] { "j1", "j2" }, skin.Joints.Select(j => j.Name).ToArray());
        Assert.Equal(Matrix4x4.Identity, skin.InverseBindMatrices[0]);
        Assert.Equal(-1f, skin.InverseBindMatrices[1].M41, 5);
        Assert.Equal("j1", skin.Skeleton!.Name);

        var meshNode = content.Scenes[0].Children.Single(n => n.Name == "mesh");
        Assert.Same(skin, meshNode.Mesh!.Skin);
        var mesh = Assert.Single(content.Meshes);
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints));
        Assert.True(mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights));
        Assert.Equal(1f, weights[0].X, 5);
        // Vertex 1 has weights 0.5 (joint 0) and 0.5 (joint 1), normalised.
        Assert.Equal(0.5f, weights[1].X, 5);
        Assert.Equal(0.5f, weights[1].Y, 5);
        Assert.Equal(0f, joints[0].X);
        Assert.Equal(1f, joints[2].X);
        // The unskinned geometry is not a second mesh.
        Assert.Single(content.Meshes);
    }

    [Fact]
    public void BindShapeMatrixIsFoldedIntoInverseBindMatrices()
    {
        var xml = SkinDocument().Replace("<bind_shape_matrix>1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1</bind_shape_matrix>", "<bind_shape_matrix>1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1</bind_shape_matrix>".Replace("1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1", "2 0 0 0 0 2 0 0 0 0 2 0 0 0 0 1"));
        var skin = Assert.Single(Read(xml).Skins);
        // A vertex (1,0,0) goes through the bind shape (2,0,0) and then the inverse bind matrix of joint 2 (a shift by -1).
        Assert.True(Vector3.Distance(Vector3.Transform(new Vector3(1, 0, 0), skin.InverseBindMatrices[1]), new Vector3(1, 0, 0)) < 1e-5f);
    }

    [Fact]
    public void RotationAnimationBecomesATrack()
    {
        var animations = "<library_animations><animation id=\"a\">" +
            "<source id=\"a-t\"><float_array id=\"a-t-a\" count=\"2\">0 1</float_array><technique_common><accessor source=\"#a-t-a\" count=\"2\"><param name=\"TIME\" type=\"float\"/></accessor></technique_common></source>" +
            "<source id=\"a-o\"><float_array id=\"a-o-a\" count=\"2\">0 90</float_array><technique_common><accessor source=\"#a-o-a\" count=\"2\"><param name=\"ANGLE\" type=\"float\"/></accessor></technique_common></source>" +
            "<source id=\"a-i\"><Name_array id=\"a-i-a\" count=\"2\">LINEAR LINEAR</Name_array><technique_common><accessor source=\"#a-i-a\" count=\"2\"><param name=\"INTERPOLATION\" type=\"name\"/></accessor></technique_common></source>" +
            "<sampler id=\"a-s\"><input semantic=\"INPUT\" source=\"#a-t\"/><input semantic=\"OUTPUT\" source=\"#a-o\"/><input semantic=\"INTERPOLATION\" source=\"#a-i\"/></sampler>" +
            "<channel source=\"#a-s\" target=\"n/rot.ANGLE\"/></animation></library_animations>";
        var content = Read(Document(Scene("<node id=\"n\" name=\"n\"><rotate sid=\"rot\">0 0 1 0</rotate></node>") + animations));
        var clip = Assert.Single(content.Animations);
        var track = Assert.Single(clip.Tracks);
        Assert.Equal("n", track.Target!.Name);
        Assert.Null(track.Translation);
        var q = track.Rotation!.Evaluate(1f);
        var expected = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        Assert.True(MathF.Abs(Quaternion.Dot(q, expected)) > 0.9999f);
        var half = track.Rotation.Evaluate(0.5f);
        Assert.True(MathF.Abs(Quaternion.Dot(half, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4))) > 0.999f);
    }

    [Fact]
    public void MatrixAnimationAndClipsAreRead()
    {
        string Anim(string id, string target, string times, string values) =>
            $"<animation id=\"{id}\"><source id=\"{id}-t\"><float_array id=\"{id}-t-a\" count=\"2\">{times}</float_array><technique_common><accessor source=\"#{id}-t-a\" count=\"2\"><param name=\"TIME\" type=\"float\"/></accessor></technique_common></source>" +
            $"<source id=\"{id}-o\"><float_array id=\"{id}-o-a\" count=\"32\">{values}</float_array><technique_common><accessor source=\"#{id}-o-a\" count=\"2\" stride=\"16\"><param name=\"TRANSFORM\" type=\"float4x4\"/></accessor></technique_common></source>" +
            $"<sampler id=\"{id}-s\"><input semantic=\"INPUT\" source=\"#{id}-t\"/><input semantic=\"OUTPUT\" source=\"#{id}-o\"/></sampler><channel source=\"#{id}-s\" target=\"{target}\"/></animation>";
        var identity = "1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1";
        var moved = "1 0 0 4 0 1 0 0 0 0 1 0 0 0 0 1";
        var animations = "<library_animations>" + Anim("a1", "n/transform", "0 2", identity + " " + moved) + Anim("a2", "m/transform", "0 1", identity + " " + moved) + "</library_animations>" +
            "<library_animation_clips><animation_clip id=\"c1\" name=\"first\"><instance_animation url=\"#a1\"/></animation_clip></library_animation_clips>";
        var content = Read(Document(Scene("<node id=\"n\" name=\"n\"><matrix sid=\"transform\">" + identity + "</matrix></node><node id=\"m\" name=\"m\"><matrix sid=\"transform\">" + identity + "</matrix></node>") + animations));
        Assert.Equal(2, content.Animations.Count);
        var first = content.Animations.Single(a => a.Name == "first");
        Assert.Equal(2f, first.Duration, 4);
        var track = Assert.Single(first.Tracks);
        Assert.True(Vector3.Distance(track.Translation!.Evaluate(1f), new Vector3(2, 0, 0)) < 1e-4f);
        Assert.Null(track.Rotation);
    }

    [Fact]
    public void BezierChannelIsResampledAsLinearKeys()
    {
        var animations = "<library_animations><animation id=\"a\">" +
            "<source id=\"a-t\"><float_array id=\"a-t-a\" count=\"2\">0 1</float_array><technique_common><accessor source=\"#a-t-a\" count=\"2\"><param name=\"TIME\" type=\"float\"/></accessor></technique_common></source>" +
            "<source id=\"a-o\"><float_array id=\"a-o-a\" count=\"2\">0 10</float_array><technique_common><accessor source=\"#a-o-a\" count=\"2\"><param name=\"X\" type=\"float\"/></accessor></technique_common></source>" +
            "<source id=\"a-i\"><Name_array id=\"a-i-a\" count=\"2\">BEZIER BEZIER</Name_array><technique_common><accessor source=\"#a-i-a\" count=\"2\"><param name=\"INTERPOLATION\" type=\"name\"/></accessor></technique_common></source>" +
            "<source id=\"a-in\"><float_array id=\"a-in-a\" count=\"4\">-0.33 0  0.67 10</float_array><technique_common><accessor source=\"#a-in-a\" count=\"2\" stride=\"2\"><param name=\"X\" type=\"float\"/><param name=\"Y\" type=\"float\"/></accessor></technique_common></source>" +
            "<source id=\"a-out\"><float_array id=\"a-out-a\" count=\"4\">0.33 0  1.33 10</float_array><technique_common><accessor source=\"#a-out-a\" count=\"2\" stride=\"2\"><param name=\"X\" type=\"float\"/><param name=\"Y\" type=\"float\"/></accessor></technique_common></source>" +
            "<sampler id=\"a-s\"><input semantic=\"INPUT\" source=\"#a-t\"/><input semantic=\"OUTPUT\" source=\"#a-o\"/><input semantic=\"INTERPOLATION\" source=\"#a-i\"/><input semantic=\"IN_TANGENT\" source=\"#a-in\"/><input semantic=\"OUT_TANGENT\" source=\"#a-out\"/></sampler>" +
            "<channel source=\"#a-s\" target=\"n/t.X\"/></animation></library_animations>";
        var content = Read(Document(Scene("<node id=\"n\" name=\"n\"><translate sid=\"t\">0 0 0</translate></node>") + animations));
        var track = Assert.Single(Assert.Single(content.Animations).Tracks);
        // Ease in and out: sampled in between, and the middle is the middle.
        Assert.True(track.Translation!.Keys.Count >= 20);
        Assert.Equal(5f, track.Translation.Evaluate(0.5f).X, 1);
        Assert.True(track.Translation.Evaluate(0.1f).X < 1.0f);
    }

    [Fact]
    public void MorphControllerGivesTargetsAndAnimatedWeights()
    {
        var geometries = "<library_geometries>" + Geometry("base", "0 0 0  1 0 0  0 1 0", "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#base-v\" offset=\"0\"/><p>0 1 2</p></triangles>") +
            Geometry("up", "0 0 1  1 0 1  0 1 1", "<triangles count=\"1\"><input semantic=\"VERTEX\" source=\"#up-v\" offset=\"0\"/><p>0 1 2</p></triangles>") + "</library_geometries>";
        var controllers = "<library_controllers><controller id=\"mc\" name=\"morph\"><morph source=\"#base\" method=\"NORMALIZED\">" +
            "<source id=\"mc-t\"><IDREF_array id=\"mc-t-a\" count=\"1\">up</IDREF_array><technique_common><accessor source=\"#mc-t-a\" count=\"1\"><param name=\"IDREF\" type=\"IDREF\"/></accessor></technique_common></source>" +
            "<source id=\"mc-w\"><float_array id=\"mc-w-a\" count=\"1\">0.25</float_array><technique_common><accessor source=\"#mc-w-a\" count=\"1\"><param name=\"MORPH_WEIGHT\" type=\"float\"/></accessor></technique_common></source>" +
            "<targets><input semantic=\"MORPH_TARGET\" source=\"#mc-t\"/><input semantic=\"MORPH_WEIGHT\" source=\"#mc-w\"/></targets></morph></controller></library_controllers>";
        var animations = "<library_animations><animation id=\"a\">" +
            "<source id=\"a-t\"><float_array id=\"a-t-a\" count=\"2\">0 1</float_array><technique_common><accessor source=\"#a-t-a\" count=\"2\"><param name=\"TIME\" type=\"float\"/></accessor></technique_common></source>" +
            "<source id=\"a-o\"><float_array id=\"a-o-a\" count=\"2\">0 1</float_array><technique_common><accessor source=\"#a-o-a\" count=\"2\"><param name=\"MORPH_WEIGHT\" type=\"float\"/></accessor></technique_common></source>" +
            "<sampler id=\"a-s\"><input semantic=\"INPUT\" source=\"#a-t\"/><input semantic=\"OUTPUT\" source=\"#a-o\"/></sampler><channel source=\"#a-s\" target=\"mc/morph-weights(0)\"/></animation></library_animations>";
        var content = Read(Document(geometries + controllers + Scene("<node id=\"n\" name=\"n\"><instance_controller url=\"#mc\"/></node>") + animations));

        var mesh = Assert.Single(content.Meshes);
        var target = Assert.Single(mesh.MorphTargets);
        Assert.Equal("up", target.Name);
        Assert.Equal(Vector3.UnitZ, target.PositionDeltas![1]);
        var node = content.Scenes[0].Children[0];
        Assert.Equal(new[] { 0.25f }, node.MorphWeights);
        var track = Assert.Single(Assert.Single(content.Animations).Tracks);
        var weights = new float[1];
        track.MorphWeights!.Evaluate(0.5f, weights);
        Assert.Equal(0.5f, weights[0], 4);
    }
}
