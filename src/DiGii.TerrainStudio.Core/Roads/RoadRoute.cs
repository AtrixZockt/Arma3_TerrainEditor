using System.Numerics;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Roads;

/// <summary>Finds a way for a road between two places that climbs gently: around hills, in bends up a slope, past houses and water.</summary>
public static class RoadRoute
{
    /// <summary>Metres between the places the search may use.</summary>
    private const float Step = 20;

    // Every direction the search may take, in the order of their angle; the longer ones make gentle bends possible.
    private static readonly (int X, int Z)[] Ways = [.. (from x in Enumerable.Range(-3, 7) from z in Enumerable.Range(-3, 7) where Gcd(Math.Abs(x), Math.Abs(z)) == 1 select (x, z)).OrderBy(d => Math.Atan2(d.z, d.x))];

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

    /// <param name="steepest">The steepest the road should get, in per cent.</param>
    /// <param name="blocked">Says where nothing may be built, within so many metres of a point.</param>
    /// <returns>Points to draw the road with, the two ends included; null when there is no way.</returns>
    public static Vector2[]? Find(HeightField h, Vector2 from, Vector2 to, float steepest, Func<Vector2, bool>? blocked = null, CancellationToken stop = default)
    {
        // Ways far around are not looked at: an ellipse around both ends would do, a box is simpler.
        float around = MathF.Max(400, Vector2.Distance(from, to) * 0.6f);
        var low = Vector2.Max(Vector2.Min(from, to) - new Vector2(around), Vector2.Zero);
        var high = Vector2.Min(Vector2.Max(from, to) + new Vector2(around), new Vector2(h.SizeX, h.SizeZ));
        int nx = (int)((high.X - low.X) / Step) + 1, nz = (int)((high.Y - low.Y) / Step) + 1, dirs = Ways.Length;
        Vector2 At(int cell) => low + new Vector2(cell % nx, cell / nx) * Step;
        int CellOf(Vector2 p) => Math.Clamp((int)MathF.Round((p.X - low.X) / Step), 0, nx - 1) + Math.Clamp((int)MathF.Round((p.Y - low.Y) / Step), 0, nz - 1) * nx;

        var height = new float[nx * nz];
        for (int i = 0; i < height.Length; i++) { var p = At(i); height[i] = h.Sample(p.X, p.Y); }
        var closed = new sbyte[nx * nz]; // 0 not looked at yet, 1 open, -1 closed
        int start = CellOf(from), goal = CellOf(to);
        bool Open(int cell)
        {
            if (cell == start || cell == goal) return true;
            if (closed[cell] == 0) closed[cell] = (sbyte)(height[cell] < 1.5f || blocked?.Invoke(At(cell)) == true ? -1 : 1);
            return closed[cell] > 0;
        }

        float limit = steepest / 100;
        var best = new Dictionary<int, (float Cost, int Before)>();
        var queue = new PriorityQueue<int, float>();
        for (int d = 0; d < dirs; d++) { best[start * dirs + d] = (0, -1); queue.Enqueue(start * dirs + d, 0); }
        int end = -1;
        var done = new HashSet<int>();
        while (queue.TryDequeue(out int state, out _))
        {
            if (!done.Add(state)) continue;
            if ((done.Count & 4095) == 0) stop.ThrowIfCancellationRequested();
            int cell = state / dirs, dir = state % dirs;
            if (cell == goal) { end = state; break; }
            float so = best[state].Cost;
            int x = cell % nx, z = cell / nx;
            for (int turn = -dirs / 4; turn <= dirs / 4; turn++)
            {
                int d = (dir + turn + dirs) % dirs, tx = x + Ways[d].X, tz = z + Ways[d].Z;
                if (tx < 0 || tz < 0 || tx >= nx || tz >= nz) continue;
                int next = tx + tz * nx;
                if (!Open(next)) continue;
                float length = new Vector2(Ways[d].X, Ways[d].Z).Length() * Step;
                float grade = MathF.Abs(height[next] - height[cell]) / length / limit;
                // The slope across the road means cuts and banks.
                var side = new Vector2(-Ways[d].Z, Ways[d].X) / (length / Step) * 10;
                var mid = (At(cell) + At(next)) / 2;
                float middle = h.Sample(mid.X, mid.Y);
                float across = MathF.Abs(h.Sample(mid.X + side.X, mid.Y + side.Y) - h.Sample(mid.X - side.X, mid.Y - side.Y)) / 20;
                float bump = MathF.Abs(middle - (height[cell] + height[next]) / 2) / 4;
                float bend = MathF.Abs(turn) / (float)dirs * MathF.Tau; // in radians
                float cost = so + length * (1 + grade * grade + MathF.Max(0, grade - 1) * 25 + across * across * 12 + bump) + bend * bend * 70;
                int key = next * dirs + d;
                if (best.TryGetValue(key, out var old) && old.Cost <= cost) continue;
                best[key] = (cost, state);
                queue.Enqueue(key, cost + Vector2.Distance(At(next), At(goal)));
            }
        }
        if (end < 0) return null;

        var cells = new List<Vector2>();
        for (int s = end; s >= 0; s = best[s].Before) cells.Add(At(s / dirs));
        cells.Reverse();
        cells[0] = from;
        cells[^1] = to;
        // The steps of the grid evened out, then only as many points as the line needs.
        for (int round = 0; round < 3; round++)
        {
            var even = cells.ToArray();
            for (int i = 1; i + 1 < cells.Count; i++) cells[i] = even[i] * 0.5f + (even[i - 1] + even[i + 1]) * 0.25f;
        }
        return Fewer(cells, 4);
    }

    /// <summary>The points a line needs so that no left-out one lies further beside it than <paramref name="off"/> metres.</summary>
    public static Vector2[] Fewer(IReadOnlyList<Vector2> line, float off)
    {
        if (line.Count < 3) return [.. line];
        var keep = new bool[line.Count];
        keep[0] = keep[^1] = true;
        var parts = new Stack<(int, int)>();
        parts.Push((0, line.Count - 1));
        while (parts.TryPop(out var part))
        {
            var (a, b) = part;
            int most = -1;
            float far = off * off;
            for (int i = a + 1; i < b; i++)
                if (RoadNetwork.DistanceSquared(line[i], line[a], line[b]) is var d && d > far) (far, most) = (d, i);
            if (most < 0) continue;
            keep[most] = true;
            parts.Push((a, most));
            parts.Push((most, b));
        }
        return [.. line.Where((_, i) => keep[i])];
    }
}
