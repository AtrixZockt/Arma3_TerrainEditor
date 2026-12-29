using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The outlines of zones over the 3D image while the zone tool is in use: the zone worked on in orange with its
/// corners, clearings in white dashes, and the outline being drawn. The strip where its edge grows is pale green, and
/// white crosses are places where nothing grows again. Like the brush's ring it is drawn here and not
/// in the 3D scene, so trees do not hide it.
/// </summary>
public sealed class ZoneOverlay : Control
{
    private static readonly Color Edit = Color.Parse("#FF9D3C");
    private static readonly IBrush EditBrush = new SolidColorBrush(Edit).ToImmutable();
    private static readonly IPen Shadow = new Pen(new SolidColorBrush(Colors.Black, 0.45).ToImmutable(), 4).ToImmutable();
    private static readonly IPen ActiveLine = new Pen(EditBrush, 2).ToImmutable();
    private static readonly IPen OtherLine = new Pen(new SolidColorBrush(Edit, 0.6).ToImmutable(), 1.2).ToImmutable();
    private static readonly IPen ActiveDashes = new Pen(Brushes.White, 2, new DashStyle([3, 2], 0)).ToImmutable();
    private static readonly IPen OtherDashes = new Pen(new SolidColorBrush(Colors.White, 0.65).ToImmutable(), 1.2, new DashStyle([4, 3], 0)).ToImmutable();
    private static readonly IBrush ClearFill = new SolidColorBrush(Colors.Black, 0.22).ToImmutable();
    private static readonly IPen CornerEdge = new Pen(new SolidColorBrush(Color.Parse("#3A3A3A")).ToImmutable(), 1).ToImmutable();
    private static readonly IPen PickedEdge = new Pen(Brushes.White, 1.5).ToImmutable();

    private static readonly Color Strip = Color.Parse("#C6E05C");
    private static readonly IBrush StripFill = new SolidColorBrush(Strip, 0.13).ToImmutable();
    private static readonly IPen StripLine = new Pen(new SolidColorBrush(Strip).ToImmutable(), 1.3, new DashStyle([4, 3], 0)).ToImmutable();
    private static readonly IPen Cross = new Pen(Brushes.White, 1.6).ToImmutable();
    private static readonly IPen CrossShadow = new Pen(new SolidColorBrush(Colors.Black, 0.55).ToImmutable(), 3.4).ToImmutable();
    private const int MostCrosses = 5000;

    private TerrainViewport? viewport;

