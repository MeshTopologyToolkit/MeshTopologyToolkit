using System.Numerics;
using System.Text;
using MeshTopologyToolkit.Fbx;

namespace MeshTopologyToolkit.Tests;

/// <summary>FBX blend shapes: Deformer BlendShape -> BlendShapeChannel -> Shape become morph targets, DeformPercent becomes default weights and a weights track.</summary>
public class FbxBlendShapeTests
{
    // A quad of 4 control points with per-polygon-vertex normals and two channels:
    //  "Smile" (default 25%): one shape moving control points 1 and 3 (and tilting their normals), animated from 0 to 100% in one second.
    //  "Brow": a shape at 50% and one at 100% (an in-between), the full-weight one must win.
    private const string Fbx = @"; FBX 7.2.0 project file
Objects:  {
	Model: 100, ""Model::Face"", ""Mesh"" {
		Version: 232
	}
	Geometry: 200, ""Geometry::Face"", ""Mesh"" {
		Vertices: *12 {
			a: 0,0,0,100,0,0,100,100,0,0,100,0
		}
		PolygonVertexIndex: *4 {
			a: 0,1,2,-4
		}
		LayerElementNormal: 0 {
			Version: 101
			Name: """"
			MappingInformationType: ""ByPolygonVertex""
			ReferenceInformationType: ""Direct""
			Normals: *12 {
				a: 0,0,1,0,0,1,0,0,1,0,0,1
			}
		}
	}
	Deformer: 300, ""Deformer::Morpher"", ""BlendShape"" {
		Version: 100
	}
	Deformer: 301, ""SubDeformer::Smile"", ""BlendShapeChannel"" {
		Version: 100
		DeformPercent: 25
		FullWeights: *1 {
			a: 100
		}
		Properties70:  {
			P: ""DeformPercent"", ""Number"", """", ""A"", 25
		}
	}
	Deformer: 302, ""SubDeformer::Brow"", ""BlendShapeChannel"" {
		Version: 100
		FullWeights: *2 {
			a: 50,100
		}
	}
	Geometry: 400, ""Geometry::Smile"", ""Shape"" {
		Version: 100
		Indexes: *2 {
			a: 1,3
		}
		Vertices: *6 {
			a: 0,50,0,0,100,0
		}
		Normals: *6 {
			a: 0,0.1,0,0,0.2,0
		}
	}
	Geometry: 401, ""Geometry::Brow_half"", ""Shape"" {
		Version: 100
		Indexes: *1 {
			a: 0
		}
		Vertices: *3 {
			a: 10,0,0
		}
	}
	Geometry: 402, ""Geometry::Brow_full"", ""Shape"" {
		Version: 100
		Indexes: *1 {
			a: 0
		}
		Vertices: *3 {
			a: 20,0,0
		}
	}
	AnimationStack: 500, ""AnimStack::Take 001"", """" {
	}
	AnimationLayer: 501, ""AnimLayer::BaseLayer"", """" {
	}
	AnimationCurveNode: 502, ""AnimCurveNode::DeformPercent"", """" {
		Properties70:  {
			P: ""d|DeformPercent"", ""Number"", """", ""A"", 25
		}
	}
	AnimationCurve: 503, ""AnimCurve::"", """" {
		Default: 25
		KeyVer: 4009
		KeyTime: *2 {
			a: 0,46186158000
		}
		KeyValueFloat: *2 {
			a: 0,100
		}
	}
}
Connections:  {
	C: ""OO"",100,0
	C: ""OO"",200,100
	C: ""OO"",300,200
	C: ""OO"",301,300
	C: ""OO"",302,300
	C: ""OO"",400,301
	C: ""OO"",401,302
	C: ""OO"",402,302
	C: ""OO"",501,500
	C: ""OO"",502,501
	C: ""OP"",502,301,""DeformPercent""
	C: ""OP"",503,502,""d|DeformPercent""
}
";

    private static FileContainer Read(string text)
    {
        var files = new Dictionary<string, byte[]> { ["face.fbx"] = Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n")) };
        var format = new FileFormatCollection(true, new FbxFileFormat());
        Assert.True(format.TryRead(new InMemoryFileSystemEntry("face.fbx", files), out var content));
        return content;
    }

    private static Node MeshNode(FileContainer content)
    {
        var stack = new Stack<Node>(content.Scenes);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.Mesh?.Mesh != null)
                return node;
            foreach (var child in node.Children)
                stack.Push(child);
        }
        throw new Xunit.Sdk.XunitException("No node with a mesh.");
    }

    // The file is in centimetres: 0.01 turns it into metres.
    private const float Metre = 0.01f;

    private static void AssertVector(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} != {actual}");

    [Fact]
    public void ChannelsBecomeMorphTargets_WithTheirNames_AndDenseDeltasPerControlPoint()
    {
        var mesh = MeshNode(Read(Fbx)).Mesh!.Mesh;

        Assert.Equal(["Smile", "Brow"], mesh.MorphTargets.Select(t => t.Name));
        var smile = mesh.MorphTargets[0].PositionDeltas!;
        Assert.Equal(4, smile.Count);   // one per control point, 0 and 2 are not in the shape
        AssertVector(Vector3.Zero, smile[0]);
        AssertVector(new Vector3(0, 50, 0) * Metre, smile[1]);
        AssertVector(Vector3.Zero, smile[2]);
        AssertVector(new Vector3(0, 100, 0) * Metre, smile[3]);
    }

    [Fact]
    public void AChannelWithInBetweenShapes_GivesItsFullWeightShape()
    {
        var brow = MeshNode(Read(Fbx)).Mesh!.Mesh.MorphTargets[1];

        AssertVector(new Vector3(20, 0, 0) * Metre, brow.PositionDeltas![0]);
        Assert.Null(brow.NormalDeltas);   // the shapes have no normals
    }

    [Fact]
    public void NormalDeltas_FollowTheElementsOfTheNormalLayer()
    {
        var mesh = MeshNode(Read(Fbx)).Mesh!.Mesh;
        var normals = mesh.MorphTargets[0].NormalDeltas!;

        // Four normal elements (by polygon vertex), one per control point of the quad: elements 1 and 3 belong to control points 1 and 3.
        Assert.Equal(4, normals.Count);
        AssertVector(Vector3.Zero, normals[0]);
        AssertVector(new Vector3(0, 0.1f, 0), normals[1]);
        AssertVector(Vector3.Zero, normals[2]);
        AssertVector(new Vector3(0, 0.2f, 0), normals[3]);
    }

    [Fact]
    public void DeformPercent_IsTheDefaultWeightOfTheNodeThatHoldsTheMesh()
    {
        var node = MeshNode(Read(Fbx));

        Assert.NotNull(node.MorphWeights);   // survives the conversion to glTF space
        Assert.Equal([0.25f, 0f], node.MorphWeights);
    }

    [Fact]
    public void ADeformPercentCurve_BecomesAMorphWeightsTrackWithTheWeightsOfAllChannels()
    {
        var content = Read(Fbx);
        var node = MeshNode(content);

        var animation = Assert.Single(content.Animations);
        var track = Assert.Single(animation.Tracks, t => t.MorphWeights != null);
        Assert.Same(node, track.Target);
        var keys = track.MorphWeights!.Keys;
        Assert.Equal(2, keys.Count);
        Assert.Equal(0f, keys[0].Time, 4);
        Assert.Equal([0f, 0f], keys[0].Weights);
        Assert.Equal(1f, keys[1].Time, 4);
        Assert.Equal([1f, 0f], keys[1].Weights);   // 100 percent is weight 1; the channel without a curve keeps its default
    }

    [Fact]
    public void ANonFiniteDelta_IsPassedOnAsItIs()
    {
        var content = Read(Fbx.Replace("a: 0,50,0,0,100,0", "a: 0,-1.#QNAN,0,0,100,0"));

        var smile = MeshNode(content).Mesh!.Mesh.MorphTargets[0].PositionDeltas!;

        Assert.True(float.IsNaN(smile[1].Y));
        Assert.Equal(100 * Metre, smile[3].Y, 5);
    }

    [Fact]
    public void AMeshWithoutBlendShapes_HasNoMorphTargetsAndNoDefaultWeights()
    {
        var plain = Fbx.Replace("C: \"OO\",300,200", "C: \"OO\",300,999");
        var node = MeshNode(Read(plain));

        Assert.Empty(node.Mesh!.Mesh.MorphTargets);
        Assert.Null(node.MorphWeights);
    }
}
