namespace DiGii.TerrainStudio.Terrain;

/// <summary>A part of a satellite tile that is another one now, compressed as the graphics card wants it.</summary>
/// <param name="Level">The mip level; the rest is in its pixels, whole blocks of four.</param>
public readonly record struct TilePart(int Column, int Row, int Level, int X, int Y, int Width, int Height, byte[] Data);

/// <summary>
/// Keeps the tiles the views draw up to date while the satellite picture is painted: only the blocks under the brush are
/// compressed again, at every mip level, which is quick enough for each step of a stroke.
/// </summary>
/// <param name="look">The tiles as they are drawn now.</param>
/// <param name="size">Pixels per side of the whole picture.</param>
/// <param name="read">The pixels of a tile with its overlap, R, G, B, A.</param>
public sealed class PictureCanvas(SatelliteTextures look, TileLayout layout, int size, Func<int, int, byte[]> read)
{
    private const int Most = 48; // tiles kept unpacked, about 1.4 MB each
    private sealed class Tile
    {
        public required byte[][] Pixels; // by mip level
        public byte[][]? Packed; // its own copy, once it was changed
        public long Used;
    }

    private readonly Dictionary<(int C, int R), Tile> tiles = [];
    private long clock;
    private SatelliteTextures look = look;

    /// <summary>Whether tiles like these can be painted: they have the size of those that are written.</summary>
    public static bool Fits(SatelliteTextures look, TileLayout l) => look.Width == l.TileSizePx && look.Height == l.TileSizePx && look.Tiles.Columns == l.Count && look.Tiles.Rows == l.Count;

    /// <summary>Puts other pixels into an area; what the graphics card needs for it.</summary>
    /// <param name="block">A block of the picture (see <see cref="PixelSheet"/>) as R, G, B; null where it is as before.</param>
    public IReadOnlyList<TilePart> Put(PixelArea area, Func<int, byte[]?> block)
    {
        var parts = new List<TilePart>();
        if (area.IsEmpty) return parts;
        int half = layout.OverlapPx / 2, side = layout.TileSizePx, columns = (size + PixelSheet.Block - 1) / PixelSheet.Block;
        // Beyond the edge of the terrain the outermost pixels go on.
        int west = area.X0 <= 0 ? -half : area.X0, east = area.X1 >= size - 1 ? size + side : area.X1, north = area.Y0 <= 0 ? -half : area.Y0, south = area.Y1 >= size - 1 ? size + side : area.Y1;
        int First(int p) => Math.Clamp((p + half - side) / layout.StepPx, 0, layout.Count - 1);
        int Last(int p) => Math.Clamp((p + half) / layout.StepPx, 0, layout.Count - 1);
        for (int r = First(north); r <= Last(south); r++)
            for (int c = First(west); c <= Last(east); c++)
            {
                int left = c * layout.StepPx - half, top = r * layout.StepPx - half;
                int x0 = Math.Max(0, west - left), x1 = Math.Min(side - 1, east - left), y0 = Math.Max(0, north - top), y1 = Math.Min(side - 1, south - top);
                if (x1 < x0 || y1 < y0) continue;
                var tile = Get(c, r);
                var to = tile.Pixels[0];
                int at = -1;
                byte[]? rgb = null;
                for (int y = y0; y <= y1; y++)
                {
                    int py = Math.Clamp(top + y, 0, size - 1);
                    for (int x = x0; x <= x1; x++)
                    {
                        int px = Math.Clamp(left + x, 0, size - 1), b = px / PixelSheet.Block + py / PixelSheet.Block * columns;
                        if (b != at) (at, rgb) = (b, block(b));
                        if (rgb is null) continue;
                        int i = (px % PixelSheet.Block + py % PixelSheet.Block * PixelSheet.Block) * 3, k = (x + y * side) * 4;
                        (to[k], to[k + 1], to[k + 2], to[k + 3]) = (rgb[i], rgb[i + 1], rgb[i + 2], 255);
                    }
                }
                Pack(c, r, tile, x0, y0, x1, y1, parts);
            }
        return parts;
    }

