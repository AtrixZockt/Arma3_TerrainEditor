using System.Numerics;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Roads;

/// <summary>How the ground is fitted to a road.</summary>
public sealed record BedSettings
{
    /// <summary>The steepest the road gets along its way, in per cent, where it can be helped. On Altis 95 % of the wide roads stay under 11, of the narrow ones under 20.</summary>
    public float Steepest { get; init; } = 12;

    /// <summary>Over how many metres bumps along the road are evened out.</summary>
    public float Smooth { get; init; } = 40;

    /// <summary>Level ground beside the road, in metres from its edge.</summary>
    public float Verge { get; init; } = 1.5f;

    /// <summary>How steep the banks beside it are, in per cent.</summary>
    public float Banks { get; init; } = 40;

    /// <summary>How much of the slope across the road stays: 0 is dead level.</summary>
    public float Tilt { get; init; } = 0.1f;
}

/// <summary>What bedding roads makes of the ground, as the parts of a height layer, and how much earth that moves.</summary>
/// <param name="Cut">The deepest cut in metres.</param>
/// <param name="Fill">The highest bank in metres.</param>
public sealed record BedResult(IReadOnlyDictionary<int, HeightTile> Tiles, GridArea Area, float Cut, float Fill, double CutVolume, double FillVolume)
{
    /// <summary>The steepest part of each road along its way, in per cent, over 30 m.</summary>
    public required IReadOnlyList<float> Steepest { get; init; }
}

/// <summary>A road's way from its start to its end, every 2 m: how high the ground is there without it, and how high the road runs.</summary>
/// <param name="At">Metres from the start.</param>
public sealed record RoadProfile(Vector2[] Points, float[] At, float[] Ground, float[] Height)
{
    public float Length => At[^1];

    /// <summary>The steepest part, in per cent over 30 m: of the road, and of the ground before.</summary>
    public float Steepest => RoadBed.Steepness(Height);
    public float GroundSteepest => RoadBed.Steepness(Ground);

    /// <summary>The deepest cut and the highest bank under the middle line, in metres.</summary>
    public float Cut => Enumerable.Range(0, At.Length).Max(i => MathF.Max(0, Ground[i] - Height[i]));
    public float Fill => Enumerable.Range(0, At.Length).Max(i => MathF.Max(0, Height[i] - Ground[i]));
}

/// <summary>
/// Levels the ground under roads: each gets an even height profile that is not steeper than wanted, the ground is level across it,
/// and banks lead back to the natural ground. Roads that meet have the same height there. Land stays land and the sea is left alone.
/// </summary>
public static class RoadBed
{
    private const float Station = 2;

    private sealed class Way
    {
        public required Vector2[] At;
        public required float[] Height, Ground;
        public required float Half;
        public required BedSettings S;
    }

    /// <param name="roads">Lines with their widths; earlier ones decide the height where a road ends on another.</param>
    /// <param name="fixedAt">The height a road has to have where it ends, when something else decides it there: a road whose ground stays as it is.</param>
    /// <param name="free">How much the ground may change at a height sample, 0 (under a building) to 1; null for everywhere.</param>
    public static BedResult Make(HeightField h, IReadOnlyList<(Vector2[] Line, float Width, BedSettings Settings)> roads, Func<Vector2, float?>? fixedAt = null, Func<int, int, float>? free = null)
    {
        var ways = Ways(h, roads, fixedAt);
        var sum = Sum(Reached(h, ways));
        var tiles = new Dictionary<int, HeightTile>();
        var area = GridArea.Empty;
        float cut = 0, fill = 0;
        double cutVolume = 0, fillVolume = 0;
        float cell = h.CellSize;
        foreach (var (k, at) in sum)
        {
            if (Part(h, k, at, free) is not { } made) continue;
            var (t, s) = Place(h, k);
            if (!tiles.TryGetValue(t, out var tile)) tiles[t] = tile = new();
            (tile.Keep[s], tile.Add[s]) = (made.Keep, made.Add);
            area = area.With(new GridArea(k % h.SamplesX, k / h.SamplesX, k % h.SamplesX, k / h.SamplesX));
            if (made.By < 0) { cut = MathF.Max(cut, -made.By); cutVolume -= made.By * cell * cell; }
            else { fill = MathF.Max(fill, made.By); fillVolume += made.By * cell * cell; }
        }
        return new(tiles, area, cut, fill, cutVolume, fillVolume) { Steepest = ways.Select(w => Steepness(w.Height)).ToArray() };
    }

