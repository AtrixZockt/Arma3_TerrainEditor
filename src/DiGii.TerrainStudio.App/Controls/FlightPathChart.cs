using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>What the flight path chart shows, all of one moment.</summary>
public sealed record FlightView(Airfield Field, FlightProfile Profile, AirfieldReport Report);

/// <summary>A runway from the side: the ground before, along and behind it, what stands there, and the ways planes come in and leave.</summary>
public sealed class FlightPathChart : Control
{
    public static readonly StyledProperty<FlightView?> ViewProperty = AvaloniaProperty.Register<FlightPathChart, FlightView?>(nameof(View));

    /// <summary>Metres from the first end of the runway where the mouse is; not a number while it is elsewhere.</summary>
    public static readonly StyledProperty<double> HoverProperty = AvaloniaProperty.Register<FlightPathChart, double>(nameof(Hover), double.NaN, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private const double Left = 48, Right = 14, Top = 10, Bottom = 20;
    private static readonly IBrush Back = Of("#262626"), Earth = Of("#3a3732"), Sea = Of("#24414f"), Dim = Of("#9b9b9b"), Light = Of("#ececec"), Good = Of("#97cc64"), Bad = Of("#e3c75a");
    private static readonly IPen Grid = new ImmutablePen(Of("#363636")), Ground = new ImmutablePen(Of("#a08a63"), 1.4), Runway = new ImmutablePen(Brushes.White.ToImmutable(), 3), Plant = new ImmutablePen(Of("#6f9a50"), 1.4), Thing = new ImmutablePen(Of("#b9a58c"), 1.6);
    private static readonly IPen In = new ImmutablePen(AirfieldOverlay.Land, 2), Out = new ImmutablePen(AirfieldOverlay.Leave, 2, new ImmutableDashStyle([5, 3], 0)), Cursor1 = new ImmutablePen(Brushes.White.ToImmutable());
    private static ImmutableSolidColorBrush Of(string colour) => new(Color.Parse(colour));

    static FlightPathChart() => AffectsRender<FlightPathChart>(ViewProperty, HoverProperty);
    public FlightPathChart() => ClipToBounds = true;

    public FlightView? View { get => GetValue(ViewProperty); set => SetValue(ViewProperty, value); }
    public double Hover { get => GetValue(HoverProperty); set => SetValue(HoverProperty, value); }

    /// <summary>What was written last, for tests.</summary>
    internal List<string> Labels { get; } = [];

    private Rect Plot => new(Left, Top, Math.Max(1, Bounds.Width - Left - Right), Math.Max(1, Bounds.Height - Top - Bottom));

    public override void Render(DrawingContext dc)
    {
        Labels.Clear();
        dc.FillRectangle(Back, new Rect(Bounds.Size));
        if (View is not { Profile: { } p, Field: { } f, Report: { } r } || Bounds.Width < 160 || Bounds.Height < 60) return;
        var plot = Plot;
        var (x0, x1) = (p.At[0], p.At[^1]);
        float touch = f.LandsBack ? f.Length - f.Touch : f.Touch, down = MathF.Max(0, p.GroundAt(touch)), end = f.LeavesBack ? 0 : f.Length, up = MathF.Max(0, p.GroundAt(end));
        float far = f.LandsBack ? x1 : x0, away = f.LeavesBack ? x0 : x1; // where the ways leave the picture
        float glideTop = down + MathF.Abs(far - touch) * f.Glide;
        // From a little below the lowest ground to where the way in begins, or the highest thing. Deep sea does not count.
        float low = MathF.Max(-6, p.Ground.Min()), high = MathF.Max(MathF.Max(p.Ground.Max(), glideTop), p.Things.Select(t => t.Top).DefaultIfEmpty(0).Max());
        if (high - low < 25) high = low + 25;
        (low, high) = (low - (high - low) * 0.06f, high + (high - low) * 0.06f);
        double X(float at) => plot.X + plot.Width * (at - x0) / (x1 - x0);
        double Y(float height) => plot.Bottom - plot.Height * (height - low) / (high - low);
        Point P(float at, float height) => new(X(at), Y(height));

        float step = Math.Max(1, RoadProfileChart.StepFor(high - low, plot.Height / 26));
        for (float h = MathF.Ceiling(low / step) * step; h < high; h += step)
        {
            double y = Math.Round(Y(h)) + 0.5;
            dc.DrawLine(Grid, new Point(plot.X, y), new Point(plot.Right, y));
            Write(string.Create(CultureInfo.InvariantCulture, $"{h + 0f:0} m"), Dim, new Point(Left - 8, y), 1, 0.5);
        }

        using (dc.PushClip(plot))
        {
            if (low < 0) dc.FillRectangle(Sea, new Rect(plot.X, Y(0), plot.Width, Math.Max(0, plot.Bottom - Y(0))));
            foreach (var t in p.Things) dc.DrawLine(t.Plant ? Plant : Thing, P(t.At, t.Foot), P(t.At, t.Top));
            dc.DrawGeometry(Earth, null, Line(Enumerable.Range(0, p.At.Length).Select(i => P(p.At[i], p.Ground[i])).Prepend(new(plot.X, plot.Bottom)).Append(new(plot.Right, plot.Bottom)), true));
            dc.DrawGeometry(null, Ground, Line(Enumerable.Range(0, p.At.Length).Select(i => P(p.At[i], p.Ground[i])), false));
            dc.DrawGeometry(null, Runway, Line(Enumerable.Range(0, p.At.Length).Where(i => p.At[i] >= 0 && p.At[i] <= f.Length).Select(i => P(p.At[i], p.Ground[i])), false));
            dc.DrawLine(In, P(touch, down), P(far, glideTop));
            dc.DrawLine(Out, P(end, up), P(away, up + MathF.Abs(away - end) * MathF.Max(0, r.WayOut.Room)));
            Tip(P(touch, down), P(far, glideTop), AirfieldOverlay.Land);
        }

        float half = touch + (far - touch) * 0.62f;
        Write(string.Create(CultureInfo.InvariantCulture, $"{f.GlideDegrees:0.0}°"), AirfieldOverlay.Land, P(half, down + MathF.Abs(half - touch) * f.Glide) - new Point(0, 11), 0.5, 0.5);
        var least = r.WayIn;
        if (least.Along >= x0 && least.Along <= x1)
        {
            var brush = r.WayInIsTight ? Bad : Good;
            var (a, b) = (P(least.Along, least.Top), P(least.Along, least.Top + least.Room));
            dc.DrawLine(new Pen(brush, 2), a, b);
            Write(least.Room < 0 ? Tr($"{-least.Room:0} m too high") : string.Create(CultureInfo.InvariantCulture, $"{least.Room:0.0} m"), brush, new Point(a.X + (f.LandsBack ? 7 : -7), least.Room < 0 ? a.Y - 9 : Math.Max((a.Y + b.Y) / 2, b.Y + 9)), f.LandsBack ? 0 : 1, 0.5);
        }

        // The two ends by their numbers, and metres before and behind them.
        Write(f.StartNumber, Light, new Point(X(0), plot.Bottom + 10), 0.5, 0.5);
        Write(f.EndNumber, Light, new Point(X(f.Length), plot.Bottom + 10), 0.5, 0.5);
        float every = Math.Max(100, RoadProfileChart.StepFor(x1 - x0, plot.Width / 110));
        for (float d = every; d <= -x0; d += every) Write(string.Create(CultureInfo.InvariantCulture, $"{d:#,0} m"), Dim, new Point(Math.Max(X(-d), plot.X + 14), plot.Bottom + 10), 0.5, 0.5);
        for (float d = every; d <= x1 - f.Length; d += every) Write(string.Create(CultureInfo.InvariantCulture, $"{d:#,0} m"), Dim, new Point(Math.Min(X(f.Length + d), plot.Right - 14), plot.Bottom + 10), 0.5, 0.5);

        if (!double.IsNaN(Hover))
        {
            double x = Math.Round(X((float)Hover)) + 0.5;
            dc.DrawLine(Cursor1, new Point(x, plot.Y), new Point(x, plot.Bottom));
        }

        void Tip(Point tip, Point from, IImmutableBrush brush)
        {
            var d = tip - from;
            double l = Math.Sqrt(d.X * d.X + d.Y * d.Y);
            if (l < 10) return;
            var (along, side) = (d / l, new Point(-d.Y / l, d.X / l));
            dc.DrawGeometry(brush, null, Line([tip, tip - along * 10 + side * 5, tip - along * 10 - side * 5], true));
        }

        void Write(string text, IBrush brush, Point at, double across, double down1)
        {
            var words = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, brush);
            Labels.Add(text);
            dc.DrawText(words, new Point(at.X - words.Width * across, at.Y - words.Height * down1));
        }
    }

    private static StreamGeometry Line(IEnumerable<Point> points, bool filled)
    {
        var shape = new StreamGeometry();
        using var g = shape.Open();
        bool begun = false;
        foreach (var p in points)
        {
            if (begun) g.LineTo(p); else g.BeginFigure(p, filled);
            begun = true;
        }
        if (begun) g.EndFigure(filled);
        return shape;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (View is not { Profile: { } p }) return;
        double t = (e.GetPosition(this).X - Plot.X) / Plot.Width;
        Hover = t is < 0 or > 1 ? double.NaN : p.At[0] + t * (p.At[^1] - p.At[0]);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover = double.NaN;
    }
}
