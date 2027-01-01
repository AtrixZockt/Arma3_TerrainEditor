using System.Numerics;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>A filled area added, changed or deleted: another list of them. The areas in both lists stay as they are.</summary>
public sealed class ChangeAreas(string name, IReadOnlyList<FilledArea> before, IReadOnlyList<FilledArea> after) : IEdit
{
    public string Name => name;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<FilledArea> areas)
    {
        world.FilledAreas.Clear();
        world.FilledAreas.AddRange(areas);
        return new ObjectChange([], Areas: true);
    }
}

/// <summary>
/// Fills areas, fills them anew and takes them back. An area that changed is first taken out, together with those that were filled
/// over it later; then they are filled again one after the other. What was done by hand on top of an area since lies on top again.
/// </summary>
/// <param name="apply">Applies an edit; called for one after the other.</param>
/// <param name="done">Takes an edit that is in the terrain already.</param>
public sealed class AreaWork(TerrainWorld world, ObjectIndex index, Action<IEdit> apply, Action<IEdit, ObjectChange> done)
{
    private const int N = HeightTile.Size;
    private static readonly HeightTile Untouched = new();

    /// <param name="after">All areas as they are to be; new ones at the end.</param>
    /// <param name="fill">The ids of those to fill, for the first time or anew.</param>
    /// <param name="empty">The ids of those to take back. The ones that are missing in <paramref name="after"/> are taken back as well.</param>
    /// <param name="create">A height layer to add for them first.</param>
    public void Change(IReadOnlyList<FilledArea> after, IReadOnlySet<int> fill, IReadOnlySet<int>? empty = null, HeightLayer? create = null)
    {
        var before = world.FilledAreas.ToArray();
        var made = after.ToDictionary(a => a.Id);
        var gone = before.Where(b => !made.ContainsKey(b.Id)).Select(b => b.Id).Concat(empty ?? new HashSet<int>()).ToHashSet();
        Heights(before, after, made, fill, gone, create);
        Surfaces(before, after, made, fill, gone);
        foreach (int id in gone) if (made.TryGetValue(id, out var a)) made[id] = a with { Ground = null, Paint = null, Stale = false, Gone = [], Full = [], WasFull = [] };
        apply(new ChangeAreas("", before, [.. after.Select(a => made[a.Id])]));
    }

    /// <summary>All areas in the order they lie over each other: as they were, then the new ones.</summary>
    private static List<(int Id, FilledArea? Was, FilledArea? Now)> InOrder(FilledArea[] before, IReadOnlyList<FilledArea> after)
    {
        var now = after.ToDictionary(a => a.Id);
        var known = before.Select(b => b.Id).ToHashSet();
        return [.. before.Select(b => (b.Id, (FilledArea?)b, now.GetValueOrDefault(b.Id))), .. after.Where(a => !known.Contains(a.Id)).Select(a => (a.Id, (FilledArea?)null, (FilledArea?)a))];
    }

    // ---- Heights

    private void Heights(FilledArea[] before, IReadOnlyList<FilledArea> after, Dictionary<int, FilledArea> made, IReadOnlySet<int> fill, HashSet<int> gone, HeightLayer? create)
    {
        var order = InOrder(before, after);
        var into = order.Where(o => o.Was?.Ground is not null && (fill.Contains(o.Id) || gone.Contains(o.Id))).Select(o => o.Was!.Layer)
            .Concat(order.Where(o => o.Now is { Kind: AreaKind.Height } && fill.Contains(o.Id) && !gone.Contains(o.Id)).Select(o => o.Now!.Layer)).ToHashSet();
        if (into.Count == 0) return;
        var layers = world.HeightLayers.ToList();
        if (create is not null) layers.Insert(HeightLayers.Top(layers), create); // the ground of the roads and rivers stays above it
        var area = GridArea.Empty;
        for (int k = 0; k < layers.Count; k++)
            if (into.Contains(layers[k].Id)) area = area.With(new LayerWork(world, index, layers, k).Do(order, made, fill, gone));
        bool follow = order.Where(o => fill.Contains(o.Id) || gone.Contains(o.Id)).All(o => (o.Now ?? o.Was)!.ObjectsFollow);
        if (!area.IsEmpty || create is not null) apply(ChangeHeights.To(world, "", layers, area, objectsFollow: follow));
    }

