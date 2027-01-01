using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The rivers over the scene and the map, while their tool is in use: the one worked on with its points, its banks and the end of the water, the others as thin lines, and the line being drawn.</summary>
public sealed class RiverOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C"), Dark = Color.Parse("#191919"), Blue = Color.Parse("#5FB3D9");
    private static readonly IImmutableBrush Edit = new ImmutableSolidColorBrush(Orange), Water = new ImmutableSolidColorBrush(Blue);
    private static readonly IPen Shadow = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.45), 4, lineJoin: PenLineJoin.Round);
    private static readonly IPen Line = new ImmutablePen(Edit, 2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Other = new ImmutablePen(new ImmutableSolidColorBrush(Blue, 0.75), 1.4, lineJoin: PenLineJoin.Round);
    private static readonly IPen NotDug = new ImmutablePen(new ImmutableSolidColorBrush(Blue, 0.75), 1.4, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen Dashes = new ImmutablePen(Edit, 2, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen Bank = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.85), 1.3, new ImmutableDashStyle([5, 4], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen DotEdge = new ImmutablePen(new ImmutableSolidColorBrush(Dark), 1.6), PickedEdge = new ImmutablePen(Brushes.White, 1.6);
    private static readonly IImmutableBrush Back = new ImmutableSolidColorBrush(Dark, 0.6);

    private TerrainViewport? viewport;

    public RiverOverlay()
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
                viewport.RiversMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.RiversMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>What was drawn last, for tests.</summary>
    internal (int Lines, int Points, bool Water) Drawn { get; private set; }

    public override void Render(DrawingContext context)
    {
        Drawn = default;
        if (viewport is not { Session: { IsRiver: true, Terrain.World.Heights: { } h } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        int lines = 0, points = 0;
        bool water = false;
        var active = s.SelectedRiver;
        foreach (var r in s.RiverList)
        {
            if (r.Id == active?.Id) continue;
            context.DrawGeometry(null, r.Dug ? Other : NotDug, On(v, h, r.Line));
            lines++;
        }
        if (active is { Points.Length: > 1 })
        {
            var way = active.Way;
            foreach (float side in (float[])[-1, 1]) context.DrawGeometry(null, Bank, On(v, h, [.. Enumerable.Range(0, way.At.Length).Where(k => k % 3 == 0 || k == way.At.Length - 1).Select(k => way.At[k] + way.Side(k) * (way.Half[k] * side))]));
            var line = On(v, h, active.Line);
            context.DrawGeometry(null, Shadow, line);
            context.DrawGeometry(null, active.Dug && !s.RiverIsStale ? Line : Dashes, line);
            lines++;
            for (int i = 0; i < active.Points.Length; i++) points += Dot(context, v.OnScreen(active.Points[i], h), i == s.RiverPoint, v.RiverHot is (RiverPart.Point, var hot) && hot == i);
            if (s.SelectedBed is { Wet: > 0 } bed && v.OnScreen(bed.WaterEnd, h) is { } end)
            {
                water = true;
                double size = v.RiverHot.Part == RiverPart.Water ? 7.5 : 6;
                context.DrawEllipse(Water, PickedEdge, end, size, size);
                var text = new FormattedText(Tr("Water up to here"), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 11, Brushes.White);
                context.FillRectangle(Back, new Rect(end.X + 10, end.Y - text.Height / 2 - 1, text.Width + 8, text.Height + 2), 3);
                context.DrawText(text, new Point(end.X + 14, end.Y - text.Height / 2));
            }
        }
        if (s.DrawsRiver && s.RiverDrawing.Count > 0)
        {
            var set = s.RiverDrawing.ToArray();
            if (v.RiverPointer is { } mouse && Vector2.Distance(mouse, set[^1]) > 0.5f) context.DrawGeometry(null, Dashes, On(v, h, RoadCurve.Through([.. set, mouse])));
            else if (set.Length > 1) context.DrawGeometry(null, Line, On(v, h, RoadCurve.Through(set)));
            foreach (var p in set) points += Dot(context, v.OnScreen(p, h), false, false);
        }
        Drawn = (lines, points, water);
    }

    private static int Dot(DrawingContext context, Point? at, bool picked, bool hot)
    {
        if (at is not { } p) return 0;
        double r = picked || hot ? 5.8 : 4.4;
        context.DrawEllipse(picked ? Edit : Brushes.White, picked ? PickedEdge : DotEdge, p, r, r);
        return 1;
    }

    private static StreamGeometry On(TerrainViewport v, HeightField heights, IReadOnlyList<Vector2> line) =>
        ScreenShape.Of(Enumerable.Range(0, line.Count - 1).SelectMany(i => v.EdgeOnScreen(line[i], line[i + 1], heights)), v.Bounds.Size, false, out _);
}
