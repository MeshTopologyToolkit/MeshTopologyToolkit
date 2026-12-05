using System.Globalization;
using System.Numerics;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    /// <summary>A COLLADA document with an index of its elements by id, and the parsing helpers for its text data.</summary>
    internal sealed class ColladaDocument
    {
        public ColladaDocument(XDocument document)
        {
            Root = document.Root ?? throw new FormatException("The document is empty.");
            if (Root.Name.LocalName != "COLLADA")
                throw new FormatException("The document is not a COLLADA document.");
            Ns = Root.Name.Namespace;
            foreach (var element in Root.DescendantsAndSelf())
            {
                var id = element.Attribute("id")?.Value;
                if (!string.IsNullOrEmpty(id) && !ById.ContainsKey(id!))
                    ById.Add(id!, element);
            }
        }

        public XElement Root { get; }

        public XNamespace Ns { get; }

        public Dictionary<string, XElement> ById { get; } = new Dictionary<string, XElement>(StringComparer.Ordinal);

        public XName N(string localName) => Ns + localName;

        /// <summary>Resolves a "#id" reference. Other URIs (external files) are not followed.</summary>
        public XElement? Find(string? url)
        {
            if (string.IsNullOrEmpty(url) || url![0] != '#')
                return null;
            return ById.TryGetValue(url.Substring(1), out var element) ? element : null;
        }

        public XElement? Find(XElement? reference, string attribute = "url") => Find(reference?.Attribute(attribute)?.Value);

        public IEnumerable<XElement> Library(string library, string item)
        {
            foreach (var lib in Root.Elements(N(library)))
                foreach (var element in lib.Elements(N(item)))
                    yield return element;
        }

        public static string? Id(XElement element) => element.Attribute("id")?.Value;

        public static string? Name(XElement element) => element.Attribute("name")?.Value ?? element.Attribute("id")?.Value;

        public static float[] ParseFloats(string? text, int capacity = 0)
        {
            var list = new List<float>(capacity);
            if (string.IsNullOrEmpty(text))
                return list.ToArray();
            int i = 0;
            while (i < text!.Length)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) ++i;
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])) ++i;
                if (i > start)
                {
                    var token = text.AsSpan(start, i - start);
                    if (float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                        list.Add(value);
                    else if (token.IndexOf("nan", StringComparison.OrdinalIgnoreCase) >= 0 || token.IndexOf("ind", StringComparison.OrdinalIgnoreCase) >= 0)
                        list.Add(0f);
                    else
                        throw new FormatException($"\"{token.ToString()}\" is not a number.");
                }
            }
            return list.ToArray();
        }

        public static int[] ParseInts(string? text, int capacity = 0)
        {
            var list = new List<int>(capacity);
            if (string.IsNullOrEmpty(text))
                return list.ToArray();
            int i = 0;
            while (i < text!.Length)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) ++i;
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i])) ++i;
                if (i > start)
                {
                    var token = text.AsSpan(start, i - start);
                    if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                        throw new FormatException($"\"{token.ToString()}\" is not an integer.");
                    list.Add(value);
                }
            }
            return list.ToArray();
        }

        public static string[] ParseWords(string? text)
            => string.IsNullOrWhiteSpace(text) ? Array.Empty<string>() : text!.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        public static int ParseInt(string? text, int defaultValue = 0)
            => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : defaultValue;

        public static float ParseFloat(string? text, float defaultValue = 0)
            => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : defaultValue;

        /// <summary>A COLLADA matrix (16 values, row by row, for column vectors) as a matrix for row vectors.</summary>
        public static Matrix4x4 ToMatrix(float[] values, int offset = 0)
        {
            if (values.Length < offset + 16)
                throw new FormatException("A matrix needs 16 values.");
            return Matrix4x4.Transpose(new Matrix4x4(
                values[offset + 0], values[offset + 1], values[offset + 2], values[offset + 3],
                values[offset + 4], values[offset + 5], values[offset + 6], values[offset + 7],
                values[offset + 8], values[offset + 9], values[offset + 10], values[offset + 11],
                values[offset + 12], values[offset + 13], values[offset + 14], values[offset + 15]));
        }
    }

    /// <summary>A COLLADA <c>source</c>: the array of values and the accessor that tells how to slice it.</summary>
    internal sealed class ColladaSource
    {
        private float[]? _floats;
        private string[]? _names;
        private readonly List<(string? Name, int Components)> _params = new List<(string?, int)>();

        public string? Id { get; private set; }

        /// <summary>Number of elements the accessor describes.</summary>
        public int Count { get; private set; }

        public int Stride { get; private set; } = 1;

        public int Offset { get; private set; }

        /// <summary>Number of values of every element that have a name (the others are padding).</summary>
        public int Components { get; private set; }

        public bool IsNames => _names != null;

        public static ColladaSource Read(XElement source, ColladaDocument doc)
        {
            var result = new ColladaSource { Id = ColladaDocument.Id(source) };
            int arrayLength = 0;

            var floatArray = source.Element(doc.N("float_array"));
            if (floatArray != null)
            {
                result._floats = ColladaDocument.ParseFloats(floatArray.Value, ColladaDocument.ParseInt(floatArray.Attribute("count")?.Value));
                arrayLength = result._floats.Length;
            }
            else
            {
                var intArray = source.Element(doc.N("int_array"));
                if (intArray != null)
                {
                    result._floats = ColladaDocument.ParseInts(intArray.Value).Select(i => (float)i).ToArray();
                    arrayLength = result._floats.Length;
                }
                else
                {
                    var names = source.Element(doc.N("Name_array")) ?? source.Element(doc.N("IDREF_array")) ?? source.Element(doc.N("SIDREF_array"));
                    if (names != null)
                    {
                        result._names = ColladaDocument.ParseWords(names.Value);
                        arrayLength = result._names.Length;
                    }
                    else if (source.Element(doc.N("bool_array")) is XElement bools)
                    {
                        result._floats = ColladaDocument.ParseWords(bools.Value).Select(w => w == "true" || w == "1" ? 1f : 0f).ToArray();
                        arrayLength = result._floats.Length;
                    }
                }
            }

            var accessor = source.Element(doc.N("technique_common"))?.Element(doc.N("accessor"));
            if (accessor != null)
            {
                result.Stride = Math.Max(1, ColladaDocument.ParseInt(accessor.Attribute("stride")?.Value, 1));
                result.Offset = Math.Max(0, ColladaDocument.ParseInt(accessor.Attribute("offset")?.Value));
                result.Count = ColladaDocument.ParseInt(accessor.Attribute("count")?.Value, -1);
                foreach (var param in accessor.Elements(doc.N("param")))
                {
                    var type = param.Attribute("type")?.Value ?? "float";
                    result._params.Add((param.Attribute("name")?.Value, ComponentsOf(type)));
                }
            }
            else
            {
                result.Count = -1;
            }
            if (result._params.Count == 0)
                result._params.Add(("", 1));

            // Every parameter occupies the number of slots of its type; a float4x4 parameter is a whole matrix.
            int used = 0;
            foreach (var p in result._params)
                used += p.Components;
            if (accessor != null && used > result.Stride && result._params.Count == 1)
                result.Stride = used;
            if (result.Count < 0)
                result.Count = arrayLength / Math.Max(1, result.Stride);
            result.Count = Math.Min(result.Count, Math.Max(0, (arrayLength - result.Offset) / Math.Max(1, result.Stride)));

            result.Components = result._params.Where(p => !string.IsNullOrEmpty(p.Name)).Sum(p => p.Components);
            if (result.Components == 0)
                result.Components = result._params.Sum(p => p.Components);
            if (result.Components > result.Stride)
                result.Components = result.Stride;
            return result;
        }

        private static int ComponentsOf(string type)
        {
            switch (type)
            {
                case "float2": case "int2": case "bool2": return 2;
                case "float3": case "int3": case "bool3": return 3;
                case "float4": case "int4": case "bool4": return 4;
                case "float3x3": return 9;
                case "float4x4": return 16;
                default: return 1;
            }
        }

        /// <summary>The named values of every element, element after element.</summary>
        public float[] GetFloats()
        {
            if (_floats == null)
                throw new FormatException($"Source \"{Id}\" has no numeric data.");
            var result = new float[Count * Components];
            // Positions of the named values inside an element.
            var slots = new List<int>();
            int slot = 0;
            bool anyNamed = _params.Any(p => !string.IsNullOrEmpty(p.Name));
            foreach (var p in _params)
            {
                if (!anyNamed || !string.IsNullOrEmpty(p.Name))
                    for (int k = 0; k < p.Components; ++k)
                        slots.Add(slot + k);
                slot += p.Components;
            }
            for (int e = 0; e < Count; ++e)
            {
                for (int c = 0; c < Components && c < slots.Count; ++c)
                {
                    int index = Offset + e * Stride + slots[c];
                    result[e * Components + c] = index < _floats.Length ? _floats[index] : 0f;
                }
            }
            return result;
        }

        public string[] GetNames()
        {
            if (_names == null)
                throw new FormatException($"Source \"{Id}\" has no names.");
            return _names;
        }

        public Vector3[] GetVector3()
        {
            var values = GetFloats();
            var result = new Vector3[Count];
            for (int i = 0; i < Count; ++i)
                result[i] = new Vector3(values[i * Components], Components > 1 ? values[i * Components + 1] : 0, Components > 2 ? values[i * Components + 2] : 0);
            return result;
        }

        public Vector2[] GetVector2()
        {
            var values = GetFloats();
            var result = new Vector2[Count];
            for (int i = 0; i < Count; ++i)
                result[i] = new Vector2(values[i * Components], Components > 1 ? values[i * Components + 1] : 0);
            return result;
        }

        public Vector4[] GetColors()
        {
            var values = GetFloats();
            var result = new Vector4[Count];
            for (int i = 0; i < Count; ++i)
            {
                int o = i * Components;
                switch (Components)
                {
                    case 1: result[i] = new Vector4(values[o], values[o], values[o], 1); break;
                    case 2: result[i] = new Vector4(values[o], values[o + 1], 0, 1); break;
                    case 3: result[i] = new Vector4(values[o], values[o + 1], values[o + 2], 1); break;
                    default: result[i] = new Vector4(values[o], values[o + 1], values[o + 2], values[o + 3]); break;
                }
            }
            return result;
        }
    }
}