    /// <summary>One height layer while areas in it are taken out and filled.</summary>
    private sealed class LayerWork
    {
        private readonly TerrainWorld world;
        private readonly ObjectIndex index;
        private readonly List<HeightLayer> layers;
        private readonly int k, columns;
        private readonly HeightField heights;
        private readonly Dictionary<int, HeightTile> tiles;
        private readonly HashSet<int> own = []; // tiles that are copies already
        private readonly HashSet<long> held = []; // samples whose filling was taken back by hand
        private readonly Dictionary<HeightProtection, HeightGuard> guards = [];
        private readonly float[] ground;

        // What was done by hand on top of an area, by tile: it makes Keep · height + Add of the filled height.
        private sealed class Hand
        {
            public readonly HeightTile By = new();
            public readonly float[] Stays = new float[N * N]; // what is left of it where the area no longer reaches
        }

        public LayerWork(TerrainWorld world, ObjectIndex index, List<HeightLayer> layers, int k)
        {
            (this.world, this.index, this.layers, this.k) = (world, index, layers, k);
            heights = world.Heights;
            columns = HeightLayers.Columns(heights);
            tiles = new(layers[k].Tiles);
            ground = world.BaseHeights ?? heights.Heights.ToArray();
        }

        /// <returns>The samples that may have another height now.</returns>
        public GridArea Do(List<(int Id, FilledArea? Was, FilledArea? Now)> order, Dictionary<int, FilledArea> made, IReadOnlySet<int> fill, HashSet<int> gone)
        {
            int layer = layers[k].Id;
            var hit = new HashSet<int>();
            var work = new List<(int Id, AreaGround? Was, FilledArea? Now)>();
            foreach (var (id, was, now) in order)
            {
                var old = was?.Layer == layer ? was.Ground : null;
                var next = now is { Kind: AreaKind.Height } && now.Layer == layer && !gone.Contains(id) && (fill.Contains(id) || old is not null) ? now : null;
                if (old is null && next is null) continue;
                if (!fill.Contains(id) && !gone.Contains(id) && !old!.After.Keys.Any(hit.Contains)) continue;
                if (old is not null) hit.UnionWith(old.After.Keys);
                if (next is not null) hit.UnionWith(TilesOf(Reach(next)));
                work.Add((id, old, next));
            }

            var hands = new Dictionary<int, Dictionary<int, Hand>>();
            for (int n = work.Count - 1; n >= 0; n--)
                if (work[n].Was is { } old) hands[work[n].Id] = TakeOut(old);
            foreach (var (id, was, now) in work)
            {
                AreaGround? marks = null;
                if (now is not null)
                {
                    (made[id], marks) = Fill(made[id], was);
                    made[id] = made[id] with { Ground = marks, Stale = false };
                }
                if (hands.TryGetValue(id, out var hand)) PutBack(hand, marks);
            }

            var area = GridArea.Empty;
            foreach (int t in own)
            {
                area = area.With(AreaOf(t));
                if (tiles[t].DoesNothing) tiles.Remove(t);
            }
            layers[k] = layers[k] with { Tiles = tiles };
            return area;
        }

        private GridArea AreaOf(int t) => new(t % columns * N, t / columns * N, Math.Min(heights.SamplesX, t % columns * N + N) - 1, Math.Min(heights.SamplesZ, t / columns * N + N) - 1);

        private GridArea Reach(FilledArea a)
        {
            if (a.Points.Length < 3) return GridArea.Empty;
            var (lo, hi) = (a.Points.Aggregate(Vector2.Min), a.Points.Aggregate(Vector2.Max));
            return GridArea.Around(heights, lo.X, lo.Y, hi.X, hi.Y, a.Way == AreaWay.Even ? 0 : a.Border);
        }

