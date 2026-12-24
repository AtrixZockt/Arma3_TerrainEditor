using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The place names over the scene and the map while their tool is on: a dot where each stands and its text above it, the one
/// worked on in orange with its area, and a triangle on each summit without a name.
/// </summary>
public sealed class NameOverlay : Control
{
    private static readonly Color Orange = Color.Parse("#FF9D3C"), Dark = Color.Parse("#191919");
    private static readonly IImmutableBrush Edit = Of(Orange), EditText = Of(Color.Parse("#FFB163")), DotFill = Of(Color.Parse("#F6F6F6"));
    private static readonly IImmutableBrush OnPhoto = Of(Colors.White), OnLight = Of(Color.Parse("#1D1B18")), SeaOnPhoto = Of(Color.Parse("#CFE6F5")), SeaOnLight = Of(Color.Parse("#123A5C"));
    private static readonly IPen DarkHalo = Pen(Of(Colors.Black, 0.62), 3), LightHalo = Pen(Of(Colors.White, 0.72), 3), PickedHalo = Pen(Of(Dark, 0.85), 3.4);
    private static readonly IPen DotEdge = Pen(Of(Dark), 1.2), PickedEdge = Pen(Of(Colors.White), 2), HotEdge = Pen(Edit, 2);
    private static readonly IImmutableBrush SummitFill = Of(Dark, 0.55), Area = Of(Orange, 0.14), OtherArea = Of(Orange, 0.05);
    private static readonly IPen SummitEdge = Pen(Of(Color.Parse("#F1D9B8")), 1.4), AreaEdge = Pen(Edit, 1.2);
    private static readonly IPen OtherAreaEdge = new ImmutablePen(Of(Orange, 0.5), 1.2, new ImmutableDashStyle([4, 3], 0));

    private static ImmutableSolidColorBrush Of(Color c, double opacity = 1) => new(c, opacity);
    private static ImmutablePen Pen(IImmutableBrush b, double width) => new(b, width, lineJoin: PenLineJoin.Round);

    private readonly Dictionary<FormattedText, Geometry?> outlines = [];
    private TerrainViewport? viewport;

    public NameOverlay()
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
                viewport.NamesMoved -= InvalidateVisual;
                viewport.CameraMoved -= InvalidateVisual;
            }
            viewport = value;
            if (viewport is null) return;
            viewport.NamesMoved += InvalidateVisual;
            viewport.CameraMoved += InvalidateVisual;
        }
    }

    /// <summary>What was drawn last, for tests.</summary>
    internal List<string> Written { get; } = [];
    internal int Dots { get; private set; }
    internal int Peaks { get; private set; }
    internal int Areas { get; private set; }

    public override void Render(DrawingContext context)
    {
        Written.Clear();
        (Dots, Peaks, Areas) = (0, 0, 0);
        if (viewport is not { Session: { IsNames: true, Terrain.World.Heights: { } heights } s } v || Bounds.Width < 2 || Bounds.Height < 2) return;
        if (outlines.Count > 1000) outlines.Clear();
        var picked = s.SelectedPlace;
        if (s.NameAreas) foreach (var p in s.PlaceList) if (p.Id != picked?.Id) DrawArea(context, v, heights, p, OtherArea, OtherAreaEdge);
        if (picked is not null) DrawArea(context, v, heights, picked, Area, AreaEdge);

        foreach (var f in s.FreeSummits)
        {
            if (v.OnScreen(new Vector2(f.X, f.Z), heights) is not { } at) continue;
            Peaks++;
            bool on = f == s.SelectedSummit;
            var triangle = new StreamGeometry();
            using (var g = triangle.Open())
            {
                g.BeginFigure(at + new Point(-6, 4), true);
                g.LineTo(at + new Point(0, -6));
                g.LineTo(at + new Point(6, 4));
                g.EndFigure(true);
            }
            context.DrawGeometry(on ? Edit : SummitFill, on ? PickedEdge : f == v.SummitHot ? HotEdge : SummitEdge, triangle);
        }

        bool light = v.IsMap && s.Map.Ground != GroundColour.Satellite;
        var marks = v.LayNames();
        for (int i = marks.Count - 1; i >= 0; i--) // the important ones on top
        {
            var (place, dot, room, text) = marks[i];
            bool on = place.Id == picked?.Id;
            Dots++;
            context.DrawEllipse(on ? Edit : DotFill, on ? PickedEdge : place.Id == v.NameHot ? HotEdge : DotEdge, dot, on ? 4.6 : 3, on ? 4.6 : 3);
            if (room is not { } r) continue;
            Written.Add(place.Name);
            if (!outlines.TryGetValue(text, out var outline)) outlines[text] = outline = text.BuildGeometry(default);
            if (outline is null) continue;
            bool sea = place.Type == "NameMarine";
            using (context.PushTransform(Matrix.CreateTranslation(r.X + 3, r.Y)))
            {
                context.DrawGeometry(null, on ? PickedHalo : light ? LightHalo : DarkHalo, outline);
                context.DrawGeometry(on ? EditText : light ? sea ? SeaOnLight : OnLight : sea ? SeaOnPhoto : OnPhoto, null, outline);
            }
        }
    }

    /// <summary>The area as it lies on the ground.</summary>
    private void DrawArea(DrawingContext context, TerrainViewport v, HeightField heights, PlaceName p, IBrush fill, IPen edge)
    {
        const int steps = 72;
        var points = new Point[steps];
        float turn = p.Angle * MathF.PI / 180, size = (heights.SamplesX - 1) * heights.CellSize;
        for (int i = 0; i < steps; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / steps);
            float a = cos * p.RadiusA, b = sin * p.RadiusB;
            // Clockwise from above, with X east and Z north.
            var at = new Vector2(p.X + a * MathF.Cos(turn) + b * MathF.Sin(turn), p.Z - a * MathF.Sin(turn) + b * MathF.Cos(turn));
            if (v.OnScreen(at, heights) is not { } s) return; // partly behind the camera
            points[i] = s;
        }
        if (points.All(q => q.X < 0) || points.All(q => q.Y < 0) || points.All(q => q.X > Bounds.Width) || points.All(q => q.Y > Bounds.Height)) return;
        Areas++;
        context.DrawGeometry(fill, edge, new PolylineGeometry(points, true) { });
        context.DrawLine(edge, points[^1], points[0]);
    }
}
