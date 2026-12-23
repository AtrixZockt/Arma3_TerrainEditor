namespace DiGii.TerrainStudio.Terrain;

/// <summary>A kind of ground: grass, rock, sand. The game takes its look, its sound and the plants on it from the material.</summary>
/// <param name="Red">Its colour in the mask, with Green and Blue.</param>
/// <param name="Own">Added or changed here: the terrain's layers.cfg does not have it like this.</param>
public sealed record GroundSurface(string Name, string? Material = null, string? Texture = null, byte Red = 128, byte Green = 128, byte Blue = 128, bool Own = false);

/// <summary>
/// What a project keeps of the mask: what was painted, and the imported mask only when it cannot be read again from the
/// terrain's own tiles. Becomes a <see cref="SurfaceMask"/> once those are read.
/// </summary>
/// <param name="Surfaces">All surfaces; the painted pixels index them.</param>
/// <param name="Pixels">The imported mask, or null when it comes from the tiles.</param>
/// <param name="Painted">By block: the surface where something was painted by hand, else <see cref="Nothing"/>.</param>
public sealed record SavedMask(int Size, float Resolution, TileLayout Tiles, IReadOnlyList<GroundSurface> Surfaces, string? Source, byte[]? Pixels, IReadOnlyDictionary<int, byte[]> Painted)
{
    public const byte Nothing = 255;
}

/// <summary>Pixels of the mask, both ends included; rows count from the north.</summary>
public readonly record struct PixelArea(int X0, int Y0, int X1, int Y1)
{
    public static readonly PixelArea Empty = new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);
    public bool IsEmpty => X1 < X0 || Y1 < Y0;
    public PixelArea With(PixelArea o) => o.IsEmpty ? this : IsEmpty ? o : new(Math.Min(X0, o.X0), Math.Min(Y0, o.Y0), Math.Max(X1, o.X1), Math.Max(Y1, o.Y1));
}

/// <summary>
/// Which surface lies where: one byte per pixel of the satellite picture, row 0 in the north, as Terrain Builder's mask.
/// Arma draws at most <see cref="MostPerTile"/> surfaces in a tile of that picture, so the mask counts them as it changes.
/// </summary>
public sealed class SurfaceMask
{
    public const int MostPerTile = 6, MostSurfaces = 64;

    /// <summary>Where the imported mask came from, to show; null when it was made here.</summary>
    public string? Source { get; init; }

    /// <summary>It was put together from the terrain's own tiles, so a project need not keep it.</summary>
    public bool FromTiles { get; init; }

    private readonly int[] counts; // by tile, then by surface

    public SurfaceMask(int size, float resolution, TileLayout tiles, IEnumerable<GroundSurface> surfaces, byte[]? pixels = null)
    {
        (Size, Resolution, Tiles) = (size, resolution, tiles);
        Surfaces = [.. surfaces];
        if (Surfaces.Count is 0 or > MostSurfaces) throw new ArgumentException($"A mask holds 1 to {MostSurfaces} surfaces, not {Surfaces.Count}.", nameof(surfaces));
        Pixels = pixels ?? new byte[size * size];
        if (Pixels.Length != size * size) throw new ArgumentException($"Expected {size} x {size} pixels, got {Pixels.Length}.", nameof(pixels));
        counts = new int[tiles.Count * tiles.Count * MostSurfaces];
        Count();
    }

    /// <summary>Pixels per side.</summary>
    public int Size { get; }

    /// <summary>Metres per pixel.</summary>
    public float Resolution { get; }
    public TileLayout Tiles { get; }
    public List<GroundSurface> Surfaces { get; }

    /// <summary>Index into <see cref="Surfaces"/> per pixel. Write with <see cref="Set"/>, or call <see cref="Count"/> after.</summary>
    public byte[] Pixels { get; }

    public byte this[int x, int y] => Pixels[x + y * Size];

    /// <summary>Pixels per side of the blocks in which the mask remembers what was imported.</summary>
    public const int Block = 64;

    // What was imported, only for the blocks that were painted on.
    private readonly Dictionary<int, byte[]> imported = [];
    private int Blocks => (Size + Block - 1) / Block;

    /// <summary>The surface a pixel had before anything was painted by hand.</summary>
    public byte Imported(int x, int y) => imported.TryGetValue(x / Block + y / Block * Blocks, out var b) ? b[x % Block + y % Block * Block] : this[x, y];

    /// <summary>The parts of the mask that were painted on.</summary>
    public IEnumerable<PixelArea> PaintedBlocks => imported.Keys.Select(b => new PixelArea(b % Blocks * Block, b / Blocks * Block, Math.Min(Size, (b % Blocks + 1) * Block) - 1, Math.Min(Size, (b / Blocks + 1) * Block) - 1));

