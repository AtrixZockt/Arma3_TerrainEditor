using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Roads;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>Draws how a road goes up and down along its way: the road, the ground before, and the earth between them. Or the ground along a measured way.</summary>
public sealed class RoadProfileChart : Control
{
    public static readonly StyledProperty<RoadProfile?> ProfileProperty = AvaloniaProperty.Register<RoadProfileChart, RoadProfile?>(nameof(Profile));
    public static readonly StyledProperty<IReadOnlyList<ProfileMark>?> MarksProperty = AvaloniaProperty.Register<RoadProfileChart, IReadOnlyList<ProfileMark>?>(nameof(Marks));
    public static readonly StyledProperty<int> HoverProperty = AvaloniaProperty.Register<RoadProfileChart, int>(nameof(Hover), -1, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    /// <summary>The height is that of the ground and the other line only for comparing: no earth is moved between them.</summary>
    public static readonly StyledProperty<bool> IsGroundOnlyProperty = AvaloniaProperty.Register<RoadProfileChart, bool>(nameof(IsGroundOnly));

    private const double Left = 48, Right = 14, Top = 8, Bottom = 20;

    public static readonly IBrush CutBrush = Of("#8a5a3c"), BankBrush = Of("#55704a");
    private static readonly IBrush Back = Of("#262626"), Below = Of("#3a3732"), Dim = Of("#9b9b9b"), Dot = Of("#f0f0f0"), Edit = Of("#ff9d3c");
    private static readonly IPen Line = new ImmutablePen(Of("#363636")), Ground = new ImmutablePen(Of("#b9b9b9"), 1, new ImmutableDashStyle([4, 3], 0)), Road = new ImmutablePen(Edit.ToImmutable(), 2),
        HoverLine = new ImmutablePen(Brushes.White.ToImmutable()), Ring = new ImmutablePen(Of("#191919"), 1.5), PickedRing = new ImmutablePen(Brushes.White.ToImmutable(), 1.5);

    private static ImmutableSolidColorBrush Of(string colour) => new(Color.Parse(colour));

    static RoadProfileChart() => AffectsRender<RoadProfileChart>(ProfileProperty, MarksProperty, HoverProperty, IsGroundOnlyProperty);

    public RoadProfile? Profile { get => GetValue(ProfileProperty); set => SetValue(ProfileProperty, value); }
    public IReadOnlyList<ProfileMark>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    public bool IsGroundOnly { get => GetValue(IsGroundOnlyProperty); set => SetValue(IsGroundOnlyProperty, value); }

    /// <summary>The station under the mouse, or -1.</summary>
    public int Hover { get => GetValue(HoverProperty); set => SetValue(HoverProperty, value); }

    /// <summary>A point of the road was clicked.</summary>
    public event Action<int>? PointPicked;

    private Rect Plot => new(Left, Top, Math.Max(1, Bounds.Width - Left - Right), Math.Max(1, Bounds.Height - Top - Bottom));

    /// <summary>The heights shown. Flat roads keep some room, so a bump of a hand's breadth does not look like a hill.</summary>
    private static (float Low, float High) Range(RoadProfile p)
    {
        var (low, high) = (Math.Min(p.Ground.Min(), p.Height.Min()), Math.Max(p.Ground.Max(), p.Height.Max()));
        float room = Math.Max((high - low) * 0.12f, (12 - (high - low)) / 2);
        return (low - Math.Max(1, room), high + Math.Max(1, room));
    }

    /// <summary>Where a point of the road is drawn.</summary>
    internal Point PlaceOf(RoadProfile p, float at, float? height = null)
    {
        var (low, high) = Range(p);
        int i = StationAt(p, at);
        return new Point(Plot.X + Plot.Width * at / Math.Max(0.01f, p.Length), Plot.Bottom - Plot.Height * ((height ?? p.Height[i]) - low) / (high - low));
    }

    /// <summary>The station nearest to a distance from the start.</summary>
    private static int StationAt(RoadProfile p, double at)
    {
        int i = Array.BinarySearch(p.At, (float)at);
        if (i >= 0) return i;
        i = Math.Clamp(~i, 1, p.At.Length - 1);
        return at - p.At[i - 1] < p.At[i] - at ? i - 1 : i;
    }

    /// <summary>1, 2 or 5 times a power of ten: so many lines at most.</summary>
    internal static float StepFor(float span, double most)
    {
        float rough = span / (float)Math.Max(1, most), ten = MathF.Pow(10, MathF.Floor(MathF.Log10(rough)));
        return rough <= ten ? ten : rough <= 2 * ten ? 2 * ten : rough <= 5 * ten ? 5 * ten : 10 * ten;
    }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Back, new Rect(Bounds.Size));
        if (Profile is not { At.Length: > 1 } p || Bounds.Width < 120 || Bounds.Height < 50) return;
        var plot = Plot;
        var (low, high) = Range(p);
        double X(float at) => plot.X + plot.Width * at / p.Length;
        double Y(float height) => plot.Bottom - plot.Height * (height - low) / (high - low);

