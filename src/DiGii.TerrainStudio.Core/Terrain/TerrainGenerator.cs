using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>What a generated terrain is on the whole.</summary>
public enum LandKind { Island, Islands, Coast, Inland }

/// <summary>Ready settings for the look of the land.</summary>
public enum Landscape { Flat, Hills, Mountains }

/// <summary>How finely to work: enough for a small picture, for a large one, or for the terrain itself. All show the same terrain.</summary>
public enum GeneratorDetail { Suggestion, Preview, Whole }

/// <summary>Level ground for a runway: its middle in metres, and its direction in degrees from north.</summary>
public sealed record AirfieldSite(float X, float Z, float Heading, float Length, float Width);

public sealed record GeneratedTerrain(HeightField Heights, AirfieldSite? Airfield);

/// <summary>What a terrain is generated from. The same settings always give the same terrain.</summary>
public sealed record GeneratorSettings
{
    public LandKind Kind { get; init; }
    public int Seed { get; init; } = 1;

    /// <summary>How much of the area is land, 0 to 1. Not for <see cref="LandKind.Inland"/>.</summary>
    public float Land { get; init; } = 0.4f;

    /// <summary>How ragged the coast is, 0 to 1.</summary>
    public float Coast { get; init; } = 0.5f;

    /// <summary>Where the sea is on a coast: degrees from north, clockwise.</summary>
    public float SeaSide { get; init; } = 180;

    /// <summary>The highest place, in metres above the sea.</summary>
    public float Highest { get; init; } = 260;

    /// <summary>The lowest ground of a terrain without sea.</summary>
    public float Lowest { get; init; } = 40;

    /// <summary>How much of the land is mountains, 0 to 1.</summary>
    public float Mountains { get; init; } = 0.25f;

    /// <summary>How much of the land is nearly level, 0 to 1.</summary>
    public float Flat { get; init; } = 0.35f;

    /// <summary>How sharp the valleys are that water cut: 0 round hills, 1 narrow gullies.</summary>
    public float Valleys { get; init; } = 0.4f;

    /// <summary>About the steepest a slope gets, in degrees. Loose ground slides at 35 to 40.</summary>
    public float Steepest { get; init; } = 32;

    /// <summary>The sea far from the coast, in metres.</summary>
    public float SeaDepth { get; init; } = 60;

    /// <summary>How wide the ground rises gently behind the shore, in metres: little makes a steep coast, a lot beaches.</summary>
    public float Beach { get; init; } = 60;

    /// <summary>The small bumps on slopes, 0 to 1.</summary>
    public float Bumps { get; init; } = 0.5f;

    /// <summary>Gentle shores as wide as <see cref="Beach"/>; without them the land rises straight from the sea.</summary>
    public bool Beaches { get; init; } = true;

    /// <summary>Parts of the coast are cliffs.</summary>
    public bool Cliffs { get; init; }

    /// <summary>Small islands off the coast.</summary>
    public bool Islets { get; init; }

    /// <summary>The larger rivers leave level ground beside them, where roads and villages fit.</summary>
    public bool ValleyFloors { get; init; } = true;

    /// <summary>The most level place is made even for a runway.</summary>
    public bool Airfield { get; init; }

    /// <summary>The settings for a kind of landscape; what isn't about the look of the land stays. Larger terrains get higher hills.</summary>
    public GeneratorSettings With(Landscape look, float size = 10240)
    {
        float High(float usual) => MathF.Max(20, MathF.Round(usual * MathF.Pow(size / 10240, 0.6f) / 10) * 10);
        return look switch
        {
            Landscape.Flat => this with { Highest = High(120), Mountains = 0.1f, Flat = 0.45f, Valleys = 0.3f, Steepest = 26, Beach = 110 },
            Landscape.Hills => this with { Highest = High(260), Mountains = 0.25f, Flat = 0.35f, Valleys = 0.4f, Steepest = 32, Beach = 60 },
            _ => this with { Highest = High(380), Mountains = 0.3f, Flat = 0.24f, Valleys = 0.5f, Steepest = 30, Beach = 30 },
        };
    }
}

/// <summary>
/// Makes the heights of a terrain. The land rises, more in the mountains than on the plains, and rivers cut down into it until both
/// are even: so all water finds its way to the sea, valleys grow towards it and no hollow is left without an outlet. This is worked
/// out coarse first and then finer, and the large valleys come from the coarse grids, so a small preview shows what will come. Hills, valleys and
/// beaches have sizes in metres: a larger terrain gets more of them.
/// </summary>
/// <remarks>Stream power erosion, solved from the mouth of each river upwards (Braun and Willett 2013), over the order in which a rising sea would flood the land (Barnes 2014).</remarks>
public static class TerrainGenerator
{
    /// <summary>What sizes of things in the noise are meant for; other terrains get more or fewer of them, not larger ones.</summary>
    private const float Usual = 10240;

