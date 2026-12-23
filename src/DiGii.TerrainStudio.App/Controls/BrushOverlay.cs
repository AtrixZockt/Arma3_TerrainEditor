using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The brush over the 3D image: its circle laid on the ground, and a disc in the item's colour where each object
/// would stand, as wide as the model. The roads around are laid over it too: the scene does not draw roads yet, and
/// the gaps the brush leaves for them would look like a fault. Drawn here and not in the 3D scene, so trees do not hide it.
/// </summary>
public sealed class BrushOverlay : Control
{
    /// <summary>A colour for each item of the mix, in order; more items start again.</summary>
    public static IReadOnlyList<Color> ItemColors { get; } =
        new[] { "#FF9D3C", "#7CC36A", "#4C9AFF", "#E57BA6", "#D9C24E", "#A28BE0", "#54C7C0", "#D5754B" }.Select(Color.Parse).ToArray();

    private static readonly (IBrush Fill, IPen Line)[] Items = ItemColors
        .Select(c => ((IBrush)new SolidColorBrush(c, 0.42).ToImmutable(), (IPen)new Pen(new SolidColorBrush(c).ToImmutable(), 1.2).ToImmutable())).ToArray();
    private static readonly IPen Shadow = new Pen(new SolidColorBrush(Colors.Black, 0.45).ToImmutable(), 4).ToImmutable();
    private static readonly IPen PaintRing = new Pen(new SolidColorBrush(Color.Parse("#FF9D3C")).ToImmutable(), 2).ToImmutable();
    private static readonly IPen EraseRing = new Pen(new SolidColorBrush(Color.Parse("#FF6B5E")).ToImmutable(), 2).ToImmutable();
    private static readonly IPen BlockedRing = new Pen(new SolidColorBrush(Color.Parse("#9B9B9B")).ToImmutable(), 2, new DashStyle([3, 3], 0)).ToImmutable();
    private static readonly IBrush EraseFill = new SolidColorBrush(Color.Parse("#FF6B5E"), 0.12).ToImmutable();

    private static readonly IBrush RoadFill = new SolidColorBrush(Colors.White, 0.28).ToImmutable();

    private const int MostDiscs = 3000;
    private TerrainViewport? viewport;

    public BrushOverlay()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null) viewport.BrushMoved -= InvalidateVisual;
            viewport = value;
            if (viewport is not null) viewport.BrushMoved += InvalidateVisual;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (viewport is not { BrushGround: { } ground, Session: { Terrain.World: { } world } session } v) return;
        float w = (float)Bounds.Width, h = (float)Bounds.Height;
        var camera = v.Camera;

        if (v.BrushMode == BrushMode.Paint && session.Brush.AvoidRoads && !v.ShowsRoads && world.Roads is { } roads)
            DrawRoads(context, roads.Near(ground.X, ground.Z, session.Brush.Radius + 60), world.Heights, camera, w, h);

        // The objects, far ones first so near ones lie on top.
        float flat = Math.Clamp(MathF.Abs(MathF.Sin(camera.Pitch)), 0.2f, 1);
        foreach (var p in v.BrushPreview.Take(MostDiscs).OrderByDescending(p => Vector3.DistanceSquared(p.Ground, camera.Position)))
        {
            if (camera.WorldToScreen(p.Ground, w, h) is not { } c || camera.WorldToScreen(p.Ground + camera.Right * p.Radius, w, h) is not { } side) continue;
            double rx = Math.Clamp(Vector2.Distance(c, side), 2.5, 400);
            var (fill, line) = Items[p.Item % Items.Length];
            context.DrawEllipse(fill, line, new Point(c.X, c.Y), rx, Math.Max(2.5, rx * flat));
        }

        DrawRing(context, ground, session, v, world.Heights, camera, w, h);
    }

    /// <summary>Each piece of road as a strip of its real width, in steps of 10 m so it follows the ground.</summary>
    internal static void DrawRoads(DrawingContext context, List<(Vector2 A, Vector2 B, float Half)> pieces, HeightField heights, Camera camera, float w, float h)
    {
        var strips = new StreamGeometry();
        using (var g = strips.Open())
        {
            g.SetFillRule(FillRule.NonZero); // where strips overlap at a bend they stay one surface
            foreach (var (a, b, half) in pieces)
            {
                float length = Vector2.Distance(a, b);
                if (length < 0.01f) continue;
                var along = (b - a) / length;
                var side = new Vector2(-along.Y, along.X) * half;
                int steps = Math.Max(1, (int)MathF.Ceiling(length / 10));
                for (int i = 0; i < steps; i++)
                {
                    Vector2 p = a + along * (length * i / steps), q = a + along * (length * (i + 1) / steps);
                    if (At(p + side) is not { } c1 || At(q + side) is not { } c2 || At(q - side) is not { } c3 || At(p - side) is not { } c4) continue;
                    g.BeginFigure(c1, true);
                    g.LineTo(c2);
                    g.LineTo(c3);
                    g.LineTo(c4);
                    g.EndFigure(true);
                }
            }
        }
        context.DrawGeometry(RoadFill, null, strips);

        Point? At(Vector2 p) => camera.WorldToScreen(new Vector3(p.X, heights.Sample(p.X, p.Y) + 0.1f, p.Y), w, h) is { } s ? new Point(s.X, s.Y) : null;
    }

    private static void DrawRing(DrawingContext context, Vector3 ground, EditorSession session, TerrainViewport v, HeightField heights, Camera camera, float w, float h)
    {
        var ring = new StreamGeometry();
        bool whole = true;
        using (var g = ring.Open())
        {
            const int parts = 96;
            bool open = false;
            for (int i = 0; i <= parts; i++)
            {
                float a = i % parts * MathF.Tau / parts, x = ground.X + MathF.Cos(a) * session.Brush.Radius, z = ground.Z + MathF.Sin(a) * session.Brush.Radius;
                var at = camera.WorldToScreen(new Vector3(x, heights.Sample(x, z) + 0.2f, z), w, h);
                if (at is not { } q)
                {
                    // Behind the camera: the line breaks there.
                    if (open) g.EndFigure(false);
                    open = whole = false;
                    continue;
                }
                if (!open) g.BeginFigure(new Point(q.X, q.Y), true);
                else g.LineTo(new Point(q.X, q.Y));
                open = true;
            }
            if (open) g.EndFigure(whole);
        }
        bool erase = v.BrushMode != BrushMode.Paint;
        context.DrawGeometry(null, Shadow, ring);
        context.DrawGeometry(erase && whole ? EraseFill : null, session.BrushProblem(v.BrushMode) is not null ? BlockedRing : erase ? EraseRing : PaintRing, ring);
    }
}
