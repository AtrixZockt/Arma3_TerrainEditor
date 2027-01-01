using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

public enum HeightTool
{
    /// <summary>Up, or down with <see cref="HeightBrush.Lower"/>.</summary>
    Raise,
    Smooth,
    /// <summary>Towards one height: that of the ground where the stroke began, or a set one.</summary>
    Flatten,
    /// <summary>An even slope from where the mouse went down to where it is let go.</summary>
    Ramp,
    /// <summary>Uneven ground: bumps and hollows.</summary>
    Roughen,
    /// <summary>Rain that runs downhill, cuts gullies and leaves what it carries where it slows down.</summary>
    Erode,
    Terrace,
    /// <summary>Takes back what the layer did here.</summary>
    Restore,
    /// <summary>No brush: an outline filled with a height, which can still be changed later (<see cref="AreaWork"/>).</summary>
    Area,
    /// <summary>No brush: a line along which a river bed is dug (<see cref="RiverWork"/>).</summary>
    River,
}

/// <summary>Which way <see cref="HeightTool.Flatten"/> may move the ground.</summary>
public enum FlattenWay { Both, OnlyFill, OnlyCut }

/// <summary>What a height brush does. The same settings always give the same ground, however fast the computer is.</summary>
public sealed record HeightBrush
{
    public HeightTool Tool { get; init; }

    /// <summary>Metres from the middle to the edge; half the width of a ramp.</summary>
    public float Radius { get; init; } = 40;

    /// <summary>Share of the radius over which the brush fades out: 0 a hard edge, 1 a soft bell.</summary>
    public float SoftEdge { get; init; } = 0.7f;

    /// <summary>How fast it works, 0 to 1 (all but <see cref="HeightTool.Raise"/>, <see cref="HeightTool.Roughen"/> and ramps).</summary>
    public float Strength { get; init; } = 0.5f;

    /// <summary>Metres per second that <see cref="HeightTool.Raise"/> and <see cref="HeightTool.Roughen"/> move the ground.</summary>
    public float Speed { get; init; } = 5;

    public bool Lower { get; init; }

    /// <summary>Raise: at most this many metres in one stroke; 0 for no limit.</summary>
    public float Limit { get; init; }

    /// <summary>Flatten: the height to reach; null for that of the ground where the stroke begins.</summary>
    public float? Height { get; init; }

    /// <summary>Ramp: the height at its far end; null for that of the ground there. Its near end has <see cref="Height"/>.</summary>
    public float? EndHeight { get; init; }
    public FlattenWay Way { get; init; }

    /// <summary>Terrace: height of one step, in metres.</summary>
    public float Step { get; init; } = 3;

    /// <summary>Roughen: metres from one bump to the next.</summary>
    public float BumpSize { get; init; } = 40;

    public int Seed { get; init; } = 1;

    /// <summary>How much of the brush counts at a distance from its middle.</summary>
    public float Weight(float distance)
    {
        float t = distance / Radius;
        if (t >= 1) return 0;
        float inner = 1 - Math.Clamp(SoftEdge, 0, 1);
        if (t <= inner) return 1;
        float s = (1 - t) / (1 - inner);
        return s * s * (3 - 2 * s);
    }
}

/// <summary>
/// One stroke of a height brush on a layer, from pressing the mouse to letting go. The terrain changes at once; what
/// <see cref="Finish"/> returns goes to the history as one step.
/// </summary>
public sealed class HeightStroke
{
    private const int N = HeightTile.Size;

    private readonly TerrainWorld world;
    private readonly ObjectIndex index;
    private readonly HeightBrush brush;
    private readonly HeightGuard? guard;
    private readonly bool shore, objectsFollow;
    private readonly HeightField heights;
    private readonly int layer, columns;
    private readonly HeightLayer[] before;
    private readonly HeightLayer was;
    private readonly Dictionary<int, HeightTile> tiles;             // of the layer; those worked on are own copies
    private readonly Dictionary<int, HeightTile?> original = new(); // what the layer held before, for those worked on
    private readonly Dictionary<int, float[]> ground = new();       // the terrain before the stroke
    private readonly Dictionary<int, float[]> start = new();        // the heights the layer gave before the stroke
    private readonly Dictionary<int, float[]> moved = new();        // how far Raise got, for its limit
    private readonly Dictionary<int, (float M42, float Ground)> standing = new();
    private readonly Random rain;
    private Vector2 last;
    private float target;
    private double drops;
    private GridArea all = GridArea.Empty;