    /// <summary>Pixels that differ from what was imported.</summary>
    public long Painted()
    {
        long n = 0;
        foreach (var a in PaintedBlocks)
            for (int y = a.Y0; y <= a.Y1; y++)
                for (int x = a.X0; x <= a.X1; x++) if (Imported(x, y) != this[x, y]) n++;
        return n;
    }

    /// <summary>A copy to write or work on while painting goes on.</summary>
    public SurfaceMask Copy() => new(this);

    private SurfaceMask(SurfaceMask of)
    {
        (Size, Resolution, Tiles, Source, FromTiles) = (of.Size, of.Resolution, of.Tiles, of.Source, of.FromTiles);
        Surfaces = [.. of.Surfaces];
        Pixels = (byte[])of.Pixels.Clone();
        counts = (int[])of.counts.Clone();
        foreach (var (block, was) in of.imported) imported[block] = was; // these are never written again
    }

    /// <summary>Another mask below what was painted by hand, which stays.</summary>
    public SurfaceMask Over(byte[] pixels, string? source)
    {
        var made = new SurfaceMask(Size, Resolution, Tiles, Surfaces, pixels) { Source = source };
        made.Paint(Saved().Painted);
        return made;
    }

    /// <summary>What a project keeps of it.</summary>
    public SavedMask Saved()
    {
        var painted = new Dictionary<int, byte[]>();
        foreach (var (block, was) in imported)
        {
            var now = CopyBlock(block);
            bool any = false;
            for (int i = 0; i < now.Length; i++)
                if (now[i] == was[i]) now[i] = SavedMask.Nothing;
                else any = true;
            if (any) painted[block] = now;
        }
        byte[]? pixels = null;
        if (!FromTiles)
        {
            pixels = (byte[])Pixels.Clone();
            foreach (var (block, was) in imported) Put(pixels, block, was);
        }
        return new(Size, Resolution, Tiles, [.. Surfaces], Source, pixels, painted);
    }

    /// <summary>There is something a project has to keep.</summary>
    public bool NeedsSaving => !FromTiles || Surfaces.Any(s => s.Own) || Painted() > 0;

