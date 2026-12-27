using System.Collections.Concurrent;
using System.Numerics;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Satellite;

public static partial class SatelliteMaker
{
    /// <summary>
    /// The satellite picture of a terrain cut out of another one, or laid around it (<see cref="TerrainCrop"/>). Pixels as large
    /// as before are taken over as they are. New ground goes on from the colours of the edge, new sea to those of the old sea.
    /// </summary>
    /// <param name="world">A snapshot of the old terrain; <paramref name="mask"/> is a copy of its mask.</param>
    /// <param name="made">The new terrain with its heights and its mask.</param>
    /// <param name="colour">Painted surfaces are in the picture in their colours, though the old tiles do not hold them.</param>
    public static PixelSheet Crop(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, bool colour, TerrainWorld made, CropSettings s,
        IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        const int N = PixelSheet.Block;
        var to = made.Mask ?? throw new ArgumentException(Tr("The new terrain has no mask."), nameof(made));
        var sheet = new PixelSheet(to.Size, to.Size);
        var old = new Blocks(world, mask, drive, colours, colour);
        double was = mask.Resolution, now = to.Resolution, north = mask.Size * was;

        EdgeRing? ring = null;
        var sea = new Vector3(18, 40, 58);
        if (s.ReachesBeyond(world))
        {
            Vector3 sum = default;
            int deep = 0;
            ring = new EdgeRing(mask.Size - 1, 3, (x, y, v) =>
            {
                var c = old.At(x, y);
                (v[0], v[1], v[2]) = (c.X, c.Y, c.Z);
                var (wx, wz) = mask.WorldAt(x, y);
                if (world.Heights.Sample(wx, wz) < -2) { sum += c; deep++; }
            });
            if (deep > 0) sea = sum / deep;
        }

        InOrder(sheet.Columns * sheet.Rows, cancel, progress, Tr("Taking over the satellite picture"), block =>
        {
            int bx = block % sheet.Columns * N, by = block / sheet.Columns * N;
            double left = (s.West + bx * now) / was, top = (north - (s.South + s.Size) + by * now) / was, step = now / was;
            var (across, down) = (Reach(left, step, N, mask.Size), Reach(top, step, N, mask.Size));
            int x0 = across.Min(a => a.From), x1 = across.Max(a => a.From + a.Shares.Length), y0 = down.Min(a => a.From), y1 = down.Max(a => a.From + a.Shares.Length);
            var part = old.Read(x0, y0, x1 - x0, y1 - y0);
            var rgb = new byte[N * N * 3];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    Vector3 c = default;
                    var (ax, ay) = (across[x], down[y]);
                    for (int j = 0; j < ay.Shares.Length; j++)
                    {
                        int from = (ax.From - x0 + (ay.From - y0 + j) * (x1 - x0)) * 3;
                        for (int i = 0; i < ax.Shares.Length; i++, from += 3) c += new Vector3(part[from], part[from + 1], part[from + 2]) * (ax.Shares[i] * ay.Shares[j]);
                    }
                    double px = left + (x + 0.5) * step - 0.5, py = top + (y + 0.5) * step - 0.5;
                    if (ring is not null && (px < -0.5 || py < -0.5 || px > mask.Size - 0.5 || py > mask.Size - 0.5)) c = Beyond(c, px, py, bx + x, by + y);
                    int k = (x + y * N) * 3;
                    (rgb[k], rgb[k + 1], rgb[k + 2]) = (Byte(c.X), Byte(c.Y), Byte(c.Z));
                }
            sheet.Put(block, rgb);
        });
        return sheet;

        Vector3 Beyond(Vector3 edge, double px, double py, int x, int y)
        {
            var (d, at) = ring!.Nearest(px, py);
            float t = EdgeRing.Smooth(d * was / Math.Max(1, s.Blend));
            float wx = (float)((x + 0.5) * now), wz = (float)(s.Size - (y + 0.5) * now), height = made.Heights.Sample(wx, wz);
            var even = new Vector3(ring.Mean(at, d, 0), ring.Mean(at, d, 1), ring.Mean(at, d, 2));
            float under = Math.Clamp((0.3f - height) / 0.6f, 0, 1);
            float spots = LayerWriter.Noise(wx / 107 + 107, wz / 107) + LayerWriter.Noise(wx / 26 + 26, wz / 26) - 1;
            even *= 1 + 0.12f * spots * (1 - under);
            var c = Vector3.Lerp(edge, even, t);
            return s.Ground == NewGround.Sea ? Vector3.Lerp(c, sea, under * t) : c;
        }
    }

    /// <summary>The old picture as it is seen, in blocks that stay for a while.</summary>
    private sealed class Blocks(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, bool colour)
    {
        private const int N = PixelSheet.Block;
        private readonly Current now = new(world, mask, drive, colours);
        private readonly int columns = (mask.Size + N - 1) / N;
        private readonly ConcurrentDictionary<int, Lazy<byte[]>> kept = new();
        private readonly ConcurrentQueue<int> order = new();

        private byte[] Get(int block)
        {
            var made = kept.GetOrAdd(block, b =>
            {
                order.Enqueue(b);
                return new Lazy<byte[]>(() =>
                {
                    int x0 = b % columns * N, y0 = b / columns * N;
                    var rgba = now.Read(x0, y0, N, N);
                    if (colour) LayerWriter.Colour(mask, x0, y0, N, rgba, colours);
                    return rgba;
                });
            });
            while (order.Count > 4 * columns + 32 && order.TryDequeue(out int old)) kept.TryRemove(old, out _);
            return made.Value;
        }

        public Vector3 At(int x, int y)
        {
            var b = Get(x / N + y / N * columns);
            int i = (x % N + y % N * N) * 4;
            return new(b[i], b[i + 1], b[i + 2]);
        }

        /// <summary>R, G, B of a rectangle that lies within the picture.</summary>
        public byte[] Read(int x0, int y0, int width, int height)
        {
            var made = new byte[width * height * 3];
            for (int r = y0 / N; r <= (y0 + height - 1) / N; r++)
                for (int c = x0 / N; c <= (x0 + width - 1) / N; c++)
                {
                    var b = Get(c + r * columns);
                    for (int y = Math.Max(y0, r * N); y < Math.Min(y0 + height, r * N + N); y++)
                        for (int x = Math.Max(x0, c * N); x < Math.Min(x0 + width, c * N + N); x++)
                        {
                            int from = (x - c * N + (y - r * N) * N) * 4, to = (x - x0 + (y - y0) * width) * 3;
                            (made[to], made[to + 1], made[to + 2]) = (b[from], b[from + 1], b[from + 2]);
                        }
                }
            return made;
        }
    }
}