    /// <summary>The tiles as they are drawn now. They are not changed again: the next stroke copies those it touches.</summary>
    public SatelliteTextures Textures()
    {
        if (!tiles.Values.Any(t => t.Packed is not null)) return look;
        var data = (byte[][]?[,])look.Data.Clone();
        foreach (var ((c, r), t) in tiles)
        {
            if (t.Packed is null) continue;
            data[c, r] = t.Packed;
            t.Packed = null;
        }
        return look = new SatelliteTextures(look.Tiles, look.Format, look.Width, look.Height, look.MipLevels, data);
    }

    private Tile Get(int c, int r)
    {
        if (!tiles.TryGetValue((c, r), out var tile))
        {
            // Those that were changed stay until they are handed out.
            while (tiles.Count >= Most && tiles.Where(t => t.Value.Packed is null).OrderBy(t => t.Value.Used).Select(t => ((int, int)?)t.Key).FirstOrDefault() is { } old) tiles.Remove(old);
            var levels = new byte[look.MipLevels][];
            levels[0] = read(c, r);
            for (int m = 1, side = layout.TileSizePx; m < levels.Length; m++, side /= 2) levels[m] = BlockEncoder.Half(levels[m - 1], side, side);
            tiles[(c, r)] = tile = new Tile { Pixels = levels };
        }
        tile.Used = ++clock;
        return tile;
    }

    private void Pack(int c, int r, Tile tile, int x0, int y0, int x1, int y1, List<TilePart> parts)
    {
        int block = look.Format == BlockFormat.Bc1 ? 8 : 16;
        if (tile.Packed is null)
            tile.Packed = look.Data[c, r] is { } known ? [.. known.Select(k => (byte[])k.Clone())]
                : [.. tile.Pixels.Select((p, m) => BlockEncoder.Encode(p, layout.TileSizePx >> m, layout.TileSizePx >> m, look.Format))];
        for (int m = 0, side = layout.TileSizePx; m < tile.Pixels.Length; m++, side /= 2)
        {
            if (m > 0)
            {
                (x0, y0, x1, y1) = (x0 / 2, y0 / 2, x1 / 2, y1 / 2);
                var (from, to) = (tile.Pixels[m - 1], tile.Pixels[m]);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        int a = (x * 2 + y * 2 * side * 2) * 4, b = a + side * 2 * 4;
                        for (int i = 0; i < 4; i++) to[(x + y * side) * 4 + i] = (byte)((from[a + i] + from[a + 4 + i] + from[b + i] + from[b + 4 + i] + 2) / 4);
                    }
            }
            int bx0 = x0 / 4, by0 = y0 / 4, across = x1 / 4 - bx0 + 1, down = y1 / 4 - by0 + 1;
            var data = new byte[across * down * block];
            var pixels = tile.Pixels[m];
            void Row(int j)
            {
                var strip = new byte[across * 4 * 4 * 4];
                for (int k = 0; k < 4; k++) pixels.AsSpan((bx0 * 4 + ((by0 + j) * 4 + k) * side) * 4, across * 16).CopyTo(strip.AsSpan(k * across * 16));
                BlockEncoder.Encode(strip, across * 4, 4, look.Format).CopyTo(data.AsSpan(j * across * block));
            }
            if (across * down > 256) Parallel.For(0, down, Row);
            else for (int j = 0; j < down; j++) Row(j);
            for (int j = 0; j < down; j++) data.AsSpan(j * across * block, across * block).CopyTo(tile.Packed[m].AsSpan((bx0 + (by0 + j) * (side / 4)) * block));
            parts.Add(new(c, r, m, bx0 * 4, by0 * 4, across * 4, down * 4, data));
        }
    }
}