    /// <summary>The height profile of one road, as <see cref="Make"/> would build it.</summary>
    /// <param name="fit">The road is fitted; else it runs as the ground does.</param>
    public static RoadProfile Profile(HeightField h, Vector2[] line, BedSettings settings, bool fit, Func<Vector2, float?>? fixedAt = null)
    {
        var way = Ways(h, [(line, 5, settings)], fixedAt)[0];
        return new(way.At, RoadCurve.Every(line, Station).At, way.Ground, fit ? way.Height : way.Ground);
    }

    /// <summary>
    /// The layer of the roads after some of them changed. Only the ground at those roads, where they were, and at roads that end
    /// on them is worked out anew; everywhere else the layer stays as it is.
    /// </summary>
    /// <param name="roads">All roads that are fitted.</param>
    /// <param name="changed">Which of them changed or are new.</param>
    /// <param name="gone">Where roads lay before.</param>
    /// <param name="area">The samples whose height may be another one.</param>
    /// <param name="along">The ground the height profiles follow, when that is another one: a road does not go down into a river it crosses.</param>
    public static IReadOnlyDictionary<int, HeightTile> Renew(HeightField h, IReadOnlyList<(Vector2[] Line, float Width, BedSettings Settings)> roads, IEnumerable<int> changed,
        IReadOnlyList<(Vector2[] Line, float Width, BedSettings Settings)> gone, IReadOnlyDictionary<int, HeightTile> layer, out GridArea area, Func<Vector2, float?>? fixedAt = null, Func<int, int, float>? free = null, HeightField? along = null)
    {
        var ways = Ways(along ?? h, roads, fixedAt);
        // Whatever ends on a road that changed changes too, and what ends on that.
        var renewed = changed.ToHashSet();
        var lines = new Queue<Vector2[]>(renewed.Select(i => roads[i].Line).Concat(gone.Select(g => g.Line)));
        while (lines.TryDequeue(out var line))
            for (int i = 0; i < roads.Count; i++)
                if (!renewed.Contains(i) && (EndsOn(roads[i].Line[0], line) || EndsOn(roads[i].Line[^1], line)))
                {
                    renewed.Add(i);
                    lines.Enqueue(roads[i].Line);
                }

        var region = new HashSet<int>();
        var before = gone.Select(g => new Way { At = RoadCurve.Every(g.Line, Station).Points, Ground = [], Height = [], Half = g.Width / 2, S = g.Settings }).ToList();
        foreach (var reached in Reached(h, [.. before, .. renewed.Order().Select(i => ways[i])], heights: false)) foreach (var r in reached) region.Add(r.Sample);
        area = GridArea.Empty;
        if (region.Count == 0) return layer;

        // The others that come near have their part in the ground there.
        var near = region.Select(k => Place(h, k).Tile).ToHashSet();
        int columns = HeightLayers.Columns(h);
        float side = HeightTile.Size * h.CellSize;
        bool Near(Way w) => w.At.Any(p =>
        {
            int x = (int)(p.X / side), z = (int)(p.Y / side), far = (int)MathF.Ceiling(Reach(w, h.CellSize) / side);
            for (int j = z - far; j <= z + far; j++) for (int i = x - far; i <= x + far; i++) if (i >= 0 && i < columns && near.Contains(i + j * columns)) return true;
            return false;
        });
        var sum = Sum(Reached(h, [.. ways.Where((w, i) => renewed.Contains(i) || Near(w))]));

        var tiles = new Dictionary<int, HeightTile>(layer);
        foreach (int t in near) tiles[t] = layer.TryGetValue(t, out var was) ? was.Copy() : new();
        foreach (int k in region)
        {
            var (t, s) = Place(h, k);
            var made = sum.TryGetValue(k, out var at) ? Part(h, k, at, free) : null;
            (tiles[t].Keep[s], tiles[t].Add[s]) = made is { } m ? (m.Keep, m.Add) : (1, 0);
            area = area.With(new GridArea(k % h.SamplesX, k / h.SamplesX, k % h.SamplesX, k / h.SamplesX));
        }
        foreach (int t in near) if (tiles[t].DoesNothing) tiles.Remove(t);
        return tiles;
    }

