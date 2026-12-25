using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

public enum PictureTool
{
    /// <summary>Lays a colour on the satellite picture; what is lighter and darker in it can stay.</summary>
    Colour,
    /// <summary>Takes the picture from another spot.</summary>
    Copy,
    /// <summary>Lighter, darker, more or less colourful, warmer or cooler.</summary>
    Adjust,
    /// <summary>Takes the hardness out of edges.</summary>
    Soften,
    /// <summary>Puts there what a picture made from the ground shows.</summary>
    Ground,
    /// <summary>Takes back what was painted by hand.</summary>
    Restore,
}

/// <summary>What a brush does to the satellite picture. Colours are R, G, B from 0 to 255, shares and changes 0 to 1 or -1 to 1.</summary>
public sealed record PictureBrush
{
    public PictureTool Tool { get; init; }
    public float Radius { get; init; } = 12;

    /// <summary>Share of the radius over which the brush fades out.</summary>
    public float SoftEdge { get; init; } = 0.5f;

    /// <summary>How much one stroke changes at most, however often it goes over a place.</summary>
    public float Strength { get; init; } = 1;

    public Vector3 Colour { get; init; }

    /// <summary>Colour: how much of the light and dark in the picture shows through.</summary>
    public float Detail { get; init; } = 0.6f;

    /// <summary>Colour: how much lighter and darker the colour itself gets in spots, and their size in metres.</summary>
    public float Variation { get; init; } = 0.15f;
    public float Grain { get; init; } = 6;

    /// <summary>Copy: from the brush to where it takes the picture, in metres.</summary>
    public Vector2 Offset { get; init; }

    /// <summary>Copy and ground: moves the colours so that they fit those around the brush.</summary>
    public bool Match { get; init; } = true;

    public float Brightness { get; init; }
    public float Contrast { get; init; }
    public float Saturation { get; init; }
    public float Warmth { get; init; }

    /// <summary>Soften: over how many metres colours run into each other.</summary>
    public float Softness { get; init; } = 4;

    /// <summary>Only on ground this steep (degrees), and only over these surfaces; null for all.</summary>
    public (float From, float To) Slope { get; init; } = (0, 90);
    public IReadOnlySet<byte>? Over { get; init; }

    public int Seed { get; init; } = 1;
}

/// <summary>Where a stroke gets its pixels, in blocks of <see cref="PixelSheet.Block"/> with R, G, B each.</summary>
/// <param name="Size">Pixels per side of the whole picture, as the surface mask.</param>
/// <param name="Resolution">Metres per pixel.</param>
/// <param name="Now">The picture as it is seen, with the colours of painted surfaces the tiles do not hold yet.</param>
/// <param name="Ground">The picture made from the ground.</param>
/// <param name="Under">The picture as it was before anything was painted by hand; null where nothing was.</param>
public sealed record PictureSources(int Size, float Resolution, Func<int, byte[]> Now, Func<int, byte[]> Ground, Func<int, byte[]?> Under)
{
    /// <summary>The picture without those colours.</summary>
    public Func<int, byte[]> Raw { get; init; } = Now;
}

/// <summary>One stroke of a brush on the satellite picture, from pressing the mouse to letting go.</summary>
public sealed class PictureStroke(TerrainWorld world, PictureSources from, PictureBrush brush)
{
    private const int N = PixelSheet.Block;

    private sealed class Part
    {
        public required byte[] Now;
        public readonly float[] Share = new float[N * N];
        public Vector3[]? Sum; // copy and ground: what the dabs brought, with their weights
        public float[]? Weight;
    }

    private readonly int columns = (from.Size + N - 1) / N;
    private readonly Dictionary<int, Part> parts = [];
    private readonly Dictionary<int, byte[]> before = [];
    private readonly Dictionary<int, byte[]?> other = []; // the ground, or what was under the painting
    private readonly Dictionary<int, Vector3[]> means = [];
    private Vector2 last;

    /// <summary>The blocks that were touched, as they are now.</summary>
    public IEnumerable<(int Block, byte[] Rgb)> Blocks => parts.Select(p => (p.Key, p.Value.Now));

    /// <summary>How a block was when the stroke began.</summary>
    public byte[] Before(int block)
    {
        if (!before.TryGetValue(block, out var rgb)) before[block] = rgb = from.Now(block);
        return rgb;
    }

    public PixelArea Begin(Vector2 at) => Move(last = at);

