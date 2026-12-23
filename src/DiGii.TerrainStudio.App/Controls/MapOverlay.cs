using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// What a map has besides its picture: roads, the heights of the contour lines, place names, where the camera of the scene
/// stands, a scale bar, and what the colours mean.
/// </summary>
public sealed class MapOverlay : Control
{
    private static readonly Typeface Plain = new("Segoe UI"), Bold = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold), Italic = new("Segoe UI", FontStyle.Italic);
    private static readonly IBrush Plate = Brush("#202020", 0.82), PlateText = Brush("#E6E6E6");
    private static readonly IBrush Cone = Brush("#5AA9EC", 0.34), Eye = Brush("#4A90D0");
    private static readonly IPen EyeEdge = new ImmutablePen(Brushes.White, 1.8), Scale = new ImmutablePen(PlateText as IImmutableBrush, 1), Tick = new ImmutablePen(Brush("#E6E6E6", 0.8), 1);
    private static readonly Geometry ConeShape = Geometry.Parse("M0 0L-24-46A52 52 0 0 1 24-46z");
    private static readonly IBrush Picked = Brush("#FF9D3C", 0.3);
    private static readonly IPen PickedEdge = new ImmutablePen(Brush("#FF9D3C"), 2);

    private static readonly IImmutableBrush RoadEdge = Brush("#14120F", 0.65);
    private static readonly IImmutableBrush Asphalt = Brush("#8D8D8D"), Street = Brush("#CFC4B0"), Dirt = Brush("#B79A6E");

    /// <summary>Ink and halo of text: dark on the light colours of height and slope, light on the satellite picture.</summary>
    private sealed record Ink(IBrush Text, IPen Halo);
    private static readonly Ink OnLight = new(Brush("#1D1B18"), Halo("#FFFFFF", 0.72, 3)), OnPhoto = new(Brushes.White, Halo("#000000", 0.62, 3));
    private static readonly Ink SeaOnLight = OnLight with { Text = Brush("#123A5C") }, SeaOnPhoto = OnPhoto with { Text = Brush("#CFE6F5") };
    private static readonly Ink HeightOnLight = new(Brush("#4A2F18"), Halo("#F0EBD7", 0.75, 2.5)), HeightOnPhoto = new(Brush("#F0E6D8"), Halo("#14100C", 0.7, 2.5));

    private static ImmutableSolidColorBrush Brush(string c, double opacity = 1) => new(Color.Parse(c), opacity);
    private static IPen Halo(string c, double opacity, double width) => new ImmutablePen(Brush(c, opacity), width, lineJoin: PenLineJoin.Round);

    private readonly Dictionary<(string, Typeface, double), (FormattedText Text, Geometry? Outline)> texts = new();
    private TerrainViewport? viewport;

    public MapOverlay()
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
                viewport.CameraMoved -= InvalidateVisual;
                viewport.MapChanged -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is not null)
            {
                viewport.CameraMoved += InvalidateVisual;
                viewport.MapChanged += InvalidateVisual;
            }
        }
    }

    /// <summary>The place names written by the last drawing, for tests.</summary>
    internal List<string> Written { get; } = [];

    public override void Render(DrawingContext context)
    {
        Written.Clear();
        if (viewport is not { Session: { Terrain.World: { } world } session } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        if (texts.Count > 2000) texts.Clear();
        var map = new Sheet(v.Camera, (float)Bounds.Width, (float)Bounds.Height, v.MapScale);
        var o = session.Map;
        bool light = o.Ground != GroundColour.Satellite;
        if (o.Roads && world.Roads is { } roads) DrawRoads(context, map, roads);
        if (o.Contours) DrawHeights(context, map, world.Heights, light ? HeightOnLight : HeightOnPhoto);
        DrawSelection(context, map, world, session);
        DrawCamera(context, map, session.Shared.SceneCamera);
        if (o.Names) DrawNames(context, map, world, light);
        DrawScale(context, map);
        if (light) DrawLegend(context, o.Ground, world);
    }

    /// <summary>The part of the terrain on screen. A place is where it is on the map, whatever its height.</summary>
    private readonly record struct Sheet(Camera Camera, float Width, float Height, float MetresPerPixel)
    {
        public float West => Camera.Position.X - Width / 2 * MetresPerPixel;
        public float North => Camera.Position.Z + Height / 2 * MetresPerPixel;
        public Point At(float x, float z) => new((x - West) / MetresPerPixel, (North - z) / MetresPerPixel);
        public bool Shows(Point p, double margin) => p.X > -margin && p.Y > -margin && p.X < Width + margin && p.Y < Height + margin;
    }

    // ---- Roads ----

    private static void DrawRoads(DrawingContext context, Sheet map, RoadNetwork roads)
    {
        var shown = new List<(Geometry Line, double Width, IImmutableBrush Colour)>();
        foreach (var r in roads.Roads.OrderByDescending(r => r.Type)) // dirt first, so streets run over it
        {
            double width = Math.Max(1.2, r.Width / map.MetresPerPixel);
            if (Line(map, r.Points, width + 4) is { } line) shown.Add((line, width, r.Type <= 3 ? Asphalt : r.Type <= 5 ? Street : Dirt));
        }
        if (shown.Count == 0) return;
        // Close up the real surface shows through. All edges first: where roads meet no line crosses them.
        using (context.PushOpacity(map.MetresPerPixel < 0.8 ? 0.6 : 1))
        {
            foreach (var (line, width, _) in shown) context.DrawGeometry(null, new ImmutablePen(RoadEdge, width + (width > 4 ? 1.6 : 1.2), lineJoin: PenLineJoin.Round), line);
            foreach (var (line, width, colour) in shown) context.DrawGeometry(null, new ImmutablePen(colour, width, lineJoin: PenLineJoin.Round), line);
        }
    }

    /// <summary>The parts of a line that are on screen, or null.</summary>
    private static StreamGeometry? Line(Sheet map, Vector2[] points, double margin)
    {
        StreamGeometry? line = null;
        StreamGeometryContext? g = null;
        bool open = false;
        for (int i = 1; i < points.Length; i++)
        {
            Point a = map.At(points[i - 1].X, points[i - 1].Y), b = map.At(points[i].X, points[i].Y);
            bool seen = Math.Max(a.X, b.X) > -margin && Math.Max(a.Y, b.Y) > -margin && Math.Min(a.X, b.X) < map.Width + margin && Math.Min(a.Y, b.Y) < map.Height + margin;
            if (!seen)
            {
                if (open) g!.EndFigure(false);
                open = false;
                continue;
            }
            g ??= (line = new StreamGeometry()).Open();
            if (!open) g.BeginFigure(a, false);
            g.LineTo(b);
            open = true;
        }
        if (open) g!.EndFigure(false);
        g?.Dispose();
        return line;
    }

    // ---- Text ----

    private (FormattedText Text, Geometry? Outline) Text(string text, Typeface face, double size)
    {
        if (texts.TryGetValue((text, face, size), out var known)) return known;
        var made = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, Brushes.White);
        return texts[(text, face, size)] = (made, made.BuildGeometry(default));
    }

    /// <summary>Text about a point, with a halo so it stays readable on anything.</summary>
    private void Write(DrawingContext context, string text, Typeface face, double size, Ink ink, Point middle, double angle = 0)
    {
        var (shape, outline) = Text(text, face, size);
        var place = Matrix.CreateTranslation(-shape.Width / 2, -shape.Height / 2) * Matrix.CreateRotation(angle * Math.PI / 180) * Matrix.CreateTranslation(middle.X, middle.Y);
        using (context.PushTransform(place))
        {
            if (outline is null) return;
            context.DrawGeometry(null, ink.Halo, outline);
            context.DrawGeometry(ink.Text, null, outline);
        }
    }

    private void DrawHeights(DrawingContext context, Sheet map, HeightField heights, Ink ink)
    {
        foreach (var l in ContourLabels.Find(heights, map.West, map.North, map.MetresPerPixel, (int)map.Width, (int)map.Height, GroundStop.ContourStepFor(map.MetresPerPixel) * 5))
            Write(context, l.Height.ToString("0", CultureInfo.InvariantCulture), Plain, 10, ink, new Point(l.At.X, l.At.Y), l.Angle);
    }

    /// <summary>How a kind of place is written, the important ones first: they keep their room.</summary>
    private static (int Rank, double Size, Typeface Face) LookOf(string type) => type switch
    {
        "NameCityCapital" => (0, 17, Bold),
        "NameCity" => (1, 15, Bold),
        "NameVillage" or "Airport" => (2, 12.5, Bold),
        "NameMarine" => (4, 12, Italic),
        "NameLocal" => (5, 11.5, Italic),
        _ => (6, 11.5, Plain),
    };

    private void DrawNames(DrawingContext context, Sheet map, TerrainWorld world, bool light)
    {
        var taken = new List<Rect>();
        double larger = map.MetresPerPixel < 6 ? 2 : 0;
        foreach (var (place, look) in world.Places.Select(p => (p, LookOf(p.Type))).OrderBy(p => p.Item2.Rank))
        {
            var at = map.At(place.X, place.Z);
            if (!map.Shows(at, 120) || place.Name.Length == 0) continue;
            var (shape, _) = Text(place.Name, look.Face, look.Size + larger);
            var room = new Rect(at.X - shape.Width / 2 - 4, at.Y - shape.Height / 2, shape.Width + 8, shape.Height);
            if (taken.Any(t => t.Intersects(room))) continue;
            taken.Add(room);
            Written.Add(place.Name);
            bool sea = place.Type == "NameMarine";
            Write(context, place.Name, look.Face, look.Size + larger, light ? sea ? SeaOnLight : OnLight : sea ? SeaOnPhoto : OnPhoto, at);
        }
    }

    // ---- What is worked on, and from where ----

    /// <summary>Selected objects too small to see at this scale get a square, so what is selected can be found from far out.</summary>
    private static void DrawSelection(DrawingContext context, Sheet map, TerrainWorld world, EditorSession session)
    {
        if (session.Selection.Count is 0 or > 500) return;
        foreach (int k in session.Selection)
        {
            var o = world.Objects[k];
            var m = world.Models[o.ModelIndex];
            var size = m.HasBounds ? m.BoundsMax!.Value - m.BoundsMin!.Value : Vector3.One;
            if (Math.Max(size.X, size.Z) / map.MetresPerPixel > 9) continue; // the picture shows it in orange
            var at = map.At(o.Transform.M41, o.Transform.M43);
            if (map.Shows(at, 5)) context.DrawRectangle(Picked, PickedEdge, new Rect(at.X - 4, at.Y - 4, 8, 8));
        }
    }

    private static void DrawCamera(DrawingContext context, Sheet map, Camera camera)
    {
        var at = map.At(camera.Position.X, camera.Position.Z);
        if (!map.Shows(at, 55)) return;
        using (context.PushTransform(Matrix.CreateRotation(camera.Yaw) * Matrix.CreateTranslation(at.X, at.Y)))
            context.DrawGeometry(Cone, null, ConeShape);
        context.DrawEllipse(Eye, EyeEdge, at, 6, 6);
    }

    // ---- Scale and legend ----

    /// <summary>The longest of 1, 2, 5, 10, 20, ... metres that fits in some pixels.</summary>
    internal static float BarFor(float metresPerPixel, float pixels)
    {
        float most = metresPerPixel * pixels, ten = MathF.Pow(10, MathF.Floor(MathF.Log10(most)));
        return most >= ten * 5 ? ten * 5 : most >= ten * 2 ? ten * 2 : ten;
    }

    private void DrawScale(DrawingContext context, Sheet map)
    {
        float metres = BarFor(map.MetresPerPixel, 150);
        double length = metres / map.MetresPerPixel;
        var (text, _) = Text(metres >= 1000 ? $"{metres / 1000:0} km" : $"{metres:0} m", Plain, 11);
        double top = map.Height - 10 - 28;
        context.DrawRectangle(Plate, null, new RoundedRect(new Rect(10, top, length + 16, 28), 2));
        text.SetForegroundBrush(PlateText);
        context.DrawText(text, new Point(18, top + 2));
        double y = Math.Round(top + 22) + 0.5, x = 18.5, end = Math.Round(18 + length) + 0.5;
        context.DrawLine(Scale, new Point(x, y), new Point(end, y));
        context.DrawLine(Scale, new Point(x, y - 4), new Point(x, y));
        context.DrawLine(Scale, new Point(end, y - 4), new Point(end, y));
    }

    private void DrawLegend(DrawingContext context, GroundColour ground, TerrainWorld world)
    {
        const double bar = 132;
        bool slope = ground == GroundColour.Slope;
        var stops = TerrainViewport.StopsOf(ground, world);
        float low = stops[0].Value, high = stops[^1].Value, span = Math.Max(1e-3f, high - low);
        var labels = new List<(float Value, string Text)>();
        if (slope)
            foreach (int d in (ReadOnlySpan<int>)[0, 15, 30, 45, 60]) labels.Add((d, d + "°"));
        else
        {
            // Both ends exactly, round heights between, and the sea by its name.
            labels.Add((high, $"{high:0} m"));
            labels.Add((low, low < 0 ? $"−{-low:0} m" : $"{low:0} m"));
            float room = span * 15 / (float)bar;
            if (low < -room && high > room) labels.Add((0, "Sea"));
            float step = BarFor(span, 1);
            step = span / step > 5 ? step : step / 2;
            for (float h = MathF.Ceiling(low / step) * step; h < high; h += step)
                if (labels.All(l => Math.Abs(l.Value - h) > room)) labels.Add((h, h < 0 ? $"−{-h:0}" : $"{h:0}"));
        }
        double wide = labels.Max(l => Text(l.Text, Plain, 11).Text.Width);
        double width = 9 + 12 + 7 + wide + 9, height = bar + 18;
        double left = Bounds.Width - 10 - width, top = Bounds.Height - 10 - height;
        context.DrawRectangle(Plate, null, new RoundedRect(new Rect(left, top, width, height), 2));
        var colours = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative) };
        foreach (var s in stops)
            colours.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(s.Colour.X * 255), (byte)(s.Colour.Y * 255), (byte)(s.Colour.Z * 255)), (s.Value - low) / span));
        context.DrawRectangle(colours, null, new Rect(left + 9, top + 9, 12, bar));
        foreach (var (value, label) in labels)
        {
            double y = top + 9 + bar * (1 - (value - low) / span);
            var (text, _) = Text(label, Plain, 11);
            text.SetForegroundBrush(PlateText);
            context.DrawText(text, new Point(left + 28, Math.Clamp(y - text.Height / 2, top + 3, top + height - 3 - text.Height)));
            context.DrawLine(Tick, new Point(left + 21, y), new Point(left + 24, y));
        }
    }
}
