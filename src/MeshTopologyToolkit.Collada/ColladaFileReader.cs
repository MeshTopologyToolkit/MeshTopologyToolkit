using System.Globalization;
using System.Xml.Linq;

namespace MeshTopologyToolkit.Collada
{
    /// <summary>
    /// Reads a COLLADA document (1.4 and 1.5) into a <see cref="FileContainer"/>: geometry of every primitive kind (triangles, polylist, polygons, tristrips,
    /// trifans, lines, linestrips) with normals, texture coordinates and colours, materials with textures from the common profile, scenes with the full
    /// transform stacks of their nodes and node instances, skin and morph controllers, and animations (transform channels and morph weights).
    /// </summary>
    /// <remarks>The content is in the space of the file; <see cref="FileContainer.FileToGltfTransform"/> says how to bring it to glTF space.</remarks>
    public partial class ColladaFileReader
    {
        private readonly FileContainer _content;
        private readonly IFileSystemEntry? _entry;
        private ColladaDocument _d = null!;

        private readonly Dictionary<string, GeometryInfo> _geometries = new Dictionary<string, GeometryInfo>(StringComparer.Ordinal);
        private readonly HashSet<string> _usedGeometries = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _consumedGeometries = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<XElement, ColladaSource> _sourceCache = new Dictionary<XElement, ColladaSource>();
        private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture?> _images = new Dictionary<string, Texture?>(StringComparer.Ordinal);
        private readonly Dictionary<XElement, Node> _nodes = new Dictionary<XElement, Node>();
        private readonly Dictionary<XElement, List<TransformElement>> _stacks = new Dictionary<XElement, List<TransformElement>>();
        private readonly Dictionary<string, Node> _nodesById = new Dictionary<string, Node>(StringComparer.Ordinal);
        private readonly Dictionary<string, Node> _morphNodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        private readonly List<PendingController> _pending = new List<PendingController>();

        /// <param name="content">Receives what the document holds.</param>
        public ColladaFileReader(FileContainer content) : this(content, null)
        {
        }

        /// <param name="content">Receives what the document holds.</param>
        /// <param name="entry">The file the document comes from; the images it refers to are looked up next to it.</param>
        public ColladaFileReader(FileContainer content, IFileSystemEntry? entry)
        {
            _content = content;
            _entry = entry;
        }

        /// <summary>Reads the document. Throws <see cref="FormatException"/> when its data is not what COLLADA says.</summary>
        public void Parse(XDocument doc)
        {
            _d = new ColladaDocument(doc);
            ParseAsset();
            ParseLibraryGeometries();
            ParseLibraryVisualScenes();
            ParseLibraryAnimations();

            // Geometries that a controller copied are only meshes of the file when something else uses them too.
            foreach (var pair in _geometries)
                if (_usedGeometries.Contains(pair.Key) || !_consumedGeometries.Contains(pair.Key))
                    _content.Add(pair.Value.Mesh);
        }

        private void ParseAsset()
        {
            float scale = 1f;
            var up = ColladaUpAxis.Y;
            var asset = _d.Root.Element(_d.N("asset"));
            if (asset != null)
            {
                var meter = asset.Element(_d.N("unit"))?.Attribute("meter")?.Value;
                if (!string.IsNullOrWhiteSpace(meter) && float.TryParse(meter, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed > 0f && float.IsFinite(parsed))
                    scale = parsed;

                switch (asset.Element(_d.N("up_axis"))?.Value.Trim())
                {
                    case "X_UP": up = ColladaUpAxis.X; break;
                    case "Z_UP": up = ColladaUpAxis.Z; break;
                }
            }
            _content.FileToGltfTransform = ColladaFileFormat.GetToGltfTransform(up, scale);
        }
    }
}
