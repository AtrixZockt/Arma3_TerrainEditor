using System.Collections.Concurrent;
using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Satellite;

/// <summary>Makes satellite pictures for a terrain, from a picture file or from its ground, and what the editor needs of them.</summary>
public static partial class SatelliteMaker
{
    /// <summary>Which part of the terrain is drawn, and how finely. North on top.</summary>
    /// <param name="West">The left edge, metres from the terrain's western edge; North counts from the southern one.</param>
    /// <param name="Step">Metres per pixel.</param>
    internal readonly record struct Grid(double West, double North, double Step, int Width, int Height);

    internal static float Luma(Vector3 c) => c.X * 0.299f + c.Y * 0.587f + c.Z * 0.114f;

    // ---- From a file ----

    /// <summary>The colours of a picture on a grid (0 to 255) and how much of it shows there. The large picture is read where the small copy is too coarse.</summary>
    internal static (Vector3[] Colours, float[] Weights) Lay(FileSource s, Grid g, double size)
    {
        var weights = new float[g.Width * g.Height];
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++) weights[x + y * g.Width] = s.Spot.Weight(g.West + (x + 0.5) * g.Step, g.North - (y + 0.5) * g.Step, size);
        if (weights.AsSpan().IndexOfAnyExcept(0f) < 0) return ([], weights);

        double mx = s.Spot.Width / s.File.Width, my = s.Spot.Height / s.File.Height; // metres per pixel of the file
        bool small = g.Step >= Math.Max(mx, my) * s.File.Shrunk * 0.99;
        int shrunk = small ? s.File.Shrunk : 1, width = small ? s.File.SmallWidth : s.File.Width, height = small ? s.File.SmallHeight : s.File.Height;
        mx *= shrunk; my *= shrunk;
        var across = Reach((g.West - s.Spot.X) / mx, g.Step / mx, g.Width, width);
        var down = Reach((s.Spot.Y + s.Spot.Height - g.North) / my, g.Step / my, g.Height, height);
        int x0 = across.Min(a => a.From), x1 = across.Max(a => a.From + a.Shares.Length), y0 = down.Min(a => a.From), y1 = down.Max(a => a.From + a.Shares.Length);
        int w = x1 - x0, h = y1 - y0, bytes = small ? 3 : 4;
        byte[] part;
        if (small)
        {
            part = new byte[w * h * 3];
            for (int y = 0; y < h; y++) s.File.Small.AsSpan((x0 + (y0 + y) * width) * 3, w * 3).CopyTo(part.AsSpan(y * w * 3));
        }
        else s.File.Pixels.Lay(x0, y0, w, h, part = new byte[w * h * 4]);

