using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>How the unfolded surface is produced.</summary>
    public enum ChartKind
    {
        /// <summary>A flat region projected on its plane.</summary>
        Planar,
        /// <summary>A curved region that unrolls without stretching (cylinder, bevel loop).</summary>
        Band,
        /// <summary>Projection along the dominant axis of the average normal.</summary>
        Fallback,
    }

    /// <summary>A run of consecutive triangle indices.</summary>
    public struct TriangleRange
    {
        public int Start { get; set; }
        public int Count { get; set; }

        public TriangleRange(int start, int count)
        {
            Start = start;
            Count = count;
        }
    }

    /// <summary>Triangle count of a mesh the mapping was made for. Used to detect that the mesh has changed.</summary>
    public class MeshMapping
    {
        public int Index { get; set; }
        public string? Name { get; set; }
        public int TriangleCount { get; set; }
    }

    /// <summary>The mapping of one chart (a connected surface patch) to a trim.</summary>
    public class ChartMapping
    {
        public int Id { get; set; }

        /// <summary>Index of the mesh in <see cref="FileContainer.Meshes"/>.</summary>
        public int Mesh { get; set; }

        /// <summary>Triangles of the chart. Triangles are numbered by the order of the faces of the draw calls.</summary>
        public List<TriangleRange> Triangles { get; set; } = new List<TriangleRange>();

        public ChartKind Kind { get; set; }

        /// <summary>Index of the trim row.</summary>
        public int Trim { get; set; }

        /// <summary>Angle in degrees that aligns the long side of the chart with the trim. Set by the fitter.</summary>
        public float Angle { get; set; }

        /// <summary>Extra quarter turns (0..3) on top of <see cref="Angle"/>.</summary>
        public int Rotation { get; set; }

        public bool FlipU { get; set; }
        public bool FlipV { get; set; }

        /// <summary>When true the chart is cut at the bevels so that the bevels of the trim land on the borders of the chart. Otherwise it is mapped linearly.</summary>
        public bool Slice { get; set; } = true;

        /// <summary>Multiplier of the UV density. 1 means the texels have the world size of the trim.</summary>
        public float Scale { get; set; } = 1.0f;

        /// <summary>Shift of the trim window as a fraction of the trim size. Used when <see cref="Slice"/> is off.</summary>
        public float OffsetU { get; set; }
        public float OffsetV { get; set; }

        /// <summary>Use the right end of the trim for the bigger part of the chart.</summary>
        public bool SnapToRight { get; set; }

        /// <summary>Use the bottom of the trim for the bigger part of the chart.</summary>
        public bool SnapToBottom { get; set; }

        /// <summary>A locked chart keeps its settings when the mapping is rebound to a changed mesh.</summary>
        public bool Locked { get; set; }

        public float[] Centroid { get; set; } = new float[3];
        public float[] Normal { get; set; } = new float[3];
        public float Area { get; set; }

        /// <summary>Size of the chart in world units along the trim (U) and across it (V).</summary>
        public float Width { get; set; }
        public float Height { get; set; }

        /// <summary>The share of the fitted rectangle that the chart covers. Low values mean a poor fit.</summary>
        public float Fill { get; set; }

        public IEnumerable<int> EnumerateTriangles()
        {
            foreach (var range in Triangles)
                for (int i = 0; i < range.Count; ++i)
                    yield return range.Start + i;
        }

        [JsonIgnore]
        public int TriangleCount => Triangles.Sum(_ => _.Count);

        public static List<TriangleRange> ToRanges(IEnumerable<int> triangles)
        {
            var result = new List<TriangleRange>();
            foreach (var t in triangles.OrderBy(_ => _))
            {
                if (result.Count > 0 && result[^1].Start + result[^1].Count == t)
                    result[^1] = new TriangleRange(result[^1].Start, result[^1].Count + 1);
                else
                    result.Add(new TriangleRange(t, 1));
            }
            return result;
        }

        [JsonIgnore]
        public Vector3 CentroidVector => new Vector3(Centroid[0], Centroid[1], Centroid[2]);
        [JsonIgnore]
        public Vector3 NormalVector => new Vector3(Normal[0], Normal[1], Normal[2]);

        public ChartMapping Clone()
        {
            var copy = (ChartMapping)MemberwiseClone();
            copy.Triangles = Triangles.ToList();
            copy.Centroid = (float[])Centroid.Clone();
            copy.Normal = (float[])Normal.Clone();
            return copy;
        }

        /// <summary>Copies the user adjustable settings from another chart.</summary>
        public void CopySettingsFrom(ChartMapping other)
        {
            Kind = other.Kind;
            Trim = other.Trim;
            Angle = other.Angle;
            Rotation = other.Rotation;
            FlipU = other.FlipU;
            FlipV = other.FlipV;
            Slice = other.Slice;
            Scale = other.Scale;
            OffsetU = other.OffsetU;
            OffsetV = other.OffsetV;
            SnapToRight = other.SnapToRight;
            SnapToBottom = other.SnapToBottom;
            Locked = other.Locked;
        }
    }

    /// <summary>The mapping of all the surfaces of a model to the trims of a sheet. Serialized as the sidecar <c>.trimmap.json</c> file.</summary>
    public class TrimMapping
    {
        public const string FileExtension = ".trimmap.json";

        public int Version { get; set; } = 1;
        public TrimSheet Sheet { get; set; } = new TrimSheet();
        public string? Source { get; set; }
        public List<MeshMapping> Meshes { get; set; } = new List<MeshMapping>();
        public List<ChartMapping> Charts { get; set; } = new List<ChartMapping>();

        public static string GetDefaultPath(string modelPath)
        {
            var directory = Path.GetDirectoryName(modelPath) ?? "";
            return Path.Combine(directory, Path.GetFileNameWithoutExtension(modelPath) + FileExtension);
        }

        public static TrimMapping Load(string path)
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<TrimMapping>(json, TrimSheet.JsonOptions) ?? throw new InvalidDataException($"{path} is not a trim mapping.");
        }

        public void Save(string path)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(this, TrimSheet.JsonOptions));
        }

        public TrimMapping Clone()
        {
            return new TrimMapping
            {
                Version = Version,
                Sheet = Sheet.Clone(),
                Source = Source,
                Meshes = Meshes.Select(m => new MeshMapping { Index = m.Index, Name = m.Name, TriangleCount = m.TriangleCount }).ToList(),
                Charts = Charts.Select(c => c.Clone()).ToList(),
            };
        }

        /// <summary>True when the meshes have the same triangle counts as the ones this mapping was made for.</summary>
        public bool Matches(TrimMapping fresh)
        {
            if (Meshes.Count != fresh.Meshes.Count)
                return false;
            return Meshes.Zip(fresh.Meshes, (a, b) => a.Index == b.Index && a.TriangleCount == b.TriangleCount).All(_ => _);
        }

        /// <summary>
        /// Transfers the settings of the locked charts of this mapping to the charts of a freshly detected mapping
        /// of a changed model. Charts are matched by position, normal and area. Returns the fresh mapping.
        /// </summary>
        public TrimMapping Rebind(TrimMapping fresh)
        {
            var used = new HashSet<ChartMapping>();
            foreach (var chart in fresh.Charts)
            {
                ChartMapping? best = null;
                float bestScore = float.MaxValue;
                foreach (var old in Charts)
                {
                    if (!old.Locked || old.Mesh != chart.Mesh || used.Contains(old))
                        continue;
                    if (Vector3.Dot(old.NormalVector, chart.NormalVector) < 0.95f)
                        continue;
                    var ratio = old.Area / Math.Max(chart.Area, 1e-12f);
                    if (ratio < 0.5f || ratio > 2.0f)
                        continue;
                    var size = MathF.Sqrt(Math.Max(chart.Area, old.Area));
                    var distance = Vector3.Distance(old.CentroidVector, chart.CentroidVector);
                    if (distance > 0.5f * size)
                        continue;
                    if (distance < bestScore)
                    {
                        bestScore = distance;
                        best = old;
                    }
                }
                if (best != null)
                {
                    used.Add(best);
                    chart.CopySettingsFrom(best);
                }
            }
            fresh.Source = Source ?? fresh.Source;
            return fresh;
        }
    }
}
