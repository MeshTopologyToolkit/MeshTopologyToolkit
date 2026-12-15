using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Serializable description of a trim sheet layout: the rows of the sheet and how they map to world units.</summary>
    public class TrimSheet
    {
        /// <summary>Height of each trim row in pixels, top to bottom.</summary>
        public List<int> TrimHeights { get; set; } = new List<int>();

        /// <summary>Texture width in pixels.</summary>
        public int Width { get; set; } = 1024;

        /// <summary>Bevel width in pixels.</summary>
        public int BevelWidth { get; set; } = 8;

        /// <summary>Full trim width in world units.</summary>
        public float WidthInUnits { get; set; } = 5.0f;

        /// <summary>Inset of the usable trim area from the trim border in pixels.</summary>
        public float UvOffsetInPixels { get; set; } = 0.5f;

        /// <summary>Optional base color texture file name.</summary>
        public string? Albedo { get; set; }

        /// <summary>Optional normal map file name.</summary>
        public string? Normal { get; set; }

        public static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

        internal static JsonSerializerOptions CreateJsonOptions()
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            };
            options.Converters.Add(new JsonStringEnumConverter());
            return options;
        }

        public TrimSheet() { }

        public TrimSheet(IEnumerable<int> trimHeights, int width = 1024, int bevelWidth = 8, float widthInUnits = 5.0f, float uvOffsetInPixels = 0.5f)
        {
            TrimHeights = trimHeights.ToList();
            Width = width;
            BevelWidth = bevelWidth;
            WidthInUnits = widthInUnits;
            UvOffsetInPixels = uvOffsetInPixels;
        }

        public TrimSheet Clone()
        {
            var copy = (TrimSheet)MemberwiseClone();
            copy.TrimHeights = TrimHeights.ToList();
            return copy;
        }

        /// <summary>True when the two sheets describe the same trim layout (the texture file names don't matter).</summary>
        public bool SameLayout(TrimSheet other)
            => Width == other.Width && BevelWidth == other.BevelWidth && WidthInUnits == other.WidthInUnits
               && UvOffsetInPixels == other.UvOffsetInPixels && TrimHeights.SequenceEqual(other.TrimHeights);

        public TrimGenerationArguments ToArguments()
        {
            if (TrimHeights.Count == 0)
                throw new InvalidOperationException("The trim sheet has no trims.");
            return new TrimGenerationArguments(TrimHeights.ToArray(), Width, BevelWidth, WidthInUnits, UvOffsetInPixels);
        }

        public static TrimSheet Load(string path)
        {
            var json = File.ReadAllText(path);
            var sheet = JsonSerializer.Deserialize<TrimSheet>(json, JsonOptions) ?? throw new InvalidDataException($"{path} is not a trim sheet.");
            // Texture paths are relative to the sheet file.
            var directory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            if (!string.IsNullOrEmpty(sheet.Albedo))
                sheet.Albedo = Path.GetFullPath(sheet.Albedo, directory);
            if (!string.IsNullOrEmpty(sheet.Normal))
                sheet.Normal = Path.GetFullPath(sheet.Normal, directory);
            return sheet;
        }

        public void Save(string path)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
        }
    }
}
