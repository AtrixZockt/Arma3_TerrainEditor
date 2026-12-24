using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What can be said about generated land, in shares of it.</summary>
public sealed record LandFacts(double Land, double SquareKm, double Highest, double Under3, double Under6, double Over30);

/// <summary>Pictures of a terrain from above for the generator, and what it is like.</summary>
public static class GeneratedPicture
{
    private static readonly (float Below, byte R, byte G, byte B)[] Steepness =
        [(3, 96, 160, 92), (8, 148, 180, 92), (18, 206, 180, 84), (30, 204, 126, 62), (float.PositiveInfinity, 170, 62, 54)];

    private static float Angle(HeightField h, float x, float z)
    {
        const float d = 7.5f;
        float dx = (h.Sample(x + d, z) - h.Sample(x - d, z)) / (2 * d), dz = (h.Sample(x, z + d) - h.Sample(x, z - d)) / (2 * d);
        return MathF.Atan(MathF.Sqrt(dx * dx + dz * dz)) * 180 / MathF.PI;
    }

    /// <summary>How steep the ground is: green where one can build, red where it is too steep. BGRA, north on top.</summary>
    public static byte[] Slope(HeightField h, int side)
    {
        var px = new byte[side * side * 4];
        float step = h.SizeX / side;
        Parallel.For(0, side, y =>
        {
            for (int x = 0; x < side; x++)
            {
                float wx = (x + 0.5f) * step, wz = h.SizeX - (y + 0.5f) * step;
                int i = (y * side + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = (96, 72, 38, 255);
                if (h.Sample(wx, wz) < 0) continue;
                float angle = Angle(h, wx, wz);
                var c = Steepness.First(s => angle < s.Below);
                (px[i], px[i + 1], px[i + 2]) = (c.B, c.G, c.R);
            }
        });
        return px;
    }

    /// <summary>Outlines the place made level for a runway.</summary>
    public static void Mark(byte[] px, int side, float size, AirfieldSite site)
    {
        float scale = side / size, line = side / 400f;
        // At least so large that it can be seen on a large terrain.
        float half = MathF.Max(site.Length * scale / 2, 5 * line), wide = MathF.Max(site.Width * scale / 2, 3 * line);
        var (sin, cos) = MathF.SinCos(site.Heading * MathF.PI / 180);
        float cx = site.X * scale, cy = side - site.Z * scale;
        int reach = (int)(half + wide) + 4;
        for (int y = Math.Max(0, (int)cy - reach); y < Math.Min(side, (int)cy + reach); y++)
            for (int x = Math.Max(0, (int)cx - reach); x < Math.Min(side, (int)cx + reach); x++)
            {
                float dx = x + 0.5f - cx, north = cy - y - 0.5f;
                float outside = MathF.Max(MathF.Abs(dx * sin + north * cos) - half, MathF.Abs(dx * cos - north * sin) - wide);
                if (MathF.Abs(outside) > line) continue;
                int i = (y * side + x) * 4;
                (px[i], px[i + 1], px[i + 2]) = (255, 255, 255);
            }
    }

    public static LandFacts Facts(HeightField h)
    {
        const int n = 400;
        float step = h.SizeX / n;
        var rows = new (int All, int A, int B, int C)[n];
        Parallel.For(0, n, j =>
        {
            var r = rows[j];
            for (int i = 0; i < n; i++)
            {
                float x = (i + 0.5f) * step, z = (j + 0.5f) * step;
                if (h.Sample(x, z) <= 0) continue;
                float angle = Angle(h, x, z);
                r.All++;
                if (angle < 3) r.A++;
                if (angle < 6) r.B++;
                if (angle > 30) r.C++;
            }
            rows[j] = r;
        });
        int all = rows.Sum(r => r.All);
        double Share(Func<(int All, int A, int B, int C), int> of) => all == 0 ? 0 : rows.Sum(of) / (double)all;
        double land = all / (double)(n * n);
        return new(land, land * h.SizeX * h.SizeZ / 1e6, h.MaxHeight, Share(r => r.A), Share(r => r.B), Share(r => r.C));
    }
}