    /// <summary>Goes on to a place; the pixels that may have changed.</summary>
    public PixelArea Move(Vector2 to)
    {
        var changed = PixelArea.Empty;
        int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(last, to) / MathF.Max(from.Resolution, brush.Radius * 0.2f)), 1, 400);
        for (int k = 1; k <= steps; k++) changed = changed.With(Dab(Vector2.Lerp(last, to, k / (float)steps)));
        last = to;
        return changed;
    }

    /// <summary>The blocks that are different now, before and after.</summary>
    public IReadOnlyList<(int Block, byte[] Before, byte[] After)> Finish() =>
        [.. parts.Where(p => !p.Value.Now.AsSpan().SequenceEqual(Before(p.Key))).OrderBy(p => p.Key).Select(p => (p.Key, Before(p.Key), p.Value.Now))];

    private PixelArea Dab(Vector2 at)
    {
        float m = from.Resolution, r = MathF.Max(brush.Radius, m), inner = 1 - Math.Clamp(brush.SoftEdge, 0.02f, 1), north = from.Size * m;
        int x0 = Math.Max(0, (int)((at.X - r) / m)), x1 = Math.Min(from.Size - 1, (int)((at.X + r) / m));
        int y0 = Math.Max(0, (int)((north - at.Y - r) / m)), y1 = Math.Min(from.Size - 1, (int)((north - at.Y + r) / m));
        if (x1 < x0 || y1 < y0) return PixelArea.Empty;
        int dx = (int)MathF.Round(brush.Offset.X / m), dy = -(int)MathF.Round(brush.Offset.Y / m);
        // Copy and ground bring other pixels, which each dab fits to what lies around it.
        Func<int, int, Vector3>? bring = brush.Tool switch { PictureTool.Copy => (x, y) => Pixel(x + dx, y + dy), PictureTool.Ground => (x, y) => Pixel(x, y, Ground), _ => null };
        var shift = bring is not null && brush.Match ? Around(at, r, (x, y) => Pixel(x, y)) - Around(at, r, bring) : Vector3.Zero;

        for (int by = y0 / N; by <= y1 / N; by++)
            for (int bx = x0 / N; bx <= x1 / N; bx++)
            {
                int block = bx + by * columns;
                if (!parts.TryGetValue(block, out var part)) parts[block] = part = new Part { Now = (byte[])Before(block).Clone() };
                var was = Before(block);
                for (int y = Math.Max(y0, by * N); y <= Math.Min(y1, by * N + N - 1); y++)
                    for (int x = Math.Max(x0, bx * N); x <= Math.Min(x1, bx * N + N - 1); x++)
                    {
                        float wx = (x + 0.5f) * m, wz = north - (y + 0.5f) * m, d = Vector2.Distance(at, new(wx, wz)) / r;
                        if (d >= 1) continue;
                        float share = d <= inner ? 1 : (1 - d) / (1 - inner);
                        share *= share * (3 - 2 * share) * brush.Strength;
                        int i = x - bx * N + (y - by * N) * N;
                        if (share <= 0 || bring is null && share <= part.Share[i] || !Allowed(x, y, wx, wz)) continue;
                        Vector3 old = Rgb(was, i), made;
                        if (bring is not null)
                        {
                            part.Sum ??= new Vector3[N * N];
                            part.Weight ??= new float[N * N];
                            part.Sum[i] += (bring(x, y) + shift) * (share * share);
                            part.Weight[i] += share * share;
                            made = part.Sum[i] / part.Weight[i];
                        }
                        else if (Target(block, i, old, wx, wz) is { } target) made = target;
                        else continue;
                        part.Share[i] = share = MathF.Max(share, part.Share[i]);
                        made = Vector3.Clamp(Vector3.Lerp(old, made, share), Vector3.Zero, new(255));
                        (part.Now[i * 3], part.Now[i * 3 + 1], part.Now[i * 3 + 2]) = ((byte)(made.X + 0.5f), (byte)(made.Y + 0.5f), (byte)(made.Z + 0.5f));
                    }
            }
        return new(x0, y0, x1, y1);
    }

    /// <summary>What a pixel becomes under the full brush.</summary>
    private Vector3? Target(int block, int i, Vector3 old, float wx, float wz)
    {
        switch (brush.Tool)
        {
            case PictureTool.Colour:
                var c = brush.Colour * (1 + brush.Variation * 1.6f * HeightStroke.Bumps(wx / brush.Grain, wz / brush.Grain, brush.Seed));
                if (brush.Detail > 0)
                {
                    // In proportion, so that a dark colour does not get the strong shades of a light one.
                    float mean = Luma(Mean(block, 9)[i]);
                    c *= 1 + brush.Detail * Math.Clamp((Luma(old) - mean) / MathF.Max(20, mean), -0.8f, 0.8f);
                }
                return c;
            case PictureTool.Adjust:
                c = old * (1 + brush.Brightness);
                if (brush.Contrast != 0) c += (old - Mean(block, 12)[i]) * (1 + brush.Brightness) * brush.Contrast;
                var grey = new Vector3(Luma(c));
                c = grey + (c - grey) * (1 + brush.Saturation);
                return c * new Vector3(1 + 0.25f * brush.Warmth, 1, 1 - 0.25f * brush.Warmth);
            case PictureTool.Soften:
                return Mean(block, brush.Softness)[i];
            default:
                if (!other.TryGetValue(block, out var rgb)) other[block] = rgb = from.Under(block);
                return rgb is null ? null : Rgb(rgb, i);
        }
    }

    private static float Luma(Vector3 c) => c.X * 0.299f + c.Y * 0.587f + c.Z * 0.114f;
    private static Vector3 Rgb(byte[] rgb, int i) => new(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]);

    private byte[] Ground(int block)
    {
        if (!other.TryGetValue(block, out var rgb)) other[block] = rgb = from.Ground(block);
        return rgb!;
    }

    private Vector3 Pixel(int x, int y, Func<int, byte[]>? of = null)
    {
        (x, y) = (Math.Clamp(x, 0, from.Size - 1), Math.Clamp(y, 0, from.Size - 1));
        return Rgb((of ?? Before)(x / N + y / N * columns), x % N + y % N * N);
    }

    /// <summary>The usual colour just outside the brush: the middle one, so a road or a house that crosses the ring does not count.</summary>
    private Vector3 Around(Vector2 at, float r, Func<int, int, Vector3> of)
    {
        const int Count = 72;
        var found = new float[3][] { new float[Count], new float[Count], new float[Count] };
        float north = from.Size * from.Resolution;
        for (int k = 0; k < Count; k++)
        {
            var (sin, cos) = MathF.SinCos(k * MathF.Tau / Count * 5 + 0.1f);
            // For the ground from further out: what it is laid over is often larger than the brush.
            float reach = r * (brush.Tool == PictureTool.Ground ? 2.5f + 1.5f * (k % 7) / 6 : 1.05f + 0.3f * (k % 7) / 6);
            var c = of((int)((at.X + cos * reach) / from.Resolution), (int)((north - at.Y - sin * reach) / from.Resolution));
            (found[0][k], found[1][k], found[2][k]) = (c.X, c.Y, c.Z);
        }
        foreach (var f in found) Array.Sort(f);
        return new(found[0][Count / 2], found[1][Count / 2], found[2][Count / 2]);
    }

    /// <summary>The picture before the stroke with everything smaller than some metres run together.</summary>
    private Vector3[] Mean(int block, float metres)
    {
        if (means.TryGetValue(block, out var made)) return made;
        int r = Math.Clamp((int)MathF.Round(metres / from.Resolution * 0.6f), 1, 60), pad = 2 * r, side = N + 2 * pad;
        int left = block % columns * N - pad, top = block / columns * N - pad;
        var all = new Vector3[side * side];
        for (int y = 0; y < side; y++) for (int x = 0; x < side; x++) all[x + y * side] = Pixel(left + x, top + y);
        var line = new Vector3[side];
        for (int pass = 0; pass < 2; pass++) // twice a mean over a square is nearly round
        {
            for (int y = 0; y < side; y++) Run(all, y * side, 1);
            for (int x = 0; x < side; x++) Run(all, x, side);
        }
        made = new Vector3[N * N];
        for (int y = 0; y < N; y++) Array.Copy(all, pad + (y + pad) * side, made, y * N, N);
        return means[block] = made;

        void Run(Vector3[] v, int start, int step)
        {
            for (int i = 0; i < side; i++) line[i] = v[start + i * step];
            Vector3 sum = default;
            for (int i = -r; i <= r; i++) sum += line[Math.Clamp(i, 0, side - 1)];
            for (int i = 0; i < side; i++)
            {
                v[start + i * step] = sum / (2 * r + 1);
                sum += line[Math.Min(side - 1, i + r + 1)] - line[Math.Max(0, i - r)];
            }
        }
    }

    private bool Allowed(int x, int y, float wx, float wz)
    {
        if (brush.Over is { } over && world.Mask is { } mask && !over.Contains(mask[x, y])) return false;
        if (brush.Slope is not (<= 0, >= 90))
        {
            float steep = MathF.Acos(Math.Clamp(world.Heights.Normal(wx, wz).Y, -1, 1)) * 180 / MathF.PI;
            if (steep < brush.Slope.From || steep > brush.Slope.To) return false;
        }
        return true;
    }
}