    /// <summary>
    /// Brings back what a project kept. Its surfaces are found by their names, the ones missing here are added; painting made
    /// on tiles of another resolution is laid on by its place in the world.
    /// </summary>
    public void Take(SavedMask saved)
    {
        var to = new byte[saved.Surfaces.Count];
        for (int s = 0; s < to.Length; s++)
        {
            var of = saved.Surfaces[s];
            int at = Surfaces.FindIndex(x => string.Equals(x.Name, of.Name, StringComparison.OrdinalIgnoreCase));
            if (at < 0 && Surfaces.Count < MostSurfaces) { Surfaces.Add(of); at = Surfaces.Count - 1; }
            else if (at >= 0 && of.Own) Surfaces[at] = of;
            to[s] = at < 0 ? SavedMask.Nothing : (byte)at;
        }
        if (saved.Size == Size)
        {
            Paint(saved.Painted.ToDictionary(p => p.Key, p => Array.ConvertAll(p.Value, v => v < to.Length ? to[v] : SavedMask.Nothing)));
            return;
        }
        int blocks = (saved.Size + Block - 1) / Block;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int sx = (int)((x + 0.5) * saved.Size / Size), sy = (int)((y + 0.5) * saved.Size / Size);
                if (saved.Painted.TryGetValue(sx / Block + sy / Block * blocks, out var b) && b[sx % Block + sy % Block * Block] is var v && v < to.Length && to[v] != SavedMask.Nothing) Set(x, y, to[v]);
            }
    }

    private void Paint(IReadOnlyDictionary<int, byte[]> painted)
    {
        foreach (var (block, now) in painted)
        {
            int x = block % Blocks * Block, y = block / Blocks * Block;
            for (int j = 0; j < Block && y + j < Size; j++)
                for (int i = 0; i < Block && x + i < Size; i++)
                    if (now[i + j * Block] is var s && s < Surfaces.Count) Set(x + i, y + j, s);
        }
    }

    private void Put(byte[] pixels, int block, byte[] from)
    {
        int x = block % Blocks * Block, y = block / Blocks * Block, width = Math.Min(Block, Size - x);
        for (int j = 0; j < Block && y + j < Size; j++) from.AsSpan(j * Block, width).CopyTo(pixels.AsSpan(x + (y + j) * Size));
    }

    /// <summary>The tile whose middle part holds a pixel; the overlaps are shared out between the neighbours.</summary>
    public (int Column, int Row) TileOf(int x, int y) => (Math.Min(Tiles.Count - 1, x / Tiles.StepPx), Math.Min(Tiles.Count - 1, y / Tiles.StepPx));

    /// <summary>The pixels of one block, row by row, <see cref="Block"/> wide.</summary>
    public byte[] CopyBlock(int block)
    {
        var made = new byte[Block * Block];
        int x = block % Blocks * Block, y = block / Blocks * Block, width = Math.Min(Block, Size - x);
        for (int j = 0; j < Block && y + j < Size; j++) Pixels.AsSpan(x + (y + j) * Size, width).CopyTo(made.AsSpan(j * Block));
        return made;
    }

    public (int X, int Y) PixelAt(float x, float z) => (Math.Clamp((int)(x / Resolution), 0, Size - 1), Math.Clamp(Size - 1 - (int)MathF.Floor(z / Resolution), 0, Size - 1));

    /// <summary>The middle of a pixel in the world.</summary>
    public (float X, float Z) WorldAt(int x, int y) => ((x + 0.5f) * Resolution, (Size - y - 0.5f) * Resolution);

    /// <summary>The pixels a tile covers, its overlap with the neighbours included.</summary>
    public PixelArea AreaOf(int column, int row)
    {
        int x = column * Tiles.StepPx - Tiles.OverlapPx / 2, y = row * Tiles.StepPx - Tiles.OverlapPx / 2;
        return new(Math.Max(0, x), Math.Max(0, y), Math.Min(Size, x + Tiles.TileSizePx) - 1, Math.Min(Size, y + Tiles.TileSizePx) - 1);
    }

    /// <summary>The tiles along one side that hold a pixel: one, or two where they overlap.</summary>
    public (int From, int To) TilesAt(int p)
    {
        int shifted = p + Tiles.OverlapPx / 2, last = Math.Min(Tiles.Count - 1, shifted / Tiles.StepPx);
        return (last > 0 && shifted - (last - 1) * Tiles.StepPx < Tiles.TileSizePx ? last - 1 : last, last);
    }

    /// <summary>Pixels of each surface in a tile.</summary>
    public ReadOnlySpan<int> CountsOf(int column, int row) => counts.AsSpan((column + row * Tiles.Count) * MostSurfaces, MostSurfaces);

    public int SurfacesIn(int column, int row)
    {
        int n = 0;
        foreach (int c in CountsOf(column, row)) if (c > 0) n++;
        return n;
    }

    public void Set(int x, int y, byte surface)
    {
        ref byte p = ref Pixels[x + y * Size];
        if (p == surface) return;
        int block = x / Block + y / Block * Blocks;
        if (!imported.ContainsKey(block)) imported[block] = CopyBlock(block);
        var (c0, c1) = TilesAt(x);
        var (r0, r1) = TilesAt(y);
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                int t = (c + r * Tiles.Count) * MostSurfaces;
                counts[t + p]--;
                counts[t + surface]++;
            }
        p = surface;
    }

    /// <summary>Whether a pixel may take a surface: every tile it lies in has it already, or has room for one more.</summary>
    public bool CanTake(int x, int y, byte surface, out (int Column, int Row) full)
    {
        var (c0, c1) = TilesAt(x);
        var (r0, r1) = TilesAt(y);
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
                if (CountsOf(c, r)[surface] == 0 && SurfacesIn(c, r) >= MostPerTile) { full = (c, r); return false; }
        full = default;
        return true;
    }

    /// <summary>Counts the surfaces of every tile anew.</summary>
    public void Count()
    {
        Array.Clear(counts);
        Parallel.For(0, Tiles.Count * Tiles.Count, t =>
        {
            var a = AreaOf(t % Tiles.Count, t / Tiles.Count);
            var of = counts.AsSpan(t * MostSurfaces, MostSurfaces);
            for (int y = a.Y0; y <= a.Y1; y++)
                foreach (byte s in Pixels.AsSpan(a.X0 + y * Size, a.X1 - a.X0 + 1))
                    if (s < MostSurfaces) of[s]++;
        });
    }

    /// <summary>Pixels of each surface on the whole terrain.</summary>
    public long[] Totals()
    {
        var all = new long[MostSurfaces];
        var gate = new object();
        Parallel.For(0, Size, () => new long[256], (y, _, mine) => { foreach (byte s in Pixels.AsSpan(y * Size, Size)) mine[s]++; return mine; },
            mine => { lock (gate) for (int s = 0; s < all.Length; s++) all[s] += mine[s]; });
        return all;
    }
}
