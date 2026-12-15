using MeshTopologyToolkit.Dds;
﻿using Cocona;
using MeshTopologyToolkit.UltimateTrim;
using System.Numerics;

namespace MeshTopologyToolkit.TrimGenerator
{
    public class GenerateNormalMapCommand
    {
        [Command("normalmap", Description = "Generate trim normal map from trim height data.")]
        public int Build(
            [Option('t', Description = "Trim height in pixels")] int[] trimHeight,
            [Option('w', Description = "Texture width in pixels")] int width = 1024,
            [Option('b', Description = "Bevel width in pixels")] int bevelWidth = 8,
            [Option('o', Description = "Output file name")] string output = "normals.png")
        {
            var args = new TrimGenerationArguments(trimHeight, width: width, bevelInPixels: bevelWidth);

            var d = args.RecommendedLodDistanceInUnits(1080, 60);

            if (string.Equals(Path.GetExtension(output), ".dds", StringComparison.InvariantCultureIgnoreCase))
            {
                var mips = new ImageContainer();
                int w = args.WidthInPixels;
                int h = args.HeightInPixels;
                var trimHeights = args.TrimHeights.ToArray();
                for (; ; )
                {
                    if (bevelWidth > 0)
                    {
                        var mipArgs = new TrimGenerationArguments(
                            trimHeights,
                            width: w,
                            bevelInPixels: bevelWidth);
                        // Halved trims don't always add up to half of the previous height, so the mip is fitted to the
                        // required size: extra rows are cropped, missing rows are flat.
                        var pixels = FitHeight(TrimTextures.BuildNormalMap(mipArgs), w, mipArgs.HeightInPixels, h);
                        mips.Add(new LDRImageMipMap(w, h, 1, pixels));
                    }
                    else
                    {
                        mips.Add(new LDRImageMipMap(w, h, 1, TrimTextures.BuildBlankNormalMap(w, h)));
                    }
                    if (w == 1 && h == 1)
                    {
                        break;
                    }
                    bevelWidth = bevelWidth / 2;
                    trimHeights = trimHeights.Select(th => Math.Max(1, th / 2)).Where(_=>_ != 0).ToArray();
                    w = Math.Max(1, w / 2);
                    h = Math.Max(1, h / 2);
                }

                new DdsImageFormat(false).TryWrite(new FileSystemEntry(output), mips);
            }
            else
            {
                var colors = TrimTextures.BuildNormalMap(args);
                StbImageFormat.SaveAs(output, colors, args.WidthInPixels, args.HeightInPixels);
            }

            return 0;
        }

        private static Color32[] FitHeight(Color32[] pixels, int width, int height, int targetHeight)
        {
            if (height == targetHeight)
                return pixels;
            var result = TrimTextures.BuildBlankNormalMap(width, targetHeight);
            Array.Copy(pixels, result, width * Math.Min(height, targetHeight));
            return result;
        }
    }
}