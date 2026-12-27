using System.Collections.Concurrent;
using System.IO.Compression;
using Microsoft.Win32.SafeHandles;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// A large colour picture in blocks of <see cref="Block"/> x <see cref="Block"/> pixels, row 0 on top. The blocks lie packed,
/// without loss, in a temporary file that goes when nobody uses the picture any longer: a satellite picture of 20,000 pixels a
/// side is 1.2 GB. Blocks may be missing; a block that is there is never changed.
/// </summary>
public sealed class PixelSheet
{
    public const int Block = 256;
    private const int Bytes = Block * Block * 3;

    private readonly record struct Stored(Store In, long At, int Length);
    private readonly ConcurrentDictionary<int, Stored> blocks = new();
    private Store? own;

    public PixelSheet(int width, int height)
    {
        if (width < 1 || height < 1) throw new ArgumentException($"A picture of {width} x {height} pixels.");
        (Width, Height) = (width, height);
    }

    public int Width { get; }
    public int Height { get; }
    public int Columns => (Width + Block - 1) / Block;
    public int Rows => (Height + Block - 1) / Block;

    /// <summary>The blocks that are there, as column + row * <see cref="Columns"/>.</summary>
    public ICollection<int> Blocks => blocks.Keys;
    public bool IsWhole => blocks.Count == Columns * Rows;

    /// <summary>Puts a block of R, G, B pixels; what lies beyond the picture's edge does not matter. From several threads at once.</summary>
    public void Put(int block, byte[] rgb)
    {
        if (rgb.Length != Bytes) throw new ArgumentException($"A block has {Bytes} bytes, not {rgb.Length}.", nameof(rgb));
        var rows = new byte[Bytes];
        rgb.AsSpan(0, Block * 3).CopyTo(rows);
        for (int i = Block * 3; i < Bytes; i++) rows[i] = (byte)(rgb[i] - rgb[i - Block * 3]);
        var packed = new MemoryStream(Bytes / 2);
        using (var z = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(rows);
        PutPacked(block, packed.GetBuffer().AsSpan(0, (int)packed.Length));
    }

    /// <summary>The R, G, B pixels of a block; null when it is missing.</summary>
    public byte[]? Get(int block)
    {
        if (Packed(block) is not { } packed) return null;
        var rgb = new byte[Bytes];
        using (var z = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress)) z.ReadExactly(rgb);
        for (int i = Block * 3; i < Bytes; i++) rgb[i] += rgb[i - Block * 3];
        return rgb;
    }

    /// <summary>A block as it is stored, for a project file.</summary>
    public byte[]? Packed(int block) => blocks.TryGetValue(block, out var s) ? s.In.Read(s.At, s.Length) : null;

    public void PutPacked(int block, ReadOnlySpan<byte> packed)
    {
        if ((uint)block >= (uint)(Columns * Rows)) throw new ArgumentOutOfRangeException(nameof(block));
        if (own is null) Interlocked.CompareExchange(ref own, new Store(), null);
        blocks[block] = new(own, own.Write(packed), packed.Length);
    }

    /// <summary>This picture with the blocks it has not taken from another one of the same size.</summary>
    public PixelSheet Over(PixelSheet below)
    {
        if ((below.Width, below.Height) != (Width, Height)) throw new ArgumentException("The two pictures have different sizes.");
        var made = new PixelSheet(Width, Height);
        foreach (var (block, s) in below.blocks) made.blocks[block] = s;
        foreach (var (block, s) in blocks) made.blocks[block] = s;
        return made;
    }

    /// <summary>This picture without some of its blocks.</summary>
    public PixelSheet Without(IEnumerable<int> gone)
    {
        var made = new PixelSheet(Width, Height);
        foreach (var (block, s) in blocks) made.blocks[block] = s;
        foreach (int block in gone) made.blocks.TryRemove(block, out _);
        return made;
    }

    /// <summary>An empty picture of the same size that keeps its blocks in the same temporary file: for many small ones.</summary>
    public PixelSheet Another()
    {
        if (own is null) Interlocked.CompareExchange(ref own, new Store(), null);
        return new PixelSheet(Width, Height) { own = own };
    }

    public bool Has(int block) => blocks.ContainsKey(block);