    public ZoneOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null) viewport.ZonesMoved -= InvalidateVisual;
            viewport = value;
            if (viewport is not null) viewport.ZonesMoved += InvalidateVisual;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (viewport is not { Session: { IsZone: true, Terrain.World: { } world } session } v) return;
        var active = session.SelectedZone;
        foreach (var z in world.Zones)
            if (z.Id != active?.Id) DrawOutline(context, v, world.Heights, z.Points, z.KeepClear, false);
        if (active is not null)
        {
            if (session.ZoneMode == ZoneMode.Edit)
            {
                foreach (var (outer, inner, closed) in session.ZoneStrip) DrawStrip(context, v, world.Heights, outer, inner, closed);
                if (session.ShowKeptPlaces) DrawKept(context, v, world.Heights, active);
            }
            DrawOutline(context, v, world.Heights, active.Points, active.KeepClear, session.ZoneMode == ZoneMode.Edit);
            if (session.ZoneMode == ZoneMode.Edit) DrawCorners(context, v, world.Heights, active, session.SelectedCorner);
        }
        if (session.ZoneMode != ZoneMode.Edit) DrawDrawing(context, v, world.Heights, session);
    }

    private static void DrawOutline(DrawingContext context, TerrainViewport v, HeightField heights, Vector2[] points, bool clear, bool active)
    {
        var line = Line(v, heights, points, true, out bool whole);
        if (active) context.DrawGeometry(null, Shadow, line);
        context.DrawGeometry(clear && whole ? ClearFill : null, clear ? active ? ActiveDashes : OtherDashes : active ? ActiveLine : OtherLine, line);
    }

    private static void DrawStrip(DrawingContext context, TerrainViewport v, HeightField heights, Vector2[] outer, Vector2[] inner, bool closed)
    {
        if (closed)
        {
            // Two rings: filled between them.
            var (a, b) = (Line(v, heights, outer, true, out bool one), Line(v, heights, inner, true, out bool two));
            if (one && two) context.DrawGeometry(StripFill, null, new CombinedGeometry(GeometryCombineMode.Xor, a, b));
        }
        else
        {
            var area = Line(v, heights, [.. outer, .. inner.Reverse()], true, out bool whole);
            if (whole) context.DrawGeometry(StripFill, null, area);
        }
        context.DrawGeometry(null, StripLine, Line(v, heights, inner, closed, out _));
    }

    private static void DrawKept(DrawingContext context, TerrainViewport v, HeightField heights, Zone zone)
    {
        var view = new Rect(v.Bounds.Size);
        int left = MostCrosses;
        foreach (var k in zone.Kept)
        {
            if (v.OnScreen(k.At, heights) is not { } at || !view.Contains(at)) continue;
            if (left-- == 0) return;
            foreach (var pen in new[] { CrossShadow, Cross })
            {
                context.DrawLine(pen, at + new Point(-3.5, -3.5), at + new Point(3.5, 3.5));
                context.DrawLine(pen, at + new Point(-3.5, 3.5), at + new Point(3.5, -3.5));
            }
        }
    }

    /// <summary>The outline laid on the ground. Where it passes behind the camera it breaks, and is no longer whole.</summary>
    private static StreamGeometry Line(TerrainViewport v, HeightField heights, IReadOnlyList<Vector2> points, bool closed, out bool whole) =>
        ScreenShape.Of(Enumerable.Range(0, closed ? points.Count : points.Count - 1).SelectMany(i => v.EdgeOnScreen(points[i], points[(i + 1) % points.Count], heights)), v.Bounds.Size, closed, out whole);

    private static void DrawCorners(DrawingContext context, TerrainViewport v, HeightField heights, Zone zone, int picked)
    {
        var points = zone.Points;
        for (int i = 0; i < points.Length; i++)
        {
            // A dot in the middle of an edge says that a corner can be added there.
            var next = points[(i + 1) % points.Length];
            if (v.OnScreen(points[i], heights) is { } a && v.OnScreen(next, heights) is { } b && Point.Distance(a, b) > 44 &&
                v.OnScreen((points[i] + next) / 2, heights) is { } middle)
                context.DrawEllipse(zone.KeepClear ? Brushes.White : EditBrush, null, middle, 2.5, 2.5);
        }
        for (int i = 0; i < points.Length; i++)
            if (v.OnScreen(points[i], heights) is { } at) DrawCorner(context, at, i == picked, i == v.ZoneHot.Corner);
    }

    private static void DrawCorner(DrawingContext context, Point at, bool picked, bool hot)
    {
        double half = picked || hot ? 5.5 : 4;
        context.DrawRectangle(picked ? EditBrush : Brushes.White, picked ? PickedEdge : CornerEdge, new Rect(at.X - half, at.Y - half, half * 2, half * 2));
    }

    private static void DrawDrawing(DrawingContext context, TerrainViewport v, HeightField heights, EditorSession session)
    {
        var points = session.ZoneDrawing.ToList();
        bool clear = session.ZoneMode == ZoneMode.DrawClearing;
        if (v.ZonePointer is { } mouse && !v.ClosesZone) points.Add(mouse);
        if (points.Count > 1)
        {
            var line = Line(v, heights, points, false, out _);
            context.DrawGeometry(null, Shadow, line);
            context.DrawGeometry(null, clear ? ActiveDashes : ActiveLine, line);
            // How it would close now.
            if (points.Count > 2) context.DrawGeometry(null, clear ? OtherDashes : OtherLine, Line(v, heights, [points[^1], points[0]], false, out _));
        }
        for (int i = 0; i < session.ZoneDrawing.Count; i++)
            if (v.OnScreen(session.ZoneDrawing[i], heights) is { } at) DrawCorner(context, at, false, i == 0 && v.ClosesZone);
    }
}
