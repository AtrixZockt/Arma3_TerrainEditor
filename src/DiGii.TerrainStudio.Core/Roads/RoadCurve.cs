using System.Numerics;

namespace DiGii.TerrainStudio.Roads;

/// <summary>A smooth line through the points a road is drawn with: no swings beside the points and no loops, however unevenly they lie (centripetal Catmull-Rom).</summary>
public static class RoadCurve
{
    /// <summary>The line as roads.shp holds it: more points where it bends, few where it is straight.</summary>
    /// <param name="off">How far the pieces may lie beside the curve, in metres.</param>
    public static Vector2[] Through(IReadOnlyList<Vector2> points, float off = 0.05f)
    {
        var p = new List<Vector2>();
        foreach (var q in points) if (p.Count == 0 || Vector2.DistanceSquared(p[^1], q) > 0.01f) p.Add(q);
        if (p.Count < 3) return [.. p];
        var line = new List<Vector2> { p[0] };
        for (int i = 0; i + 1 < p.Count; i++)
        {
            // Beyond the ends the line goes on as it bends there.
            var before = i > 0 ? p[i - 1] : Mirrored(p[1], p[0], p[2]);
            var after = i + 2 < p.Count ? p[i + 2] : Mirrored(p[^2], p[^1], p[^3]);
            Part(before, p[i], p[i + 1], after, 0, 1, p[i], p[i + 1], 0);
        }
        return [.. line];

        void Part(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t0, float t1, Vector2 from, Vector2 to, int depth)
        {
            float mid = (t0 + t1) / 2;
            var m = At(a, b, c, d, mid);
            float length = Vector2.Distance(from, to);
            bool bent = Beside(m, from, to) > off || Beside(At(a, b, c, d, t0 + (t1 - t0) * 0.25f), from, to) > off || Beside(At(a, b, c, d, t0 + (t1 - t0) * 0.75f), from, to) > off;
            if (depth < 9 && length > 1.5f && (bent || length > 60))
            {
                Part(a, b, c, d, t0, mid, from, m, depth + 1);
                Part(a, b, c, d, mid, t1, m, to, depth + 1);
            }
            else line.Add(to);
        }
    }

    // The point the curve would come from: the neighbour's neighbour mirrored at the middle of the first piece.
    private static Vector2 Mirrored(Vector2 next, Vector2 end, Vector2 second)
    {
        var along = next - end;
        float l = along.LengthSquared();
        if (l < 1e-6f) return end - along;
        var rel = second - (end + next) / 2;
        var dir = along / MathF.Sqrt(l);
        return second - 2 * Vector2.Dot(rel, dir) * dir;
    }

    private static float Beside(Vector2 p, Vector2 a, Vector2 b) => MathF.Sqrt(Terrain.RoadNetwork.DistanceSquared(p, a, b));

    private static Vector2 At(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, float t)
    {
        float t1 = Knot(p0, p1), t2 = t1 + Knot(p1, p2), t3 = t2 + Knot(p2, p3);
        float at = t1 + (t2 - t1) * t;
        var a1 = Vector2.Lerp(p0, p1, at / t1);
        var a2 = Vector2.Lerp(p1, p2, (at - t1) / (t2 - t1));
        var a3 = Vector2.Lerp(p2, p3, (at - t2) / (t3 - t2));
        var b1 = Vector2.Lerp(a1, a2, at / t2);
        var b2 = Vector2.Lerp(a2, a3, (at - t1) / (t3 - t1));
        return Vector2.Lerp(b1, b2, (at - t1) / (t2 - t1));
    }

    private static float Knot(Vector2 a, Vector2 b) => MathF.Max(1e-3f, MathF.Sqrt(Vector2.Distance(a, b)));

    /// <summary>Few points that make a line again, and whether as a curve through them or as they are.</summary>
    /// <param name="off">How far the line may lie beside the old one, in metres.</param>
    public static (Vector2[] Points, bool Smooth) Fewest(IReadOnlyList<Vector2> line, float off)
    {
        if (line.Count < 3) return ([.. line], true);
        return Fitted(line, RoadRoute.Fewer(line, 10), off) is { } made && made.Length < line.Count ? (made, true) : ([.. line], false);
    }

    /// <summary>
    /// Points for a curve that runs along a line: those given, and more where the curve through them lies too far beside it.
    /// Null when no curve can follow it (a sharp corner).
    /// </summary>
    /// <param name="start">Points on the line, in its order, with both its ends.</param>
    public static Vector2[]? Fitted(IReadOnlyList<Vector2> line, IReadOnlyList<Vector2> start, float off)
    {
        var (every, at) = Every(line, 2);
        var points = start.Select(p => (Along: RoadLines.Along(line, p), Point: p)).ToList();
        for (int more = 0; more <= every.Length / 3; more++)
        {
            var made = Through(points.Select(p => p.Point).ToList());
            if (made.Length < 2) return null;
            float worst = off;
            int where = -1;
            for (int k = 0; k < every.Length; k++)
                if (RoadLines.Nearest(made, every[k]).Distance is var d && d > worst) (worst, where) = (d, k);
            if (where < 0) return [.. points.Select(p => p.Point)];
            int i = points.FindIndex(p => p.Along > at[where]);
            if (i <= 0 || at[where] - points[i - 1].Along < 3 || points[i].Along - at[where] < 3) return null;
            points.Insert(i, (at[where], every[where]));
        }
        return null;
    }

    /// <summary>Points every so many metres along a line, both ends included, with the distance from its start.</summary>
    public static (Vector2[] Points, float[] At) Every(IReadOnlyList<Vector2> line, float step)
    {
        var far = new float[line.Count];
        for (int i = 1; i < line.Count; i++) far[i] = far[i - 1] + Vector2.Distance(line[i - 1], line[i]);
        float length = far[^1];
        int n = Math.Max(1, (int)MathF.Round(length / step));
        var (points, at) = (new Vector2[n + 1], new float[n + 1]);
        for (int k = 0, i = 1; k <= n; k++)
        {
            float t = at[k] = length * k / n;
            while (i < line.Count - 1 && far[i] < t) i++;
            points[k] = Vector2.Lerp(line[i - 1], line[i], far[i] > far[i - 1] ? Math.Clamp((t - far[i - 1]) / (far[i] - far[i - 1]), 0, 1) : 0);
        }
        return (points, at);
    }

    /// <summary>The smallest radius the line bends with, over 20 m; infinite when it is straight.</summary>
    public static float Tightest(IReadOnlyList<Vector2> line)
    {
        var p = Every(line, 10).Points;
        float least = float.PositiveInfinity;
        for (int i = 2; i < p.Length; i++)
        {
            float a = Vector2.Distance(p[i - 1], p[i]), b = Vector2.Distance(p[i - 2], p[i]), c = Vector2.Distance(p[i - 2], p[i - 1]);
            var (u, v) = (p[i - 1] - p[i - 2], p[i] - p[i - 2]);
            float area = MathF.Abs(u.X * v.Y - u.Y * v.X) / 2;
            if (area > 1e-4f) least = MathF.Min(least, a * b * c / (4 * area));
        }
        return least;
    }
}
