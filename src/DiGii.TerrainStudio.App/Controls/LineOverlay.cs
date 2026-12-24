using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The lines over the scene and the map while the line tool is on: the one worked on in orange with its points and openings to take
/// hold of, the others thin, and the one being drawn dashed.
/// </summary>
public sealed class LineOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C");
    private static readonly IImmutableBrush Edit = new ImmutableSolidColorBrush(Orange), Dark = new ImmutableSolidColorBrush(Color.Parse("#191919"), 0.45);
    private static readonly IPen Shadow = new ImmutablePen(Dark, 4, lineJoin: PenLineJoin.Round);
    private static readonly IPen Line = new ImmutablePen(Edit, 2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Hot = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.8), 1.8, lineJoin: PenLineJoin.Round);
    private static readonly IPen Other = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.45), 1.2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Dashes = new ImmutablePen(Edit, 2, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen DotEdge = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#3A3A3A")), 1), PickedEdge = new ImmutablePen(Brushes.White, 2);
    private static readonly IPen GapEdge = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#191919")), 1.2);
    private static readonly IPen White = new ImmutablePen(Brushes.White, 2.4), WhiteShadow = new ImmutablePen(Dark, 5);

    private TerrainViewport? viewport;

    public LineOverlay()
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
                viewport.LinesMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.LinesMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>The points and openings drawn last, for tests.</summary>
    internal int Dots { get; private set; }
    internal int Gaps { get; private set; }

    public override void Render(DrawingContext context)
    {
        (Dots, Gaps) = (0, 0);
        if (viewport is not { Session: { IsLine: true, Terrain.World: { } world } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        var h = world.Heights;
        int picked = s.SelectedLine?.Id ?? 0;
        foreach (var other in s.LineList)
            if (other.Id != picked && other.Way.Length > 1) context.DrawGeometry(null, other.Id == v.LineHot.Line ? Hot : Other, RoadOverlay.OnGround(v, h, other.Way));

        if (s.SelectedLine is { Way.Length: > 1 } line)
        {
            Stroke(context, RoadOverlay.OnGround(v, h, line.Way), Line);
            for (int i = 0; i < line.Gaps.Count; i++) Gap(context, v, h, ObjectLine.On(line.Way, line.Gaps[i].At), i == s.SelectedGap, i == v.LineHot.Gap);
            var points = line.Handles;
            for (int i = 0; i < points.Length; i++) Dot(context, v, h, points[i], i == s.SelectedLinePoint, i == v.LineHot.Point);
        }

        if (s.LineMode == LineMode.Draw) DrawDrawing(context, v, h, s);
        if (s.AlongWay is { Length: > 1 } beside)
        {
            Stroke(context, RoadOverlay.OnGround(v, h, beside), Dashes);
            Dot(context, v, h, beside[0], false, false);
            Dot(context, v, h, beside[^1], false, false);
        }
    }

    private void DrawDrawing(DrawingContext context, TerrainViewport v, HeightField h, EditorSession s)
    {
        var points = s.LineDrawing.ToList();
        Vector2? next = v.LinePointer is { } mouse && !v.ClosesLine ? s.LinePlace(mouse, v.LineFree) : null;
        if (v.ClosesLine) points.Add(points[0]);
        else if (next is { } n && (points.Count == 0 || Vector2.Distance(points[^1], n) > 0.1f)) points.Add(n);
        if (points.Count > 1) Stroke(context, RoadOverlay.OnGround(v, h, points), Dashes);
        for (int i = 0; i < s.LineDrawing.Count; i++) Dot(context, v, h, s.LineDrawing[i], false, false);
        if (next is { } at) Dot(context, v, h, at, true, false);
        // A ring where a click closes it.
        if (!v.ClosesLine || v.OnScreen(s.LineDrawing[0], h) is not { } first) return;
        context.DrawEllipse(null, WhiteShadow, first, 9, 9);
        context.DrawEllipse(null, White, first, 9, 9);
    }

    private void Dot(DrawingContext context, TerrainViewport v, HeightField h, Vector2 place, bool picked, bool hot)
    {
        if (v.OnScreen(place, h) is not { } at) return;
        Dots++;
        double r = picked || hot ? 6 : 4.5;
        context.DrawEllipse(picked ? Edit : Brushes.White, picked ? PickedEdge : DotEdge, at, r, r);
    }

    /// <summary>An opening: a diamond that can be dragged along the line.</summary>
    private void Gap(DrawingContext context, TerrainViewport v, HeightField h, Vector2 place, bool picked, bool hot)
    {
        if (v.OnScreen(place, h) is not { } at) return;
        Gaps++;
        double r = picked || hot ? 8 : 6;
        var diamond = new StreamGeometry();
        using (var g = diamond.Open())
        {
            g.BeginFigure(at - new Point(r, 0), true);
            g.LineTo(at - new Point(0, r));
            g.LineTo(at + new Point(r, 0));
            g.LineTo(at + new Point(0, r));
            g.EndFigure(true);
        }
        context.DrawGeometry(Edit, picked ? PickedEdge : GapEdge, diamond);
    }

    private static void Stroke(DrawingContext context, Geometry line, IPen pen)
    {
        context.DrawGeometry(null, Shadow, line);
        context.DrawGeometry(null, pen, line);
    }
}
