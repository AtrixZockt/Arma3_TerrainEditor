using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>What is measured, over the scene and the map: the way or the area with the length of each side, and the side to the mouse.</summary>
public sealed class MeasureOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C"), Dark = Color.Parse("#191919");
    private static readonly IImmutableBrush Edit = new ImmutableSolidColorBrush(Orange), Inside = new ImmutableSolidColorBrush(Orange, 0.14);
    private static readonly IPen Shadow = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.45), 4, lineJoin: PenLineJoin.Round);
    private static readonly IPen Line = new ImmutablePen(Edit, 2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Dashes = new ImmutablePen(Edit, 2, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen DotEdge = new ImmutablePen(new ImmutableSolidColorBrush(Dark), 1.6);
    private static readonly IPen White = new ImmutablePen(Brushes.White, 2.2), WhiteShadow = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.45), 5);
    private static readonly IPen Halo = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.8), 3, lineJoin: PenLineJoin.Round);
    private static readonly Typeface Plain = new("Segoe UI"), Strong = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);

    /// <summary>A side shorter than this on screen has no room for its length.</summary>
    private const double Room = 40;

    private TerrainViewport? viewport;

    public MeasureOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null)
            {
                viewport.MeasureMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.MeasureMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>What was drawn last, for tests.</summary>
    internal int Dots { get; private set; }
    internal List<string> Labels { get; } = [];

    public override void Render(DrawingContext context)
    {
        Dots = 0;
        Labels.Clear();
        if (viewport is not { Session: { IsMeasure: true, Terrain.World.Heights: { } h } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        var points = s.MeasurePoints.ToList();
        int set = points.Count;
        if (v.MeasureNext is { } next && set > 0) points.Add(next);
        int n = points.Count;
        bool area = s.MeasuresArea && n > 2, closed = area || v.ClosesMeasure;

        float? Level(MeasuredPoint p) => s.MeasureOnGround ? null : Measurement.HeightOf(p, h, false) + 0.05f;
        Point? At(MeasuredPoint p) => v.OnScreen(p.At, h, Level(p));

        // The sides as they lie on the ground, or straight through the air.
        var sides = new List<(MeasuredPoint From, MeasuredPoint To, List<Point?> On)>();
        for (int i = 0; i < (closed ? n : n - 1); i++)
        {
            var (a, b) = (points[i], points[(i + 1) % n]);
            var (from, to) = (Level(a), Level(b));
            int steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(a.At, b.At) / 12), 1, 80);
            sides.Add((a, b, [.. Enumerable.Range(0, steps + 1).Select(k => k / (float)steps).Select(t => v.OnScreen(Vector2.Lerp(a.At, b.At, t), h, from is null ? null : float.Lerp(from.Value, to!.Value, t)))]));
        }
        if (area && Shape(sides.SelectMany(e => e.On), true) is { } inside) context.DrawGeometry(Inside, null, inside);
        for (int i = 0; i < sides.Count; i++)
        {
            bool open = i >= set - 1 && !s.MeasureEnded; // to the mouse, or back to the first point
            foreach (var part in Parts(sides[i].On))
            {
                var line = Shape(part.Select(p => (Point?)p), false)!;
                if (!open) context.DrawGeometry(null, Shadow, line);
                context.DrawGeometry(null, open ? Dashes : Line, line);
            }
        }

        for (int i = 0; i < set; i++)
            if (At(points[i]) is { } dot)
            {
                Dots++;
                double r = i == v.MeasureHot ? 6 : 4.6;
                context.DrawEllipse(Brushes.White, DotEdge, dot, r, r);
            }
        if (v.ClosesMeasure && At(points[0]) is { } first)
        {
            context.DrawEllipse(null, WhiteShadow, first, 9, 9);
            context.DrawEllipse(null, White, first, 9, 9);
        }
        if (s.ProfilePlace is { } place && !s.MeasuresArea && v.OnScreen(place, h) is { } spot)
            foreach (var pen in (IPen[])[WhiteShadow, White])
            {
                context.DrawLine(pen, spot - new Point(8, 0), spot + new Point(8, 0));
                context.DrawLine(pen, spot - new Point(0, 8), spot + new Point(0, 8));
            }

        if (n < 2) return;
        Point? middle = area ? v.OnScreen(Measurement.MiddleOf([.. points.Select(p => p.At)]), h) : null;
        if (s.MeasureLengths && sides.Count > 1)
            foreach (var (a, b, _) in sides)
            {
                if (At(a) is not { } from || At(b) is not { } to || Point.Distance(from, to) < Room) continue;
                if (v.OnScreen((a.At + b.At) / 2, h, Level(a) is { } low ? (low + Level(b)!.Value) / 2 : null) is not { } half) continue;
                // Beside the side, away from the middle of an area.
                var along = (to - from) / Point.Distance(from, to);
                var beside = new Point(-along.Y, along.X);
                if (middle is { } m ? (half - m) is var o && beside.X * o.X + beside.Y * o.Y < 0 : beside.X < 0) beside = -beside;
                Write(context, EditorSession.Metres(Measurement.Between(a, b, h, s.MeasureOnGround)), 12, Plain, half, beside);
            }
        if (area) { if (middle is { } m) Write(context, EditorSession.SquareMetres(new Zone { Id = 0, Points = [.. points.Select(p => p.At)] }.Area), 16, Strong, m, null); }
        else if (At(points[^1]) is { } end)
            Write(context, EditorSession.Metres(sides.Take(n - 1).Sum(e => Measurement.Between(e.From, e.To, h, s.MeasureOnGround)), whole: true), 15, Strong, end + new Point(0, -12), new Point(1, 0));
    }

    /// <summary>What of a line is in front of the camera.</summary>
    private static IEnumerable<List<Point>> Parts(List<Point?> line)
    {
        var part = new List<Point>();
        foreach (var p in line)
        {
            if (p is { } q) { part.Add(q); continue; }
            if (part.Count > 1) yield return part;
            part = [];
        }
        if (part.Count > 1) yield return part;
    }

    /// <summary>Null when a point of it is behind the camera.</summary>
    private static StreamGeometry? Shape(IEnumerable<Point?> points, bool filled)
    {
        var shape = new StreamGeometry();
        using var g = shape.Open();
        bool begun = false;
        foreach (var p in points)
        {
            if (p is not { } q) { if (begun) g.EndFigure(false); return null; }
            if (!begun) g.BeginFigure(q, filled);
            else g.LineTo(q);
            begun = true;
        }
        if (begun) g.EndFigure(filled);
        return shape;
    }

    /// <param name="beside">The way from the place the text goes to, so that it does not lie on it; null: in the middle of it.</param>
    private void Write(DrawingContext context, string text, double size, Typeface face, Point at, Point? beside)
    {
        var shape = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White);
        if (beside is { } b) at += new Point(b.X * (shape.Width / 2 + 9), b.Y * (shape.Height / 2 + 5));
        var corner = at - new Point(shape.Width / 2, shape.Height / 2);
        if (corner.X > Bounds.Width || corner.Y > Bounds.Height || corner.X + shape.Width < 0 || corner.Y + shape.Height < 0) return;
        Labels.Add(text);
        if (shape.BuildGeometry(corner) is { } outline) context.DrawGeometry(null, Halo, outline);
        context.DrawText(shape, corner);
    }
}
