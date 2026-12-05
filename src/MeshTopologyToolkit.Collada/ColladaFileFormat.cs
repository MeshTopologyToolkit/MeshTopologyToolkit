using System.Xml;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    /// <summary>
    /// Reads and writes COLLADA (.dae) files: geometry, materials and textures, node hierarchies, skins, morph targets and animations.
    /// See <see cref="ColladaFileReader"/> for what is read; the writer produces a COLLADA 1.4.1 document with the same content.
    /// </summary>
    public class ColladaFileFormat : IFileFormat
    {
        static readonly SupportedExtension[] _extensions = new[] {
            new SupportedExtension("Collada .DAE", ".dae"),
        };

        private readonly ColladaUpAxis _upAxis;

        /// <summary>The file extensions this format handles.</summary>
        public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

        /// <param name="upAxis">The up axis of the files that are written (and the space <see cref="FormatToGltfTransform"/> describes).</param>
        public ColladaFileFormat(ColladaUpAxis upAxis = ColladaUpAxis.Y)
        {
            _upAxis = upAxis;
        }

        /// <inheritdoc/>
        public bool TryRead(IFileSystemEntry entry, out FileContainer content)
        {
            content = new FileContainer();

            if (!entry.Exists)
                return false;

            try
            {
                XDocument doc;
                using (var stream = entry.OpenRead())
                {
                    if (stream == null)
                        return false;
                    doc = XDocument.Load(stream);
                }
                var result = new FileContainer();
                new ColladaFileReader(result, entry).Parse(doc);
                content = result;
                return true;
            }
            catch (Exception e) when (e is XmlException || e is FormatException || e is InvalidOperationException || e is ArgumentException
                || e is IndexOutOfRangeException || e is OverflowException || e is KeyNotFoundException || e is NotSupportedException || e is InvalidCastException)
            {
                content = new FileContainer();
                return false;
            }
        }

        /// <inheritdoc/>
        public SpaceTransform FormatToGltfTransform => GetToGltfTransform(_upAxis);

        /// <inheritdoc/>
        public bool TryWrite(IFileSystemEntry entry, FileContainer content)
        {
            var doc = new ColladaWriter(content, _upAxis, entry).Build();
            using (var stream = entry.OpenWrite())
            {
                doc.Save(stream);
            }
            return true;
        }

        /// <summary>
        /// Convert an arbitrary string into a valid COLLADA element ID (an XML NCName).
        /// This:
        ///  - encodes illegal XML characters,
        ///  - ensures the name starts with a valid NCName start char (prefixing if necessary),
        ///  - avoids names beginning with "xml" (case-insensitive).
        /// </summary>
        /// <param name="input">The input string to convert.</param>
        /// <param name="fallbackPrefix">Prefix to add when the result would be invalid as an NCName start. Defaults to "id".</param>
        /// <returns>A safe string that can be used as a COLLADA element id attribute.</returns>
        public static string ToColladaId(string? input, string fallbackPrefix = "id")
        {
            if (input is null) throw new ArgumentNullException(nameof(input));
            if (string.IsNullOrWhiteSpace(fallbackPrefix)) fallbackPrefix = "id";

            // Trim whitespace and reduce runs of whitespace to single space
            var trimmed = System.Text.RegularExpressions.Regex.Replace(input.Trim(), @"\s+", " ");

            // Use XmlConvert to encode characters not allowed in XML local names.
            // This converts e.g. spaces -> _x0020_, etc. It does NOT include a ':'.
            string encoded = XmlConvert.EncodeLocalName(trimmed);

            // Ensure it is a valid NCName (start char must be letter or underscore).
            // XmlConvert.VerifyNCName throws if it's not a valid NCName.
            bool valid = true;
            try
            {
                XmlConvert.VerifyNCName(encoded);
            }
            catch
            {
                valid = false;
            }

            // If not valid, prefix with fallbackPrefix_ and re-encode to be sure.
            if (!valid)
            {
                // If encoded already starts with fallbackPrefix, keep to avoid long duplication.
                string candidate = encoded.StartsWith(fallbackPrefix + "_", StringComparison.OrdinalIgnoreCase)
                    ? encoded
                    : (fallbackPrefix + "_" + encoded);

                // Re-encode (EncodeLocalName won't change already-encoded sequences but ensures safety)
                encoded = XmlConvert.EncodeLocalName(candidate);

                // If still invalid (very unlikely), forcibly create simple id with hex hash
                try
                {
                    XmlConvert.VerifyNCName(encoded);
                }
                catch
                {
                    // fallback to deterministic hex-based id to guarantee NCName safety
                    string hex = BitConverter.ToString(System.Security.Cryptography.SHA1.Create()
                                              .ComputeHash(System.Text.Encoding.UTF8.GetBytes(input))).Replace("-", "");
                    encoded = $"{fallbackPrefix}_{hex}";
                }
            }

            // Avoid names starting with "xml" (case-insensitive) per XML recommendations
            if (encoded.Length >= 3 && encoded.StartsWith("xml", StringComparison.OrdinalIgnoreCase))
            {
                encoded = fallbackPrefix + "_" + encoded;
                // ensure still valid (should be)
                encoded = XmlConvert.EncodeLocalName(encoded);
            }

            return encoded;
        }

        internal static SpaceTransform GetToGltfTransform(ColladaUpAxis axis, float scale = 1.0f)
        {
            switch (axis)
            {
                case ColladaUpAxis.X:
                    return new SpaceTransform(SpaceTransform.YZX, scale, flipV: true);
                case ColladaUpAxis.Y:
                    return new SpaceTransform(SpaceTransform.XYZ, scale, flipV: true);
                case ColladaUpAxis.Z:
                    return new SpaceTransform(SpaceTransform.X_ZY, scale, flipV: true);
                default:
                    throw new ArgumentException("Unknwon axis", nameof(axis));
            }
        }
    }
}