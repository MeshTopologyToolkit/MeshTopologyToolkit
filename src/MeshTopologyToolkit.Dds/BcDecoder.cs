using System;

namespace MeshTopologyToolkit.Dds
{
    /// <summary>Decoder of the block compressed formats BC1 (DXT1), BC2 (DXT3) and BC3 (DXT5).</summary>
    public static class BcDecoder
    {
        public static Color32 FromRgb565(int v)
        {
            int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
            return new Color32((byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)), 255);
        }
    
        /// <summary>Decodes BC1 (8 byte blocks), BC2 and BC3 (16 byte blocks).</summary>
        public static void Decode(byte[] d, int offset, int w, int h, Color32[] px, int blockSize, out bool hasAlpha, bool dxt5 = false)
        {
            hasAlpha = false;
            var colors = new Color32[4];
            var alphas = new byte[8];
            var bw = (w + 3) / 4;
            var bh = (h + 3) / 4;
            for (int by = 0; by < bh; ++by)
            {
                for (int bx = 0; bx < bw; ++bx)
                {
                    var o = offset + (by * bw + bx) * blockSize;
                    var colorOfs = blockSize == 16 ? o + 8 : o;
                    int c0 = d[colorOfs] | (d[colorOfs + 1] << 8);
                    int c1 = d[colorOfs + 2] | (d[colorOfs + 3] << 8);
                    var p0 = FromRgb565(c0);
                    var p1 = FromRgb565(c1);
                    colors[0] = p0;
                    colors[1] = p1;
                    // BC1 in 3-colour mode has punch-through alpha; BC2/BC3 always use 4 colours.
                    var threeColor = blockSize == 8 && c0 <= c1;
                    if (!threeColor)
                    {
                        colors[2] = new Color32((byte)((2 * p0.R + p1.R) / 3), (byte)((2 * p0.G + p1.G) / 3), (byte)((2 * p0.B + p1.B) / 3), 255);
                        colors[3] = new Color32((byte)((p0.R + 2 * p1.R) / 3), (byte)((p0.G + 2 * p1.G) / 3), (byte)((p0.B + 2 * p1.B) / 3), 255);
                    }
                    else
                    {
                        colors[2] = new Color32((byte)((p0.R + p1.R) / 2), (byte)((p0.G + p1.G) / 2), (byte)((p0.B + p1.B) / 2), 255);
                        colors[3] = new Color32(0, 0, 0, 0);
                    }
    
                    if (blockSize == 16 && dxt5)
                    {
                        int a0 = d[o], a1 = d[o + 1];
                        alphas[0] = (byte)a0;
                        alphas[1] = (byte)a1;
                        if (a0 > a1)
                            for (int i = 1; i <= 6; ++i) alphas[1 + i] = (byte)(((7 - i) * a0 + i * a1) / 7);
                        else
                        {
                            for (int i = 1; i <= 4; ++i) alphas[1 + i] = (byte)(((5 - i) * a0 + i * a1) / 5);
                            alphas[6] = 0;
                            alphas[7] = 255;
                        }
                    }
    
                    uint indices = BitConverter.ToUInt32(d, colorOfs + 4);
                    ulong alphaBits = 0;
                    if (blockSize == 16 && dxt5)
                        for (int i = 0; i < 6; ++i) alphaBits |= (ulong)d[o + 2 + i] << (8 * i);
    
                    for (int py = 0; py < 4; ++py)
                    {
                        var y = by * 4 + py;
                        if (y >= h) break;
                        for (int pxl = 0; pxl < 4; ++pxl)
                        {
                            var x = bx * 4 + pxl;
                            if (x >= w) continue;
                            var i = py * 4 + pxl;
                            var c = colors[(indices >> (2 * i)) & 3];
                            if (blockSize == 16)
                            {
                                byte a;
                                if (dxt5)
                                    a = alphas[(int)((alphaBits >> (3 * i)) & 7)];
                                else
                                {
                                    var nibble = (d[o + i / 2] >> (4 * (i & 1))) & 15;
                                    a = (byte)(nibble * 17);
                                }
                                c = new Color32(c.R, c.G, c.B, a);
                            }
                            else if (c.A == 0)
                            {
                                hasAlpha = true;
                            }
                            px[y * w + x] = c;
                        }
                    }
                }
            }
        }
    }
}
