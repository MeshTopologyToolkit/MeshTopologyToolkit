using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Builds the single material that all the trim mapped meshes share.</summary>
    public static class TrimMaterial
    {
        public static Material Create(bool normalMap, bool checkerMap, string? albedo, TrimGenerationArguments args, string? normalFile = null)
        {
            var material = new Material("Default", new Vector4(1.0f, 1.0f, 1.0f, 1.0f));

            if (!string.IsNullOrEmpty(albedo))
                material.SetTexture(MaterialParam.BaseColor, new Texture(new FileSystemEntry(albedo)));

            if (!normalMap && !string.IsNullOrEmpty(normalFile))
                material.SetTexture(MaterialParam.Normal, new Texture(new FileSystemEntry(normalFile)));

            if (normalMap)
                material.SetTexture(MaterialParam.Normal, new Texture(TrimTextures.BuildNormalMapPng(args)));

            if (checkerMap && string.IsNullOrEmpty(albedo))
                material.SetTexture(MaterialParam.BaseColor, new Texture(TrimTextures.BuildCheckerPng(args.WidthInPixels, args.HeightInPixels, 4, args.TrimRecepies[0].HeightInPixels, 0)));

            return material;
        }

        /// <summary>Makes the material the only material of the container and of all its meshes.</summary>
        public static void Assign(FileContainer container, Material material)
        {
            container.Materials.Clear();
            container.Textures.Clear();
            container.Add(material);
            foreach (var texture in material.TextureParams.Values)
                container.Textures.Add(texture);
            var references = new List<MeshReference>();
            foreach (var scene in container.Scenes)
            {
                if (scene.Mesh != null)
                    references.Add(scene.Mesh);
                references.AddRange(scene.VisitAllChildren().Where(n => n.Mesh != null).Select(n => n.Mesh!));
            }
            foreach (var reference in references)
            {
                var count = Math.Max(1, reference.Mesh.DrawCalls.Select(d => d.MaterialIndex + 1).DefaultIfEmpty(1).Max());
                reference.Materials.Clear();
                for (int i = 0; i < count; ++i)
                    reference.Materials.Add(material);
            }
        }
    }
}