    /// <summary>Of a ramp: the heights of its ends and its length on the map; null while it is too short to be one.</summary>
    public (float From, float To, float Length)? RampMade { get; private set; }

    /// <summary>The objects the last step moved up or down.</summary>
    public List<int> Moved { get; } = [];

    /// <param name="layer">Index of the layer in <see cref="TerrainWorld.HeightLayers"/> that takes the changes.</param>
    /// <param name="objectsFollow">Objects keep their height over the ground; else they stay where they are.</param>
    /// <param name="create">A new layer that is put on top first and takes the changes; undoing the stroke takes it away again.</param>
    public HeightStroke(TerrainWorld world, ObjectIndex index, HeightBrush brush, int layer, HeightProtection? protection = null, bool objectsFollow = true, HeightLayer? create = null)
    {
        before = world.HeightLayers.ToArray();
        if (create is not null)
        {
            layer = HeightLayers.Top(world.HeightLayers); // the ground of the roads and rivers stays above it
            world.HeightLayers.Insert(layer, create);
        }
        (this.world, this.index, this.brush, this.layer, this.objectsFollow) = (world, index, brush, layer, objectsFollow);
        if (world.HeightLayers[layer].Locked) throw new InvalidOperationException(Tr($"The height layer {world.HeightLayers[layer].Name} is locked."));
        heights = world.Heights;
        world.BaseHeights ??= heights.Heights.ToArray();
        columns = HeightLayers.Columns(heights);
        was = world.HeightLayers[layer];
        tiles = new(was.Tiles);
        world.HeightLayers[layer] = was with { Tiles = tiles };
        guard = protection is { } p && (p.Buildings || p.Roads) ? new HeightGuard(world, index, p) : null;
        shore = protection?.Shore == true;
        rain = new Random(brush.Seed);
    }

    /// <summary>Everything the stroke changed so far.</summary>
    public GridArea Area => all;

    public void Begin(Vector2 at)
    {
        last = at;
        target = brush.Height ?? heights.SurfaceHeight(at.X, at.Y);
    }