        private IEnumerable<int> TilesOf(GridArea a)
        {
            if (a.IsEmpty) yield break;
            for (int z = a.Z0 / N; z <= a.Z1 / N; z++)
                for (int x = a.X0 / N; x <= a.X1 / N; x++) yield return x + z * columns;
        }

        private HeightTile Own(int t)
        {
            if (own.Add(t)) tiles[t] = tiles.GetValueOrDefault(t)?.Copy() ?? new HeightTile();
            return tiles[t];
        }

        private Dictionary<int, Hand> TakeOut(AreaGround area)
        {
            var hands = new Dictionary<int, Hand>();
            foreach (var (t, after) in area.After)
            {
                var before = area.Before[t];
                var now = Own(t);
                for (int s = 0; s < N * N; s++)
                {
                    float ak = after.Keep[s], aa = after.Add[s], ck = now.Keep[s], ca = now.Add[s];
                    if (ak == before.Keep[s] && aa == before.Add[s] || held.Count > 0 && held.Contains(Key(t, s))) continue;
                    if (ck != ak || ca != aa)
                    {
                        float keep = ak > 1e-4f ? ck / ak : 1;
                        if (ak <= 1e-4f && ck > 1e-3f || keep > 1.001f) { held.Add(Key(t, s)); continue; }
                        if (MathF.Abs(keep - 1) < 1e-5f) keep = 1;
                        if (!hands.TryGetValue(t, out var hand)) hands[t] = hand = new Hand();
                        hand.By.Keep[s] = keep;
                        hand.By.Add[s] = ca - keep * aa;
                        // Beyond the area only what was added to ground that still counted; the rest was made for the filled height.
                        hand.Stays[s] = keep == 1 ? (ca - aa) * Math.Clamp(ak, 0, 1) : 0;
                    }
                    (now.Keep[s], now.Add[s]) = (before.Keep[s], before.Add[s]);
                }
            }
            return hands;
        }

        private void PutBack(Dictionary<int, Hand> hands, AreaGround? area)
        {
            foreach (var (t, hand) in hands)
            {
                var now = Own(t);
                var (before, after) = area is not null && area.After.TryGetValue(t, out var a) ? (area.Before[t], a) : (Untouched, Untouched);
                for (int s = 0; s < N * N; s++)
                    if (after.Keep[s] == before.Keep[s] && after.Add[s] == before.Add[s]) now.Add[s] += hand.Stays[s];
                    else
                    {
                        now.Add[s] = hand.By.Keep[s] * now.Add[s] + hand.By.Add[s];
                        now.Keep[s] *= hand.By.Keep[s];
                    }
            }
        }

        private static long Key(int t, int s) => (long)t * N * N + s;

