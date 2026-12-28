using Avalonia;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// Lines and areas over the picture, made of places on the ground in pixels. Only what can be seen of them is drawn: a place beside
/// the camera lies millions of pixels away, and a dashed line to it would be cut into dashes all the way, which takes minutes.
/// </summary>
internal static class ScreenShape
{
    /// <summary>Beyond the edges, so that neither the cut nor the width of a line is seen.</summary>
    internal const double Margin = 40;

    /// <param name="points">Null for one behind the camera: the line breaks there.</param>
    /// <param name="closed">Back to the first point. Only a shape that is <paramref name="whole"/> is closed and can be filled.</param>
    public static StreamGeometry Of(IEnumerable<Point?> points, Size view, bool closed, out bool whole)
    {
        var all = points as IReadOnlyList<Point?> ?? [.. points];
        var seen = new Rect(view).Inflate(Margin);
        whole = all.All(p => p is not null);
        var shape = new StreamGeometry();
        using var g = shape.Open();
        if (whole && closed)
        {
            var rest = Cut([.. all.Select(p => p!.Value)], seen);
            for (int i = 0; i < rest.Count; i++) if (i == 0) g.BeginFigure(rest[0], true); else g.LineTo(rest[i]);
            if (rest.Count > 0) g.EndFigure(true);
            return shape;
        }
        if (closed && all.Count > 0) all = [.. all, all[0]];
        bool open = false;
        for (int i = 1; i < all.Count; i++)
        {
            if (all[i - 1] is not { } a || all[i] is not { } b || Cut(a, b, seen) is not { } part) { End(); continue; }
            if (part.From != a) End();
            if (!open) g.BeginFigure(part.From, false);
            g.LineTo(part.To);
            open = true;
            if (part.To != b) End();
        }
        End();
        return shape;

        void End()
        {
            if (open) g.EndFigure(false);
            open = false;
        }
    }

    public static StreamGeometry Line(IEnumerable<Point?> points, Size view) => Of(points, view, false, out _);

    /// <summary>The part of a line inside a rectangle; null when none is.</summary>
    internal static (Point From, Point To)? Cut(Point a, Point b, Rect r)
    {
        var d = b - a;
        double from = 0, to = 1;
        if (!Side(-d.X, a.X - r.Left) || !Side(d.X, r.Right - a.X) || !Side(-d.Y, a.Y - r.Top) || !Side(d.Y, r.Bottom - a.Y)) return null;
        return (from == 0 ? a : a + d * from, to == 1 ? b : a + d * to);

        bool Side(double step, double room)
        {
            if (step == 0) return room >= 0;
            double t = room / step;
            if (step < 0) from = Math.Max(from, t);
            else to = Math.Min(to, t);
            return from <= to;
        }
    }

    /// <summary>The part of an area inside a rectangle. Its outline goes along the edges of the rectangle where the area goes on beyond them.</summary>
    internal static List<Point> Cut(List<Point> area, Rect r)
    {
        area = Half(area, p => p.X - r.Left);
        area = Half(area, p => r.Right - p.X);
        area = Half(area, p => p.Y - r.Top);
        return Half(area, p => r.Bottom - p.Y);

        static List<Point> Half(List<Point> area, Func<Point, double> room)
        {
            var kept = new List<Point>(area.Count + 4);
            for (int i = 0; i < area.Count; i++)
            {
                var (a, b) = (area[i], area[(i + 1) % area.Count]);
                var (ra, rb) = (room(a), room(b));
                if (ra >= 0) kept.Add(a);
                if (ra >= 0 != rb >= 0) kept.Add(a + (b - a) * (ra / (ra - rb)));
            }
            return kept;
        }
    }
}