    private static bool EndsOn(Vector2 end, Vector2[] line)
    {
        for (int i = 1; i < line.Length; i++) if (RoadNetwork.DistanceSquared(end, line[i - 1], line[i]) < 4) return true;
        return false;
    }

    private static List<Way> Ways(HeightField h, IReadOnlyList<(Vector2[] Line, float Width, BedSettings Settings)> roads, Func<Vector2, float?>? fixedAt)
    {
        var ways = roads.Select(r =>
        {
            var at = RoadCurve.Every(r.Line, Station).Points;
            var ground = at.Select(p => h.Sample(p.X, p.Y)).ToArray();
            var z = Smoothed(ground, r.Settings.Smooth / Station / 2);
            NotSteeper(z, r.Settings.Steepest / 100 * Station);
            return new Way { At = at, Ground = ground, Height = Smoothed(z, 4), Half = r.Width / 2, S = r.Settings };
        }).ToList();
        for (int i = 0; i < ways.Count; i++) Join(ways, i, fixedAt);
        return ways;
    }

    private const float MostBank = 40; // in metres

    /// <summary>How far from its middle line a road may change the ground.</summary>
    private static float Reach(Way w, float cell) => w.Half + w.S.Verge + cell * 0.5f + MostBank;

    private readonly record struct Hit(int Sample, float Target, float Share, float Own);

    /// <summary>For each road the height samples it reaches: the height it wants there, how much it counts against others, and how much against the ground.</summary>
    private static Hit[][] Reached(HeightField h, IReadOnlyList<Way> ways, bool heights = true)
    {
        int nx = h.SamplesX, nz = h.SamplesZ;
        float cell = h.CellSize;
        var all = new Hit[ways.Count][];
        Parallel.For(0, ways.Count, n =>
        {
            var w = ways[n];
            float held = w.Half + w.S.Verge + cell * 0.5f, reach = Reach(w, cell);
            var found = new List<Hit>();
            var seen = new HashSet<int>();
            var near = new SegmentIndex(w.At, reach);
            foreach (int k in near.Samples(nx, nz, cell))
            {
                if (!seen.Add(k)) continue;
                var p = new Vector2(k % nx * cell, k / nx * cell);
                if (near.Nearest(p) is not { } hit || hit.Distance > reach) continue;
                if (!heights) { found.Add(new(k, 0, 0, 0)); continue; }
                float natural = h[k % nx, k / nx];
                // Of the slope across the road a little stays; the slope along it is the road's own.
                float target = Along(w.Height, hit) + w.S.Tilt * Math.Clamp(natural - Along(w.Ground, hit), -held, held);
                float bank = Math.Clamp(MathF.Abs(target - natural) / (w.S.Banks / 100), 2 * cell, MostBank);
                float u = Math.Clamp((hit.Distance - held) / bank, 0, 1), own = 1 - u * u * (3 - 2 * u);
                float share = MathF.Exp(-hit.Distance * hit.Distance / 64) + 1e-6f; // where two roads meet, the nearer one counts more
                found.Add(new(k, target, share, own));
            }
            all[n] = [.. found];
        });
        return all;
    }

