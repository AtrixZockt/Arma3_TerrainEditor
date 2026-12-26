using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The filled areas over the scene and the map, while their tool is in use: the one worked on with its corners, the others as thin lines, and the outline being drawn.</summary>
public sealed class FillOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C"), Dark = Color.Parse("#191919");
    private static readonly IImmutableBrush Edit = new ImmutableSolidColorBrush(Orange), Inside = new ImmutableSolidColorBrush(Orange, 0.05);
    private static readonly IPen Shadow = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.45), 4, lineJoin: PenLineJoin.Round);
    private static readonly IPen Line = new ImmutablePen(Edit, 2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Other = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.6), 1.2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Dashes = new ImmutablePen(Edit, 2, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen Back = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.6), 1.2, new ImmutableDashStyle([4, 3], 0));
    private static readonly IPen DotEdge = new ImmutablePen(new ImmutableSolidColorBrush(Dark), 1.6), PickedEdge = new ImmutablePen(Brushes.White, 1.6);

    private TerrainViewport? viewport;

    public FillOverlay()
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
                viewport.AreasMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.AreasMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>What was drawn last, for tests.</summary>
    internal (int Outlines, int Corners) Drawn { get; private set; }

    public override void Render(DrawingContext context)
    {
        Drawn = default;
        if (viewport is not { Session: { IsFill: true, Terrain.World.Heights: { } h } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        int outlines = 0, corners = 0;
        var active = s.SelectedArea;
        foreach (var a in s.AreaList)
        {
            if (a.Id == active?.Id) continue;
            // One that was taken back is dashed: nothing of it is on the ground.
            context.DrawGeometry(null, a.IsFilled ? Other : Back, Outline(v, h, a.Points, true, out _));
            outlines++;
        }
        if (active is not null)
        {
            var line = Outline(v, h, active.Points, true, out bool whole);
            context.DrawGeometry(whole ? Inside : null, Shadow, line);
            context.DrawGeometry(null, active is { IsFilled: true, Stale: false } ? Line : Dashes, line);
            outlines++;
            for (int i = 0; i < active.Points.Length; i++)
            {
                // A dot in the middle of an edge says that a corner can be added there.
                var next = active.Points[(i + 1) % active.Points.Length];
                if (v.OnScreen(active.Points[i], h) is { } a && v.OnScreen(next, h) is { } b && Point.Distance(a, b) > 60 && v.OnScreen((active.Points[i] + next) / 2, h) is { } middle)
                    context.DrawEllipse(Edit, null, middle, 2.2, 2.2);
            }
            for (int i = 0; i < active.Points.Length; i++) corners += Dot(context, v.OnScreen(active.Points[i], h), i == s.AreaCorner, i == v.AreaHot.Corner);
        }
        if (s.DrawsArea && s.AreaDrawing.Count > 0)
        {
            var points = s.AreaDrawing.ToList();
            var set = Outline(v, h, points, false, out _);
            context.DrawGeometry(null, Shadow, set);
            context.DrawGeometry(null, Line, set);
            if (v.ClosesArea) context.DrawGeometry(null, Dashes, Outline(v, h, [points[^1], points[0]], false, out _));
            else if (v.AreaPointer is { } mouse)
            {
                context.DrawGeometry(null, Dashes, Outline(v, h, [points[^1], mouse], false, out _));
                if (points.Count > 1) context.DrawGeometry(null, Back, Outline(v, h, [mouse, points[0]], false, out _)); // how it would close now
            }
            for (int i = 0; i < points.Count; i++) corners += Dot(context, v.OnScreen(points[i], h), false, i == 0 && v.ClosesArea);
        }
        Drawn = (outlines, corners);
    }

    private static int Dot(DrawingContext context, Point? at, bool picked, bool hot)
    {
        if (at is not { } p) return 0;
        double r = picked || hot ? 5.8 : 4.4;
        context.DrawEllipse(picked ? Edit : Brushes.White, picked ? PickedEdge : DotEdge, p, r, r);
        return 1;
    }

    /// <summary>The outline laid on the ground. Where it passes behind the camera it breaks, and is no longer whole.</summary>
    private static StreamGeometry Outline(TerrainViewport v, HeightField heights, IReadOnlyList<Vector2> points, bool closed, out bool whole)
    {
        var line = new StreamGeometry();
        whole = true;
        using var g = line.Open();
        bool open = false;
        for (int i = 0; i < (closed ? points.Count : points.Count - 1); i++)
            foreach (var p in v.EdgeOnScreen(points[i], points[(i + 1) % points.Count], heights))
            {
                if (p is not { } q)
                {
                    if (open) g.EndFigure(false);
                    open = whole = false;
                    continue;
                }
                if (!open) g.BeginFigure(q, closed);
                else g.LineTo(q);
                open = true;
            }
        if (open) g.EndFigure(whole && closed);
        return line;
    }
}
