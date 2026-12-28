using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The airfields over the scene and the map: the runway, the way planes come in and leave, and the taxiways.</summary>
public sealed class AirfieldOverlay : Control
{
    private static readonly Color LandColour = Color.Parse("#62BDF5"), LeaveColour = Color.Parse("#FF9D3C"), Dark = Color.Parse("#191919");
    /// <summary>Everything about landing is blue, everything about taking off orange, in the panels too.</summary>
    public static readonly IImmutableBrush Land = new ImmutableSolidColorBrush(LandColour), Leave = new ImmutableSolidColorBrush(LeaveColour);
    private static readonly IImmutableBrush Strip = new ImmutableSolidColorBrush(Colors.White, 0.16), OtherStrip = new ImmutableSolidColorBrush(Colors.White, 0.08), Curtain = new ImmutableSolidColorBrush(LandColour, 0.16);
    private static readonly IPen Edge = new ImmutablePen(Brushes.White.ToImmutable(), 1.8, lineJoin: PenLineJoin.Round), OtherEdge = new ImmutablePen(new ImmutableSolidColorBrush(Colors.White, 0.7), 1.2, lineJoin: PenLineJoin.Round);
    private static readonly IPen Shadow = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.45), 4.5, lineJoin: PenLineJoin.Round);
    private static readonly IPen LandLine = new ImmutablePen(Land, 2.2, lineJoin: PenLineJoin.Round), LeaveLine = new ImmutablePen(Leave, 2.2, lineJoin: PenLineJoin.Round), Post = new ImmutablePen(new ImmutableSolidColorBrush(LandColour, 0.55), 1);
    private static readonly IPen LandDashes = new ImmutablePen(Land, 2, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round), LeaveDashes = new ImmutablePen(Leave, 2, new ImmutableDashStyle([4, 3], 0), lineJoin: PenLineJoin.Round);
    private static readonly IPen Roll = new ImmutablePen(Leave, 2.4, new ImmutableDashStyle([7, 4], 0));
    private static readonly IPen DotEdge = new ImmutablePen(new ImmutableSolidColorBrush(Dark), 1.4), PickedEdge = new ImmutablePen(Brushes.White.ToImmutable(), 1.8);
    private static readonly IPen Halo = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.8), 3, lineJoin: PenLineJoin.Round), White = new ImmutablePen(Brushes.White.ToImmutable(), 2.2), WhiteShadow = new ImmutablePen(new ImmutableSolidColorBrush(Dark, 0.45), 5);
    private static readonly Typeface Plain = new("Segoe UI"), Strong = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);

    /// <summary>How much of the way in is shown.</summary>
    private const float Shown = 700;

    private TerrainViewport? viewport;

    public AirfieldOverlay()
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
                viewport.AirfieldsMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.AirfieldsMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>What was drawn last, for tests.</summary>
    internal List<string> Labels { get; } = [];
    internal int Dots { get; private set; }

    public override void Render(DrawingContext context)
    {
        Labels.Clear();
        Dots = 0;
        if (viewport is not { Session: { IsAirfields: true, Terrain.World.Heights: { } h } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        var picked = s.SelectedAirfield;
        foreach (var f in s.AirfieldList) if (f.Id != picked?.Id) Runway(context, v, h, f, false);
        if (picked is not null) One(context, v, h, s, picked);
        if (s.RunwayDrawing is { } d && d.From != d.To)
        {
            var f = new Airfield { Width = Vector2.Distance(d.From, d.To) < 1000 ? 30 : 40 }.Between(d.From, d.To);
            Runway(context, v, h, f, true);
            if (v.OnScreen(d.To, h) is { } end) Write(context, Tr($"{f.Length:0} m, {f.Heading:0}°"), 14, Strong, end + new Point(0, -22), Brushes.White);
        }
        Drawn(context, v, h, s);
        if (s.ProfilePlace is { } place && v.OnScreen(place, h) is { } spot)
            foreach (var pen in (IPen[])[WhiteShadow, White])
            {
                context.DrawLine(pen, spot - new Point(8, 0), spot + new Point(8, 0));
                context.DrawLine(pen, spot - new Point(0, 8), spot + new Point(0, 8));
            }
    }

    private void One(DrawingContext context, TerrainViewport v, HeightField h, EditorSession s, Airfield f)
    {
        Runway(context, v, h, f, true);
        if (s.FlightPaths) WayIn(context, v, h, f);
        // Taking off: along the runway to the end planes leave over.
        var from = f.LeavesBack ? f.End : f.Start;
        var roll = Line(v, h, [from + f.Leaving * (f.Length * 0.3f), from + f.Leaving * (f.Length * 0.88f)]);
        Draw(context, roll, Roll, shadow: true);
        Arrow(context, roll, Leave);

        if (s.Taxiways)
        {
            Draw(context, Line(v, h, f.TaxiIn), LeaveDashes, shadow: true);
            Draw(context, Line(v, h, f.TaxiOff), LandDashes, shadow: true);
            // The parking place belongs to both: it is drawn with the way after landing, on top.
            Points(f.TaxiIn, AirfieldPart.TaxiIn, Leave);
            Points(f.TaxiOff, AirfieldPart.TaxiOff, Land);
            if (f.TaxiOff.Count > 0 && v.OnScreen(f.TaxiOff[^1], h) is { } stand) Write(context, Tr("Parking"), 12, Plain, stand + new Point(0, -16), Brushes.White);
        }

        foreach (var (end, part) in new[] { (f.Start, AirfieldPart.Start), (f.End, AirfieldPart.End) })
            if (v.OnScreen(end, h) is { } p) Dot(p, v.AirfieldHot.Part == part ? 7 : 5.4, Brushes.White, DotEdge);
        if (v.OnScreen(f.Start, h) is { } a && v.OnScreen(f.End, h) is { } b && Point.Distance(a, b) is > 30 and var l)
        {
            var along = (b - a) / l;
            Write(context, f.StartNumber, 16, Strong, a - along * 24, Brushes.White);
            Write(context, f.EndNumber, 16, Strong, b + along * 24, Brushes.White);
        }

        void Points(IReadOnlyList<Vector2> way, AirfieldPart part, IImmutableBrush brush)
        {
            for (int i = 0; i < way.Count; i++)
            {
                var spot = new AirfieldSpot(part, i);
                if (v.OnScreen(way[i], h) is { } p) Dot(p, v.AirfieldHot == spot || s.AirfieldPoint == spot ? 5.6 : 3.8, brush, s.AirfieldPoint == spot ? PickedEdge : DotEdge);
            }
        }

        void Dot(Point at, double r, IBrush brush, IPen edge)
        {
            Dots++;
            context.DrawEllipse(brush, edge, at, r, r);
        }
    }

    private void Runway(DrawingContext context, TerrainViewport v, HeightField h, Airfield f, bool picked)
    {
        var c = f.Corners;
        var around = Line(v, h, [c[0], c[1], c[2], c[3], c[0]]);
        if (ScreenShape.Of(around, Bounds.Size, true, out bool whole) is var inside && whole) context.DrawGeometry(picked ? Strip : OtherStrip, null, inside);
        Draw(context, around, picked ? Edge : OtherEdge, picked);
    }

    /// <summary>The last part of the way down, as a curtain that stands on the ground, so its height can be seen.</summary>
    private void WayIn(DrawingContext context, TerrainViewport v, HeightField h, Airfield f)
    {
        var (down, back) = (f.Touchdown, -f.Landing);
        float ground = MathF.Max(0, h.SurfaceHeight(down.X, down.Y));
        const int Steps = 28;
        var (path, foot) = (new List<Point?>(), new List<Point?>());
        for (int i = 0; i <= Steps; i++)
        {
            float d = Shown * i / Steps;
            var p = down + back * d;
            path.Add(v.OnScreen(p, h, ground + d * f.Glide + 0.2f));
            bool on = p.X >= 0 && p.Y >= 0 && p.X < h.SizeX && p.Y < h.SizeZ;
            foot.Add(v.OnScreen(p, h, MathF.Max(0, on ? h.SurfaceHeight(p.X, p.Y) : 0) + 0.2f));
        }
        if (ScreenShape.Of(path.Concat(foot.AsEnumerable().Reverse()), Bounds.Size, true, out bool whole) is var curtain && whole) context.DrawGeometry(Curtain, null, curtain);
        for (int i = 4; i <= Steps; i += 4) if (path[i] is { } top && foot[i] is { } low) context.DrawLine(Post, top, low);
        Draw(context, path, LandLine, shadow: true);
        Arrow(context, [.. path.AsEnumerable().Reverse()], Land);
        if (path[^1] is { } far) Write(context, string.Create(CultureInfo.InvariantCulture, $"{f.GlideDegrees:0.0}°"), 13, Strong, far + new Point(0, -14), Land);
    }

    private void Drawn(DrawingContext context, TerrainViewport v, HeightField h, EditorSession s)
    {
        if (s.AirfieldMode is not (AirfieldMode.TaxiOff or AirfieldMode.TaxiIn) || s.TaxiDrawing.Count == 0) return;
        bool off = s.AirfieldMode == AirfieldMode.TaxiOff;
        Draw(context, Line(v, h, s.TaxiDrawing), off ? LandLine : LeaveLine, shadow: true);
        if (s.CursorGround is { } g) Draw(context, Line(v, h, [s.TaxiDrawing[^1], new(g.X, g.Z)]), off ? LandDashes : LeaveDashes, shadow: false);
        foreach (var p in s.TaxiDrawing) if (v.OnScreen(p, h) is { } dot) { Dots++; context.DrawEllipse(off ? Land : Leave, DotEdge, dot, 4.6, 4.6); }
    }

    /// <summary>A way as it lies on the ground.</summary>
    private static List<Point?> Line(TerrainViewport v, HeightField h, IReadOnlyList<Vector2> way)
    {
        var made = new List<Point?>();
        for (int i = 1; i < way.Count; i++) made.AddRange(v.EdgeOnScreen(way[i - 1], way[i], h).Skip(i > 1 ? 1 : 0));
        return made;
    }

    private void Draw(DrawingContext context, List<Point?> line, IPen pen, bool shadow)
    {
        var shape = ScreenShape.Line(line, Bounds.Size);
        if (shadow) context.DrawGeometry(null, Shadow, shape);
        context.DrawGeometry(null, pen, shape);
    }

    /// <summary>At the end of a line, along its last piece that is long enough to have a direction.</summary>
    private void Arrow(DrawingContext context, List<Point?> line, IImmutableBrush brush)
    {
        if (line.Count < 2 || line[^1] is not { } tip) return;
        for (int i = line.Count - 2; i >= 0; i--)
        {
            if (line[i] is not { } p) return;
            if (Point.Distance(p, tip) is var l && l < 6) continue;
            var along = (tip - p) / l;
            var side = new Point(-along.Y, along.X);
            var shape = ScreenShape.Of([tip + along * 5, tip - along * 9 + side * 6, tip - along * 9 - side * 6], Bounds.Size, true, out _);
            context.DrawGeometry(brush, DotEdge, shape);
            return;
        }
    }

    private void Write(DrawingContext context, string text, double size, Typeface face, Point middle, IBrush brush)
    {
        var shape = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);
        var corner = middle - new Point(shape.Width / 2, shape.Height / 2);
        if (corner.X > Bounds.Width || corner.Y > Bounds.Height || corner.X + shape.Width < 0 || corner.Y + shape.Height < 0) return;
        Labels.Add(text);
        if (shape.BuildGeometry(corner) is { } outline) context.DrawGeometry(null, Halo, outline);
        context.DrawText(shape, corner);
    }
}
