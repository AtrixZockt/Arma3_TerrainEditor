using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// A brush stroke on the terrain's satellite picture. The picture on screen also shows the colours of painted surfaces, which
/// the tiles do not hold yet: the brush reads what is seen, and where it paints, its own colour counts from then on.
/// </summary>
public sealed class PicturePainting(TerrainWorld world, SurfaceMask mask, PictureSources from, PictureBrush brush)
{
    private const int N = PixelSheet.Block, M = SurfaceMask.Block;
    private readonly PictureStroke stroke = new(world, from, brush);
    private readonly int columns = (from.Size + N - 1) / N, maskColumns = (from.Size + M - 1) / M;
    private readonly Dictionary<int, byte[]> made = [];
    private readonly Dictionary<int, byte[]> shown = [];
    private readonly Dictionary<int, byte[]?> shownBefore = [];

    public PictureTool Tool => brush.Tool;

    /// <summary>All pixels the stroke may have changed.</summary>
    public PixelArea Area { get; private set; } = PixelArea.Empty;

    public PixelArea Begin(Vector2 at) => Take(stroke.Begin(at));
    public PixelArea Move(Vector2 to) => Take(stroke.Move(to));

    /// <summary>A block as it is now, R, G, B; null when the stroke did not reach it.</summary>
    public byte[]? Block(int block) => made.GetValueOrDefault(block);

    private PixelArea Take(PixelArea area)
    {
        if (area.IsEmpty) return area;
        Area = Area.With(area);
        foreach (var (block, now) in stroke.Blocks)
        {
            int left = block % columns * N, top = block / columns * N;
            int x0 = Math.Max(area.X0, left), x1 = Math.Min(area.X1, left + N - 1), y0 = Math.Max(area.Y0, top), y1 = Math.Min(area.Y1, top + N - 1);
            if (x1 < x0 || y1 < y0) continue;
            if (!made.TryGetValue(block, out var to)) made[block] = to = (byte[])from.Raw(block).Clone();
            var was = stroke.Before(block);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int i = (x - left + (y - top) * N) * 3;
                    if (now[i] == was[i] && now[i + 1] == was[i + 1] && now[i + 2] == was[i + 2]) continue;
                    (to[i], to[i + 1], to[i + 2]) = (now[i], now[i + 1], now[i + 2]);
                    if (mask[x, y] is var s && s != mask.Shown(x, y)) Show(x, y, s);
                }
        }
        return area;
    }

    /// <summary>The picture has its final colour here, whatever surface was painted.</summary>
    private void Show(int x, int y, byte surface)
    {
        int block = x / M + y / M * maskColumns;
        if (!shown.TryGetValue(block, out var own))
        {
            // The array that is there belongs to steps of the undo list, too.
            var old = shownBefore[block] = mask.ShownIn([block])[block];
            own = new byte[M * M];
            if (old is null) Array.Fill(own, SavedMask.Nothing);
            else old.CopyTo(own, 0);
            shown[block] = own;
            mask.SetShown(new Dictionary<int, byte[]?> { [block] = own });
        }
        own[x % M + y % M * M] = surface == mask.Imported(x, y) ? SavedMask.Nothing : surface;
    }

    /// <summary>What was painted as a step to undo, already in the terrain; null when nothing changed.</summary>
    /// <param name="store">Any sheet of this terrain's size: the step keeps its pixels in the same temporary file.</param>
    public PaintPicture? Finish(string name, PixelSheet store)
    {
        var changed = stroke.Finish();
        if (changed.Count == 0) return null;
        // Undo puts whole blocks back as they are without the colours of painted surfaces, so it has to know for all of a block
        // which of those colours the tiles held: they may be written in between.
        var around = changed.SelectMany(c => MaskBlocks(c.Block)).Union(shown.Keys).ToList();
        var after = mask.ShownIn(around);
        var old = around.ToDictionary(b => b, b => shownBefore.TryGetValue(b, out var was) ? was : after[b]);
        var edit = new PaintPicture(name, world.NewSatellite ?? throw new InvalidOperationException(Tr("The terrain has no satellite picture to paint on.")), store,
            [.. changed.Select(c => (c.Block, from.Raw(c.Block), made[c.Block], c.Before, c.After))], old, after);
        edit.Apply(world);
        return edit;
    }

    private IEnumerable<int> MaskBlocks(int block)
    {
        const int k = N / M;
        for (int y = block / columns * k; y < Math.Min(maskColumns, (block / columns + 1) * k); y++)
            for (int x = block % columns * k; x < Math.Min(maskColumns, (block % columns + 1) * k); x++)
                yield return x + y * maskColumns;
    }

    /// <summary>As if it had not begun: the mask is as before, and the blocks have to be read anew.</summary>
    public void Cancel() => mask.SetShown(shownBefore);
}

