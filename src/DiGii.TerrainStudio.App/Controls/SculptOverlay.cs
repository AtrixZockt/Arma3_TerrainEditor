using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The height brush over the picture: its edge laid on the ground, dashed where the soft edge begins, a cross in the middle; for a
/// ramp both ends and the line between them. The surface brush of the Ground mode looks the same. In the scene also the roads around, which it does not draw yet, and the legend.
/// </summary>
public sealed class SculptOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C");
    private static readonly IImmutableBrush Fill = new ImmutableSolidColorBrush(Orange, 0.06);
    private static readonly IPen Shadow = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#191919"), 0.5), 5);
    private static readonly IPen Edge = new ImmutablePen(new ImmutableSolidColorBrush(Orange), 2.2);
    private static readonly IPen Inner = new ImmutablePen(new ImmutableSolidColorBrush(Orange, 0.75), 1.3, new ImmutableDashStyle([4, 3], 0));
    private static readonly IPen Along = new ImmutablePen(new ImmutableSolidColorBrush(Orange), 2, new ImmutableDashStyle([3.5, 2.5], 0));
    private static readonly IPen Blocked = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#9B9B9B")), 2, new ImmutableDashStyle([3, 3], 0));
    private static readonly IPen From = new ImmutablePen(Brushes.White, 1.8, new ImmutableDashStyle([4, 3], 0));
    private static readonly IPen Cross = new ImmutablePen(Brushes.White, 1.8), CrossShadow = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#191919"), 0.5), 3.6);

    private TerrainViewport? viewport;

    public SculptOverlay()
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
                viewport.SculptMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.SculptMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>The rings drawn last, for tests: 1 for a brush, 2 for a ramp.</summary>
    internal int Rings { get; private set; }

    public override void Render(DrawingContext context)
    {
        Rings = 0;
        if (viewport is not { Session: { IsObjects: false, IsRoads: false, Terrain.World: { } world } session } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        if (session.IsGround) { DrawPaint(context, v, session, world); return; }
        var settings = session.Sculpt;
        if (!v.IsMap && settings.Ground != GroundColour.Satellite) Legend.Draw(context, Bounds.Size, settings.Ground, world);
        if (v.SculptGround is not { } ground || session.IsFill && !session.IsPickingHeight) return; // the areas have an overlay of their own

        var sheet = new Sheet(v.Camera, world.Heights, (float)Bounds.Width, (float)Bounds.Height);
        var at = new Vector2(ground.X, ground.Z);
        if (!v.IsMap && settings.Roads && world.Roads is { } roads)
            BrushOverlay.DrawRoads(context, roads.Near(at.X, at.Y, settings.Radius + 150), world.Heights, v.Camera, sheet.Width, sheet.Height);

        if (session.IsPickingHeight) { DrawCross(context, sheet, at); return; }
        var edge = !session.IsSculpting && session.SculptProblem(settings.Tool) is not null ? Blocked : Edge;
        if (session.RampStart is { } start)
        {
            DrawLine(context, sheet, start, at);
            DrawRing(context, sheet, start, settings.Radius, edge);
        }
        DrawRing(context, sheet, at, settings.Radius, edge);
        float inside = settings.Radius * (1 - settings.Edge / 100);
        if (settings.Edge > 0 && inside > settings.Radius * 0.02f && settings.Tool != HeightTool.Ramp && edge == Edge && Ring(sheet, at, inside, out _) is { } inner)
            context.DrawGeometry(null, Inner, inner);
        DrawCross(context, sheet, at);
    }

    private void DrawPaint(DrawingContext context, TerrainViewport v, EditorSession session, World.TerrainWorld world)
    {
        if (session.IsPicture) { DrawPicture(context, v, session, world); return; }
        var settings = session.Paint;
        if (settings.Tiles && settings.Ground != GroundColour.Satellite && session.Mask is not null) Legend.DrawTiles(context, Bounds.Size);
        if (session.IsFill) return;
        if (v.SculptGround is not { } ground) return;
        var sheet = new Sheet(v.Camera, world.Heights, (float)Bounds.Width, (float)Bounds.Height);
        var at = new Vector2(ground.X, ground.Z);
        bool ring = settings.Tool is not (SurfaceTool.Fill or SurfaceTool.Everywhere);
        if (!v.ShowsRoads && (settings.Roads || settings.Tool == SurfaceTool.Roads) && world.Roads is { } roads)
            BrushOverlay.DrawRoads(context, roads.Near(at.X, at.Y, (ring ? settings.Radius : 0) + 150), world.Heights, v.Camera, sheet.Width, sheet.Height);
        if (ring)
        {
            var edge = session.Mask is null || settings.Tool == SurfaceTool.Roads && world.Roads is null ? Blocked : Edge;
            DrawRing(context, sheet, at, settings.Radius, edge);
            float inside = settings.Radius * (1 - settings.Edge / 100);
            if (settings.Edge > 0 && inside > settings.Radius * 0.02f && edge == Edge) context.DrawGeometry(null, Inner, Ring(sheet, at, inside, out _));
        }
        DrawCross(context, sheet, at);
    }

    /// <summary>The brush on the satellite picture, and with it the place that is copied from.</summary>
    private void DrawPicture(DrawingContext context, TerrainViewport v, EditorSession session, World.TerrainWorld world)
    {
        if (v.SculptGround is not { } ground) return;
        var settings = session.Picture;
        var sheet = new Sheet(v.Camera, world.Heights, (float)Bounds.Width, (float)Bounds.Height);
        var at = new Vector2(ground.X, ground.Z);
        if (!v.ShowsRoads && session.Paint.Roads && world.Roads is { } roads)
            BrushOverlay.DrawRoads(context, roads.Near(at.X, at.Y, settings.Radius + 150), world.Heights, v.Camera, sheet.Width, sheet.Height);
        if (!session.IsPicking)
        {
            if (session.CopySourceAt(at) is { } from)
            {
                var ring = Ring(sheet, from, settings.Radius, out _);
                context.DrawGeometry(null, Shadow, ring);
                context.DrawGeometry(null, From, ring);
                DrawCross(context, sheet, from);
                Rings++;
            }
            var edge = session.Mask is null || session.PictureProblem is not null ? Blocked : Edge;
            DrawRing(context, sheet, at, settings.Radius, edge);
            float inside = settings.Radius * (1 - settings.Edge / 100);
            if (settings.Edge > 0 && inside > settings.Radius * 0.02f && edge == Edge) context.DrawGeometry(null, Inner, Ring(sheet, at, inside, out _));
        }
        DrawCross(context, sheet, at);
    }

    private readonly record struct Sheet(Camera Camera, HeightField Heights, float Width, float Height)
    {
        public Point? At(float x, float z) => Camera.WorldToScreen(new Vector3(x, Heights.Sample(x, z) + 0.2f, z), Width, Height) is { } q ? new Point(q.X, q.Y) : null;
    }

    private void DrawRing(DrawingContext context, Sheet sheet, Vector2 at, float radius, IPen edge)
    {
        var ring = Ring(sheet, at, radius, out bool whole);
        context.DrawGeometry(null, Shadow, ring);
        context.DrawGeometry(whole && edge == Edge ? Fill : null, edge, ring);
        Rings++;
    }

    private static StreamGeometry Ring(Sheet sheet, Vector2 at, float radius, out bool whole)
    {
        const int parts = 96;
        var ring = new StreamGeometry();
        whole = true;
        using var g = ring.Open();
        bool open = false;
        for (int i = 0; i <= parts; i++)
        {
            float a = i % parts * MathF.Tau / parts;
            if (sheet.At(at.X + MathF.Cos(a) * radius, at.Y + MathF.Sin(a) * radius) is not { } q)
            {
                // Behind the camera: the line breaks there.
                if (open) g.EndFigure(false);
                open = whole = false;
                continue;
            }
            if (!open) g.BeginFigure(q, true);
            else g.LineTo(q);
            open = true;
        }
        if (open) g.EndFigure(whole);
        return ring;
    }

    private static void DrawLine(DrawingContext context, Sheet sheet, Vector2 from, Vector2 to)
    {
        int steps = Math.Clamp((int)(Vector2.Distance(from, to) / sheet.Heights.CellSize), 1, 400);
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            bool open = false;
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector2.Lerp(from, to, i / (float)steps);
                if (sheet.At(p.X, p.Y) is not { } q)
                {
                    if (open) g.EndFigure(false);
                    open = false;
                    continue;
                }
                if (!open) g.BeginFigure(q, false);
                else g.LineTo(q);
                open = true;
            }
            if (open) g.EndFigure(false);
        }
        context.DrawGeometry(null, Shadow, line);
        context.DrawGeometry(null, Along, line);
    }

    private static void DrawCross(DrawingContext context, Sheet sheet, Vector2 at)
    {
        if (sheet.At(at.X, at.Y) is not { } q) return;
        foreach (var pen in (IPen[])[CrossShadow, Cross])
        {
            context.DrawLine(pen, q - new Point(7, 0), q + new Point(7, 0));
            context.DrawLine(pen, q - new Point(0, 7), q + new Point(0, 7));
        }
    }
}
