using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

public enum SurfaceTool
{
    /// <summary>Lays a surface on the ground.</summary>
    Paint,
    /// <summary>Breaks up straight borders between surfaces.</summary>
    Blend,
    /// <summary>A strip along the roads under the brush.</summary>
    Roads,
    /// <summary>Changes a whole connected patch of one surface at once.</summary>
    Fill,
    /// <summary>Paints everywhere on the terrain where the conditions hold.</summary>
    Everywhere,
    /// <summary>Takes back what was painted by hand.</summary>
    Restore,
    /// <summary>Takes the rarest surfaces out of every tile that holds more than the game draws.</summary>
    Fit,
    /// <summary>Covers the inside of an outline, which can still be changed later (<see cref="AreaWork"/>).</summary>
    Area,
}

/// <summary>What a surface brush does. A pixel has one surface and no shades, so soft edges and thin cover are patches.</summary>
public sealed record SurfaceBrush
{
    public SurfaceTool Tool { get; init; }
    public byte Surface { get; init; }
    public float Radius { get; init; } = 12;

    /// <summary>Share of the radius over which the edge frays out.</summary>
    public float SoftEdge { get; init; } = 0.4f;

    /// <summary>Share of the ground that is covered, in patches.</summary>
    public float Cover { get; init; } = 1;

    /// <summary>Size of the patches and of the frayed edge, in metres.</summary>
    public float Grain { get; init; } = 6;

    /// <summary>Only on ground this steep (degrees) and this high (metres).</summary>
    public (float From, float To) Slope { get; init; } = (0, 90);
    public (float From, float To) Height { get; init; } = (-10_000, 10_000);

    /// <summary>Only over these surfaces; null for all.</summary>
    public IReadOnlySet<byte>? Over { get; init; }

    /// <summary>Roads: metres beside the edge of the road.</summary>
    public float Beside { get; init; } = 1.5f;

    /// <summary>
    /// In a tile that has its six surfaces, the rarest one gives way when it covers no more than this many square metres;
    /// 0 for never. What cannot be painted stays as it is.
    /// </summary>
    public float GiveWay { get; init; } = 250;

    public int Seed { get; init; } = 1;

    /// <summary>Fill: a patch larger than this many square metres is left alone, so one click cannot repaint an island.</summary>
    public float FillAtMost { get; init; } = 100_000;

    /// <summary>Fit: only this tile; null for every one.</summary>
    public (int Column, int Row)? Tile { get; init; }
}

/// <summary>One stroke of a surface brush, from pressing the mouse to letting go; <see cref="Finish"/> gives the undo step.</summary>
public sealed class SurfaceStroke(TerrainWorld world, SurfaceMask mask, SurfaceBrush brush)
{
    internal const int N = SurfaceMask.Block;
    private readonly Dictionary<int, byte[]> before = new();
    private readonly int columns = (mask.Size + N - 1) / N;
    private Vector2 last;
    private PixelArea changed;

    /// <summary>Tiles that had no room for the surface.</summary>
    public HashSet<(int Column, int Row)> Full { get; } = [];

    /// <summary>What gave way in full tiles: the surface and how many pixels it had there.</summary>
    public List<(int Column, int Row, byte Surface, int Pixels)> Gone { get; } = [];

    /// <summary>The patch that was to be filled is larger than the brush allows.</summary>
    public bool TooLarge { get; private set; }

    public PixelArea Begin(Vector2 at)
    {
        last = at;
        if (brush.Tool is not (SurfaceTool.Fill or SurfaceTool.Everywhere or SurfaceTool.Fit)) return Move(at);
        changed = PixelArea.Empty;
        if (brush.Tool == SurfaceTool.Fill) FillPatch(at);
        else if (brush.Tool == SurfaceTool.Everywhere) CoverAll();
        else FitTiles();
        return changed;
    }