/// <summary>What one stroke painted on the satellite picture.</summary>
public sealed class PaintPicture : IEdit
{
    private readonly PixelSheet before, after, under;
    private readonly HashSet<int> inTiles; // blocks that only the terrain's tiles held
    private readonly int written;
    private readonly Dictionary<int, int> painted = [], paintedBefore = [];
    private readonly IReadOnlyDictionary<int, byte[]?> shownBefore, shownAfter;

    internal PaintPicture(string name, NewSatellite now, PixelSheet store, IReadOnlyList<(int Block, byte[] Raw, byte[] After, byte[] Seen, byte[] SeenAfter)> blocks,
        IReadOnlyDictionary<int, byte[]?> shownBefore, IReadOnlyDictionary<int, byte[]?> shownAfter)
    {
        Name = name;
        (before, after, under) = (store.Another(), store.Another(), store.Another());
        (this.shownBefore, this.shownAfter) = (shownBefore, shownAfter);
        written = now.Written;
        inTiles = [.. blocks.Where(b => now.Sheet?.Has(b.Block) != true).Select(b => b.Block)];
        foreach (var (block, raw, made, seen, seenAfter) in blocks)
        {
            before.Put(block, raw);
            after.Put(block, made);
            var first = now.Under?.Get(block);
            if (first is null) under.Put(block, first = seen);
            paintedBefore[block] = now.Painted.GetValueOrDefault(block);
            painted[block] = Different(seenAfter, first);
        }
        Changed = blocks.Sum(b => Different(b.SeenAfter, b.Seen));
    }

    public string Name { get; }

    /// <summary>How many pixels look different.</summary>
    public int Changed { get; }

    /// <summary>The blocks they are in.</summary>
    public IReadOnlyCollection<int> Blocks => (IReadOnlyCollection<int>)after.Blocks;

    private static int Different(byte[] a, byte[] b)
    {
        int n = 0;
        for (int i = 0; i < a.Length; i += 3) if (a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2]) n++;
        return n;
    }

    public ObjectChange Apply(TerrainWorld world)
    {
        var now = world.NewSatellite!;
        now.Sheet = now.Sheet is { } sheet ? after.Over(sheet) : after;
        if (under.Blocks.Count > 0) now.Under = now.Under is { } old ? old.Over(under) : under;
        return Put(world, now, painted, shownAfter);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        var now = world.NewSatellite!;
        var sheet = now.Sheet is { } s ? before.Over(s) : before;
        // What the tiles still hold need not be written again.
        if (now.Written == written) sheet = sheet.Without(inTiles);
        now.Sheet = sheet.Blocks.Count > 0 ? sheet : null;
        if (now.Under is { } u && under.Blocks.Count > 0) now.Under = u.Without(under.Blocks) is { Blocks.Count: > 0 } left ? left : null;
        return Put(world, now, paintedBefore, shownBefore);
    }

    private ObjectChange Put(TerrainWorld world, NewSatellite now, Dictionary<int, int> counts, IReadOnlyDictionary<int, byte[]?> shown)
    {
        var all = new Dictionary<int, int>(now.Painted);
        foreach (var (block, n) in counts) if (n > 0) all[block] = n; else all.Remove(block);
        now.Painted = all;
        world.Mask?.SetShown(shown);
        return new ObjectChange([], Picture: Blocks);
    }
}
