using System.Buffers.Binary;
using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>Reads the colours out of block-compressed pictures (BC1 and BC3), where the processor needs them.</summary>
public static class BlockColours
{
    /// <summary>All pixels as R, G, B, A.</summary>
    public static byte[] Decode(byte[] data, int width, int height, BlockFormat format)
    {
        var made = new byte[width * height * 4];
        int size = format == BlockFormat.Bc1 ? 8 : 16, across = (width + 3) / 4;
        Span<byte> block = stackalloc byte[64];
        for (int b = 0; b < across * ((height + 3) / 4); b++)
        {
            DecodeBlock(data.AsSpan(b * size, size), format, block);
            int x = b % across * 4, y = b / across * 4;
            for (int j = 0; j < 4 && y + j < height; j++)
                block.Slice(j * 16, Math.Min(4, width - x) * 4).CopyTo(made.AsSpan((x + (y + j) * width) * 4));
        }
        return made;
    }

    public static void DecodeBlock(ReadOnlySpan<byte> data, BlockFormat format, Span<byte> rgba)
    {
        Span<byte> alpha = stackalloc byte[8];
        ulong alphas = 0;
        if (format == BlockFormat.Bc3)
        {
            (alpha[0], alpha[1]) = (data[0], data[1]);
            bool eight = alpha[0] > alpha[1];
            for (int i = 1; i < (eight ? 7 : 5); i++) alpha[i + 1] = (byte)(((eight ? 7 : 5) - i) * alpha[0] / (eight ? 7 : 5) + i * alpha[1] / (eight ? 7 : 5));
            if (!eight) (alpha[6], alpha[7]) = (0, 255);
            for (int i = 0; i < 6; i++) alphas |= (ulong)data[2 + i] << 8 * i;
            data = data[8..];
        }
        int a = BinaryPrimitives.ReadUInt16LittleEndian(data), b = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        uint picks = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        Span<int> c = stackalloc int[12];
        (c[0], c[1], c[2]) = Rgb(a);
        (c[3], c[4], c[5]) = Rgb(b);
        bool four = format == BlockFormat.Bc3 || a > b;
        for (int i = 0; i < 3; i++)
            (c[6 + i], c[9 + i]) = four ? ((2 * c[i] + c[3 + i]) / 3, (c[i] + 2 * c[3 + i]) / 3) : ((c[i] + c[3 + i]) / 2, 0);
        for (int p = 0; p < 16; p++)
        {
            int k = (int)(picks >> 2 * p & 3);
            for (int i = 0; i < 3; i++) rgba[p * 4 + i] = (byte)c[k * 3 + i];
            rgba[p * 4 + 3] = format == BlockFormat.Bc3 ? alpha[(int)(alphas >> 3 * p & 7)] : !four && k == 3 ? (byte)0 : (byte)255;
        }
        static (int, int, int) Rgb(int v) => ((v >> 11) * 255 / 31, (v >> 5 & 63) * 255 / 63, (v & 31) * 255 / 31);
    }

    /// <summary>
    /// The colour each surface has in the satellite picture, on average over the terrain (0 to 1); null for one that lies nowhere.
    /// Taken from a small copy of every tile, by the surfaces it shows. The sea tints its floor in the picture, so with the
    /// heights given only dry ground counts, but for surfaces that lie under water alone.
    /// </summary>
    public static Vector3?[] InSatellite(SurfaceMask mask, SatelliteTextures sat, HeightField? heights = null)
    {
        int level = Math.Min(3, sat.MipLevels - 1), size = sat.Width >> level;
        var tiles = sat.Tiles;
        int kinds = mask.Surfaces.Count;
        var sums = new double[kinds * 2, 4]; // on land, then under water
        Parallel.For(0, tiles.Columns * tiles.Rows, t =>
        {
            int c = t % tiles.Columns, r = t / tiles.Columns;
            if (sat.Data[c, r]?[level] is not { } data) return;
            var all = Decode(data, size, size, sat.Format);
            var mine = new double[kinds * 2, 4];
            float px = tiles.TileWorldSize / size;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float wx = tiles.FirstTileWest + c * tiles.TileStep + (x + 0.5f) * px, wz = tiles.FirstTileNorth - r * tiles.TileStep - (y + 0.5f) * px;
                    if (wx < 0 || wz < 0 || wx >= mask.Size * mask.Resolution || wz >= mask.Size * mask.Resolution) continue;
                    var (mx, my) = mask.PixelAt(wx, wz);
                    int s = mask.Shown(mx, my);
                    if (s >= kinds) continue;
                    if (heights is not null && heights.Sample(wx, wz) < 0.5f) s += kinds;
                    for (int i = 0; i < 3; i++) mine[s, i] += all[(x + y * size) * 4 + i];
                    mine[s, 3]++;
                }
            lock (sums) for (int s = 0; s < kinds * 2; s++) for (int i = 0; i < 4; i++) sums[s, i] += mine[s, i];
        });
        Vector3? Of(int s) => sums[s, 3] < 20 ? null : new Vector3((float)(sums[s, 0] / sums[s, 3]), (float)(sums[s, 1] / sums[s, 3]), (float)(sums[s, 2] / sums[s, 3])) / 255;
        return [.. Enumerable.Range(0, kinds).Select(s => Of(s) ?? Of(s + kinds))];
    }

    /// <summary>The mean colour of a picture, 0 to 1.</summary>
    public static Vector3 Mean(byte[] data, int width, int height, BlockFormat format)
    {
        var all = Decode(data, width, height, format);
        double r = 0, g = 0, b = 0;
        for (int i = 0; i < all.Length; i += 4) { r += all[i]; g += all[i + 1]; b += all[i + 2]; }
        double n = all.Length / 4 * 255.0;
        return new((float)(r / n), (float)(g / n), (float)(b / n));
    }
}
