using System.Numerics;
using MeshTopologyToolkit.Operators;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Detects the surfaces of a model, maps them to the closest trims of a trim sheet and writes the UVs.</summary>
    public static class TrimUnwrapper
    {
        /// <summary>Finds charts in every mesh of the container and fits each of them to a trim.</summary>
        public static TrimMapping AutoMap(FileContainer container, TrimSheet sheet, UnwrapOptions? options = null, string? source = null)
        {
            options ??= new UnwrapOptions();
            var args = sheet.ToArguments();
            var mapping = new TrimMapping { Sheet = sheet, Source = source };
            var worlds = GetWorldMatrices(container);

            for (int m = 0; m < container.Meshes.Count; ++m)
            {
                var mesh = container.Meshes[m];
                if (!CanUnwrap(mesh))
                    continue;
                var tri = new TriMesh(mesh, worlds.TryGetValue(mesh, out var world) ? world : Matrix4x4.Identity);
                mapping.Meshes.Add(new MeshMapping { Index = m, Name = mesh.Name, TriangleCount = tri.TriangleCount });
                foreach (var chart in ChartSegmenter.Segment(tri, options))
                {
                    var layout = ChartUnfolder.Unfold(tri, chart.Triangles, chart.Kind, chart.Normal);
                    var chartMapping = new ChartMapping
                    {
                        Id = mapping.Charts.Count,
                        Mesh = m,
                        Kind = chart.Kind,
                        Triangles = ChartMapping.ToRanges(chart.Triangles),
                        Centroid = new[] { chart.Centroid.X, chart.Centroid.Y, chart.Centroid.Z },
                        Normal = new[] { chart.Normal.X, chart.Normal.Y, chart.Normal.Z },
                        Area = chart.Area,
                    };
                    TrimFitter.Fit(chartMapping, layout, chart.Area, args);
                    mapping.Charts.Add(chartMapping);
                }
            }
            return mapping;
        }

        /// <summary>Returns a copy of the container whose meshes have the texture coordinates of the mapping.</summary>
        public static FileContainer Apply(FileContainer container, TrimMapping mapping, UnwrapOptions? options = null)
        {
            options ??= new UnwrapOptions();
            var op = new ApplyOperator(container, mapping, options);
            return op.Transform(container);
        }

        /// <summary>Builds the UVs of a single mesh.</summary>
        public static IMesh ApplyToMesh(IMesh mesh, Matrix4x4 world, IEnumerable<ChartMapping> charts, TrimGenerationArguments args, UnwrapOptions options)
        {
            var tri = new TriMesh(mesh, world);
            var bakers = new (ChartBaker Baker, int Local)[tri.TriangleCount];
            foreach (var chart in charts)
            {
                var baker = new ChartBaker(tri, chart, args, options);
                int local = 0;
                foreach (var t in baker.Triangles)
                {
                    if (t >= 0 && t < bakers.Length && !tri.Tris[t].Degenerate)
                        bakers[t] = (baker, local);
                    ++local;
                }
            }

            var builder = new UnwrapMeshBuilder(tri.Mesh, options.PaintCharts);
            int drawCall = 0;
            for (int t = 0; t < tri.TriangleCount; ++t)
            {
                while (drawCall < tri.Tris[t].DrawCall)
                    builder.EndDrawCall(tri.Mesh.DrawCalls[drawCall++]);
                var (baker, localIndex) = bakers[t];
                if (baker != null)
                {
                    builder.CurrentColor = baker.Color;
                    baker.Emit(localIndex, builder);
                }
                else
                {
                    builder.CurrentColor = Vector4.One;
                    builder.AddOriginalTriangle(tri.Tris[t]);
                }
            }
            while (drawCall < tri.Mesh.DrawCalls.Count)
                builder.EndDrawCall(tri.Mesh.DrawCalls[drawCall++]);

            IMesh result = builder.Build();
            if (options.GenerateTangents && result.HasAttribute(MeshAttributeKey.Normal))
                result = new EnsureTangentsOperator(true).Transform(result);
            return result;
        }

        /// <summary>True for meshes that have triangles and no morph targets.</summary>
        public static bool CanUnwrap(IMesh mesh)
        {
            if (mesh.MorphTargets.Count > 0 || !mesh.HasAttribute(MeshAttributeKey.Position))
                return false;
            return mesh.DrawCalls.Any(d => d.Type == MeshTopology.TriangleList || d.Type == MeshTopology.TriangleStrip || d.Type == MeshTopology.TriangleFan);
        }

        /// <summary>The world matrix of the first node that uses each mesh.</summary>
        public static Dictionary<IMesh, Matrix4x4> GetWorldMatrices(FileContainer container)
        {
            var result = new Dictionary<IMesh, Matrix4x4>(ReferenceEqualityComparer.Instance as IEqualityComparer<IMesh>);
            void Visit(Node node)
            {
                if (node.Mesh != null && !result.ContainsKey(node.Mesh.Mesh))
                    result.Add(node.Mesh.Mesh, node.GetWorldSpaceTransform().ToMatrix());
            }
            foreach (var scene in container.Scenes)
            {
                Visit(scene);
                foreach (var node in scene.VisitAllChildren())
                    Visit(node);
            }
            return result;
        }

        private sealed class ApplyOperator : ContentOperatorBase
        {
            private readonly TrimMapping _mapping;
            private readonly UnwrapOptions _options;
            private readonly TrimGenerationArguments _args;
            private readonly Dictionary<IMesh, Matrix4x4> _worlds;
            private readonly Dictionary<IMesh, int> _indices;

            public ApplyOperator(FileContainer container, TrimMapping mapping, UnwrapOptions options)
            {
                _mapping = mapping;
                _options = options;
                _args = mapping.Sheet.ToArguments();
                _worlds = GetWorldMatrices(container);
                _indices = new Dictionary<IMesh, int>(ReferenceEqualityComparer.Instance as IEqualityComparer<IMesh>);
                for (int i = 0; i < container.Meshes.Count; ++i)
                    _indices[container.Meshes[i]] = i;
            }

            public override IMesh Transform(IMesh mesh)
            {
                if (!_indices.TryGetValue(mesh, out var index) || !CanUnwrap(mesh))
                    return mesh;
                var charts = _mapping.Charts.Where(c => c.Mesh == index).ToList();
                if (charts.Count == 0)
                    return mesh;
                return ApplyToMesh(mesh, _worlds.TryGetValue(mesh, out var world) ? world : Matrix4x4.Identity, charts, _args, _options);
            }
        }
    }
}