    private (int X0, int Y0, int X1, int Y1) BlocksOf(int x, int y, int width, int height) =>
        (Math.Clamp(x, 0, Width - 1) / Block, Math.Clamp(y, 0, Height - 1) / Block, Math.Clamp(x + width - 1, 0, Width - 1) / Block, Math.Clamp(y + height - 1, 0, Height - 1) / Block);

    /// <summary>Whether any, or all, of an area is there. An area may reach beyond the edge.</summary>
    public bool Touches(int x, int y, int width, int height) => Count(x, y, width, height).There > 0;
    public bool Covers(int x, int y, int width, int height) => Count(x, y, width, height) is var (there, of) && there == of;

    private (int There, int Of) Count(int x, int y, int width, int height)
    {
        var (x0, y0, x1, y1) = BlocksOf(x, y, width, height);
        int n = 0;
        for (int by = y0; by <= y1; by++) for (int bx = x0; bx <= x1; bx++) if (blocks.ContainsKey(bx + by * Columns)) n++;
        return (n, (x1 - x0 + 1) * (y1 - y0 + 1));
    }

    /// <summary>
    /// Lays the picture over an area given as R, G, B, A rows. Beyond the edge of the picture its outermost pixels go on;
    /// where blocks are missing nothing changes.
    /// </summary>
    public void Lay(int x, int y, int width, int height, byte[] rgba)
    {
        var (x0, y0, x1, y1) = BlocksOf(x, y, width, height);
        for (int by = y0; by <= y1; by++)
            for (int bx = x0; bx <= x1; bx++)
            {
                if (Get(bx + by * Columns) is not { } rgb) continue;
                int left = bx == x0 ? 0 : bx * Block - x, right = bx == x1 ? width : (bx + 1) * Block - x;
                int top = by == y0 ? 0 : by * Block - y, bottom = by == y1 ? height : (by + 1) * Block - y;
                for (int j = top; j < bottom; j++)
                {
                    int row = (Math.Clamp(y + j, 0, Height - 1) - by * Block) * Block, to = (left + j * width) * 4;
                    for (int i = left; i < right; i++, to += 4)
                    {
                        int from = (row + Math.Clamp(x + i, 0, Width - 1) - bx * Block) * 3;
                        (rgba[to], rgba[to + 1], rgba[to + 2], rgba[to + 3]) = (rgb[from], rgb[from + 1], rgb[from + 2], 255);
                    }
                }
            }
    }

    /// <summary>Takes a picture row by row, from the top down or from the bottom up, and stores its blocks as they fill.</summary>
    public sealed class Writer(PixelSheet sheet)
    {
        private readonly byte[][] band = [.. Enumerable.Range(0, sheet.Columns).Select(_ => new byte[Bytes])];
        private int at = -1;

        public void Row(int y, ReadOnlySpan<byte> rgb)
        {
            if (y / Block != at) { Flush(); at = y / Block; }
            for (int c = 0; c < band.Length; c++)
                rgb.Slice(c * Block * 3, Math.Min(Block, sheet.Width - c * Block) * 3).CopyTo(band[c].AsSpan(y % Block * Block * 3));
        }

        /// <summary>After the last row.</summary>
        public void Flush()
        {
            if (at < 0) return;
            int row = at;
            Parallel.For(0, band.Length, c => sheet.Put(c + row * sheet.Columns, band[c]));
            at = -1;
        }
    }

    /// <summary>The temporary file. Windows deletes it with its last handle, also when the program ends unexpectedly.</summary>
    private sealed class Store
    {
        private readonly SafeFileHandle file;
        private long end;

        public Store()
        {
            var folder = Path.Combine(Path.GetTempPath(), "DiGii Terrain Studio");
            Directory.CreateDirectory(folder);
            file = File.OpenHandle(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".pixels"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose | FileOptions.RandomAccess);
        }

        public long Write(ReadOnlySpan<byte> data)
        {
            long at = Interlocked.Add(ref end, data.Length) - data.Length;
            RandomAccess.Write(file, data, at);
            return at;
        }

        public byte[] Read(long at, int length)
        {
            var data = new byte[length];
            for (int n = 0; n < length;)
                n += RandomAccess.Read(file, data.AsSpan(n), at + n) is > 0 and var k ? k : throw new EndOfStreamException(Tr("The temporary file of a picture ends early."));
            return data;
        }
    }
}