        float step = Math.Max(1, StepFor(high - low, plot.Height / 26));
        for (float h = MathF.Ceiling(low / step) * step; h < high; h += step)
        {
            double y = Math.Round(Y(h)) + 0.5;
            dc.DrawLine(Line, new Point(plot.X, y), new Point(plot.Right, y));
            var text = Words(string.Create(CultureInfo.InvariantCulture, $"{h + 0f:0} m"));
            dc.DrawText(text, new Point(Left - 8 - text.Width, y - text.Height / 2));
        }
        step = Math.Max(1, StepFor(p.Length, plot.Width / 90));
        for (float m = 0; m <= p.Length; m += step)
        {
            var text = Words(string.Create(CultureInfo.InvariantCulture, $"{m:#,0} m"));
            double x = m == 0 ? X(0) : X(m) - text.Width / 2;
            if (x + text.Width <= Bounds.Width) dc.DrawText(text, new Point(x, plot.Bottom + 3));
        }

        // The earth: what stays, what is cut away, what is put there.
        Area(Below, i => Y(IsGroundOnly ? p.Height[i] : Math.Min(p.Ground[i], p.Height[i])), _ => plot.Bottom);
        if (!IsGroundOnly)
        {
            Area(CutBrush, i => Y(p.Height[i]), i => Y(Math.Max(p.Ground[i], p.Height[i])));
            Area(BankBrush, i => Y(p.Height[i]), i => Y(Math.Min(p.Ground[i], p.Height[i])));
        }
        Path(Ground, p.Ground);
        Path(Road, p.Height);

        if ((uint)Hover < (uint)p.At.Length)
        {
            double x = Math.Round(X(p.At[Hover])) + 0.5;
            dc.DrawLine(HoverLine, new Point(x, plot.Y), new Point(x, plot.Bottom));
        }
        foreach (var m in Marks ?? []) dc.DrawEllipse(m.IsPicked ? Edit : Dot, m.IsPicked ? PickedRing : Ring, PlaceOf(p, m.At, m.Height), 4, 4);

        void Area(IBrush brush, Func<int, double> upper, Func<int, double> lower)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(new Point(X(p.At[0]), upper(0)), true);
                for (int i = 1; i < p.At.Length; i++) g.LineTo(new Point(X(p.At[i]), upper(i)));
                for (int i = p.At.Length - 1; i >= 0; i--) g.LineTo(new Point(X(p.At[i]), lower(i)));
                g.EndFigure(true);
            }
            dc.DrawGeometry(brush, null, shape);
        }

        void Path(IPen pen, float[] heights)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                g.BeginFigure(new Point(X(p.At[0]), Y(heights[0])), false);
                for (int i = 1; i < p.At.Length; i++) g.LineTo(new Point(X(p.At[i]), Y(heights[i])));
                g.EndFigure(false);
            }
            dc.DrawGeometry(null, pen, shape);
        }
    }

    private static FormattedText Words(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, Dim);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Profile is not { } p) return;
        var at = e.GetPosition(this);
        Cursor? hand = IsGroundOnly || MarkAt(at) is null ? null : new Cursor(StandardCursorType.Hand);
        Cursor = hand;
        Hover = at.X < Left - 4 || at.X > Bounds.Width - Right + 4 ? -1 : StationAt(p, (at.X - Plot.X) / Plot.Width * p.Length);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover = -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && MarkAt(e.GetPosition(this)) is { } m) PointPicked?.Invoke(m.Index);
    }

    private ProfileMark? MarkAt(Point at) => Profile is not { } p ? null
        : Marks?.Select(m => (Mark: m, Far: Point.Distance(PlaceOf(p, m.At, m.Height), at))).Where(m => m.Far < 9).OrderBy(m => m.Far).Select(m => m.Mark).FirstOrDefault();
}