        private (FilledArea Area, AreaGround Marks) Fill(FilledArea a, AreaGround? was)
        {
            var reach = Reach(a);
            var (before, after) = (new Dictionary<int, HeightTile>(), new Dictionary<int, HeightTile>());
            if (reach.IsEmpty) return (a, new(before, after));
            float cell = heights.CellSize;
            // One sample more on each side: what the inside is stretched between.
            var wide = new GridArea(Math.Max(0, reach.X0 - 1), Math.Max(0, reach.Z0 - 1), Math.Min(heights.SamplesX - 1, reach.X1 + 1), Math.Min(heights.SamplesZ - 1, reach.Z1 + 1));
            int width = wide.X1 - wide.X0 + 1, depth = wide.Z1 - wide.Z0 + 1;
            float border = a.Way == AreaWay.Even ? 0 : a.Border;
            var weight = AreaRaster.Inside(a.Points, wide.X0 * cell, wide.Z0 * cell, cell, cell, width, depth, MathF.Max(border, cell));
            HeightGuard? guard = null;
            if (a.Protection is { Buildings: true } or { Roads: true } && !guards.TryGetValue(a.Protection, out guard)) guards[a.Protection] = guard = new HeightGuard(world, index, a.Protection);
            for (int j = 0; j < depth; j++)
                for (int i = 0; i < width; i++)
                {
                    ref float w = ref weight[i + j * width];
                    if (w < 0)
                    {
                        float t = border > 0 ? MathF.Max(0, 1 + w / border) : 0;
                        w = t * t * (3 - 2 * t);
                    }
                    else w = 1;
                    if (w > 0 && guard is not null) w *= guard[wide.X0 + i, wide.Z0 + j];
                }

            var so = layers.ToArray();
            so[k] = layers[k] with { Tiles = tiles };
            float[]? even = null;
            if (a.Way == AreaWay.Even)
            {
                even = new float[weight.Length];
                HeightLayers.Read(heights, ground, so, k, wide, even);
                Stretch(even, weight, width, depth);
            }
            else if (a.Way == AreaWay.Level && !a.OwnHeight) a = a with { Height = MathF.Round(AlongEdge(a.Points, so), 1) };

            for (int j = 0; j < depth; j++)
                for (int i = 0; i < width; i++)
                {
                    float w = weight[i + j * width];
                    if (w <= 0) continue;
                    int x = wide.X0 + i, z = wide.Z0 + j, t = x / N + z / N * columns, s = x % N + z % N * N;
                    if (held.Count > 0 && held.Contains(Key(t, s)))
                    {
                        // Taken back by hand: it stays, and the area remembers what it had made of it.
                        if (was is not null && was.After.TryGetValue(t, out var old)) Mark(t, s, (was.Before[t].Keep[s], was.Before[t].Add[s]), (old.Keep[s], old.Add[s]));
                        continue;
                    }
                    var tile = Own(t);
                    var from = (tile.Keep[s], tile.Add[s]);
                    if (a.Way == AreaWay.Raise) tile.Add[s] += a.By * w;
                    else
                    {
                        float height = even is null ? a.Height : even[i + j * width];
                        tile.Keep[s] *= 1 - w;
                        tile.Add[s] += (height - tile.Add[s]) * w;
                    }
                    Mark(t, s, from, (tile.Keep[s], tile.Add[s]));
                }
            return (a, new(before, after));

            void Mark(int t, int s, (float Keep, float Add) from, (float Keep, float Add) to)
            {
                if (from == to) return;
                if (!after.TryGetValue(t, out var now)) (before[t], after[t]) = (new HeightTile(), now = new HeightTile());
                (before[t].Keep[s], before[t].Add[s]) = from;
                (now.Keep[s], now.Add[s]) = to;
            }
        }

