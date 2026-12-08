using System.Text;
using MeshTopologyToolkit.Fbx;

namespace MeshTopologyToolkit.Tests;

/// <summary>Character Creator writes uninitialised morph data into its ASCII FBX files: "-1.#QNAN" and denormals. The reader must take them as numbers.</summary>
public class FbxAsciiNonFiniteTests
{
    private static FbxDocument Parse(string text) => FbxFileFormat.Parse(Encoding.UTF8.GetBytes(text.Replace("\n", "\r\n")));

    [Fact]
    public void AnArrayWithMicrosoftNonFiniteNumbers_IsParsed_AndTheNumbersKeepTheirMeaning()
    {
        var doc = Parse(
            "; FBX 7.2.0 project file\n" +
            "Objects:  {\n" +
            "\tGeometry: 1, \"Geometry::Shape\", \"Shape\" {\n" +
            "\t\tNormals: *20 {\n" +
            "\t\t\ta: 7.90505033345994e-323,-1.#QNAN,6.36598737437801e-314,1.#INF,-1.#INF,1.#IND,1.#SNAN,0.5,0.25,0.125,1,2,3,4,5,6,7,8,9,10\n" +
            "\t\t}\n" +
            "\t}\n" +
            "}\n");

        var values = (double[])doc.Child("Objects")!.Child("Geometry")!.Child("Normals")!.Properties[0].Value;

        Assert.Equal(20, values.Length);
        Assert.Equal(7.90505033345994e-323, values[0]);
        Assert.True(double.IsNaN(values[1]));
        Assert.Equal(6.36598737437801e-314, values[2]);
        Assert.True(double.IsPositiveInfinity(values[3]));
        Assert.True(double.IsNegativeInfinity(values[4]));
        Assert.True(double.IsNaN(values[5]));
        Assert.True(double.IsNaN(values[6]));
        Assert.Equal(0.5, values[7]);
        Assert.Equal(10, values[19]);
    }

    [Fact]
    public void TheWordForms_NanAndInf_AreNumbersToo()
    {
        var doc = Parse(
            "; FBX 7.2.0 project file\n" +
            "Objects:  {\n" +
            "\tValues: *20 {\n" +
            "\t\ta: nan,-nan,NaN,-nan(ind),inf,-inf,+inf,Infinity,-Infinity,1,2,3,4,5,6,7,8,9,10,11\n" +
            "\t}\n" +
            "}\n");

        var values = (double[])doc.Child("Objects")!.Child("Values")!.Properties[0].Value;

        Assert.Equal(20, values.Length);
        for (int i = 0; i < 4; ++i)
            Assert.True(double.IsNaN(values[i]), $"values[{i}]");
        Assert.True(double.IsPositiveInfinity(values[4]));
        Assert.True(double.IsNegativeInfinity(values[5]));
        Assert.True(double.IsPositiveInfinity(values[6]));
        Assert.True(double.IsPositiveInfinity(values[7]));
        Assert.True(double.IsNegativeInfinity(values[8]));
        Assert.Equal(1, values[9]);
        Assert.Equal(11, values[19]);
    }

    [Fact]
    public void AShortRunWithANonFiniteNumber_GivesSingleDoubles()
    {
        var doc = Parse(
            "; FBX 7.2.0 project file\n" +
            "Objects:  {\n" +
            "\tP: \"Scale\", \"Vector\", \"\", \"A\", 1.#QNAN, -1.#INF, 2\n" +
            "}\n");

        var properties = doc.Child("Objects")!.Child("P")!.Properties;

        Assert.Equal(7, properties.Count);
        Assert.Equal("Scale", properties[0].AsString());
        Assert.True(double.IsNaN(properties[4].AsDouble()));
        Assert.True(double.IsNegativeInfinity(properties[5].AsDouble()));
        Assert.Equal(2, properties[6].AsDouble());
    }

    [Fact]
    public void WordsThatAreNotNumbers_StayStrings()
    {
        var doc = Parse(
            "; FBX 7.2.0 project file\n" +
            "Objects:  {\n" +
            "\tP: Information, Nanometer, Infra, -5\n" +
            "}\n");

        var properties = doc.Child("Objects")!.Child("P")!.Properties;

        Assert.Equal(4, properties.Count);
        Assert.Equal("Information", properties[0].AsString());
        Assert.Equal("Nanometer", properties[1].AsString());
        Assert.Equal("Infra", properties[2].AsString());
        Assert.Equal(-5, properties[3].AsInt());
    }
}