    /// <summary>Goes on to a place, <paramref name="seconds"/> after the step before; also while the mouse stands still.</summary>
    /// <returns>The samples that changed.</returns>
    public GridArea Move(Vector2 to, double seconds)
    {
        Moved.Clear();
        if (brush.Tool == HeightTool.Ramp) return Ramp(to);
        int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(last, to) / (brush.Radius * 0.15f)), 1, 200);
        var area = GridArea.Empty;
        for (int k = 1; k <= steps; k++)
            area = area.With(Dab(Vector2.Lerp(last, to, k / (float)steps), (float)(seconds / steps)));
        last = to;
        return Done(area);
    }

    /// <summary>The step for the history, or null when nothing changed.</summary>
    public ChangeHeights? Finish()
    {
        foreach (var (t, old) in original)
            if (old is null && tiles[t].DoesNothing) tiles.Remove(t);
        heights.RecomputeRange();
        if (all.IsEmpty)
        {
            if (layer < before.Length) world.HeightLayers[layer] = was;
            else world.HeightLayers.RemoveAt(layer);
            return null;
        }
        var (what, from, to) = (new List<int>(), new List<float>(), new List<float>());
        foreach (var (k, was) in standing)
        {
            float now = world.Objects[k].Transform.M42;
            if (now == was.M42) continue;
            what.Add(k); from.Add(was.M42); to.Add(now);
        }
        string name = brush.Tool == HeightTool.Raise && brush.Lower ? Tr("Lower the ground") : NameOf(brush.Tool);
        return new ChangeHeights(name, before, world.HeightLayers.ToArray(), all, what.ToArray(), from.ToArray(), to.ToArray());
    }

    private static string NameOf(HeightTool tool) => tool switch
    {
        HeightTool.Raise => Tr("Raise the ground"), HeightTool.Smooth => Tr("Smooth the ground"), HeightTool.Flatten => Tr("Flatten the ground"),
        HeightTool.Ramp => Tr("Ramp"), HeightTool.Roughen => Tr("Roughen the ground"), HeightTool.Erode => Tr("Erode the ground"),
        HeightTool.Terrace => Tr("Terraces"), _ => Tr("Restore the ground"),
    };

    /// <summary>Objects that moved with the ground so far.</summary>
    public IReadOnlyCollection<int> Objects => standing.Keys;

    private GridArea Done(GridArea area)
    {
        if (area.IsEmpty) return area;
        HeightLayers.Compose(world, area);
        heights.WidenRange(area);
        all = all.With(area);
        if (objectsFollow) Follow(area);
        return area;
    }

    private void Follow(GridArea area)
    {
        float cell = heights.CellSize;
        var mid = new Vector2(area.X0 + area.X1, area.Z0 + area.Z1) * cell / 2;
        float reach = new Vector2(area.X1 - area.X0 + 2, area.Z1 - area.Z0 + 2).Length() * cell / 2;
        index.Near(mid.X, mid.Y, reach, k =>
        {
            var o = world.Objects[k];
            var t = o.Transform;
            var zero = Placement.ZeroPoint(t, world.Models[o.ModelIndex].Center ?? Vector3.Zero);
            double fx = zero.X / cell, fz = zero.Z / cell;
            int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
            if (i + 1 < area.X0 || i > area.X1 || j + 1 < area.Z0 || j > area.Z1) return true;
            if (!standing.TryGetValue(k, out var was))
                standing[k] = was = (t.M42, HeightField.InCell(fx - i, fz - j, Before(i, j), Before(i + 1, j), Before(i, j + 1), Before(i + 1, j + 1)));
            float now = was.M42 + (heights.SurfaceHeight(zero.X, zero.Z) - was.Ground);
            if (now == t.M42) return true;
            t.M42 = now;
            Moved.Add(k);
            o.Transform = t;
            world.Objects[k] = o;
            return true;
        });
    }

    private float Before(int i, int j)
    {
        (i, j) = (Math.Clamp(i, 0, heights.SamplesX - 1), Math.Clamp(j, 0, heights.SamplesZ - 1));
        return ground.TryGetValue(i / N + j / N * columns, out var g) ? g[i % N + j % N * N] : heights[i, j];
    }

    // ---- one step of the brush

    private GridArea Dab(Vector2 at, float seconds)
    {
        float cell = heights.CellSize;
        var area = GridArea.Around(heights, at.X, at.Y, at.X, at.Y, brush.Radius);
        if (area.IsEmpty) return area;
        Open(area);

        // One sample more on each side, for the tools that look at their neighbours.
        var wide = new GridArea(Math.Max(0, area.X0 - 1), Math.Max(0, area.Z0 - 1), Math.Min(heights.SamplesX - 1, area.X1 + 1), Math.Min(heights.SamplesZ - 1, area.Z1 + 1));
        int width = wide.X1 - wide.X0 + 1, depth = wide.Z1 - wide.Z0 + 1;
        var h = new float[width * depth];
        HeightLayers.Read(world, layer, wide, h);
        var weight = new float[h.Length];
        for (int j = area.Z0; j <= area.Z1; j++)
            for (int i = area.X0; i <= area.X1; i++)
            {
                float w = brush.Weight(Vector2.Distance(at, new Vector2(i, j) * cell));
                if (w > 0 && guard is not null) w *= guard[i, j];
                weight[i - wide.X0 + (j - wide.Z0) * width] = w;
            }

        if (brush.Tool is HeightTool.Smooth or HeightTool.Erode)
        {
            var made = brush.Tool == HeightTool.Smooth ? Smoothed(h, weight, width, depth, seconds) : Eroded(h, weight, width, depth, seconds, at, wide);
            Each((i, j, k, w) => Rise(i, j, h[k], made[k] - h[k]));
            return area;
        }
        float fast = 1 - MathF.Exp(-8 * brush.Strength * seconds); // the share done in this step, at full weight
        Each((i, j, k, w) =>
        {
            float now = h[k];
            switch (brush.Tool)
            {
                case HeightTool.Raise:
                {
                    float up = brush.Speed * seconds * w;
                    if (brush.Limit > 0)
                    {
                        ref float got = ref TileOf(moved, i, j)[i % N + j % N * N];
                        up = Math.Clamp(brush.Limit * w - got, 0, up);
                        got += up;
                    }
                    Rise(i, j, now, brush.Lower ? -up : up);
                    break;
                }
                case HeightTool.Flatten:
                    if (brush.Way == FlattenWay.OnlyFill && now >= target || brush.Way == FlattenWay.OnlyCut && now <= target) break;
                    Towards(i, j, now, target, 1 - MathF.Pow(1 - fast, w));
                    break;
                case HeightTool.Roughen:
                    Rise(i, j, now, Bumps(i * cell / brush.BumpSize, j * cell / brush.BumpSize, brush.Seed) * brush.Speed * seconds * w);
                    break;
                case HeightTool.Terrace:
                {
                    // From the ground before the stroke, so going over it again changes nothing more.
                    float s = start[i / N + j / N * columns][i % N + j % N * N] / brush.Step, floor = MathF.Floor(s);
                    float rise = Math.Clamp((s - floor - 0.7f) / 0.3f, 0, 1);
                    Rise(i, j, now, ((floor + rise * rise * (3 - 2 * rise)) * brush.Step - now) * (1 - MathF.Pow(1 - fast, w)));
                    break;
                }
                case HeightTool.Restore:
                {
                    var tile = tiles[i / N + j / N * columns];
                    int s = i % N + j % N * N;
                    float part = 1 - MathF.Pow(1 - fast, w);
                    tile.Keep[s] += (1 - tile.Keep[s]) * part;
                    tile.Add[s] -= tile.Add[s] * part;
                    if (MathF.Abs(tile.Add[s]) < 0.002f && 1 - tile.Keep[s] < 1e-4f) (tile.Keep[s], tile.Add[s]) = (1, 0);
                    break;
                }
            }
        });
        return area;

        void Each(Action<int, int, int, float> work)
        {
            for (int j = area.Z0; j <= area.Z1; j++)
                for (int i = area.X0; i <= area.X1; i++)
                {
                    int k = i - wide.X0 + (j - wide.Z0) * width;
                    if (weight[k] > 0) work(i, j, k, weight[k]);
                }
        }
    }

    private GridArea Ramp(Vector2 to)
    {
        // The whole ramp anew from where it began: what the mouse has passed on the way does not count.
        var area = all;
        foreach (int t in original.Keys)
        {
            var (tile, old) = (tiles[t], original[t]);
            if (old is null) { Array.Fill(tile.Keep, 1f); Array.Clear(tile.Add); }
            else { old.Keep.CopyTo(tile.Keep, 0); old.Add.CopyTo(tile.Add, 0); }
        }
        float cell = heights.CellSize;
        var along = to - last;
        float length = along.Length();
        RampMade = null;
        if (length < cell) return Done(area);

        var (lo, hi) = (Vector2.Min(last, to), Vector2.Max(last, to));
        var over = GridArea.Around(heights, lo.X, lo.Y, hi.X, hi.Y, brush.Radius);
        if (over.IsEmpty) return Done(area);
        Open(over);
        float from = target, end = brush.EndHeight ?? (brush.Height is null ? BeforeAt(to) : target);
        RampMade = (from, end, length);
        for (int j = over.Z0; j <= over.Z1; j++)
            for (int i = over.X0; i <= over.X1; i++)
            {
                var p = new Vector2(i, j) * cell - last;
                float t = Vector2.Dot(p, along) / (length * length);
                float side = MathF.Abs(p.X * along.Y - p.Y * along.X) / length, past = MathF.Max(0, MathF.Max(-t, t - 1)) * length;
                float w = brush.Weight(MathF.Sqrt(side * side + past * past)) * (guard?[i, j] ?? 1);
                if (w > 0) Towards(i, j, start[i / N + j / N * columns][i % N + j % N * N], float.Lerp(from, end, Math.Clamp(t, 0, 1)), w);
            }
        return Done(area.With(over));
    }

    private float BeforeAt(Vector2 p)
    {
        double fx = p.X / heights.CellSize, fz = p.Y / heights.CellSize;
        int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
        return HeightField.InCell(fx - i, fz - j, Before(i, j), Before(i + 1, j), Before(i, j + 1), Before(i + 1, j + 1));
    }

    // ---- writing into the layer

    private void Rise(int i, int j, float now, float by)
    {
        if (by == 0) return;
        tiles[i / N + j / N * columns].Add[i % N + j % N * N] += Kept(i, j, now + by) - now;
    }

    private void Towards(int i, int j, float now, float height, float part)
    {
        float made = now + (height - now) * part;
        if (Kept(i, j, made) != made) { Rise(i, j, now, made - now); return; }
        var tile = tiles[i / N + j / N * columns];
        int s = i % N + j % N * N;
        tile.Keep[s] *= 1 - part;
        tile.Add[s] += (height - tile.Add[s]) * part;
    }

    /// <summary>A height on the side of the water it was before the stroke, when the shore is protected.</summary>
    private float Kept(int i, int j, float height)
    {
        if (!shore) return height;
        return start[i / N + j / N * columns][i % N + j % N * N] >= 0 ? MathF.Max(height, 0) : MathF.Min(height, -0.01f);
    }

    /// <summary>Makes the layer's tiles under an area ready to be written, and keeps what was there.</summary>
    private void Open(GridArea area)
    {
        for (int tz = area.Z0 / N; tz <= area.Z1 / N; tz++)
            for (int tx = area.X0 / N; tx <= area.X1 / N; tx++)
            {
                int t = tx + tz * columns;
                if (original.ContainsKey(t)) continue;
                var old = tiles.GetValueOrDefault(t);
                original[t] = old;
                var whole = new GridArea(tx * N, tz * N, Math.Min(heights.SamplesX, tx * N + N) - 1, Math.Min(heights.SamplesZ, tz * N + N) - 1);
                ground[t] = Read(whole, world.HeightLayers.Count - 1);
                start[t] = Read(whole, layer);
                tiles[t] = old?.Copy() ?? new HeightTile();
            }

        float[] Read(GridArea a, int upTo)
        {
            int width = a.X1 - a.X0 + 1;
            var read = new float[width * (a.Z1 - a.Z0 + 1)];
            HeightLayers.Read(world, upTo, a, read);
            if (width == N && read.Length == N * N) return read;
            var tile = new float[N * N];
            for (int j = 0; j * width < read.Length; j++) read.AsSpan(j * width, width).CopyTo(tile.AsSpan(j * N));
            return tile;
        }
    }

    private static float[] TileOf(Dictionary<int, float[]> of, int i, int j, int columns)
    {
        int t = i / N + j / N * columns;
        if (!of.TryGetValue(t, out var tile)) of[t] = tile = new float[N * N];
        return tile;
    }

    private float[] TileOf(Dictionary<int, float[]> of, int i, int j) => TileOf(of, i, j, columns);

    // ---- the tools that look at more than one sample

    private float[] Smoothed(float[] h, float[] weight, int width, int depth, float seconds)
    {
        float todo = 40 * brush.Strength * seconds;
        int passes = Math.Clamp((int)MathF.Ceiling(todo), 1, 40);
        float part = MathF.Min(1, todo / passes);
        var (now, next) = ((float[])h.Clone(), new float[h.Length]);
        for (int p = 0; p < passes; p++)
        {
            for (int j = 0; j < depth; j++)
                for (int i = 0; i < width; i++)
                {
                    int k = i + j * width;
                    float w = weight[k];
                    if (w <= 0) { next[k] = now[k]; continue; }
                    int l = Math.Max(0, i - 1), r = Math.Min(width - 1, i + 1), d = Math.Max(0, j - 1) * width, u = Math.Min(depth - 1, j + 1) * width, m = j * width;
                    float mean = (now[l + d] + now[r + d] + now[l + u] + now[r + u] + 2 * (now[i + d] + now[i + u] + now[l + m] + now[r + m]) + 4 * now[k]) / 16;
                    next[k] = now[k] + (mean - now[k]) * part * w;
                }
            (now, next) = (next, now);
        }
        return now;
    }

    /// <summary>Drops of rain that run downhill, take ground along where they are fast and leave it where they slow down.</summary>
    private float[] Eroded(float[] h, float[] weight, int width, int depth, float seconds, Vector2 at, GridArea wide)
    {
        const float Inertia = 0.3f, Capacity = 1.5f, Least = 0.01f, Take = 0.15f, Leave = 0.3f, Dry = 0.03f, Gravity = 4, Fastest = 2;
        float cell = heights.CellSize;
        var made = new float[h.Length];
        for (int k = 0; k < h.Length; k++) made[k] = h[k] / cell; // counted in cells, so it looks the same on any grid
        float radius = brush.Radius / cell;
        drops += 1.5 * brush.Strength * seconds * radius * radius * Math.PI;
        for (; drops >= 1; drops--)
        {
            float turn = rain.NextSingle() * MathF.Tau, out1 = MathF.Sqrt(rain.NextSingle()) * radius;
            float x = at.X / cell - wide.X0 + MathF.Cos(turn) * out1, z = at.Y / cell - wide.Z0 + MathF.Sin(turn) * out1;
            float dx = 0, dz = 0, speed = 1, water = 1, load = 0;
            for (int life = 0; life < 48; life++)
            {
                int i = (int)MathF.Floor(x), j = (int)MathF.Floor(z);
                if (i < 0 || j < 0 || i >= width - 1 || j >= depth - 1) break;
                float tx = x - i, tz = z - j;
                int k = i + j * width;
                float w = weight[k] * (1 - tx) * (1 - tz) + weight[k + 1] * tx * (1 - tz) + weight[k + width] * (1 - tx) * tz + weight[k + width + 1] * tx * tz;
                if (w <= 0) break;
                float a = made[k], b = made[k + 1], c = made[k + width], d = made[k + width + 1];
                float gx = (b - a) * (1 - tz) + (d - c) * tz, gz = (c - a) * (1 - tx) + (d - b) * tx;
                float here = a * (1 - tx) * (1 - tz) + b * tx * (1 - tz) + c * (1 - tx) * tz + d * tx * tz;
                dx = dx * Inertia - gx * (1 - Inertia);
                dz = dz * Inertia - gz * (1 - Inertia);
                float l = MathF.Sqrt(dx * dx + dz * dz);
                if (l < 1e-6f) break;
                (dx, dz) = (dx / l, dz / l);
                x += dx; z += dz;
                int ni = (int)MathF.Floor(x), nj = (int)MathF.Floor(z);
                if (ni < 0 || nj < 0 || ni >= width - 1 || nj >= depth - 1) break;
                float nx = x - ni, nz = z - nj;
                int n = ni + nj * width;
                float fall = made[n] * (1 - nx) * (1 - nz) + made[n + 1] * nx * (1 - nz) + made[n + width] * (1 - nx) * nz + made[n + width + 1] * nx * nz - here;
                float can = MathF.Max(-fall, Least) * speed * water * Capacity;
                float put = load > can || fall > 0
                    ? fall > 0 ? MathF.Min(fall, load) : (load - can) * Leave
                    : -MathF.Min((can - load) * Take, -fall);
                put *= w;
                load -= put;
                made[k] += put * (1 - tx) * (1 - tz);
                made[k + 1] += put * tx * (1 - tz);
                made[k + width] += put * (1 - tx) * tz;
                made[k + width + 1] += put * tx * tz;
                speed = Math.Clamp(MathF.Sqrt(MathF.Max(0.01f, speed * speed - fall * Gravity)), 0.1f, Fastest);
                water *= 1 - Dry;
            }
        }
        for (int k = 0; k < made.Length; k++) made[k] = weight[k] > 0 ? made[k] * cell : h[k];
        return made;
    }

    /// <summary>Hills and hollows between about -1 and 1, the same everywhere on the terrain for the same seed.</summary>
    public static float Bumps(float x, float z, int seed)
    {
        float sum = 0, size = 1, part = 0.6f;
        for (int o = 0; o < 4; o++, size *= 2.03f, part *= 0.5f) sum += part * Value(x * size, z * size, seed + o * 131);
        return sum;

        static float Value(float x, float z, int seed)
        {
            int i = (int)MathF.Floor(x), j = (int)MathF.Floor(z);
            float tx = x - i, tz = z - j;
            tx = tx * tx * (3 - 2 * tx); tz = tz * tz * (3 - 2 * tz);
            return float.Lerp(float.Lerp(At(i, j), At(i + 1, j), tx), float.Lerp(At(i, j + 1), At(i + 1, j + 1), tx), tz);

            float At(int a, int b)
            {
                uint n = unchecked((uint)(a * 374761393 + b * 668265263 + seed * 1274126177));
                n = (n ^ n >> 13) * 1274126177u;
                return ((n ^ n >> 16) & 0xffff) / 32767.5f - 1;
            }
        }
    }
}