        /// <summary>The average height along the outline.</summary>
        private float AlongEdge(Vector2[] points, HeightLayer[] so)
        {
            double sum = 0;
            int n = 0;
            float size = heights.CellSize * (Math.Min(heights.SamplesX, heights.SamplesZ) - 1);
            Span<float> v = stackalloc float[4];
            for (int i = 0; i < points.Length; i++)
            {
                var (a, b) = (points[i], points[(i + 1) % points.Length]);
                int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b) / heights.CellSize));
                for (int m = 0; m < steps; m++)
                {
                    var p = Vector2.Clamp(Vector2.Lerp(a, b, m / (float)steps), Vector2.Zero, new(size)) / heights.CellSize;
                    int x = Math.Clamp((int)p.X, 0, heights.SamplesX - 2), z = Math.Clamp((int)p.Y, 0, heights.SamplesZ - 2);
                    HeightLayers.Read(heights, ground, so, k, new(x, z, x + 1, z + 1), v);
                    sum += HeightField.InCell(p.X - x, p.Y - z, v[0], v[1], v[2], v[3]);
                    n++;
                }
            }
            return (float)(sum / n);
        }
    }

    /// <summary>
    /// Makes the heights with a weight the smoothest ground between those without. First on every second sample, and so on down to
    /// a handful, so that a large area takes a few passes only.
    /// </summary>
    public static void Stretch(float[] h, float[] weight, int width, int depth)
    {
        var free = new bool[h.Length];
        int n = 0;
        for (int k = 0; k < h.Length; k++) if (free[k] = weight[k] > 0) n++;
        if (n == 0 || n == h.Length) return; // nothing to stretch, or nothing to hold it
        Level(h, free, width, depth);

        static void Level(float[] h, bool[] free, int width, int depth)
        {
            if (width > 4 && depth > 4)
            {
                int w = (width + 1) / 2, d = (depth + 1) / 2;
                var (low, open) = (new float[w * d], new bool[w * d]);
                for (int j = 0; j < d; j++)
                    for (int i = 0; i < w; i++)
                    {
                        float sum = 0;
                        int held = 0;
                        for (int y = j * 2; y < Math.Min(depth, j * 2 + 2); y++)
                            for (int x = i * 2; x < Math.Min(width, i * 2 + 2); x++)
                                if (!free[x + y * width]) { sum += h[x + y * width]; held++; }
                        open[i + j * w] = held == 0;
                        low[i + j * w] = held == 0 ? 0 : sum / held;
                    }
                if (open.AsSpan().Contains(false))
                {
                    float mean = 0;
                    int fixedOnes = 0;
                    for (int i = 0; i < low.Length; i++) if (!open[i]) { mean += low[i]; fixedOnes++; }
                    for (int i = 0; i < low.Length; i++) if (open[i]) low[i] = mean / fixedOnes;
                    Level(low, open, w, d);
                    for (int j = 0; j < depth; j++)
                        for (int i = 0; i < width; i++)
                        {
                            if (!free[i + j * width]) continue;
                            float x = Math.Clamp((i - 0.5f) / 2, 0, w - 1), y = Math.Clamp((j - 0.5f) / 2, 0, d - 1);
                            int x0 = Math.Min((int)x, w - 2), y0 = Math.Min((int)y, d - 2);
                            h[i + j * width] = float.Lerp(float.Lerp(low[x0 + y0 * w], low[x0 + 1 + y0 * w], x - x0), float.Lerp(low[x0 + (y0 + 1) * w], low[x0 + 1 + (y0 + 1) * w], x - x0), y - y0);
                        }
                }
            }
            // Red and black samples in turn, so rows can go side by side and the result is always the same.
            for (int pass = 0; pass < 80; pass++)
                Parallel.For(0, depth, j =>
                {
                    for (int i = (j + pass) & 1; i < width; i += 2)
                    {
                        int k = i + j * width;
                        if (!free[k]) continue;
                        float sum = 0;
                        int n = 0;
                        if (i > 0) { sum += h[k - 1]; n++; }
                        if (i < width - 1) { sum += h[k + 1]; n++; }
                        if (j > 0) { sum += h[k - width]; n++; }
                        if (j < depth - 1) { sum += h[k + width]; n++; }
                        h[k] += (sum / n - h[k]) * 1.5f;
                    }
                });
        }
    }

    // ---- Surfaces

    private void Surfaces(FilledArea[] before, IReadOnlyList<FilledArea> after, Dictionary<int, FilledArea> made, IReadOnlySet<int> fill, HashSet<int> gone)
    {
        if (world.Mask is not { } mask) return;
        var hit = new HashSet<int>();
        var work = new List<(int Id, AreaPaint? Was, FilledArea? Now)>();
        foreach (var (id, was, now) in InOrder(before, after))
        {
            var old = was?.Paint?.For(mask);
            var next = now is { Kind: AreaKind.Surface } && !gone.Contains(id) && (fill.Contains(id) || old is not null) ? now : null;
            if (old is null && next is null) continue;
            if (!fill.Contains(id) && !gone.Contains(id) && !old!.Blocks.Keys.Any(hit.Contains)) continue;
            if (old is not null) hit.UnionWith(old.Blocks.Keys);
            if (next is not null) hit.UnionWith(BlocksOf(mask, next));
            work.Add((id, old, next));
        }
        if (work.Count == 0) return;

        var tight = TooFull(mask).Concat(before.Where(b => work.Any(w => w.Id == b.Id)).SelectMany(b => b.WasFull).Select(f => (f.Column, f.Row))).ToHashSet();
        var held = new HashSet<int>();
        if (work.Any(w => w.Was is not null))
        {
            var back = new SurfaceStroke(world, mask, new SurfaceBrush { Tool = SurfaceTool.Restore });
            for (int n = work.Count - 1; n >= 0; n--) if (work[n].Was is { } old) back.GiveBack(old, held);
            Take(back);
        }
        string[] names = [.. mask.Surfaces.Select(s => s.Name)];
        foreach (var (id, was, now) in work)
        {
            if (now is null) continue;
            FullTile[] wasFull = [.. TooFull(mask).Select(t => new FullTile(t.Column, t.Row))];
            int surface = mask.Surfaces.FindIndex(s => string.Equals(s.Name, now.Surface, StringComparison.OrdinalIgnoreCase));
            var blocks = new Dictionary<int, (byte[] Before, byte[] After)>();
            var a = made[id] with { Gone = [], Full = [], WasFull = wasFull };
            if (surface >= 0)
            {
                var brush = now.Where.On(new SurfaceBrush { Tool = SurfaceTool.Area, Surface = (byte)surface, Cover = now.Cover, GiveWay = now.GiveWay, Seed = id }, mask);
                var stroke = new SurfaceStroke(world, mask, brush);
                stroke.Cover(now.Points, now.Uneven, held);
                if (Take(stroke) is { } edit)
                    foreach (var (t, from, to) in edit.Tiles)
                    {
                        var (b, n) = ((byte[])from.Clone(), (byte[])to.Clone());
                        for (int i = 0; i < b.Length; i++) if (b[i] == n[i]) b[i] = n[i] = SavedMask.Nothing;
                        blocks[t] = (b, n);
                    }
                a = a with
                {
                    Gone = [.. stroke.Gone.GroupBy(g => g.Surface).Select(g => new GoneSurface(names[g.Key], g.Sum(x => x.Pixels) * mask.Resolution * mask.Resolution)).OrderByDescending(g => g.SquareMetres)],
                    Full = [.. stroke.Full.Select(f => new FullTile(f.Column, f.Row))],
                };
            }
            if (was is not null && held.Count > 0) Remember(mask, was, held, blocks); // painted since, on top of it: still the area's below
            made[id] = a with { Paint = new(mask.Size, names, blocks), Stale = false };
        }
        // What was given back can meet surfaces that came into the tile since.
        foreach (var t in TooFull(mask).Where(t => !tight.Contains(t)).ToList())
        {
            var fit = new SurfaceStroke(world, mask, new SurfaceBrush { Tool = SurfaceTool.Fit, Tile = t });
            fit.Begin(default);
            Take(fit);
        }

        ChangeSurfaces? Take(SurfaceStroke s)
        {
            if (s.Finish() is not { } edit) return null;
            var area = PixelArea.Empty;
            int columns = (mask.Size + SurfaceMask.Block - 1) / SurfaceMask.Block;
            foreach (var (t, _, _) in edit.Tiles)
                area = area.With(new(t % columns * SurfaceMask.Block, t / columns * SurfaceMask.Block, Math.Min(mask.Size, (t % columns + 1) * SurfaceMask.Block) - 1, Math.Min(mask.Size, (t / columns + 1) * SurfaceMask.Block) - 1));
            done(edit, new ObjectChange([], Surface: area));
            return edit;
        }
    }

    private static IEnumerable<(int Column, int Row)> TooFull(SurfaceMask mask) =>
        from r in Enumerable.Range(0, mask.Tiles.Count) from c in Enumerable.Range(0, mask.Tiles.Count) where mask.SurfacesIn(c, r) > SurfaceMask.MostPerTile select (c, r);

    private static IEnumerable<int> BlocksOf(SurfaceMask mask, FilledArea a)
    {
        if (a.Points.Length < 3) yield break;
        var (lo, hi) = (a.Points.Aggregate(Vector2.Min), a.Points.Aggregate(Vector2.Max));
        var (x0, y0) = mask.PixelAt(MathF.Max(0, lo.X - a.Uneven), hi.Y + a.Uneven);
        var (x1, y1) = mask.PixelAt(hi.X + a.Uneven, MathF.Max(0, lo.Y - a.Uneven));
        int columns = (mask.Size + SurfaceMask.Block - 1) / SurfaceMask.Block;
        for (int y = y0 / SurfaceMask.Block; y <= y1 / SurfaceMask.Block; y++)
            for (int x = x0 / SurfaceMask.Block; x <= x1 / SurfaceMask.Block; x++) yield return x + y * columns;
    }

    private static void Remember(SurfaceMask mask, AreaPaint was, HashSet<int> held, Dictionary<int, (byte[] Before, byte[] After)> blocks)
    {
        const int B = SurfaceMask.Block;
        int columns = (mask.Size + B - 1) / B;
        foreach (int p in held)
        {
            int x = p % mask.Size, y = p / mask.Size, t = x / B + y / B * columns, i = x % B + y % B * B;
            if (!was.Blocks.TryGetValue(t, out var old) || old.After[i] == SavedMask.Nothing) continue;
            if (!blocks.TryGetValue(t, out var now))
            {
                now = (new byte[B * B], new byte[B * B]);
                Array.Fill(now.Before, SavedMask.Nothing);
                Array.Fill(now.After, SavedMask.Nothing);
                blocks[t] = now;
            }
            (now.Before[i], now.After[i]) = (old.Before[i], old.After[i]);
        }
    }

    // ---- What an area did, and what other steps make of the areas

    /// <summary>The ground an area took away and put there: cubic metres, and metres where that is deepest and highest.</summary>
    public static (double Dug, float Deepest, double Banked, float Highest) Volumes(TerrainWorld world, FilledArea area)
    {
        int k = world.HeightLayers.FindIndex(l => l.Id == area.Layer);
        if (area.Ground is not { } g || k < 0) return default;
        var h = world.Heights;
        int columns = HeightLayers.Columns(h);
        double dug = 0, banked = 0;
        float deepest = 0, highest = 0, part = world.HeightLayers[k].Strength;
        foreach (var (t, after) in g.After)
        {
            var before = g.Before[t];
            var at = new GridArea(t % columns * N, t / columns * N, Math.Min(h.SamplesX, t % columns * N + N) - 1, Math.Min(h.SamplesZ, t / columns * N + N) - 1);
            int width = at.X1 - at.X0 + 1;
            var below = new float[width * (at.Z1 - at.Z0 + 1)];
            HeightLayers.Read(world, k - 1, at, below);
            for (int i = 0; i < below.Length; i++)
            {
                int s = i % width + i / width * N;
                float by = ((after.Keep[s] - before.Keep[s]) * below[i] + after.Add[s] - before.Add[s]) * part;
                if (by < 0) { dug -= by; deepest = MathF.Max(deepest, -by); }
                else { banked += by; highest = MathF.Max(highest, by); }
            }
        }
        double cell = (double)h.CellSize * h.CellSize;
        return (dug * cell, deepest, banked * cell, highest);
    }

    /// <summary>
    /// The areas after a height layer was merged into the one below it: what they did is now part of that layer. In a layer with less
    /// than full strength they had done only a part of what they say, so there they become ordinary ground.
    /// </summary>
    public static IReadOnlyList<FilledArea> Merged(IReadOnlyList<FilledArea> areas, HeightLayer high, HeightLayer low)
    {
        FilledArea[] above = [.. areas.Where(a => a.Kind == AreaKind.Height && a.Layer == high.Id)], below = [.. areas.Where(a => a.Kind == AreaKind.Height && a.Layer == low.Id)];
        if (above.Length + below.Length == 0) return areas;
        // The lower ones were filled when nothing of the upper ones was there yet, as far as they are concerned.
        var first = new Dictionary<int, HeightTile>(high.Tiles);
        foreach (var a in above.Reverse())
            foreach (var (t, before) in a.Ground?.Before ?? new Dictionary<int, HeightTile>())
            {
                var (after, tile) = (a.Ground!.After[t], first.GetValueOrDefault(t)?.Copy() ?? new HeightTile());
                for (int s = 0; s < N * N; s++)
                    if (after.Keep[s] != before.Keep[s] || after.Add[s] != before.Add[s]) (tile.Keep[s], tile.Add[s]) = (before.Keep[s], before.Add[s]);
                first[t] = tile;
            }
        IEnumerable<FilledArea> low2 = low.Strength < 1 ? [] : below.Select(a => a with { Ground = Each(a.Ground, (t, x) => On(first.GetValueOrDefault(t), x)) });
        IEnumerable<FilledArea> high2 = high.Strength < 1 ? [] : above.Select(a => a with { Layer = low.Id, Ground = Each(a.Ground, (t, x) => On(x, low.Tiles.GetValueOrDefault(t))) });
        return [.. areas.Where(a => !above.Contains(a) && !below.Contains(a)), .. low2, .. high2];

        static AreaGround? Each(AreaGround? g, Func<int, HeightTile, HeightTile> make)
        {
            if (g is null) return null;
            var (before, after) = (new Dictionary<int, HeightTile>(), new Dictionary<int, HeightTile>());
            foreach (var (t, b) in g.Before)
            {
                var a = g.After[t];
                var (b2, a2) = (make(t, b), make(t, a));
                for (int s = 0; s < N * N; s++)
                    if (a.Keep[s] == b.Keep[s] && a.Add[s] == b.Add[s]) (b2.Keep[s], b2.Add[s], a2.Keep[s], a2.Add[s]) = (1, 0, 1, 0);
                (before[t], after[t]) = (b2, a2);
            }
            return new(before, after);
        }

        // As HeightLayer.MergedInto puts them together, so what nobody touched since is the same to the last digit.
        static HeightTile On(HeightTile? high, HeightTile? low)
        {
            (high, low) = (high ?? Untouched, low ?? Untouched);
            var made = new HeightTile();
            for (int s = 0; s < N * N; s++)
            {
                made.Keep[s] = high.Keep[s] * low.Keep[s];
                made.Add[s] = high.Keep[s] * low.Add[s] + high.Add[s];
            }
            return made;
        }
    }

    /// <summary>The areas after another mask came below what was painted: what they give back is the new one.</summary>
    public static IReadOnlyList<FilledArea> OnMask(IReadOnlyList<FilledArea> areas, SurfaceMask before, SurfaceMask after)
    {
        return [.. areas.Select(a => a.Paint is null ? a : a with { Paint = OnMask(a.Paint, before, after) })];
    }

    internal static AreaPaint OnMask(AreaPaint painted, SurfaceMask before, SurfaceMask after)
    {
        const int B = SurfaceMask.Block;
        int columns = (before.Size + B - 1) / B;
        if (painted.For(before) is not { } paint) return painted;
        var blocks = new Dictionary<int, (byte[], byte[])>();
        foreach (var (t, (was, now)) in paint.Blocks)
        {
            var made = (byte[])was.Clone();
            for (int i = 0; i < made.Length; i++)
            {
                int x = t % columns * B + i % B, y = t / columns * B + i / B;
                if (now[i] != SavedMask.Nothing && was[i] == before.Imported(x, y)) made[i] = after.Imported(x, y);
            }
            blocks[t] = (made, now);
        }
        return paint with { Blocks = blocks };
    }
}