    /// <summary>Land that goes on past the edge is worked out this much further, or it would slope down to the edge as to a shore.</summary>
    private static float Around(LandKind kind) => kind is LandKind.Coast or LandKind.Inland ? 0.14f : 0;

    public static GeneratedTerrain Make(GeneratorSettings s, int gridSize, float cellSize, GeneratorDetail detail = GeneratorDetail.Whole, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        float size = gridSize * cellSize;
        var shape = new Shape(s, size);
        // The large valleys are made on cells of about 80 m, the finest on 10 m.
        int coarse = Math.Clamp((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)MathF.Max(1, size * shape.Wide / 115)), 32, 512);
        int finest = Math.Clamp((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)MathF.Max(1, size * shape.Wide / 14)), coarse * 2, 2048);
        finest = Math.Min(finest, detail switch { GeneratorDetail.Suggestion => coarse * 2, GeneratorDetail.Preview => coarse * 4, _ => 2048 });
        float unit = size * shape.Wide / 10; // the width in steps of 10 m: what rivers do depends on it
        float low = s.Kind == LandKind.Inland ? s.Lowest : 0;
        float[]? h = null;
        bool[] land = [];
        AirfieldSite? site = null;
        int n = coarse;
        for (int step = 0; ; n *= 2, step++)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Letting rivers cut valleys: {n} × {n}"));
            land = shape.LandOn(n);
            var (rise, soft) = shape.Rise(n, land);
            var next = new float[n * n];
            if (h is null) Parallel.For(0, n * n, i => next[i] = land[i] ? 1e-3f * Noise.At(i % n * 0.37f, i / n * 0.37f, s.Seed + 99) : 0);
            else Double(h, n / 2, next, land);
            // The fine grids only sharpen the valleys: given as much time, they would comb every slope.
            int rounds = step switch { 0 => 60, 1 => 14, 2 => 3, _ => 2 };
            float time = step switch { 0 => 60, 1 => 25 + 35 * s.Valleys, 2 => 4 + 16 * s.Valleys, _ => 1 + 5 * s.Valleys };
            for (int k = 0; k < rounds; k++)
            {
                cancel.ThrowIfCancellationRequested();
                // The height differences so far say how many metres one step of them will be in the end.
                float most = step == 0 && k < rounds / 3 ? float.PositiveInfinity : MathF.Tan(Math.Clamp(s.Steepest, 5, 70) * MathF.PI / 180) * size * shape.Wide / n / Metres(next, land, s.Highest - low);
                Erode(next, land, rise, soft, n, unit / n, s.Valleys, time, most);
            }
            h = next;
            if (step == 1 && s.Airfield) site = LevelPlace(h, land, n, size, shape.Wide, Metres(h, land, s.Highest - low));
            if (n >= finest) break;
        }
        progress?.Report("Shaping the coast");
        if (s.ValleyFloors) Floors(h, land, n, unit / n, Metres(h, land, s.Highest - low));
        return Finish(s, h, land, n, gridSize, cellSize, size, shape.Wide, site, cancel);
    }

    private static float Metres(float[] h, bool[] land, float height)
    {
        float top = 1e-3f;
        for (int i = 0; i < h.Length; i++) if (land[i] && h[i] > top) top = h[i];
        return MathF.Max(1, height) / top;
    }

    // ---- Where land is ----

    private sealed class Shape
    {
        private readonly GeneratorSettings s;
        private readonly (Vector2 At, float Radius)[] islands;
        private readonly List<(Vector2 At, float Radius, float Turn)> islets = [];
        private readonly float size, more, level;

        public Shape(GeneratorSettings s, float size)
        {
            (this.s, this.size) = (s, size);
            more = size / Usual;
            Wide = 1 + 2 * Around(s.Kind);
            islands = Islands(s);
            level = s.Kind == LandKind.Inland ? float.NegativeInfinity : Level(s.Land);
            if (s.Islets && s.Kind != LandKind.Inland) AddIslets();
        }

        /// <summary>Small islands off the coast, some alone and some in groups, longer than wide.</summary>
        private void AddIslets()
        {
            var random = new Random(s.Seed * 104729 + 5);
            int wanted = Math.Clamp((int)(4 + 4 * more), 5, 20);
            for (int tries = 0; islets.Count < wanted && tries < 8000; tries++)
            {
                float r = MathF.Min(0.02f, (50 + 260 * MathF.Pow(random.NextSingle(), 2.5f)) / size); // small ones also on a small terrain
                Vector2 at;
                if (islets.Count > 0 && random.NextSingle() < 0.55f)
                {
                    var (sin, cos) = MathF.SinCos(random.NextSingle() * MathF.Tau);
                    var beside = islets[random.Next(islets.Count)];
                    at = beside.At + new Vector2(sin, cos) * (beside.Radius + r) * (1.7f + 1.6f * random.NextSingle());
                }
                else at = new(random.NextSingle(), random.NextSingle());
                if (at.X < 0.05f || at.Y < 0.05f || at.X > 0.95f || at.Y > 0.95f) continue;
                float off = level - Of(at.X, at.Y);
                if (off > 0.03f && off < 0.2f && Of(at.X + 2 * r, at.Y) < level && Of(at.X - 2 * r, at.Y) < level && Of(at.X, at.Y + 2 * r) < level && Of(at.X, at.Y - 2 * r) < level
                    && islets.All(o => Vector2.Distance(o.At, at) > 1.6f * (o.Radius + r))) islets.Add((at, r, random.NextSingle() * MathF.PI));
            }
        }

        private bool IsLand(float x, float z)
        {
            if (Of(x, z) > level) return true;
            foreach (var (at, r, turn) in islets)
            {
                float dx = x - at.X, dz = z - at.Y;
                if (dx * dx + dz * dz > 3.6f * r * r) continue;
                var (sin, cos) = MathF.SinCos(turn);
                float a = (dx * sin + dz * cos) / 1.35f, b = (dx * cos - dz * sin) * 1.35f;
                if (MathF.Sqrt(a * a + b * b) < r * (0.2f + 1.6f * Noise.Sum(x * size / 230, z * size / 230, s.Seed + 21, 4, 0.6f))) return true;
            }
            return false;
        }

        private static (Vector2, float)[] Islands(GeneratorSettings s)
        {
            var random = new Random(s.Seed * 7919 + 17);
            if (s.Kind == LandKind.Island)
            {
                // A body and a few lobes on it: they make the bays and headlands. The more ragged the coast, the further out they lie.
                var body = new Vector2(0.5f + (random.NextSingle() - 0.5f) * 0.1f, 0.5f + (random.NextSingle() - 0.5f) * 0.1f);
                var lobes = new List<(Vector2, float)> { (body, 0.25f) };
                float first = random.NextSingle() * MathF.Tau;
                int count = 3 + random.Next(3);
                for (int k = 0; k < count; k++)
                {
                    float turn = first + (k + 0.7f * random.NextSingle()) * MathF.Tau / count, r = 0.10f + 0.13f * random.NextSingle();
                    var (sin, cos) = MathF.SinCos(turn);
                    lobes.Add((body + new Vector2(sin, cos) * (0.17f + (0.09f + 0.11f * random.NextSingle()) * (0.5f + s.Coast)), r));
                }
                return [.. lobes];
            }
            var made = new List<(Vector2, float)> { (new(0.3f + random.NextSingle() * 0.4f, 0.3f + random.NextSingle() * 0.4f), 0.26f) };
            for (int tries = 0; made.Count < 8 && tries < 400; tries++)
            {
                float r = 0.07f + 0.13f * random.NextSingle() * random.NextSingle();
                var at = new Vector2(0.1f + 0.8f * random.NextSingle(), 0.1f + 0.8f * random.NextSingle());
                if (made.All(m => Vector2.Distance(m.Item1, at) > (m.Item2 + r) * 0.95f)) made.Add((at, r));
            }
            return [.. made];
        }

        /// <summary>The higher, the more it is land. x to the east and z to the north, 0 to 1.</summary>
        private float Of(float x, float z)
        {
            float rough = 0.12f + 0.40f * s.Coast, fine = 5 * MathF.Sqrt(MathF.Max(0.5f, more));
            // The coast is bent first and then frayed, so bays and headlands differ in size.
            float bx = x + (Noise.Sum(x * 2.1f, z * 2.1f, s.Seed + 1, 3) - 0.5f) * 0.42f, bz = z + (Noise.Sum(x * 2.1f, z * 2.1f, s.Seed + 2, 3) - 0.5f) * 0.42f;
            float fray = (Noise.Sum(x * fine, z * fine, s.Seed + 3, 6 + (int)MathF.Round(0.5f * MathF.Log2(MathF.Max(0.25f, more))), 0.42f + 0.14f * s.Coast) - 0.5f) * rough;
            float v;
            if (s.Kind == LandKind.Coast)
            {
                var (sin, cos) = MathF.SinCos(s.SeaSide * MathF.PI / 180);
                v = -((bx - 0.5f) * sin + (bz - 0.5f) * cos);
            }
            else
            {
                v = float.NegativeInfinity;
                foreach (var (at, r) in islands) v = MathF.Max(v, (1 - Vector2.Distance(at, new(bx, bz)) / r) * MathF.Sqrt(r));
                v *= 0.6f;
            }
            v += fray;
            if (s.Kind != LandKind.Coast)
            {
                // Open water along the edge of the terrain.
                // It starts far in and is bent like the coast, so no coast runs along the edge as if it were cut.
                static float To(float a, float b) => MathF.Min(MathF.Min(a, 1 - a), MathF.Min(b, 1 - b));
                float soft = Math.Clamp(1 - To(0.35f * x + 0.65f * bx, 0.35f * z + 0.65f * bz) / 0.26f, 0, 1.4f), near = Math.Clamp(1 - To(x, z) / 0.045f, 0, 1);
                v -= 0.55f * soft * soft + 3 * near * near;
            }
            return v;
        }

        /// <summary>The value above which as much is land as was asked for.</summary>
        private float Level(float share)
        {
            const int n = 256;
            var all = new float[n * n];
            Parallel.For(0, n, z => { for (int x = 0; x < n; x++) all[x + z * n] = Of((x + 0.5f) / n, (z + 0.5f) / n); });
            Array.Sort(all);
            return all[Math.Clamp((int)((1 - Math.Clamp(share, 0.02f, 0.95f)) * n * n), 0, n * n - 1)];
        }

        /// <summary>How many times as wide as the terrain the grids are.</summary>
        public float Wide { get; }

        /// <summary>Where a place on a grid is on the terrain, 0 to 1 inside it.</summary>
        private float On(int i, int n) => (i + 0.5f) / n * Wide - (Wide - 1) / 2;

        public bool[] LandOn(int n)
        {
            var land = new bool[n * n];
            Parallel.For(0, n, z => { for (int x = 0; x < n; x++) land[x + z * n] = IsLand(On(x, n), On(z, n)); });
            if (s.Kind == LandKind.Inland) return land;
            // Lakes at sea level and specks of land are taken out.
            var seen = new bool[n * n];
            var queue = new Queue<int>();
            var part = new List<int>();
            for (int start = 0; start < land.Length; start++)
            {
                if (seen[start]) continue;
                part.Clear();
                queue.Enqueue(start);
                seen[start] = true;
                bool edge = false;
                while (queue.TryDequeue(out int i))
                {
                    part.Add(i);
                    int x = i % n, z = i / n;
                    edge |= x == 0 || z == 0 || x == n - 1 || z == n - 1;
                    if (x > 0) Look(i - 1);
                    if (x < n - 1) Look(i + 1);
                    if (z > 0) Look(i - n);
                    if (z < n - 1) Look(i + n);
                    void Look(int j) { if (!seen[j] && land[j] == land[start]) { seen[j] = true; queue.Enqueue(j); } }
                }
                double area = part.Count * Math.Pow(size * Wide / n, 2);
                if (land[start] ? area < 12_000 : !edge || area < 50_000) { bool now = !land[start]; foreach (int i in part) land[i] = now; }
            }
            return land;
        }

        /// <summary>How fast each place rises: little on the plains, much in the mountains. And how easily water cuts into its rock.</summary>
        public (float[] Rise, float[] Soft) Rise(int n, bool[] land)
        {
            const int m = 256;
            // Ranks, so that as much is plain or mountain as was asked for.
            var values = new float[m * m];
            Parallel.For(0, m, z => { for (int x = 0; x < m; x++) values[x + z * m] = Lift(On(x, m), On(z, m)); });
            int step = Math.Max(1, n / m);
            var sorted = Enumerable.Range(0, m * m).Where(i => n < m ? land[i % m * n / m + i / m * n / m * n] : land[i % m * step + i / m * step * n]).Select(i => values[i]).DefaultIfEmpty(0).Order().ToArray();
            float At(float share) => sorted[Math.Clamp((int)(share * (sorted.Length - 1)), 0, sorted.Length - 1)];
            float flat = At(s.Flat), high = At(Math.Max(s.Flat + 0.02f, 1 - s.Mountains)), top = At(1);
            var rise = new float[n * n];
            var soft = new float[n * n];
            Parallel.For(0, n, z =>
            {
                for (int x = 0; x < n; x++)
                {
                    if (!land[x + z * n]) continue;
                    float v = Lift(On(x, n), On(z, n));
                    float hills = Smooth((v - flat) / Math.Max(1e-4f, high - flat)), peaks = Smooth((v - high) / Math.Max(1e-4f, top - high));
                    float local = Noise.Sum(On(x, n) * 9 * more, On(z, n) * 9 * more, s.Seed + 6, 3);
                    soft[x + z * n] = MathF.Pow(2, 4 * (Noise.Sum(On(x, n) * 6 * more, On(z, n) * 6 * more, s.Seed + 7, 3) - 0.5f));
                    float alone = Smooth((Noise.Sum(On(x, n) * 13 * more, On(z, n) * 13 * more, s.Seed + 13, 2) - 0.6f) * 6);
                    hills = MathF.Max(hills, alone * (0.35f + 0.65f * local));
                    rise[x + z * n] = 0.02f + 0.07f * local + (0.05f + 0.26f * local) * hills + (0.22f + 0.60f * local) * peaks;
                }
            });
            return (rise, soft);
        }

        private float Lift(float x, float z)
        {
            float ranges = MathF.Pow(more, 0.6f);
            float bend = 0.16f * (Noise.Sum(x * 3 * ranges, z * 3 * ranges, s.Seed + 4, 3) - 0.5f) / ranges;
            float ridge = Noise.Sum((x + bend) * 3.1f * ranges, (z - bend) * 3.1f * ranges, s.Seed + 5, 4, 0.45f) * 1.5f - 0.25f;
            float middle = 0;
            if (s.Kind is LandKind.Island or LandKind.Islands)
                foreach (var (at, r) in islands) middle = MathF.Max(middle, 1 - Vector2.Distance(at, new(x, z)) / (r * 1.25f));
            else if (s.Kind == LandKind.Coast)
            {
                var (sin, cos) = MathF.SinCos(s.SeaSide * MathF.PI / 180);
                middle = 0.5f - ((x - 0.5f) * sin + (z - 0.5f) * cos) * 0.8f;
            }
            return ridge * 0.62f + middle * 0.38f;
        }
    }

    private static float Smooth(float t) { t = Math.Clamp(t, 0, 1); return t * t * (3 - 2 * t); }

    // ---- Rivers ----

    /// <summary>One long step of time: the land rises, and every river cuts down towards the place it flows to.</summary>
    private static void Erode(float[] h, bool[] land, float[] rise, float[] soft, int n, float cell, float valleys, float time, float most)
    {
        var (order, to) = Flood(h, land, n);
        var area = new float[n * n];
        for (int k = order.Length - 1; k >= 0; k--)
        {
            int i = order[k];
            area[i] += cell * cell;
            if (to[i] != i) area[to[i]] += area[i];
        }
        const float strength = 0.022f;
        foreach (int i in order)
        {
            int j = to[i];
            if (j == i) continue;
            bool across = i / n != j / n && i % n != j % n;
            float f = strength * soft[i] * time * MathF.Sqrt(area[i]) / (cell * (across ? 1.41421f : 1));
            float up = h[i] + time * rise[i];
            h[i] = MathF.Min((up + f * MathF.Min(h[j], up)) / (1 + f), h[j] + most * (across ? 1.41421f : 1)); // what is too steep slides
        }
        // Slopes creep: a lot makes round hills.
        float creep = 0.02f + 0.20f * (1 - valleys) * (1 - valleys);
        int passes = Math.Max(1, (int)MathF.Round((1 + 5 * (1 - valleys)) * 2 / cell));
        var old = new float[h.Length];
        for (int p = 0; p < passes; p++)
        {
            h.CopyTo(old, 0);
            Parallel.For(1, n - 1, z =>
            {
                for (int x = 1; x < n - 1; x++)
                {
                    int i = x + z * n;
                    if (land[i]) h[i] = old[i] + creep * (old[i - 1] + old[i + 1] + old[i - n] + old[i + n] - 4 * old[i]);
                }
            });
        }
    }

    /// <summary>Levels the ground beside the larger rivers: what lies little above the river it drains to comes down to it, the slopes above keep their shape.</summary>
    private static void Floors(float[] h, bool[] land, int n, float cell, float metres)
    {
        const float river = 5000; // half a square kilometre drains into it
        var (order, to) = Flood(h, land, n);
        var area = new float[n * n];
        for (int k = order.Length - 1; k >= 0; k--)
        {
            int i = order[k];
            area[i] += cell * cell;
            if (to[i] != i) area[to[i]] += area[i];
        }
        var bed = new float[n * n];
        var deep = new float[n * n];
        var off = new float[n * n];
        foreach (int i in order)
        {
            int j = to[i];
            if (j == i || area[i] > river) (bed[i], deep[i]) = (h[i], j == i ? 0 : MathF.Min(16, 3 + 2.2f * MathF.Log2(area[i] / river)));
            else (bed[i], deep[i]) = (bed[j], deep[j]);
            float above = MathF.Max(0, h[i] - bed[i]) * metres;
            if (deep[i] > 0) off[i] = deep[i] * above / (above + deep[i]) / metres;
        }
        // Across a watershed the two sides come down by different amounts.
        for (int pass = 0; pass < 2; pass++) Blur(off, land, n, Math.Max(1, (int)MathF.Round(5 / cell)));
        Parallel.For(0, h.Length, i => { if (land[i]) h[i] = MathF.Max(h[i] * 0.15f, h[i] - off[i]); });
    }

    /// <summary>The mean of the land around each place, in a square.</summary>
    private static void Blur(float[] v, bool[] land, int n, int radius)
    {
        var made = new float[v.Length];
        for (int turn = 0; turn < 2; turn++)
        {
            var from = turn == 0 ? v : made;
            var into = turn == 0 ? made : v;
            int along = turn == 0 ? 1 : n, next = turn == 0 ? n : 1;
            Parallel.For(0, n, line =>
            {
                float sum = 0;
                int count = 0;
                for (int i = -radius; i < n; i++)
                {
                    int add = i + radius, drop = i - radius - 1;
                    if (add < n && land[line * next + add * along]) { sum += from[line * next + add * along]; count++; }
                    if (drop >= 0 && land[line * next + drop * along]) { sum -= from[line * next + drop * along]; count--; }
                    if (i >= 0) into[line * next + i * along] = land[line * next + i * along] && count > 0 ? sum / count : 0;
                }
            });
        }
    }

    /// <summary>Where the ground of a runway's size differs least in height, on land and above the beach; null when there is no room.</summary>
    private static AirfieldSite? LevelPlace(float[] h, bool[] land, int n, float size, float wide, float metres)
    {
        float length = MathF.Min(1500, size * 0.2f), width = MathF.Min(280, size * 0.05f), cell = size * wide / n, start = size * (wide - 1) / 2;
        float step = MathF.Max(cell, size / 90), edge = length * 0.55f;
        AirfieldSite? best = null;
        float least = float.MaxValue;
        for (float z = edge; z < size - edge; z += step)
            for (float x = edge; x < size - edge; x += step)
                for (int turn = 0; turn < 8; turn++)
                {
                    var (sin, cos) = MathF.SinCos(turn * MathF.PI / 8);
                    float low = float.MaxValue, high = float.MinValue;
                    bool fits = true;
                    for (int a = -6; a <= 6 && fits; a++)
                        for (int b = -1; b <= 1; b++)
                        {
                            float along = a / 6f * (length / 2 + 60), side = b * (width / 2 + 60);
                            int i = (int)((x + sin * along + cos * side + start) / cell), j = (int)((z + cos * along - sin * side + start) / cell);
                            if (i < 0 || j < 0 || i >= n || j >= n || !land[i + j * n]) { fits = false; break; }
                            float v = h[i + j * n] * metres;
                            low = MathF.Min(low, v);
                            high = MathF.Max(high, v);
                            if (high - low >= least) { fits = false; break; }
                        }
                    if (!fits) continue;
                    least = high - low;
                    best = new(x, z, turn * 22.5f, length, width);
                }
        return best;
    }

    /// <summary>All land in the order a rising sea reaches it, and where the water of each place goes.</summary>
    private static (int[] Order, int[] To) Flood(float[] h, bool[] land, int n)
    {
        var to = new int[n * n];
        Array.Fill(to, -1);
        var order = new int[n * n];
        int count = 0;
        var queue = new PriorityQueue<int, float>(n * 8);
        // It starts at the sea, and at the edge of the terrain.
        for (int i = 0; i < to.Length; i++)
        {
            int x = i % n, z = i / n;
            bool edge = x == 0 || z == 0 || x == n - 1 || z == n - 1;
            if (land[i] && !edge) continue;
            to[i] = i;
            bool shore = land[i];
            for (int dz = -1; dz <= 1 && !shore; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (x + dx >= 0 && z + dz >= 0 && x + dx < n && z + dz < n && land[i + dx + dz * n]) { shore = true; break; }
            if (shore) queue.Enqueue(i, h[i]);
        }
        while (queue.TryDequeue(out int i, out float level))
        {
            order[count++] = i;
            int x = i % n, z = i / n;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int xx = x + dx, zz = z + dz, j = xx + zz * n;
                    if (xx < 0 || zz < 0 || xx >= n || zz >= n || to[j] >= 0) continue;
                    to[j] = i;
                    queue.Enqueue(j, MathF.Max(level, h[j]));
                }
        }
        var made = order[..count];
        // Water takes the steepest way down among the places that were reached before.
        var rank = new int[n * n];
        for (int k = 0; k < made.Length; k++) rank[made[k]] = k;
        Parallel.ForEach(System.Collections.Concurrent.Partitioner.Create(0, made.Length), range =>
        {
            for (int k = range.Item1; k < range.Item2; k++)
            {
                int i = made[k];
                if (to[i] == i) continue;
                int x = i % n, z = i / n, best = to[i];
                float steepest = 0;
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, zz = z + dz;
                        if (dx == 0 && dz == 0 || xx < 0 || zz < 0 || xx >= n || zz >= n) continue;
                        int j = xx + zz * n;
                        float fall = (h[i] - h[j]) * (dx != 0 && dz != 0 ? 0.70711f : 1) * (0.65f + 0.7f * Noise.Dot(xx, zz)); // else rivers keep to eight directions
                        if (fall > steepest && rank[j] < k && (rank[j] > 0 || made[0] == j)) (steepest, best) = (fall, j);
                    }
                to[i] = best;
            }
        });
        return (made, to);
    }

    /// <summary>The grid twice as fine.</summary>
    private static void Double(float[] from, int n, float[] made, bool[] land)
    {
        int m = n * 2;
        Parallel.For(0, m, z =>
        {
            for (int x = 0; x < m; x++) if (land[x + z * m]) made[x + z * m] = Between(from, n, (x + 0.5f) / 2 - 0.5f, (z + 0.5f) / 2 - 0.5f);
        });
    }

    private static float Between(float[] h, int n, float x, float z)
    {
        x = Math.Clamp(x, 0, n - 1.001f); z = Math.Clamp(z, 0, n - 1.001f);
        int i = (int)x, j = (int)z;
        float fx = x - i, fz = z - j;
        int a = i + j * n;
        return (h[a] * (1 - fx) + h[a + 1] * fx) * (1 - fz) + (h[a + n] * (1 - fx) + h[a + n + 1] * fx) * fz;
    }

    /// <summary>As <see cref="Between"/>, but without edges along the lines of the coarse grid.</summary>
    private static float Curved(float[] h, int n, float x, float z)
    {
        x = Math.Clamp(x, 0, n - 1); z = Math.Clamp(z, 0, n - 1);
        int i = (int)x, j = (int)z;
        float fx = x - i, fz = z - j, sum = 0;
        for (int b = -1; b <= 2; b++)
        {
            int row = Math.Clamp(j + b, 0, n - 1) * n;
            float wz = Weight(b - fz);
            if (wz == 0) continue;
            float line = 0;
            for (int a = -1; a <= 2; a++) line += h[row + Math.Clamp(i + a, 0, n - 1)] * Weight(a - fx);
            sum += line * wz;
        }
        return sum;
        static float Weight(float t) // cubic B-spline
        {
            t = MathF.Abs(t);
            return t < 1 ? 2 / 3f - t * t + t * t * t / 2 : t < 2 ? (2 - t) * (2 - t) * (2 - t) / 6 : 0;
        }
    }

    // ---- Metres, coast and sea ----

    private static GeneratedTerrain Finish(GeneratorSettings s, float[] h, bool[] land, int n, int grid, float cellSize, float size, float wide, AirfieldSite? site, CancellationToken cancel)
    {
        // How far each place is from the coast, in metres: above 0 on land.
        var off = new float[n * n];
        bool sea = s.Kind != LandKind.Inland;
        if (sea)
        {
            var (inland, outside) = (Distance(land, n, false), Distance(land, n, true));
            for (int i = 0; i < off.Length; i++) off[i] = (land[i] ? inland[i] - 0.5f : 0.5f - outside[i]) * size * wide / n;
        }
        float top = 0;
        for (int i = 0; i < h.Length; i++) if (land[i]) top = MathF.Max(top, h[i]);
        float low = sea ? 0 : s.Lowest, scale = (s.Highest - low) / MathF.Max(1e-6f, top);
        float cell = size * wide / n, start = size * (wide - 1) / 2; // of the grid the valleys were made on
        float more = size / Usual, beach = s.Beaches ? MathF.Max(5, s.Beach) : 6;

        float At(float wx, float wz)
        {
            float gx = (wx + start) / cell - 0.5f, gz = (wz + start) / cell - 0.5f;
            float v = Curved(h, n, gx, gz) * scale;
            if (sea)
            {
                float d = Between(off, n, gx, gz);
                // Where the coast is a cliff, and how high.
                float cliff = s.Cliffs ? Smooth((Noise.Sum(wx / Usual * 7, wz / Usual * 7, s.Seed + 11, 3) - 0.47f) * 9) : 0;
                if (d > 0)
                {
                    float width = float.Lerp(beach, 6, cliff);
                    v = MathF.Max(v, 0.3f) * Smooth(d / width + 0.12f) + MathF.Min(1.6f, d * 1.6f / MathF.Max(8, width * 0.75f));
                    if (cliff > 0) v += cliff * (8 + 45 * Noise.Sum(wx / Usual * 11, wz / Usual * 11, s.Seed + 12, 3)) * Smooth(d / 24) * MathF.Exp(-d / 380);
                }
                else
                {
                    // A shelf along the coast, then down to the deep.
                    float shelf = MathF.Min(size, 1.5f * Usual) * (0.03f + 0.05f * Noise.Sum(wx / Usual * 4, wz / Usual * 4, s.Seed + 8, 3)) * (1 - 0.6f * cliff);
                    float deep = s.SeaDepth * (1 - MathF.Exp(d / shelf)) * (0.75f + 0.5f * Noise.Sum(wx / Usual * 6, wz / Usual * 6, s.Seed + 9, 4));
                    v = -MathF.Max(deep, MathF.Min(1.5f, -d * 1.5f / MathF.Max(8, beach * 0.75f)));
                }
            }
            else v += low;
            // What is smaller than the valleys' grid: more on slopes than on level ground.
            float slope = MathF.Abs(Curved(h, n, gx + 1, gz) - Curved(h, n, gx - 1, gz)) + MathF.Abs(Curved(h, n, gx, gz + 1) - Curved(h, n, gx, gz - 1));
            float fine = Noise.Sum(wx / 55, wz / 55, s.Seed + 10, 3) - 0.5f;
            return v + fine * MathF.Min(9, slope * scale / (2 * cell) * 16) * 2 * s.Bumps * (sea ? Smooth(MathF.Abs(v) / 6) : 1);
        }

        // The runway lies as high as the ground there is on the whole.
        float runway = 0;
        var (sin, cos) = MathF.SinCos((site?.Heading ?? 0) * MathF.PI / 180);
        if (site is not null)
        {
            for (int a = -10; a <= 10; a++)
                for (int b = -2; b <= 2; b++)
                {
                    float along = a / 20f * site.Length, side = b / 4f * site.Width;
                    runway += At(site.X + sin * along + cos * side, site.Z + cos * along - sin * side) / 105;
                }
            runway = MathF.Max(runway, low + 4);
        }
        var made = new float[grid * grid];
        Parallel.For(0, grid, new ParallelOptions { CancellationToken = cancel }, z =>
        {
            for (int x = 0; x < grid; x++)
            {
                float wx = x * cellSize, wz = z * cellSize, v = At(wx, wz);
                if (site is not null)
                {
                    float dx = wx - site.X, dz = wz - site.Z;
                    float a = MathF.Max(0, MathF.Abs(dx * sin + dz * cos) - site.Length / 2), b = MathF.Max(0, MathF.Abs(dx * cos - dz * sin) - site.Width / 2);
                    if (a * a + b * b < 300 * 300 && v > low) v = float.Lerp(runway, v, Smooth(MathF.Sqrt(a * a + b * b) / 300));
                }
                made[x + z * grid] = v;
            }
        });
        // The highest place as it was asked for, whatever smoothing took off it.
        float highest = made.Max(), lowest = sea ? 0 : made.Min();
        if (highest > lowest + 1) for (int i = 0; i < made.Length; i++) if (made[i] > lowest) made[i] = low + (made[i] - lowest) * ((s.Highest - low) / (highest - lowest));
        if (!sea) for (int i = 0; i < made.Length; i++) made[i] = MathF.Max(made[i], low);
        return new(new HeightField(grid, grid, cellSize, made), site);
    }

    /// <summary>For each cell of one kind the distance to the nearest of the other, in cells (two sweeps, a few percent off).</summary>
    private static float[] Distance(bool[] land, int n, bool from)
    {
        var d = new float[n * n];
        for (int i = 0; i < d.Length; i++) d[i] = land[i] == from ? 0 : 1e9f;
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++) Take(x, z, -1);
        for (int z = n - 1; z >= 0; z--) for (int x = n - 1; x >= 0; x--) Take(x, z, 1);
        return d;
        void Take(int x, int z, int s)
        {
            int i = x + z * n;
            float v = d[i];
            if (x + s >= 0 && x + s < n) v = MathF.Min(v, d[i + s] + 1);
            if (z + s >= 0 && z + s < n)
            {
                v = MathF.Min(v, d[i + s * n] + 1);
                if (x > 0) v = MathF.Min(v, d[i + s * n - 1] + 1.41421f);
                if (x < n - 1) v = MathF.Min(v, d[i + s * n + 1] + 1.41421f);
            }
            d[i] = v;
        }
    }

    // ---- Noise ----

    private static class Noise
    {
        /// <summary>Several sizes at once, 0 to 1 and mostly about a half.</summary>
        public static float Sum(float x, float z, int seed, int octaves, float keep = 0.5f)
        {
            float sum = 0, all = 0, weight = 1;
            for (int o = 0; o < octaves; o++)
            {
                sum += weight * At(x + o * 17.3f, z - o * 9.1f, seed + o * 101);
                all += weight;
                weight *= keep;
                (x, z) = (x * 1.6f + z * 1.2f, z * 1.6f - x * 1.2f); // twice as fine, and turned
            }
            return sum / all;
        }

        /// <summary>A number of 0 to 1 for a cell, always the same.</summary>
        public static float Dot(int i, int j)
        {
            uint k = (uint)(i * 374761393 + j * 668265263);
            k = (k ^ k >> 13) * 1274126177;
            return ((k ^ k >> 16) & 0xFFFF) / 65535f;
        }

        /// <summary>Slopes at the corners of a grid, smooth between them (Perlin). 0 to 1.</summary>
        public static float At(float x, float z, int seed)
        {
            int i = (int)MathF.Floor(x), j = (int)MathF.Floor(z);
            float fx = x - i, fz = z - j;
            float u = fx * fx * fx * (fx * (fx * 6 - 15) + 10), v = fz * fz * fz * (fz * (fz * 6 - 15) + 10);
            float a = Corner(i, j, fx, fz, seed), b = Corner(i + 1, j, fx - 1, fz, seed), c = Corner(i, j + 1, fx, fz - 1, seed), d = Corner(i + 1, j + 1, fx - 1, fz - 1, seed);
            return Math.Clamp(0.5f + 0.75f * (a + (b - a) * u + (c + (d - c) * u - a - (b - a) * u) * v), 0, 1);
        }

        private static float Corner(int i, int j, float x, float z, int seed)
        {
            uint k = (uint)(i * 374761393 + j * 668265263 + seed * 1274126177);
            k = (k ^ k >> 13) * 1274126177;
            k ^= k >> 16;
            var (sin, cos) = MathF.SinCos((k & 0xFFFF) * (MathF.PI * 2 / 65536));
            return x * cos + z * sin;
        }
    }
}