        var rows = new Vector3[g.Width * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < g.Width; x++)
            {
                Vector3 sum = default;
                int i = (across[x].From - x0 + y * w) * bytes;
                foreach (float share in across[x].Shares) { sum += new Vector3(part[i], part[i + 1], part[i + 2]) * share; i += bytes; }
                rows[x + y * g.Width] = sum;
            }
        var made = new Vector3[g.Width * g.Height];
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
            {
                Vector3 sum = default;
                int i = x + (down[y].From - y0) * g.Width;
                foreach (float share in down[y].Shares) { sum += rows[i] * share; i += g.Width; }
                made[x + y * g.Width] = sum;
            }
        return (made, weights);
    }

    /// <summary>For each new pixel along one side the old ones it is made of: their mean when it covers several, else the two it lies between.</summary>
    private static (int From, float[] Shares)[] Reach(double start, double step, int count, int of)
    {
        var made = new (int, float[])[count];
        for (int i = 0; i < count; i++)
        {
            double a = start + i * step, b = a + step;
            if (step <= 1.0001)
            {
                double middle = Math.Clamp((a + b) / 2 - 0.5, 0, of - 1);
                int at = Math.Min((int)middle, Math.Max(0, of - 2));
                float t = (float)(middle - at);
                made[i] = t < 1e-4 ? (at, [1f]) : (at, [1 - t, t]);
                continue;
            }
            (a, b) = (Math.Clamp(a, 0, of), Math.Clamp(b, 0, of));
            int first = Math.Min((int)a, of - 1), last = Math.Clamp((int)Math.Ceiling(b) - 1, first, of - 1);
            var shares = new float[last - first + 1];
            for (int k = 0; k < shares.Length; k++) shares[k] = (float)Math.Max(1e-6, Math.Min(b, first + k + 1) - Math.Max(a, first + k));
            float all = shares.Sum();
            for (int k = 0; k < shares.Length; k++) shares[k] /= all;
            made[i] = (first, shares);
        }
        return made;
    }

    /// <summary>The mean colour of the land in a laid picture; of all of it when it shows no land.</summary>
    internal static Vector3 LandMean(Vector3[] colours, float[] weights, float[] heights)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            Vector3 sum = default;
            int n = 0;
            for (int i = 0; i < colours.Length; i++)
                if (weights[i] > 0.5f && (pass == 1 || heights[i] > 0.5f)) { sum += colours[i]; n++; }
            if (n > Math.Max(20, colours.Length / 1000)) return sum / n;
        }
        return new(100);
    }

    /// <summary>
    /// The change of colours a picture gets. The land is moved to the mean of the model with its spread kept in proportion; the
    /// sea only becomes darker, for the greens of the land would turn it purple. Then brightness, contrast around the mean of
    /// the land, and saturation.
    /// </summary>
    internal sealed class Toner(FileSource s, Vector3 mean)
    {
        private readonly Vector3 to = s.Like?.Mean ?? mean;
        private readonly float k = s.Like is { } l ? Luma(l.Mean) / Math.Max(1, Luma(mean)) : 1;
        private readonly bool like = s.Like is not null;

        public Vector3 Of(Vector3 c, float height)
        {
            if (like)
            {
                var land = (c - mean) * k * 1.25f + to;
                float w = Math.Clamp((height + 4) / 6, 0, 1);
                c = land * w + c * (k * 0.8f) * (1 - w);
            }
            c *= 1 + s.Brightness;
            float middle = Luma(to) * (1 + s.Brightness);
            c = (c - new Vector3(middle)) * (1 + s.Contrast) + new Vector3(middle);
            var grey = new Vector3(Luma(c));
            return Vector3.Clamp(grey + (c - grey) * (1 + s.Saturation), Vector3.Zero, new(255));
        }
    }

    // ---- From the ground ----

    private static readonly Vector3 Sun = Vector3.Normalize(new(-0.5f, 0.71f, 0.5f)); // from the north-west; X east, Y up, Z north

    /// <summary>The ground on a grid: colours of the surfaces with spots, light on the slopes, roads, and the sea by its depth.</summary>
    internal static Vector3[] Ground(GroundSource s, TerrainWorld world, SurfaceMask mask, IReadOnlyDictionary<int, Vector3> roads, Grid g)
    {
        var made = new Vector3[g.Width * g.Height];
        var heights = new float[made.Length];
        Vector3 Colour(int x, int y) => s.Colours.ElementAtOrDefault(mask[Math.Clamp(x, 0, mask.Size - 1), Math.Clamp(y, 0, mask.Size - 1)]);
        bool fine = g.Step < mask.Resolution * 1.5;
        for (int y = 0; y < g.Height; y++)
            for (int x = 0; x < g.Width; x++)
            {
                float wx = (float)(g.West + (x + 0.5) * g.Step), wz = (float)(g.North - (y + 0.5) * g.Step);
                int mx = (int)(wx / mask.Resolution), my = (int)((world.SizeMeters - wz) / mask.Resolution);
                Vector3 c = default;
                if (fine)
                    for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) c += Colour(mx + i, my + j) * ((2 - Math.Abs(i)) * (2 - Math.Abs(j)) / 16f);
                else c = Colour(mx, my);
                float spots = 0.5f * Spot(427) + 0.35f * Spot(107) + 0.3f * Spot(26) + 0.25f * Spot(5);
                float Spot(float metres) => LayerWriter.Noise(wx / metres + metres, wz / metres) - 0.5f;
                c *= 1 + s.Variation * 0.56f * spots;
                float light = Vector3.Dot(world.Heights.Normal(wx, wz), Sun);
                c *= 1 + s.Light * 0.8f * (light - Sun.Y);
                made[x + y * g.Width] = c;
                heights[x + y * g.Width] = world.Heights.Sample(wx, wz);
            }

        if (s.Roads && world.Roads is { } net)
        {
            float north = (float)g.North, west = (float)g.West, step = (float)g.Step;
            foreach (var (a, b, half, type) in net.In(west, north - g.Height * step, west + g.Width * step, north))
            {
                var colour = roads.GetValueOrDefault(type, new Vector3(92, 88, 80));
                float reach = half + step;
                int x0 = Math.Max(0, (int)((Math.Min(a.X, b.X) - reach - west) / step)), x1 = Math.Min(g.Width - 1, (int)((Math.Max(a.X, b.X) + reach - west) / step));
                int y0 = Math.Max(0, (int)((north - Math.Max(a.Y, b.Y) - reach) / step)), y1 = Math.Min(g.Height - 1, (int)((north - Math.Min(a.Y, b.Y) + reach) / step));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float d = MathF.Sqrt(RoadNetwork.DistanceSquared(new(west + (x + 0.5f) * step, north - (y + 0.5f) * step), a, b));
                        float share = Math.Clamp((half - d) / step + 0.5f, 0, 1) * Math.Min(1, 2 * half / step);
                        if (share > 0) made[x + y * g.Width] = Vector3.Lerp(made[x + y * g.Width], colour, share * 0.85f);
                    }
            }
        }

        for (int i = 0; i < made.Length; i++)
        {
            float under = Math.Clamp((0.3f - heights[i]) / 0.6f, 0, 1);
            if (under > 0) made[i] = Vector3.Lerp(made[i], Vector3.Lerp(s.Shallow, s.Deep, MathF.Pow(Math.Clamp(-heights[i] / Math.Max(0.5f, s.DeepFrom), 0, 1), 0.6f)), under);
        }
        return made;
    }

    /// <summary>The colour of each type of road: the mean of its picture where that is not see-through.</summary>
    public static IReadOnlyDictionary<int, Vector3> RoadColours(TerrainWorld world, ProjectDrive? drive)
    {
        var made = new Dictionary<int, Vector3>();
        foreach (var (type, texture) in world.Roads?.Textures ?? new Dictionary<int, string>())
        {
            if (drive is null || !drive.Exists(texture)) continue;
            try
            {
                var paa = PaaImage.Load(drive.Resolve(texture));
                if (paa.Format == PaaFormat.Unsupported || paa.Mips.Count == 0) continue;
                int level = Math.Clamp((int)Math.Log2(Math.Max(1, paa.Width / 64)), 0, paa.Mips.Count - 1), w = paa.Width >> level, h = paa.Height >> level;
                var all = BlockColours.Decode(paa.Mips[level], w, h, paa.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3);
                Vector3 sum = default;
                float n = 0;
                for (int i = 0; i < all.Length; i += 4) { sum += new Vector3(all[i], all[i + 1], all[i + 2]) * all[i + 3]; n += all[i + 3]; }
                if (n > 0) made[type] = sum / n;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException) { } // the usual grey then
        }
        return made;
    }

    // ---- The whole picture ----

    /// <summary>
    /// The new picture at the resolution of the mask. Where it blends into the one there is, or leaves it, the terrain's tiles
    /// and what was changed before are taken; a terrain without tiles gets the colours of its surfaces there.
    /// </summary>
    /// <param name="world">A snapshot; <paramref name="mask"/> is a copy.</param>
    /// <param name="colours">The colours of the surfaces, 0 to 1.</param>
    public static PixelSheet Make(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, SatelliteSource source, IReadOnlyList<Vector3?> colours, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var sheet = new PixelSheet(mask.Size, mask.Size);
        double size = world.SizeMeters;
        const int N = PixelSheet.Block;
        var toner = source is FileSource f ? new Toner(f, Draft.Land(f, world)) : null;
        var roads = source is GroundSource { Roads: true } ? RoadColours(world, drive) : new Dictionary<int, Vector3>();
        var below = new Current(world, mask, drive, colours);
        bool everything = world.Satellite is null && world.NewSatellite?.Sheet is null;
        InOrder(sheet.Columns * sheet.Rows, cancel, progress, Tr("Making the satellite picture"), block =>
        {
            int x0 = block % sheet.Columns * N, y0 = block / sheet.Columns * N;
            var g = new Grid(x0 * (double)mask.Resolution, size - y0 * (double)mask.Resolution, mask.Resolution, N, N);
            Vector3[] made;
            float[]? weights = null;
            if (source is FileSource file)
            {
                (made, weights) = Lay(file, g, size);
                if (made.Length == 0 && !everything) return;
                for (int i = 0; i < made.Length; i++)
                    if (weights[i] > 0) made[i] = toner!.Of(made[i], world.Heights.Sample((float)(g.West + (i % N + 0.5) * g.Step), (float)(g.North - (i / N + 0.5) * g.Step)));
            }
            else made = Ground((GroundSource)source, world, mask, roads, g);

            byte[]? old = null;
            int inX = Math.Min(N, mask.Size - x0), inY = Math.Min(N, mask.Size - y0);
            if (weights is not null)
                for (int y = 0; y < inY && old is null; y++)
                    if (weights.AsSpan(y * N, inX).IndexOfAnyExcept(1f) >= 0) old = below.Read(x0, y0, N, N);
            var rgb = new byte[N * N * 3];
            for (int i = 0; i < N * N; i++)
            {
                var c = made.Length == 0 ? default : made[i];
                if (old is not null) c = Vector3.Lerp(new(old[i * 4], old[i * 4 + 1], old[i * 4 + 2]), c, weights![i]);
                (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = (Byte(c.X), Byte(c.Y), Byte(c.Z));
            }
            sheet.Put(block, rgb);
        });
        return sheet;
    }

    internal static byte Byte(float v) => (byte)Math.Clamp((int)(v + 0.5f), 0, 255);

    /// <summary>Whether the new picture shows a pixel of the mask, so that the satellite picture has the ground there as it is now.</summary>
    public static Func<int, int, bool> Takes(SatelliteSource source, TerrainWorld world, SurfaceMask mask)
    {
        if (source is not FileSource f || world.Satellite is null && world.NewSatellite?.Sheet is null || f.Spot.IsWhole(world.SizeMeters, mask.Resolution)) return (_, _) => true;
        double size = world.SizeMeters;
        return (x, y) => f.Spot.Weight((x + 0.5) * mask.Resolution, size - (y + 0.5) * mask.Resolution, size) > 0.5f;
    }

    /// <summary>What the tiles hold now in some blocks of a picture, so that undo can go back to it after they were written anew.</summary>
    public static PixelSheet OnDisk(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, ICollection<int> blocks, IProgress<string>? progress = null)
    {
        var sheet = new PixelSheet(mask.Size, mask.Size);
        var plain = world.Snapshot();
        plain.NewSatellite = null;
        var below = new Current(plain, mask, drive, colours);
        const int N = PixelSheet.Block;
        var order = blocks.Order().ToList();
        InOrder(order.Count, default, progress, Tr("Keeping the satellite picture for undo"), k =>
        {
            var rgba = below.Read(order[k] % sheet.Columns * N, order[k] / sheet.Columns * N, N, N);
            var rgb = new byte[N * N * 3];
            for (int i = 0; i < N * N; i++) (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]);
            sheet.Put(order[k], rgb);
        });
        return sheet;
    }

    /// <summary>What a brush on the picture reads. It holds the tiles it was asked for, so keep it while the brush is in use.</summary>
    /// <param name="colours">The colours of the surfaces, 0 to 1, for a terrain without tiles.</param>
    /// <param name="ground">How the ground is drawn, for the brush that brings it back.</param>
    /// <param name="colour">Painted surfaces are seen in their colours, though the tiles do not hold them yet.</param>
    public static PictureSources Sources(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, GroundSource ground, bool colour = false)
    {
        const int N = PixelSheet.Block;
        int columns = (mask.Size + N - 1) / N;
        var now = new Current(world, mask, drive, colours);
        var roads = new Lazy<IReadOnlyDictionary<int, Vector3>>(() => ground.Roads ? RoadColours(world, drive) : new Dictionary<int, Vector3>());
        byte[] Read(int block, bool painted)
        {
            int x0 = block % columns * N, y0 = block / columns * N;
            var rgba = now.Read(x0, y0, N, N);
            if (painted) LayerWriter.Colour(mask, x0, y0, N, rgba, colours);
            var rgb = new byte[N * N * 3];
            for (int i = 0; i < N * N; i++) (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]);
            return rgb;
        }
        return new(mask.Size, mask.Resolution, block => Read(block, colour), block =>
        {
            var g = new Grid(block % columns * N * (double)mask.Resolution, world.SizeMeters - block / columns * N * (double)mask.Resolution, mask.Resolution, N, N);
            var made = Ground(ground, world, mask, roads.Value, g);
            var rgb = new byte[N * N * 3];
            for (int i = 0; i < N * N; i++) (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = (Byte(made[i].X), Byte(made[i].Y), Byte(made[i].Z));
            return rgb;
        }, block => world.NewSatellite?.Under?.Get(block)) { Raw = block => Read(block, false) };
    }

    /// <summary>What keeps the tiles the views draw current while a brush paints on them.</summary>
    public static PictureCanvas Canvas(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, SatelliteTextures look) =>
        new(look, mask.Tiles, mask.Size, (c, r) => LayerWriter.SatelliteTile(world, world.NewSatellite?.Sheet, mask, drive, mask.Tiles, c, r, colours)!);

    /// <summary>
    /// The tiles as the views draw them, with a new picture in them. Those it does not touch are taken from
    /// <paramref name="known"/> when they go together.
    /// </summary>
    public static SatelliteTextures Textures(TerrainWorld world, NewSatellite made, SurfaceMask? mask, ProjectDrive? drive, SatelliteTextures? known, IReadOnlyList<Vector3?> colours, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var (l, sheet) = (made.Tiles, made.Sheet ?? throw new ArgumentException(Tr("There is no new picture.")));
        int n = l.Count, size = l.TileSizePx;
        if (known is not null && (known.Width != size || known.Height != size || known.Format != BlockFormat.Bc1 || known.Tiles.Columns != n || known.Tiles.Rows != n)) known = null;
        int levels = known?.MipLevels ?? (int)Math.Log2(size) - 1;
        var data = new byte[][]?[n, n];
        InOrder(n * n, cancel, progress, Tr("Preparing the satellite picture"), t =>
        {
            int c = t % n, r = t / n, x0 = c * l.StepPx - l.OverlapPx / 2, y0 = r * l.StepPx - l.OverlapPx / 2;
            if (known is not null && !sheet.Touches(x0, y0, size, size)) { data[c, r] = known.Data[c, r]; return; }
            if (LayerWriter.SatelliteTile(world, sheet, mask, drive, l, c, r, colours) is not { } rgba) return;
            var mips = new byte[levels][];
            for (int m = 0, side = size; m < levels; m++, side /= 2)
            {
                mips[m] = BlockEncoder.Encode(rgba, side, side, BlockFormat.Bc1);
                if (m < levels - 1) rgba = BlockEncoder.Half(rgba, side, side);
            }
            data[c, r] = mips;
        });
        return new SatelliteTextures(world.Satellite ?? NewSatellite.Layout(l, made.Resolution, world.SizeMeters), BlockFormat.Bc1, size, size, levels, data);
    }

    /// <summary>Writes the satellite picture as it is now, in one piece, as a PNG.</summary>
    /// <param name="colour">With the colours of what was painted since.</param>
    public static void Export(string path, TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, bool colour, IProgress<string>? progress = null)
    {
        var l = mask.Tiles;
        var row = new byte[l.Count][];
        int at = -1;
        PngWriter.WriteRgb(path, mask.Size, mask.Size, (y, rgb) =>
        {
            int r = Math.Min(l.Count - 1, y / l.StepPx);
            if (r != at)
            {
                at = r;
                progress?.Report(Tr($"Writing the satellite picture: {100 * r / l.Count} %"));
                Parallel.For(0, l.Count, c => row[c] = LayerWriter.SatelliteTile(world, world.NewSatellite?.Sheet, mask, drive, l, c, r, colours, colour)!);
            }
            for (int c = 0; c < l.Count; c++)
            {
                int x0 = c * l.StepPx, x1 = c == l.Count - 1 ? mask.Size : Math.Min(mask.Size, x0 + l.StepPx), from = (l.OverlapPx / 2 + (y - r * l.StepPx + l.OverlapPx / 2) * l.TileSizePx) * 4;
                for (int x = x0; x < x1; x++, from += 4) (rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]) = (row[c][from], row[c][from + 1], row[c][from + 2]);
            }
        });
    }

    /// <summary>Works through a list on all processors but nearly in order, so tiles read for one block serve the next.</summary>
    private static void InOrder(int count, CancellationToken cancel, IProgress<string>? progress, string what, Action<int> work)
    {
        int done = 0;
        var parallel = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) };
        Parallel.ForEach(Partitioner.Create(Enumerable.Range(0, count), EnumerablePartitionerOptions.NoBuffering), parallel, k =>
        {
            work(k);
            if (Interlocked.Increment(ref done) is var n && n % 32 == 0) progress?.Report($"{what}: {100L * n / count} %");
        });
    }

    /// <summary>The satellite picture as it is, pixel by pixel, from the terrain's tiles and what was changed since.</summary>
    private sealed class Current(TerrainWorld world, SurfaceMask mask, ProjectDrive? drive, IReadOnlyList<Vector3?> colours)
    {
        private readonly ConcurrentDictionary<int, Lazy<byte[]>> tiles = new();
        private readonly ConcurrentQueue<int> order = new();

        public byte[] Read(int x0, int y0, int width, int height)
        {
            var l = mask.Tiles;
            var made = new byte[width * height * 4];
            var sheet = world.NewSatellite?.Sheet;
            if (sheet?.Covers(x0, y0, width, height) != true)
            {
                int At(int p) => Math.Min(l.Count - 1, Math.Clamp(p, 0, mask.Size - 1) / l.StepPx);
                for (int r = At(y0); r <= At(y0 + height - 1); r++)
                    for (int c = At(x0); c <= At(x0 + width - 1); c++)
                    {
                        var tile = Tile(c, r);
                        for (int y = Math.Max(y0, r * l.StepPx); y < y0 + height && y < mask.Size && At(y) == r; y++)
                            for (int x = Math.Max(x0, c * l.StepPx); x < x0 + width && x < mask.Size && At(x) == c; x++)
                            {
                                int from = (x - c * l.StepPx + l.OverlapPx / 2 + (y - r * l.StepPx + l.OverlapPx / 2) * l.TileSizePx) * 4, to = (x - x0 + (y - y0) * width) * 4;
                                (made[to], made[to + 1], made[to + 2], made[to + 3]) = (tile[from], tile[from + 1], tile[from + 2], 255);
                            }
                    }
            }
            sheet?.Lay(x0, y0, width, height, made);
            return made;
        }

        private byte[] Tile(int c, int r)
        {
            int key = c + r * mask.Tiles.Count;
            var made = tiles.GetOrAdd(key, k =>
            {
                order.Enqueue(k);
                return new Lazy<byte[]>(() => LayerWriter.SatelliteTile(world, null, mask, drive, mask.Tiles, c, r, colours)!);
            });
            while (order.Count > 2 * mask.Tiles.Count + 24 && order.TryDequeue(out int old)) tiles.TryRemove(old, out _);
            return made.Value;
        }
    }
}
