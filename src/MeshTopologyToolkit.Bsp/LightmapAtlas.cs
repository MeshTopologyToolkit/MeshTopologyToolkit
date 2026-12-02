namespace MeshTopologyToolkit.Bsp;

/// <summary>Packs small lightmap rectangles into fixed size RGBA pages with a shelf packer.</summary>
internal sealed class LightmapAtlas
{
    private readonly List<byte[]> _pages = new List<byte[]>();
    private int _shelfX, _shelfY, _shelfHeight;

    public LightmapAtlas(int size)
    {
        Size = size;
        _shelfX = _shelfY = _shelfHeight = 0;
    }

    public int Size { get; }

    public int PageCount => _pages.Count;

    public byte[] GetPage(int index) => _pages[index];

    /// <summary>
    /// Reserves a (width + 2) x (height + 2) rectangle (a one pixel border avoids bleeding) and writes the RGB texels into it.
    /// Returns the page and the position of the first texel (inside the border).
    /// </summary>
    public bool TryAdd(int width, int height, byte[] rgb, out int page, out int x, out int y)
    {
        page = x = y = 0;
        var w = width + 2;
        var h = height + 2;
        if (w > Size || h > Size) return false;

        if (_pages.Count == 0)
            NewPage();

        if (_shelfX + w > Size)
        {
            _shelfY += _shelfHeight;
            _shelfX = 0;
            _shelfHeight = 0;
        }
        if (_shelfY + h > Size)
        {
            NewPage();
        }

        var originX = _shelfX;
        var originY = _shelfY;
        _shelfX += w;
        _shelfHeight = Math.Max(_shelfHeight, h);

        page = _pages.Count - 1;
        x = originX + 1;
        y = originY + 1;
        Write(_pages[page], originX, originY, width, height, rgb);
        return true;
    }

    private void NewPage()
    {
        var data = new byte[Size * Size * 4];
        for (int i = 3; i < data.Length; i += 4) data[i] = 255;
        _pages.Add(data);
        _shelfX = _shelfY = _shelfHeight = 0;
    }

    private void Write(byte[] page, int originX, int originY, int width, int height, byte[] rgb)
    {
        for (int row = -1; row <= height; ++row)
        {
            var srcRow = Math.Clamp(row, 0, height - 1);
            for (int col = -1; col <= width; ++col)
            {
                var srcCol = Math.Clamp(col, 0, width - 1);
                var s = (srcRow * width + srcCol) * 3;
                var d = ((originY + 1 + row) * Size + originX + 1 + col) * 4;
                page[d] = rgb[s];
                page[d + 1] = rgb[s + 1];
                page[d + 2] = rgb[s + 2];
                page[d + 3] = 255;
            }
        }
    }
}
