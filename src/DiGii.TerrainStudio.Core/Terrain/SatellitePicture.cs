using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>The satellite picture of a whole terrain in one small piece, put together from its tiles.</summary>
public static class SatellitePicture
{
    /// <summary>R, G, B, A rows, north on top. Black where a tile is missing.</summary>
    public static byte[] Render(SatelliteTextures sat, float terrainSize, int pixels) => Render(sat, 0, terrainSize, terrainSize / pixels, pixels, pixels);

    /// <summary>A part of it.</summary>
    /// <param name="west">World X of its left edge.</param>
    /// <param name="north">World Z of its top edge.</param>
    /// <param name="wanted">Metres a pixel.</param>
    public static byte[] Render(SatelliteTextures sat, float west, float north, float wanted, int width, int height)
    {
        var tiles = sat.Tiles;
        int Column(float x) => Math.Clamp((int)MathF.Floor((x - tiles.FirstTileWest - tiles.Inset) / tiles.TileStep), 0, tiles.Columns - 1);
        int Row(float z) => Math.Clamp((int)MathF.Floor((tiles.FirstTileNorth - tiles.Inset - z) / tiles.TileStep), 0, tiles.Rows - 1);
        var (firstColumn, lastColumn, firstRow, lastRow) = (Column(west), Column(west + width * wanted), Row(north), Row(north - height * wanted));
        // The level whose pixels are just finer than those asked for.
        int mip = 0;
        while (mip + 1 < sat.MipLevels && tiles.TileWorldSize / (sat.Width >> mip + 1) <= wanted * 1.01f) mip++;
        int w = sat.Width >> mip, h = sat.Height >> mip;
        var decoded = new byte[tiles.Columns, tiles.Rows][];
        Parallel.For(0, tiles.Columns * tiles.Rows, i =>
        {
            var (c, r) = (i % tiles.Columns, i / tiles.Columns);
            if (c >= firstColumn && c <= lastColumn && r >= firstRow && r <= lastRow && sat.Data[c, r] is { } mips) decoded[c, r] = BlockColours.Decode(mips[mip], w, h, sat.Format);
        });

        var made = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            float z = north - (y + 0.5f) * wanted;
            int r = Row(z);
            float v = (tiles.FirstTileNorth - r * tiles.TileStep - z) / tiles.TileWorldSize * h - 0.5f;
            for (int x = 0; x < width; x++)
            {
                float wx = west + (x + 0.5f) * wanted;
                int c = Column(wx);
                int to = (y * width + x) * 4;
                made[to + 3] = 255;
                if (decoded[c, r] is not { } from) continue;
                var colour = Sample(from, w, h, (wx - tiles.FirstTileWest - c * tiles.TileStep) / tiles.TileWorldSize * w - 0.5f, v);
                (made[to], made[to + 1], made[to + 2]) = ((byte)colour.X, (byte)colour.Y, (byte)colour.Z);
            }
        });
        return made;
    }

    private static Vector3 Sample(byte[] rgba, int w, int h, float x, float y)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
        float fx = x - x0, fy = y - y0;
        return Vector3.Lerp(Vector3.Lerp(At(x0, y0), At(x1, y0), fx), Vector3.Lerp(At(x0, y1), At(x1, y1), fx), fy) + new Vector3(0.5f);
        Vector3 At(int a, int b) { int i = (b * w + a) * 4; return new(rgba[i], rgba[i + 1], rgba[i + 2]); }
    }

    /// <summary>The colour of the terrain's edge on average: what lies beyond it should look alike.</summary>
    public static (byte R, byte G, byte B) Edge(byte[] rgba, int pixels)
    {
        long r = 0, g = 0, b = 0, n = 0;
        int band = Math.Max(1, pixels / 64);
        for (int y = 0; y < pixels; y++)
            for (int x = 0; x < pixels; x++)
            {
                if (x >= band && x < pixels - band && y >= band && y < pixels - band) continue;
                int i = (y * pixels + x) * 4;
                r += rgba[i]; g += rgba[i + 1]; b += rgba[i + 2]; n++;
            }
        return ((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }
}
