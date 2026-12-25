namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// What a square map has along its edge, all the way round, to carry it on beyond: at the edge itself exactly as it is, further
/// out as the mean of a longer and longer stretch, so nothing runs outwards in stripes.
/// </summary>
public sealed class EdgeRing
{
    private readonly int side, channels;
    private readonly double[] sums; // before each place, by channel
    private readonly float[] values;

    /// <param name="last">Number of the last sample of a side; the first is 0.</param>
    /// <param name="read">Puts the values of a sample (column, row) into its place.</param>
    public EdgeRing(int last, int channels, Action<int, int, Span<float>> read)
    {
        (side, this.channels) = (last, channels);
        int n = 4 * last;
        values = new float[n * channels];
        sums = new double[(n + 1) * channels];
        for (int s = 0; s < n; s++)
        {
            int at = s % last;
            var (x, y) = (s / last) switch { 0 => (at, 0), 1 => (last, at), 2 => (last - at, last), _ => (0, last - at) };
            read(x, y, values.AsSpan(s * channels, channels));
            for (int c = 0; c < channels; c++) sums[(s + 1) * channels + c] = sums[s * channels + c] + values[s * channels + c];
        }
    }

    public int Count => 4 * side;

    /// <summary>How far a place lies beyond the edge, and where on the ring the edge is nearest to it; both in samples.</summary>
    public (double Distance, double At) Nearest(double x, double y)
    {
        double qx = Math.Clamp(x, 0, side), qy = Math.Clamp(y, 0, side), dx = x - qx, dy = y - qy;
        double at = y <= 0 ? qx : x >= side ? side + qy : y >= side ? 3.0 * side - qx : 4.0 * side - qy;
        return (Math.Sqrt(dx * dx + dy * dy), at);
    }

    /// <summary>The mean of the ring from <paramref name="half"/> samples before a place to as many after it; with 0 what is there.</summary>
    public float Mean(double at, double half, int channel = 0)
    {
        int n = Count;
        if (half < 0.5)
        {
            double floor = Math.Floor(at);
            int a = (int)(((long)floor % n + n) % n), b = (a + 1) % n;
            float t = (float)(at - floor);
            float here = t == 0 ? values[a * channels + channel] : float.Lerp(values[a * channels + channel], values[b * channels + channel], t);
            if (half <= 0) return here;
            return (float)(here + (Whole(at, 0.5) - here) * half * 2);
        }
        return (float)Whole(at, half);

        double Whole(double middle, double reach) => 2 * reach >= n ? sums[n * channels + channel] / n : (Sum(middle + reach + 0.5) - Sum(middle - reach + 0.5)) / (2 * reach);

        // The sum of everything before a place, the ring taken as often as it goes round. A sample reaches half a step to both sides.
        double Sum(double p)
        {
            double floor = Math.Floor(p);
            long k = (long)floor, round = Math.DivRem(k, n, out long i);
            if (i < 0) { i += n; round--; }
            return round * sums[n * channels + channel] + sums[i * channels + channel] + (p - floor) * values[i * channels + channel];
        }
    }

    /// <summary>From 0 to 1 without a kink at either end.</summary>
    public static float Smooth(double t) { t = Math.Clamp(t, 0, 1); return (float)(t * t * (3 - 2 * t)); }
}
