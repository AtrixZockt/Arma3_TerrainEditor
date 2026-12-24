using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The road worked on, over the scene and the map: its middle line in orange with the points to take hold of, the road being drawn,
/// the way that was found, and the place where a road would be cut. The roads themselves are drawn by the scene.
/// </summary>
public sealed class RoadOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C");
    private static readonly IImmutableBrush Edit = new ImmutableSolidColorBrush(Orange), Dark = new ImmutableSolidColorBrush(Color.Parse("#191919"), 0.5);
    private static readonly IPen Shadow = new ImmutablePen(Dark, 5, lineJoin: PenLineJoin.Round);
    private static readonly IPen Line = new ImmutablePen(Edit, 2.4, lineJoin: PenLineJoin.Round);
    private static readonly IPen Hot = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.65), 1.8, lineJoin: PenLineJoin.Round);
    private static readonly IPen Dashes = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.9), 1.8, new ImmutableDashStyle([4, 3], 0));
    private static readonly IPen DotEdge = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#3A3A3A")), 1), PickedEdge = new ImmutablePen(Brushes.White, 2);
    private static readonly IPen White = new ImmutablePen(Brushes.White, 2.4), WhiteShadow = new ImmutablePen(Dark, 5);

    private TerrainViewport? viewport;

    public RoadOverlay()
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
                viewport.RoadsMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.RoadsMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>The points drawn last, for tests.</summary>
    internal int Dots { get; private set; }

    public override void Render(DrawingContext context)
    {
        Dots = 0;
        if (viewport is not { Session: { IsRoads: true, Terrain.World: { } world } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        var h = world.Heights;
        if (!v.IsMap && s.RoadDefaults.Ground != GroundColour.Satellite) Legend.Draw(context, Bounds.Size, s.RoadDefaults.Ground, world);

        if (v.RoadHot.Road != 0 && v.RoadHot.Road != s.SelectedRoad?.Id && s.RoadList.FirstOrDefault(r => r.Id == v.RoadHot.Road) is { } hovered)
            context.DrawGeometry(null, Hot, OnGround(v, h, hovered.Line));

        if (s.SelectedRoad is { } road && road.Line.Length > 1)
        {
            Stroke(context, OnGround(v, h, road.Line), Line);
            if (s.RoadTool == RoadTool.Edit && road.HasHandles)
                for (int i = 0; i < road.Handles.Length; i++)
                    Dot(context, v, h, road.Handles[i], i == s.SelectedRoadPoint, v.RoadHot.Point == i && v.RoadHot.Road == road.Id);
        }

        switch (s.RoadTool)
        {
            case RoadTool.Draw: DrawDrawing(context, v, h, s); break;
            case RoadTool.Way: DrawWay(context, v, h, s); break;
            case RoadTool.Cut when v.RoadHot.Road != 0: DrawCut(context, v, world.WidthOf(s.RoadList.First(r => r.Id == v.RoadHot.Road).Type), h, s); break;
        }
        if (s.ProfilePlace is { } place && v.OnScreen(place, h) is { } at)
            foreach (var pen in (IPen[])[WhiteShadow, White])
            {
                context.DrawLine(pen, at - new Point(8, 0), at + new Point(8, 0));
                context.DrawLine(pen, at - new Point(0, 8), at + new Point(0, 8));
            }
    }

    private void DrawDrawing(DrawingContext context, TerrainViewport v, HeightField h, EditorSession s)
    {
        var points = s.RoadDrawing.ToList();
        Vector2? next = v.RoadPointer is { } mouse ? s.RoadPlace(mouse, v.RoadReach(mouse)) : null;
        if (next is { } n && (points.Count == 0 || Vector2.Distance(points[^1], n) > 0.5f)) points.Add(n);
        if (points.Count > 1) Stroke(context, OnGround(v, h, RoadCurve.Through(points)), Line);
        foreach (var p in s.RoadDrawing) Dot(context, v, h, p, false, false);
        if (next is { } at) Snapped(context, v, h, at, v.RoadPointer!.Value);
    }

    private void DrawWay(DrawingContext context, TerrainViewport v, HeightField h, EditorSession s)
    {
        Vector2? next = v.RoadPointer is { } mouse && s.WayTo is null ? s.RoadPlace(mouse, v.RoadReach(mouse)) : null;
        if (s.Way is { } way) Stroke(context, OnGround(v, h, RoadCurve.Through(way)), Line);
        else if (s.WayFrom is { } from && (s.WayTo ?? next) is { } to) context.DrawGeometry(null, Dashes, OnGround(v, h, [from, to]));
        if (s.WayFrom is { } a) Dot(context, v, h, a, false, v.RoadHot.Point == 0);
        if (s.WayTo is { } b) Dot(context, v, h, b, false, v.RoadHot.Point == 1);
        if (next is { } at) Snapped(context, v, h, at, v.RoadPointer!.Value);
    }

    /// <summary>A bar across the road where a click cuts it.</summary>
    private static void DrawCut(DrawingContext context, TerrainViewport v, float width, HeightField h, EditorSession s)
    {
        var line = s.RoadList.First(r => r.Id == v.RoadHot.Road).Line;
        int i = RoadLines.Nearest(line, v.RoadHot.At).Index;
        var along = Vector2.Normalize(line[i + 1] - line[i]);
        var across = new Vector2(-along.Y, along.X) * MathF.Max(width * 0.75f, v.RoadReach(v.RoadHot.At));
        if (v.OnScreen(v.RoadHot.At - across, h) is not { } a || v.OnScreen(v.RoadHot.At + across, h) is not { } b) return;
        context.DrawLine(WhiteShadow, a, b);
        context.DrawLine(White, a, b);
    }

    /// <summary>A ring where the next point holds on to a road.</summary>
    private static void Snapped(DrawingContext context, TerrainViewport v, HeightField h, Vector2 at, Vector2 mouse)
    {
        if (at == mouse || v.OnScreen(at, h) is not { } p) return;
        context.DrawEllipse(null, WhiteShadow, p, 8, 8);
        context.DrawEllipse(null, White, p, 8, 8);
    }

    private void Dot(DrawingContext context, TerrainViewport v, HeightField h, Vector2 place, bool picked, bool hot)
    {
        if (v.OnScreen(place, h) is not { } at) return;
        Dots++;
        double r = picked || hot ? 6 : 4.5;
        context.DrawEllipse(picked ? Edit : Brushes.White, picked ? PickedEdge : DotEdge, at, r, r);
    }

    private static void Stroke(DrawingContext context, Geometry line, IPen pen)
    {
        context.DrawGeometry(null, Shadow, line);
        context.DrawGeometry(null, pen, line);
    }

    /// <summary>A line laid on the ground. Where it passes behind the camera it breaks; points closer together than a pixel are left out.</summary>
    internal static StreamGeometry OnGround(TerrainViewport v, HeightField h, IReadOnlyList<Vector2> points)
    {
        var line = new StreamGeometry();
        using var g = line.Open();
        bool open = false;
        Point last = default;
        for (int i = 1; i < points.Count; i++)
            foreach (var p in v.EdgeOnScreen(points[i - 1], points[i], h))
            {
                if (p is not { } q)
                {
                    if (open) g.EndFigure(false);
                    open = false;
                    continue;
                }
                if (!open) { g.BeginFigure(q, false); last = q; }
                else if (Point.Distance(q, last) >= 1 || i == points.Count - 1) { g.LineTo(q); last = q; }
                open = true;
            }
        if (open) g.EndFigure(false);
        return line;
    }
}
