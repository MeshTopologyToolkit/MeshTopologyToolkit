using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Pixel generators for trim sheet textures (normal map, mask map, checker map).</summary>
    public static class TrimTextures
    {
        public static Color32[] BuildBlankNormalMap(int widthInPixels, int heightInPixels)
        {
            var colors = new Color32[widthInPixels * heightInPixels];
            for (int i = 0; i < colors.Length; ++i)
                colors[i] = new Color32(128, 128, 255, 255);
            return colors;
        }

        public static Color32[] BuildNormalMap(TrimGenerationArguments arguments)
        {
            var pixels = BuildHdrNormalMap(arguments);
            var colors = new Color32[pixels.Length];
            for (int i = 0; i < colors.Length; ++i)
                colors[i] = Color32.EncodeNormal(pixels[i]);
            return colors;
        }

        public static IFileSystemEntry BuildNormalMapPng(TrimGenerationArguments args)
        {
            var colors = BuildNormalMap(args);
            var ms = new MemoryStream();
            StbImageFormat.SaveAsPng(ms, colors, args.WidthInPixels, args.HeightInPixels);
            return new InMemoryFileSystemEntry("normals.png", ms.ToArray());
        }

        public static Color32[] BuildMaskMap(TrimGenerationArguments arguments)
        {
            var pixels = new Color32[arguments.WidthInPixels * arguments.HeightInPixels];
            var n = new Color32(255, 255, 255, 255);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = n;
            var y = 0;
            foreach (var trimHeight in arguments.TrimHeights)
            {
                if (trimHeight >= 2)
                    DrawMaskBevel(pixels, arguments.WidthInPixels, y, trimHeight, arguments.BevelInPixels);
                y += trimHeight;
            }
            return pixels;
        }

        public static Vector4[] BuildCheckerMap(int width, int height, int levels, int cellSize, int gridLevels)
        {
            var pixels = new Vector4[width * height];
            levels = levels.NextPowerOfTwo();
            var indexRange = (float)levels;
            if (cellSize <= 0)
                cellSize = Math.Max(1, Math.Min(width, height) / 16);
            var mask = levels - 1;
            var minLevel = 0.25f;
            var levelRange = 0.5f;

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var levelIndex = ((x / cellSize) ^ (y / cellSize)) & mask;
                    var level = levelIndex / indexRange * levelRange + minLevel;
                    pixels[y * width + x] = new Vector4(level, level, level, 1.0f);
                }
            }

            if (gridLevels > 0)
            {
                void DrawRect(int x1, int y1, int x2, int y2)
                {
                    for (int x = x1; x < x2; x++)
                    {
                        pixels[y1 * width + x] = Vector4.UnitW;
                        pixels[(y2 - 1) * width + x] = Vector4.UnitW;
                    }
                    for (int y = y1; y < y2; y++)
                    {
                        pixels[y * width + x1] = Vector4.UnitW;
                        pixels[y * width + (x2 - 1)] = Vector4.UnitW;
                    }
                }
                gridLevels = gridLevels.NextPowerOfTwo();
                for (int x = 0; x < gridLevels; ++x)
                    for (int y = 0; y < gridLevels; y++)
                        DrawRect(x * width / gridLevels, y * width / gridLevels, (x + 1) * width / gridLevels, (y + 1) * width / gridLevels);
            }

            // Orientation arrows: red points along +U, green along -V (up in the image).
            void DrawArrows(int x1, int y1)
            {
                pixels[(y1 + 0) * width + (x1 + 1)] = new Vector4(1, 0, 0, 1);
                pixels[(y1 + 0) * width + (x1 + 2)] = new Vector4(1, 0, 0, 1);
                pixels[(y1 - 1) * width + (x1 + 3)] = new Vector4(1, 0, 0, 1);
                pixels[(y1 + 1) * width + (x1 + 3)] = new Vector4(1, 0, 0, 1);
                pixels[(y1 + 0) * width + (x1 + 4)] = new Vector4(1, 0, 0, 1);

                pixels[(y1 - 1) * width + (x1 + 0)] = new Vector4(0, 1, 0, 1);
                pixels[(y1 - 2) * width + (x1 + 0)] = new Vector4(0, 1, 0, 1);
                pixels[(y1 - 3) * width + (x1 - 1)] = new Vector4(0, 1, 0, 1);
                pixels[(y1 - 3) * width + (x1 + 1)] = new Vector4(0, 1, 0, 1);
                pixels[(y1 - 4) * width + (x1 + 0)] = new Vector4(0, 1, 0, 1);
            }
            var step = cellSize;
            while (step < 9)
                step *= 2;
            for (int x = 0; x <= width - step; x += step)
                for (int y = 0; y <= height - step; y += step)
                    DrawArrows(x + step / 2, y + step / 2);

            return pixels;
        }

        public static IFileSystemEntry BuildCheckerPng(int width, int height, int levels, int cellSize, int gridLevels)
        {
            var colors = BuildCheckerMap(width, height, levels, cellSize, gridLevels);
            var ms = new MemoryStream();
            StbImageFormat.SaveAsPng(ms, colors, width, height);
            return new InMemoryFileSystemEntry("checker.png", ms.ToArray());
        }

        private static void DrawMaskBevel(Color32[] pixels, int width, int top, int trimHeight, int bevel)
        {
            bevel = (int)Math.Min((float)bevel, trimHeight / 4.0f);
            if (bevel < 1)
                return;

            var n = new Color32(0, 0, 0, 255);
            for (int y = 0; y < trimHeight; ++y)
            {
                for (int x = 0; x < bevel; ++x)
                    pixels[(y + top) * width + x] = n;
                for (int x = width - bevel; x < width; ++x)
                    pixels[(y + top) * width + x] = n;
            }
            for (int x = 0; x < width; ++x)
            {
                for (int y = 0; y < bevel; ++y)
                    pixels[(y + top) * width + x] = n;
                for (int y = trimHeight - bevel; y < trimHeight; ++y)
                    pixels[(y + top) * width + x] = n;
            }
        }

        private static Vector3[] BuildHdrNormalMap(TrimGenerationArguments arguments)
        {
            var pixels = new Vector3[arguments.WidthInPixels * arguments.HeightInPixels];
            var n = new Vector3(0, 0, 1);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = n;
            var y = 0;
            foreach (var trimHeight in arguments.TrimHeights)
            {
                if (trimHeight >= 2)
                    DrawNormalBevel(pixels, arguments.WidthInPixels, y, trimHeight, arguments.BevelInPixels);
                y += trimHeight;
            }
            return pixels;
        }

        private static void DrawNormalBevel(Vector3[] pixels, int width, int top, int trimHeight, int bevel)
        {
            bevel = (int)Math.Min((float)bevel, trimHeight / 4.0f);
            if (bevel < 1)
                return;

            var quaterPi = MathF.PI * 0.25f;
            var corner = Vector3.Normalize(new Vector3(1f, 1f, 1f));
            for (int y = 0; y < trimHeight; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    Vector3 n = Vector3.Zero;

                    if (y < bevel)
                    {
                        var a = quaterPi + quaterPi * (y / (float)bevel);
                        n += new Vector3(0f, MathF.Cos(a), 0.0f);
                    }
                    else if (y >= trimHeight - bevel)
                    {
                        var a = quaterPi + quaterPi * ((trimHeight - 1 - y) / (float)bevel);
                        n += new Vector3(0f, -MathF.Cos(a), 0.0f);
                    }
                    if (x < bevel)
                    {
                        var a = quaterPi + quaterPi * (x / (float)bevel);
                        n += new Vector3(-MathF.Cos(a), 0f, 0.0f);
                    }
                    else if (x >= width - bevel)
                    {
                        var a = quaterPi + quaterPi * ((width - 1 - x) / (float)bevel);
                        n += new Vector3(MathF.Cos(a), 0f, 0.0f);
                    }

                    var l = n.LengthSquared();
                    if (l > 1.0f)
                    {
                        n = Vector3.Normalize(n);
                    }
                    else
                    {
                        n = new Vector3(n.X, n.Y, MathF.Sqrt(1.0f - l));
                        while (n.Z < corner.Z - 0.005f)
                        {
                            n.Z = corner.Z;
                            n = Vector3.Normalize(n);
                        }
                    }

                    pixels[(y + top) * width + x] = n;
                }
            }
        }
    }
}