    private static Dictionary<int, (float Height, float Weight)> Sum(Hit[][] reached)
    {
        var sum = new Dictionary<int, (float Height, float Share, float Own)>();
        foreach (var hits in reached)
            foreach (var r in hits)
            {
                var so = sum.GetValueOrDefault(r.Sample);
                sum[r.Sample] = (so.Height + r.Share * r.Target, so.Share + r.Share, MathF.Max(so.Own, r.Own));
            }
        return sum.ToDictionary(s => s.Key, s => (s.Value.Height / s.Value.Share, s.Value.Own));
    }

    /// <summary>What the layer does at a sample, and how far that moves the ground; null for nothing.</summary>
    private static (float Keep, float Add, float By)? Part(HeightField h, int k, (float Height, float Weight) at, Func<int, int, float>? free)
    {
        int i = k % h.SamplesX, j = k / h.SamplesX;
        float old = h[i, j];
        if (old <= 0) return null;
        float shore = Math.Clamp((old - 0.3f) / 1.2f, 0, 1);
        float part = at.Weight * shore * (free?.Invoke(i, j) ?? 1);
        float now = MathF.Max(old + part * (at.Height - old), MathF.Min(old, 0.05f)); // land stays land
        return MathF.Abs(now - old) < 0.005f ? null : (1 - part, now - (1 - part) * old, now - old);
    }

    private static (int Tile, int Sample) Place(HeightField h, int k)
    {
        int i = k % h.SamplesX, j = k / h.SamplesX;
        return (i / HeightTile.Size + j / HeightTile.Size * HeightLayers.Columns(h), i % HeightTile.Size + j % HeightTile.Size * HeightTile.Size);
    }

    private static float Along(float[] v, (float Distance, int Index, float Part) at) => v[at.Index] + (v[Math.Min(at.Index + 1, v.Length - 1)] - v[at.Index]) * at.Part;

    /// <summary>The steepest part of a height profile over 30 m, in per cent.</summary>
    internal static float Steepness(float[] z)
    {
        int over = Math.Min(z.Length - 1, (int)(30 / Station));
        float most = 0;
        for (int i = over; i < z.Length && over > 0; i++) most = MathF.Max(most, MathF.Abs(z[i] - z[i - over]) / (over * Station) * 100);
        return most;
    }

    /// <summary>The road ends on another: there it takes that one's height.</summary>
    private static void Join(List<Way> ways, int i, Func<Vector2, float?>? fixedAt)
    {
        var w = ways[i];
        bool joined = false;
        foreach (bool last in new[] { false, true })
        {
            var end = last ? w.At[^1] : w.At[0];
            float? height = null;
            for (int o = 0; o < ways.Count && height is null; o++)
            {
                if (o == i) continue;
                var other = ways[o];
                int k = 0;
                float best = float.MaxValue;
                for (int n = 0; n < other.At.Length; n++) if (Vector2.DistanceSquared(other.At[n], end) is var d && d < best) (best, k) = (d, n);
                // Of two that end together the earlier one decides.
                if (best < 4 && (o < i || k > 2 && k < other.At.Length - 3)) height = other.Height[k];
            }
            if (fixedAt?.Invoke(end) is { } given) height = given;
            if (height is not { } wanted) continue;
            // From there on it climbs or falls as steeply as it may until it is back at its own height.
            float step = w.S.Steepest / 100 * Station;
            int count = w.Height.Length;
            ref float At(int k) => ref w.Height[last ? count - 1 - k : k];
            At(0) = wanted;
            joined = true;
            for (int k = 1; k < count; k++)
            {
                float held = Math.Clamp(At(k), At(k - 1) - step, At(k - 1) + step);
                if (held == At(k)) break;
                At(k) = held;
            }
        }
        if (!joined) return;
        // Both ends keep their height here.
        w.Height = Smoothed(w.Height, 4);
    }