    /// <summary>Goes on to a place; the pixels that changed.</summary>
    public PixelArea Move(Vector2 to)
    {
        changed = PixelArea.Empty;
        if (brush.Tool is SurfaceTool.Fill or SurfaceTool.Everywhere or SurfaceTool.Fit) return changed; // done with the click
        int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(last, to) / MathF.Max(mask.Resolution, brush.Radius * 0.25f)), 1, 400);
        for (int k = 1; k <= steps; k++) Dab(Vector2.Lerp(last, to, k / (float)steps));
        last = to;
        return changed;
    }

    /// <summary>
    /// Paints a strip along a line, and gives back what an earlier strip covered where this one does not.
    /// </summary>
    /// <param name="reach">Half the width of the strip.</param>
    /// <param name="earlier">The pixels of the earlier strip with what was there before it, and the surface it was painted with.</param>
    /// <returns>The pixels of this strip with what was there before both.</returns>
    public Dictionary<int, byte> Strip(IReadOnlyList<Vector2> line, float reach, IReadOnlyDictionary<int, byte> earlier, int earlierSurface)
    {
        var wanted = new HashSet<int>();
        float soft = MathF.Max(0.5f, brush.SoftEdge * 2);
        for (int i = 1; i < line.Count; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            var (x0, y0) = mask.PixelAt(MathF.Max(0, MathF.Min(a.X, b.X) - reach - soft), MathF.Max(a.Y, b.Y) + reach + soft);
            var (x1, y1) = mask.PixelAt(MathF.Max(a.X, b.X) + reach + soft, MathF.Max(0, MathF.Min(a.Y, b.Y) - reach - soft));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (wanted.Contains(x + y * mask.Size)) continue;
                    var (wx, wz) = mask.WorldAt(x, y);
                    float share = 1 - (MathF.Sqrt(RoadNetwork.DistanceSquared(new(wx, wz), a, b)) - reach) / soft;
                    if (share >= 1 || share > 0 && Patch(wx, wz) < share) wanted.Add(x + y * mask.Size);
                }
        }
        foreach (var (p, was) in earlier)
            if (!wanted.Contains(p) && mask[p % mask.Size, p / mask.Size] == earlierSurface) Put(p % mask.Size, p / mask.Size, was);
        var made = new Dictionary<int, byte>();
        if (line.Count < 2) return made;
        foreach (int p in wanted.Order())
        {
            var (x, y) = (p % mask.Size, p / mask.Size);
            byte was = earlier.TryGetValue(p, out var known) ? known : mask[x, y];
            if (mask[x, y] != brush.Surface) Put(x, y, brush.Surface);
            if (mask[x, y] == brush.Surface && was != brush.Surface) made[p] = was;
        }
        return made;
    }

    /// <summary>Covers the inside of an outline.</summary>
    /// <param name="uneven">Metres by which the edge may leave it.</param>
    /// <param name="held">Pixels to leave as they are.</param>
    public PixelArea Cover(Vector2[] outline, float uneven, IReadOnlySet<int> held)
    {
        changed = PixelArea.Empty;
        if (outline.Length < 3) return changed;
        var (lo, hi) = (outline.Aggregate(Vector2.Min), outline.Aggregate(Vector2.Max));
        if (hi.X + uneven < 0 || hi.Y + uneven < 0 || lo.X - uneven > mask.Size * mask.Resolution || lo.Y - uneven > mask.Size * mask.Resolution) return changed;
        var (x0, y0) = mask.PixelAt(MathF.Max(0, lo.X - uneven), hi.Y + uneven);
        var (x1, y1) = mask.PixelAt(hi.X + uneven, MathF.Max(0, lo.Y - uneven));
        int width = x1 - x0 + 1;
        var (left, top) = mask.WorldAt(x0, y0);
        var inside = Areas.AreaRaster.Inside(outline, left, top, mask.Resolution, -mask.Resolution, width, y1 - y0 + 1, MathF.Max(mask.Resolution, uneven * 1.2f));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float d = inside[x - x0 + (y - y0) * width];
                if (d <= -uneven || mask[x, y] == brush.Surface || held.Contains(x + y * mask.Size)) continue;
                var (wx, wz) = mask.WorldAt(x, y);
                if (uneven > 0 && d < uneven && d + Math.Clamp(HeightStroke.Bumps(wx / (uneven * 2.5f), wz / (uneven * 2.5f), brush.Seed + 40) * 1.6f, -1, 1) * uneven <= 0) continue;
                if ((brush.Cover >= 1 || Patch(wx, wz) < brush.Cover) && Allowed(x, y, wx, wz)) Put(x, y, brush.Surface);
            }
        return changed;
    }

    /// <summary>Covers the pixels of an area for which something holds, such as the bed of a river.</summary>
    /// <param name="inside">Metres from the edge at a place, above 0 inside. The edge frays by the soft edge of the brush, in metres.</param>
    /// <param name="held">Pixels to leave as they are.</param>
    public PixelArea Lay(Vector2 low, Vector2 high, Func<Vector2, float> inside, IReadOnlySet<int> held)
    {
        changed = PixelArea.Empty;
        float size = mask.Size * mask.Resolution, soft = MathF.Max(0.01f, brush.SoftEdge);
        if (high.X < 0 || high.Y < 0 || low.X > size || low.Y > size) return changed;
        var (x0, y0) = mask.PixelAt(MathF.Max(0, low.X), high.Y);
        var (x1, y1) = mask.PixelAt(high.X, MathF.Max(0, low.Y));
        var hits = new List<int>[y1 - y0 + 1];
        Parallel.For(0, hits.Length, j =>
        {
            var row = hits[j] = [];
            for (int x = x0; x <= x1; x++)
            {
                var (wx, wz) = mask.WorldAt(x, y0 + j);
                float d = inside(new(wx, wz));
                if (d > -soft && (d >= soft || Patch(wx, wz) < (d / soft + 1) / 2)) row.Add(x);
            }
        });
        for (int j = 0; j < hits.Length; j++)
            foreach (int x in hits[j]) if (mask[x, y0 + j] != brush.Surface && !held.Contains(x + (y0 + j) * mask.Size)) Put(x, y0 + j, brush.Surface);
        return changed;
    }

    /// <summary>Gives back what lay under a filled area before it. What was painted there since stays.</summary>
    /// <param name="held">Takes the pixels that were painted since: areas below this one leave them too.</param>
    public PixelArea GiveBack(Areas.AreaPaint paint, HashSet<int> held)
    {
        changed = PixelArea.Empty;
        foreach (var (t, (was, now)) in paint.Blocks)
        {
            int left = t % columns * N, top = t / columns * N;
            for (int i = 0; i < was.Length; i++)
            {
                if (now[i] == SavedMask.Nothing) continue;
                int x = left + i % N, y = top + i / N, p = x + y * mask.Size;
                if (held.Contains(p)) continue;
                if (mask[x, y] == now[i]) Write(x, y, was[i]);
                else held.Add(p);
            }
        }
        return changed;
    }

    /// <summary>The step for the history, or null when nothing changed. The mask is as after it already.</summary>
    public ChangeSurfaces? Finish()
    {
        var tiles = new List<(int Tile, byte[] Before, byte[] After)>();
        foreach (var (t, was) in before)
        {
            var now = Copy(t);
            if (!now.AsSpan().SequenceEqual(was)) tiles.Add((t, was, now));
        }
        return tiles.Count == 0 ? null : new ChangeSurfaces(brush.Tool switch { SurfaceTool.Blend => Tr("Blend surfaces"), SurfaceTool.Roads => Tr("Paint along roads"), SurfaceTool.Restore => Tr("Restore imported surfaces"), SurfaceTool.Fit => Tr("Fit tiles to six surfaces"), SurfaceTool.Fill or SurfaceTool.Area => Tr("Fill with ") + mask.Surfaces[brush.Surface].Name, _ => Tr("Paint ") + mask.Surfaces[brush.Surface].Name }, tiles);
    }

    private void Dab(Vector2 at)
    {
        float r = brush.Radius, inner = 1 - Math.Clamp(brush.SoftEdge, 0, 1);
        var (x0, y0) = mask.PixelAt(MathF.Max(0, at.X - r), at.Y + r);
        var (x1, y1) = mask.PixelAt(at.X + r, MathF.Max(0, at.Y - r));
        var roads = brush.Tool == SurfaceTool.Roads ? world.Roads?.Near(at.X, at.Y, r + brush.Beside + 10) ?? [] : null;
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var (wx, wz) = mask.WorldAt(x, y);
                float d = Vector2.Distance(at, new(wx, wz)) / r;
                if (d >= 1) continue;
                float share = d <= inner ? 1 : (1 - d) / (1 - inner);
                if (roads is not null)
                {
                    float beside = float.MaxValue;
                    foreach (var (a, b, half) in roads) beside = MathF.Min(beside, MathF.Sqrt(RoadNetwork.DistanceSquared(new(wx, wz), a, b)) - half);
                    share = MathF.Min(share, 1 - (beside - brush.Beside) / MathF.Max(0.5f, brush.Beside * brush.SoftEdge * 2));
                }
                if (share <= 0) continue;
                byte s = brush.Surface;
                if (brush.Tool == SurfaceTool.Restore)
                {
                    s = mask.Imported(x, y);
                    if (share < 1 && Patch(wx, wz) >= share) continue;
                }
                else if (brush.Tool == SurfaceTool.Blend)
                {
                    float reach = brush.Grain * share;
                    var (sx, sy) = mask.PixelAt(wx + Wave(wx, wz, 7) * reach, wz + Wave(wx, wz, 77) * reach);
                    s = Before(sx, sy);
                }
                else if (share * brush.Cover < 1 && Patch(wx, wz) >= share * brush.Cover) continue;
                if (mask[x, y] != s && Allowed(x, y, wx, wz)) Put(x, y, s);
            }
    }

    private void FitTiles()
    {
        for (int t = 0; t < mask.Tiles.Count * mask.Tiles.Count; t++)
        {
            int c = t % mask.Tiles.Count, r = t / mask.Tiles.Count;
            if (brush.Tile is { } only && only != (c, r)) continue;
            while (mask.SurfacesIn(c, r) > SurfaceMask.MostPerTile)
                if (!MakeRoom(c, r, float.MaxValue)) { Full.Add((c, r)); break; }
        }
    }

    private void FillPatch(Vector2 at)
    {
        var (x, y) = mask.PixelAt(at.X, at.Y);
        byte from = mask[x, y];
        if (from == brush.Surface) return;
        int most = (int)MathF.Min(int.MaxValue / 2, brush.FillAtMost / (mask.Resolution * mask.Resolution));
        var seen = new HashSet<int> { x + y * mask.Size };
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out int p))
        {
            if (seen.Count > most) { TooLarge = true; return; }
            int px = p % mask.Size, py = p / mask.Size;
            foreach (var (nx, ny) in ((int, int)[])[(px - 1, py), (px + 1, py), (px, py - 1), (px, py + 1)])
                if (nx >= 0 && ny >= 0 && nx < mask.Size && ny < mask.Size && mask[nx, ny] == from && seen.Add(nx + ny * mask.Size)) queue.Enqueue(nx + ny * mask.Size);
        }
        foreach (int p in seen.Order())
        {
            var (wx, wz) = mask.WorldAt(p % mask.Size, p / mask.Size);
            if ((brush.Cover >= 1 || Patch(wx, wz) < brush.Cover) && mask[p % mask.Size, p / mask.Size] == from && Allowed(p % mask.Size, p / mask.Size, wx, wz)) Put(p % mask.Size, p / mask.Size, brush.Surface);
        }
    }

    private void CoverAll()
    {
        // Looking is most of the work and goes side by side; painting counts tiles and goes row by row.
        const int Rows = 256;
        for (int top = 0; top < mask.Size; top += Rows)
        {
            var hits = new List<int>[Math.Min(Rows, mask.Size - top)];
            Parallel.For(0, hits.Length, j =>
            {
                var row = hits[j] = [];
                for (int x = 0; x < mask.Size; x++)
                {
                    if (mask[x, top + j] == brush.Surface) continue;
                    var (wx, wz) = mask.WorldAt(x, top + j);
                    if (Allowed(x, top + j, wx, wz) && (brush.Cover >= 1 || Patch(wx, wz) < brush.Cover)) row.Add(x);
                }
            });
            for (int j = 0; j < hits.Length; j++) foreach (int x in hits[j]) Put(x, top + j, brush.Surface);
        }
    }

    private float Wave(float x, float z, int seed) => HeightStroke.Bumps(x / brush.Grain, z / brush.Grain, brush.Seed + seed) * 1.6f;

    /// <summary>0 to 1, evenly spread, in patches with grains at their edges.</summary>
    private float Patch(float x, float z)
    {
        float v = HeightStroke.Bumps(x / brush.Grain, z / brush.Grain, brush.Seed) * 2.3f;
        return 1 / (1 + MathF.Exp(-2.2f * v));
    }

    private bool Allowed(int x, int y, float wx, float wz)
    {
        if (brush.Over is { } over && !over.Contains(Before(x, y))) return false;
        if (brush.Height is not (<= -10_000, >= 10_000))
        {
            float h = world.Heights.SurfaceHeight(wx, wz);
            if (h < brush.Height.From || h > brush.Height.To) return false;
        }
        if (brush.Slope is not (<= 0, >= 90))
        {
            float steep = MathF.Acos(Math.Clamp(world.Heights.Normal(wx, wz).Y, -1, 1)) * 180 / MathF.PI;
            if (steep < brush.Slope.From || steep > brush.Slope.To) return false;
        }
        return true;
    }

    private void Put(int x, int y, byte s)
    {
        while (!mask.CanTake(x, y, s, out var full))
            if (Full.Contains(full) || !MakeRoom(full.Column, full.Row, brush.GiveWay)) { Full.Add(full); return; }
        Write(x, y, s);
    }

    /// <summary>Takes the rarest surface out of a full tile: what lies next to it grows over it.</summary>
    private bool MakeRoom(int column, int row, float most)
    {
        var counts = mask.CountsOf(column, row);
        int rare = -1;
        for (int s = 0; s < counts.Length; s++)
            if (counts[s] > 0 && (rare < 0 || counts[s] < counts[rare])) rare = s;
        int had = counts[rare];
        if (had * mask.Resolution * mask.Resolution > most) return false;
        var a = mask.AreaOf(column, row);
        for (int y = a.Y0; y <= a.Y1; y++)
            for (int x = a.X0; x <= a.X1; x++)
                if (mask[x, y] == rare) Write(x, y, Neighbour(x, y, (byte)rare));
        int left = mask.CountsOf(column, row)[rare];
        if (left < had) Gone.Add((column, row, (byte)rare, had - left));
        return left == 0; // else its neighbours are full as well
    }

    /// <summary>The nearest other surface that every tile here has room for.</summary>
    private byte Neighbour(int x, int y, byte not)
    {
        for (int r = 1; r < mask.Tiles.TileSizePx; r++)
            for (int k = -r; k <= r; k++)
                foreach (var (dx, dy) in ((int, int)[])[(k, -r), (k, r), (-r, k), (r, k)])
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= mask.Size || ny >= mask.Size) continue;
                    byte s = mask[nx, ny];
                    if (s != not && mask.CanTake(x, y, s, out _)) return s;
                }
        return not;
    }

    private byte Before(int x, int y) => before.TryGetValue(x / N + y / N * columns, out var t) ? t[x % N + y % N * N] : mask[x, y];

    private void Write(int x, int y, byte s)
    {
        int t = x / N + y / N * columns;
        if (!before.ContainsKey(t)) before[t] = Copy(t);
        mask.Set(x, y, s);
        changed = changed.With(new(x, y, x, y));
    }

    private byte[] Copy(int t) => mask.CopyBlock(t);
}

