using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Formats.Shapes;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The terrain from above with the shapes that come or go. The wheel zooms, dragging moves it, a double click shows all again.</summary>
public sealed class ShapesMap : Control
{
    private static IBrush Of(string colour, double opacity = 1) => new SolidColorBrush(Color.Parse(colour), opacity).ToImmutable();
    private static readonly IBrush Back = Of("#1E1E1E"), Sea = Of("#244C66"), Orange = Of("#FF9D3C"), Inside = Of("#FF9D3C", 0.45), White = Of("#FFFFFF"), Road = Of("#EFE2C4"), Green = Of("#A9DC76");

    private ShapesViewModel? form;
    private IReadOnlyList<DrawnShapes>? of;
    private readonly List<(StreamGeometry Shape, DrawnShapes Of)> made = [];
    private Avalonia.Vector middle; // metres from the south-west corner
    private double zoom = 1;
    private Point? held;

    public ShapesMap()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (form is not null) form.Changed -= InvalidateVisual;
        form = DataContext as ShapesViewModel;
        if (form is not null) form.Changed += InvalidateVisual;
        ShowAll();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (form is not null) form.Changed -= InvalidateVisual;
    }

    private void ShowAll()
    {
        zoom = 1;
        if (form is not null) middle = new(form.World.SizeMeters / 2, form.World.SizeMeters / 2);
        InvalidateVisual();
    }

    /// <summary>Pixels per metre.</summary>
    private double Scale => form is null ? 1 : Math.Min(Bounds.Width, Bounds.Height) / (form.World.SizeMeters * 1.04) * zoom;
    internal Point ToScreen(double x, double z) => new(Bounds.Width / 2 + (x - middle.X) * Scale, Bounds.Height / 2 - (z - middle.Y) * Scale);
    private Avalonia.Vector ToMetres(Point p) => new((p.X - Bounds.Width / 2) / Scale + middle.X, (Bounds.Height / 2 - p.Y) / Scale + middle.Y);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        var p = e.GetPosition(this);
        var under = ToMetres(p);
        zoom = Math.Clamp(zoom * Math.Pow(1.25, e.Delta.Y), 0.05, 60);
        middle += under - ToMetres(p); // what is under the mouse stays there
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.ClickCount == 2) { ShowAll(); return; }
        held = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (held is not { } from) return;
        var to = e.GetPosition(this);
        middle += ToMetres(from) - ToMetres(to);
        held = to;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); held = null; e.Pointer.Capture(null); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) { base.OnPointerCaptureLost(e); held = null; }

    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(Back, new Rect(Bounds.Size));
        if (form is null || Bounds.Width < 10 || Bounds.Height < 10) return;
        double size = form.World.SizeMeters, scale = Scale;
        var terrain = new Rect(ToScreen(0, size), ToScreen(size, 0));
        if (form.Map is { } map) dc.DrawImage(map, new Rect(map.Size), terrain);
        else dc.FillRectangle(Sea, terrain);

        if (!ReferenceEquals(of, form.Drawn))
        {
            of = form.Drawn;
            made.Clear();
            made.AddRange(of.Select(d => (Shape(d), d)));
        }
        var zero = ToScreen(0, 0);
        using (dc.PushTransform(Matrix.CreateScale(scale, -scale) * Matrix.CreateTranslation(zero.X, zero.Y)))
            foreach (var (shape, d) in made.OrderBy(m => m.Of.Kind == ShapeKind.Areas ? 0 : m.Of.Kind == ShapeKind.Lines ? 1 : 2))
                dc.DrawGeometry(d.Kind == ShapeKind.Areas && d.Fills ? Inside : null, d.Kind switch
                {
                    ShapeKind.Areas => new Pen(Orange, (d.Fills ? 1.2 : 2) / scale),
                    ShapeKind.Lines => new Pen(d.IsRoad ? Road : White, 1.4 / scale),
                    _ => new Pen(Green, Math.Clamp(2.4 + zoom * 0.4, 2.8, 7) / scale, lineCap: PenLineCap.Round),
                }, shape);
    }

    private static StreamGeometry Shape(DrawnShapes d)
    {
        var shape = new StreamGeometry();
        using var g = shape.Open();
        g.SetFillRule(FillRule.EvenOdd); // the holes
        foreach (var p in d.Parts)
        {
            if (p.Length == 0) continue;
            g.BeginFigure(new Point(p[0].X, p[0].Y), d.Kind == ShapeKind.Areas);
            if (d.Kind == ShapeKind.Points) g.LineTo(new Point(p[0].X + 0.02, p[0].Y));
            else foreach (var q in p.AsSpan(1)) g.LineTo(new Point(q.X, q.Y));
            g.EndFigure(d.Kind == ShapeKind.Areas);
        }
        return shape;
    }
}