    private static float[] Smoothed(float[] v, float sigma)
    {
        int r = (int)MathF.Ceiling(sigma * 2.5f);
        if (r < 1 || v.Length < 3) return (float[])v.Clone();
        var made = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            float sum = 0, all = 0;
            for (int k = -r; k <= r; k++)
            {
                // Beyond the ends the profile goes on mirrored through the end, so it keeps its height and its slope there.
                int at = i + k;
                float x = at < 0 ? 2 * v[0] - v[Math.Min(-at, v.Length - 1)] : at >= v.Length ? 2 * v[^1] - v[Math.Max(2 * v.Length - 2 - at, 0)] : v[at];
                float w = MathF.Exp(-k * k / (2 * sigma * sigma));
                sum += x * w;
                all += w;
            }
            made[i] = sum / all;
        }
        return made;
    }

    /// <summary>The mean of the lowest profile above and the highest below that keep the slope: cuts and fills even out.</summary>
    private static void NotSteeper(float[] z, float step)
    {
        var (up, down) = ((float[])z.Clone(), (float[])z.Clone());
        for (int i = 1; i < z.Length; i++) { up[i] = MathF.Max(up[i], up[i - 1] - step); down[i] = MathF.Min(down[i], down[i - 1] + step); }
        for (int i = z.Length - 2; i >= 0; i--) { up[i] = MathF.Max(up[i], up[i + 1] - step); down[i] = MathF.Min(down[i], down[i + 1] + step); }
        for (int i = 0; i < z.Length; i++) z[i] = (up[i] + down[i]) / 2;
    }

    /// <summary>Which piece of a line is nearest to a point.</summary>
    internal sealed class SegmentIndex(Vector2[] line, float reach)
    {
        private const float Cell = 16;
        private readonly Dictionary<(int, int), List<int>> cells = Fill(line);

        private static Dictionary<(int, int), List<int>> Fill(Vector2[] line)
        {
            var cells = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i + 1 < line.Length; i++)
            {
                var key = Of((line[i] + line[i + 1]) / 2);
                if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
                list.Add(i);
            }
            return cells;
        }

        private static (int, int) Of(Vector2 p) => ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Y / Cell));

        /// <summary>The height samples that may lie within reach.</summary>
        public IEnumerable<int> Samples(int nx, int nz, float cell)
        {
            float r = reach + Cell;
            foreach (var (cx, cz) in cells.Keys)
            {
                int i0 = Math.Max(0, (int)((cx * Cell - r) / cell)), i1 = Math.Min(nx - 1, (int)(((cx + 1) * Cell + r) / cell));
                int j0 = Math.Max(0, (int)((cz * Cell - r) / cell)), j1 = Math.Min(nz - 1, (int)(((cz + 1) * Cell + r) / cell));
                for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) yield return i + j * nx;
            }
        }

        public (float Distance, int Index, float Part)? Nearest(Vector2 p)
        {
            var (cx, cz) = Of(p);
            (float, int, float)? found = null;
            float best = float.MaxValue;
            int rings = (int)(reach / Cell) + 2;
            for (int ring = 0; ring <= rings && (ring - 2) * Cell <= MathF.Sqrt(best); ring++)
                for (int dz = -ring; dz <= ring; dz++)
                    for (int dx = -ring; dx <= ring; dx += Math.Abs(dz) == ring ? 1 : Math.Max(1, 2 * ring))
                    {
                        if (!cells.TryGetValue((cx + dx, cz + dz), out var list)) continue;
                        foreach (int i in list)
                        {
                            var (a, ab) = (line[i], line[i + 1] - line[i]);
                            float l = ab.LengthSquared(), t = l > 0 ? Math.Clamp(Vector2.Dot(p - a, ab) / l, 0, 1) : 0, d = Vector2.DistanceSquared(p, a + ab * t);
                            if (d < best) { best = d; found = (MathF.Sqrt(d), i, t); }
                        }
                    }
            return found;
        }
    }
}