/// <summary>The list of surfaces changed: one was added, or has another colour or picture. The pixels stay.</summary>
public sealed class ChangeSurfaceList(string name, IReadOnlyList<GroundSurface> before, IReadOnlyList<GroundSurface> after) : IEdit
{
    public string Name { get; } = name;
    public ObjectChange Apply(TerrainWorld world) => Put(world, after);
    public ObjectChange Revert(TerrainWorld world) => Put(world, before);

    private static ObjectChange Put(TerrainWorld world, IReadOnlyList<GroundSurface> list)
    {
        var mask = world.Mask ?? throw new InvalidOperationException(Tr("The terrain has no surface mask."));
        mask.Surfaces.Clear();
        mask.Surfaces.AddRange(list);
        return new ObjectChange([], Surface: PixelArea.Empty);
    }
}

/// <summary>Another mask was imported below what was painted by hand.</summary>
public sealed class ReplaceMask(SurfaceMask before, SurfaceMask after) : IEdit
{
    public string Name => Tr("Import mask");
    public ObjectChange Apply(TerrainWorld world) => Put(world, after);
    public ObjectChange Revert(TerrainWorld world) => Put(world, before);

    private static ObjectChange Put(TerrainWorld world, SurfaceMask mask)
    {
        world.Mask = mask;
        return new ObjectChange([], Surface: PixelArea.Empty);
    }
}

