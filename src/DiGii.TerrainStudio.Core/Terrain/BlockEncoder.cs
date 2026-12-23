using System.Buffers.Binary;
using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>Compresses pictures into 4 x 4 blocks: BC1 (DXT1) without, BC3 (DXT5) with an alpha channel.</summary>
public static class BlockEncoder
{
    /// <summary>All blocks of a picture given as R, G, B, A. Its sides are multiples of four.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> rgba, int width, int height, BlockFormat format)
    {
        if (width % 4 != 0 || height % 4 != 0) throw new ArgumentException($"{width} x {height} pixels are not whole blocks of four.");
        int size = format == BlockFormat.Bc1 ? 8 : 16, across = width / 4;
        var made = new byte[across * (height / 4) * size];
        Span<byte> block = stackalloc byte[64];
        for (int b = 0; b < made.Length / size; b++)
        {
            int x = b % across * 4, y = b / across * 4;
            for (int j = 0; j < 4; j++) rgba.Slice((x + (y + j) * width) * 4, 16).CopyTo(block[(j * 16)..]);
            var to = made.AsSpan(b * size, size);
            if (format == BlockFormat.Bc3) { Alpha(block, to); to = to[8..]; }
            Colour(block, to);
        }
        return made;
    }

    /// <summary>The picture at half the size: each pixel the mean of four.</summary>
    public static byte[] Half(ReadOnlySpan<byte> rgba, int width, int height)
    {
        int w = width / 2, h = height / 2;
        var made = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int a = (x * 2 + y * 2 * width) * 4, b = a + width * 4;
                for (int i = 0; i < 4; i++) made[(x + y * w) * 4 + i] = (byte)((rgba[a + i] + rgba[a + 4 + i] + rgba[b + i] + rgba[b + 4 + i] + 2) / 4);
            }
        return made;
    }

    // ---- Colour: two end colours of 16 bits and two between them ----

    // The pair whose first point between them (two thirds and one third) comes nearest to a value, for blocks of one colour.
    private static readonly (byte A, byte B)[] Five = Pairs(31), Six = Pairs(63);

    private static (byte, byte)[] Pairs(int most)
    {
        var made = new (byte, byte)[256];
        for (int v = 0; v < 256; v++)
        {
            int least = int.MaxValue;
            for (int a = 0; a <= most; a++)
                for (int b = Math.Max(0, a - 3); b <= Math.Min(most, a + 3); b++)
                {
                    // Near pairs only: cards differ a little in how they mix, which counts more the further the two lie apart.
                    int d = Math.Abs((2 * (a * 255 / most) + b * 255 / most) / 3 - v) * 16 + Math.Abs(a - b);
                    if (d < least) (least, made[v]) = (d, ((byte)a, (byte)b));
                }
        }
        return made;
    }

    private static void Colour(ReadOnlySpan<byte> block, Span<byte> to)
    {
        Span<Vector3> p = stackalloc Vector3[16];
        var mean = Vector3.Zero;
        bool one = true;
        for (int i = 0; i < 16; i++)
        {
            p[i] = new(block[i * 4], block[i * 4 + 1], block[i * 4 + 2]);
            mean += p[i];
            one &= p[i] == p[0];
        }
        if (one)
        {
            var (r, g, b) = (Five[block[0]], Six[block[1]], Five[block[2]]);
            int first = r.A << 11 | g.A << 5 | b.A, second = r.B << 11 | g.B << 5 | b.B;
            // The larger one has to come first, or there is only one colour between them.
            uint picks = first == second ? 0 : first > second ? 0xAAAAAAAA : 0xFFFFFFFF;
            Put(to, Math.Max(first, second), Math.Min(first, second), picks);
            return;
        }
        mean /= 16;

        // The direction in which the colours spread most.
        float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
        foreach (var q in p)
        {
            var d = q - mean;
            xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z; yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
        }
        var axis = xx >= yy && xx >= zz ? new Vector3(xx, xy, xz) : yy >= zz ? new Vector3(xy, yy, yz) : new Vector3(xz, yz, zz);
        for (int i = 0; i < 4; i++)
        {
            float length = axis.Length();
            if (length < 1e-6f) break;
            axis /= length;
            axis = new(xx * axis.X + xy * axis.Y + xz * axis.Z, xy * axis.X + yy * axis.Y + yz * axis.Z, xz * axis.X + yz * axis.Y + zz * axis.Z);
        }
        axis = axis.LengthSquared() > 1e-12f ? Vector3.Normalize(axis) : Vector3.UnitY;
        float low = float.MaxValue, high = float.MinValue;
        foreach (var q in p) { float t = Vector3.Dot(q - mean, axis); low = Math.Min(low, t); high = Math.Max(high, t); }

        var (from, till) = (mean + axis * high, mean + axis * low);
        float best = float.MaxValue;
        int a = 0, b2 = 0;
        uint chosen = 0;
        for (int round = 0; round < 4; round++)
        {
            int qa = Pack(from), qb = Pack(till);
            if (qa < qb) (qa, qb) = (qb, qa);
            var (error, picks) = Pick(p, qa, qb);
            if (error < best) (best, a, b2, chosen) = (error, qa, qb, picks);
            else if (round > 0) break;
            // The end colours that fit this choice best (least squares).
            float aa = 0, ab = 0, bb = 0;
            Vector3 ax = default, bx = default;
            for (int i = 0; i < 16; i++)
            {
                float w = (picks >> 2 * i & 3) switch { 0 => 1, 1 => 0, 2 => 2 / 3f, _ => 1 / 3f };
                aa += w * w; ab += w * (1 - w); bb += (1 - w) * (1 - w);
                ax += p[i] * w; bx += p[i] * (1 - w);
            }
            float det = aa * bb - ab * ab;
            if (Math.Abs(det) < 1e-4f) break;
            (from, till) = ((ax * bb - bx * ab) / det, (bx * aa - ax * ab) / det);
        }
        Put(to, a, b2, chosen);
    }

    private static (float Error, uint Picks) Pick(ReadOnlySpan<Vector3> p, int a, int b)
    {
        Vector3 first = Unpack(a), second = Unpack(b), third = (2 * first + second) / 3, fourth = (first + 2 * second) / 3;
        float error = 0;
        uint picks = 0;
        for (int i = 0; i < 16; i++)
        {
            float d = Vector3.DistanceSquared(p[i], first), e = Vector3.DistanceSquared(p[i], second);
            uint k = 0;
            if (e < d) (d, k) = (e, 1);
            if (a != b) // with equal ends the fourth would be black
            {
                if ((e = Vector3.DistanceSquared(p[i], third)) < d) (d, k) = (e, 2);
                if ((e = Vector3.DistanceSquared(p[i], fourth)) < d) (d, k) = (e, 3);
            }
            error += d;
            picks |= k << 2 * i;
        }
        return (error, picks);
    }

    private static int Pack(Vector3 c)
    {
        static int To(float v, int most) => Math.Clamp((int)MathF.Round(v * most / 255), 0, most);
        return To(c.X, 31) << 11 | To(c.Y, 63) << 5 | To(c.Z, 31);
    }

    private static Vector3 Unpack(int v) => new((v >> 11) * 255 / 31, (v >> 5 & 63) * 255 / 63, (v & 31) * 255 / 31);

    private static void Put(Span<byte> to, int a, int b, uint picks)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(to, (ushort)a);
        BinaryPrimitives.WriteUInt16LittleEndian(to[2..], (ushort)b);
        BinaryPrimitives.WriteUInt32LittleEndian(to[4..], picks);
    }

    // ---- Alpha: two end values with six between them, or with four and the full 0 and 255 ----

    private static void Alpha(ReadOnlySpan<byte> block, Span<byte> to)
    {
        int low = 255, high = 0, innerLow = 255, innerHigh = 0;
        for (int i = 0; i < 16; i++)
        {
            int v = block[i * 4 + 3];
            (low, high) = (Math.Min(low, v), Math.Max(high, v));
            if (v is > 0 and < 255) (innerLow, innerHigh) = (Math.Min(innerLow, v), Math.Max(innerHigh, v));
        }
        if (low == high)
        {
            to[..8].Clear();
            (to[0], to[1]) = ((byte)low, (byte)low);
            return;
        }
        if (innerLow > innerHigh) (innerLow, innerHigh) = (0, 0);
        var wide = PickAlpha(block, high, low);
        var full = PickAlpha(block, innerLow, innerHigh);
        var (a, b, picks) = wide.Error <= full.Error ? (high, low, wide.Picks) : (innerLow, innerHigh, full.Picks);
        (to[0], to[1]) = ((byte)a, (byte)b);
        for (int i = 0; i < 6; i++) to[2 + i] = (byte)(picks >> 8 * i);
    }

    private static (int Error, ulong Picks) PickAlpha(ReadOnlySpan<byte> block, int a, int b)
    {
        Span<int> of = stackalloc int[8];
        (of[0], of[1]) = (a, b);
        int steps = a > b ? 7 : 5;
        for (int i = 1; i < steps; i++) of[i + 1] = ((steps - i) * a + i * b) / steps;
        if (a <= b) (of[6], of[7]) = (0, 255);
        int error = 0;
        ulong picks = 0;
        for (int p = 0; p < 16; p++)
        {
            int v = block[p * 4 + 3], least = int.MaxValue, k = 0;
            for (int i = 0; i < 8; i++) if (Math.Abs(of[i] - v) is var d && d < least) (least, k) = (d, i);
            error += least * least;
            picks |= (ulong)k << 3 * p;
        }
        return (error, picks);
    }
}
