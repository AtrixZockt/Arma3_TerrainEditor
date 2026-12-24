using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>A summit that stands out from what is around it.</summary>
/// <param name="Prominence">How far one has to go down at least on the way to anything higher; for the highest of an island, down to the sea.</param>
public readonly record struct Summit(float X, float Z, float Height, float Prominence);

/// <summary>Finds the summits of a terrain that are worth a name.</summary>
public static class Summits
{
    /// <summary>A name this close belongs to the summit, or to something else that needs the room.</summary>
    public const float NamedWithin = 500;

    private const int Finest = 1024;

    /// <summary>How far summits have to stand out on a terrain: 50 m on a mountainous one, less on a flat one.</summary>
    public static float ProminenceFor(HeightField heights) => Math.Clamp(heights.MaxHeight * 0.12f, 15, 50);

    /// <summary>
    /// The summits, highest first. The ground is flooded from above: each summit starts an island, and where two islands meet, the
    /// lower one has gone down to its saddle.
    /// </summary>
    public static IReadOnlyList<Summit> Find(HeightField heights, float prominence, int most = 40)
    {
        int step = Math.Max(1, (int)Math.Ceiling(Math.Max(heights.SamplesX, heights.SamplesZ) / (double)Finest));
        int w = (heights.SamplesX + step - 1) / step, h = (heights.SamplesZ + step - 1) / step;
        var (top, at) = (new float[w * h], new int[w * h]);
        var all = heights.Heights;
        for (int c = 0; c < top.Length; c++)
        {
            int i0 = c % w * step, j0 = c / w * step;
            float best = float.MinValue;
            for (int j = j0; j < Math.Min(j0 + step, heights.SamplesZ); j++)
                for (int i = i0; i < Math.Min(i0 + step, heights.SamplesX); i++)
                    if (all[j * heights.SamplesX + i] is var v && v > best) (best, at[c]) = (v, j * heights.SamplesX + i);
            top[c] = best;
        }

        var order = Enumerable.Range(0, top.Length).Where(c => top[c] > 0).ToArray();
        Array.Sort(order.Select(c => -top[c]).ToArray(), order);
        var root = new int[top.Length]; // of the island a cell belongs to, plus 1; the root is its summit
        var found = new List<Summit>();
        int Of(int c)
        {
            while (root[c] != c + 1)
            {
                root[c] = root[root[c] - 1]; // a shorter way for the next time
                c = root[c] - 1;
            }
            return c;
        }
        void End(int summit, float saddle)
        {
            if (top[summit] - saddle < prominence) return;
            int x = summit % w, z = summit / w;
            if (x == 0 || z == 0 || x == w - 1 || z == h - 1) return; // it may go on rising beyond the edge
            found.Add(new(at[summit] % heights.SamplesX * heights.CellSize, at[summit] / heights.SamplesX * heights.CellSize, top[summit], top[summit] - saddle));
        }
        foreach (int c in order)
        {
            int mine = -1, x = c % w, z = c / w;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if ((uint)nx >= (uint)w || (uint)nz >= (uint)h || root[nz * w + nx] == 0) continue;
                    int other = Of(nz * w + nx);
                    if (mine < 0) mine = other;
                    else if (other != mine)
                    {
                        var (higher, lower) = top[other] > top[mine] ? (other, mine) : (mine, other);
                        End(lower, top[c]);
                        root[lower] = higher + 1;
                        mine = higher;
                    }
                }
            root[c] = (mine < 0 ? c : mine) + 1;
        }
        foreach (int c in order) if (root[c] == c + 1) End(c, 0);
        return found.OrderByDescending(s => s.Height).Take(most).ToList();
    }

    /// <summary>Those without a name nearby.</summary>
    public static IReadOnlyList<Summit> Unnamed(IReadOnlyList<Summit> summits, IReadOnlyList<PlaceName> places) =>
        summits.Where(s => !places.Any(p => Vector2.DistanceSquared(new(p.X, p.Z), new(s.X, s.Z)) < NamedWithin * NamedWithin)).ToList();
}