/// <summary>Surfaces were painted: the pixels of the touched parts of the mask before and after.</summary>
public sealed class ChangeSurfaces(string name, IReadOnlyList<(int Tile, byte[] Before, byte[] After)> tiles) : IEdit
{
    public string Name { get; } = name;

    public ObjectChange Apply(TerrainWorld world) => Write(world, after: true);
    public ObjectChange Revert(TerrainWorld world) => Write(world, after: false);

    /// <summary>Pixels that have another surface.</summary>
    public int Pixels => tiles.Sum(t => { int n = 0; for (int i = 0; i < t.Before.Length; i++) if (t.Before[i] != t.After[i]) n++; return n; });

    /// <summary>The blocks of the mask it touches, with their pixels before and after.</summary>
    public IReadOnlyList<(int Tile, byte[] Before, byte[] After)> Tiles => tiles;

    private ObjectChange Write(TerrainWorld world, bool after)
    {
        const int N = SurfaceStroke.N;
        var mask = world.Mask ?? throw new InvalidOperationException(Tr("The terrain has no surface mask."));
        int columns = (mask.Size + N - 1) / N;
        var area = PixelArea.Empty;
        foreach (var (t, was, now) in tiles)
        {
            var from = after ? now : was;
            int x = t % columns * N, y = t / columns * N, x1 = Math.Min(mask.Size, x + N), y1 = Math.Min(mask.Size, y + N);
            for (int j = y; j < y1; j++)
                for (int i = x; i < x1; i++) mask.Set(i, j, from[i - x + (j - y) * N]);
            area = area.With(new(x, y, x1 - 1, y1 - 1));
        }
        return new ObjectChange([], Surface: area);
    }
}
