using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The open terrain from above with the frame of the new one: dragged by its inside, resized by its corners. What the frame
/// leaves out is dark, and where it reaches beyond the terrain the new ground is hinted at.
/// </summary>
public sealed class CropMap : Control
{
    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#1E1E1E")).ToImmutable();
    private static readonly IBrush Dark = new SolidColorBrush(Colors.Black, 0.55).ToImmutable();
    private static readonly IBrush Orange = new SolidColorBrush(Color.Parse("#FF9D3C")).ToImmutable();
    private static readonly IPen Edge = new Pen(Orange, 2).ToImmutable();
    private static readonly IPen HandleEdge = new Pen(new SolidColorBrush(Color.Parse("#1E1E1E")).ToImmutable()).ToImmutable();
    private static readonly IPen OldEdge = new Pen(new SolidColorBrush(Colors.White, 0.6).ToImmutable(), 1, new DashStyle([4, 4], 0)).ToImmutable();
    private static readonly IBrush RoadBrush = new SolidColorBrush(Color.Parse("#E9E2D2"), 0.75).ToImmutable();
    private static readonly IBrush Shadow = new SolidColorBrush(Colors.Black, 0.8).ToImmutable();
    private const double Reach = 9;

    private CropViewModel? form;
    private StreamGeometry? roads;
    private Rect shown; // metres: X from the west, Y from the south
    private (bool East, bool North)? corner;
    private readonly Cursor rising = new(StandardCursorType.TopRightCorner), falling = new(StandardCursorType.TopLeftCorner), moving = new(StandardCursorType.SizeAll);
    private Point? grab; // where in the frame it is held

    public CropMap()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (form is not null) form.Changed -= OnFormChanged;
        form = DataContext as CropViewModel;
        roads = null;
        if (form is not null) form.Changed += OnFormChanged;
        Fit();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (form is not null) form.Changed -= OnFormChanged;
    }

    private void OnFormChanged()
    {
        if (corner is null && grab is null) Fit();
        InvalidateVisual();
    }

    /// <summary>Shows the terrain and the frame with room around them to pull it out. Not while it is held: the map would run away.</summary>
    private void Fit()
    {
        if (form is null) return;
        double size = form.World.SizeMeters;
        var both = new Rect(0, 0, size, size).Union(new Rect(form.West, form.South, form.Size, form.Size));
        shown = both.Inflate(Math.Max(both.Width, both.Height) * 0.07);
        InvalidateVisual();
    }

    private double Scale => Math.Min(Bounds.Width / shown.Width, Bounds.Height / shown.Height);

    /// <summary>A place of the terrain on the control.</summary>
    internal Point ToScreen(double x, double z) => new(Bounds.Width / 2 + (x - shown.Center.X) * Scale, Bounds.Height / 2 - (z - shown.Center.Y) * Scale);
    private Point ToMetres(Point p) => new((p.X - Bounds.Width / 2) / Scale + shown.Center.X, (Bounds.Height / 2 - p.Y) / Scale + shown.Center.Y);
    private Rect Square(double west, double south, double size) => new(ToScreen(west, south + size), ToScreen(west + size, south));

    // ---- The mouse ----

    private (bool East, bool North)? CornerAt(Point p)
    {
        if (form is null) return null;
        foreach (bool east in (bool[])[true, false])
            foreach (bool north in (bool[])[true, false])
            {
                var c = ToScreen(form.West + (east ? form.Size : 0), form.South + (north ? form.Size : 0));
                if (Math.Abs(c.X - p.X) <= Reach && Math.Abs(c.Y - p.Y) <= Reach) return (east, north);
            }
        return null;
    }

    private bool IsInside(Point p) => form is not null && Square(form.West, form.South, form.Size).Contains(p);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (form is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        corner = CornerAt(p);
        if (corner is null && IsInside(p)) grab = ToMetres(p) - new Point(form.West, form.South);
        if (corner is null && grab is null) return;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (form is null) return;
        var p = e.GetPosition(this);
        var at = ToMetres(p);
        if (corner is { } c) form.PullCorner(c.East, c.North, at.X, at.Y);
        else if (grab is { } g) form.MoveTo(at.X - g.X, at.Y - g.Y);
        else Cursor = CornerAt(p) is { } over ? over.East == over.North ? rising : falling : IsInside(p) ? moving : Cursor.Default;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        Release();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Release();
    }

    private void Release()
    {
        if (corner is null && grab is null) return;
        (corner, grab) = (null, null);
        Fit();
    }

    // ---- The picture ----

    public override void Render(DrawingContext dc)
    {
        var all = new Rect(Bounds.Size);
        dc.FillRectangle(Back, all);
        if (form is null || shown.Width <= 0 || all.Width < 10 || all.Height < 10) return;
        double size = form.World.SizeMeters;
        var sea = new SolidColorBrush(form.SeaColour);
        var terrain = Square(0, 0, size);
        var frame = Square(form.West, form.South, form.Size);
        bool beyond = form.IsBeyond;

        if (beyond)
        {
            using var _ = dc.PushClip(frame);
            if (form.IsSea || form.Map is null) dc.FillRectangle(sea, frame);
            else Around(dc, form.Map, terrain, frame);
        }
        if (form.Map is { } map) dc.DrawImage(map, new Rect(map.Size), terrain);
        else dc.FillRectangle(sea, terrain);

        using (dc.PushClip(terrain))
        using (dc.PushTransform(Matrix.CreateScale(Scale, -Scale) * Matrix.CreateTranslation(ToScreen(0, 0).X, ToScreen(0, 0).Y)))
            dc.DrawGeometry(null, new Pen(RoadBrush, 1.2 / Scale), roads ??= Roads());

        // All but the frame is dark.
        dc.FillRectangle(Dark, new Rect(all.TopLeft, new Point(all.Right, Math.Max(0, frame.Top))));
        dc.FillRectangle(Dark, new Rect(new Point(0, frame.Bottom), all.BottomRight));
        dc.FillRectangle(Dark, new Rect(new Point(0, frame.Top), new Point(Math.Max(0, frame.Left), frame.Bottom)));
        dc.FillRectangle(Dark, new Rect(new Point(frame.Right, frame.Top), new Point(all.Right, frame.Bottom)));
        if (beyond) dc.DrawRectangle(OldEdge, terrain);

        Names(dc);
        dc.DrawRectangle(Edge, frame);
        foreach (var c in new[] { frame.TopLeft, frame.TopRight, frame.BottomLeft, frame.BottomRight })
            dc.DrawRectangle(Orange, HandleEdge, new Rect(c.X - 4.5, c.Y - 4.5, 9, 9));
    }

    /// <summary>Ground that goes on as the edge is: its outermost pixels drawn out to the frame.</summary>
    private static void Around(DrawingContext dc, Bitmap map, Rect t, Rect f)
    {
        double w = map.Size.Width, h = map.Size.Height;
        double[] fromX = [0, 0, w - 1], wide = [1, w, 1], fromY = [0, 0, h - 1], high = [1, h, 1];
        double[] x = [Math.Min(f.Left, t.Left), t.Left, t.Right, Math.Max(f.Right, t.Right)], y = [Math.Min(f.Top, t.Top), t.Top, t.Bottom, Math.Max(f.Bottom, t.Bottom)];
        for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++)
                if ((i, j) != (1, 1) && x[i + 1] > x[i] && y[j + 1] > y[j])
                    dc.DrawImage(map, new Rect(fromX[i], fromY[j], wide[i], high[j]), new Rect(new Point(x[i], y[j]), new Point(x[i + 1], y[j + 1])));
    }

    private StreamGeometry Roads()
    {
        var made = new StreamGeometry();
        using var g = made.Open();
        foreach (var road in form!.World.RoadList)
        {
            var line = road.Line;
            if (line.Length < 2) continue;
            g.BeginFigure(new Point(line[0].X, line[0].Y), false);
            for (int i = 1; i < line.Length; i++) g.LineTo(new Point(line[i].X, line[i].Y));
            g.EndFigure(false);
        }
        return made;
    }

    /// <summary>The place names; one that would lie on another is left out.</summary>
    private void Names(DrawingContext dc)
    {
        var taken = new List<Rect>();
        foreach (var p in form!.World.Places)
        {
            if (string.IsNullOrWhiteSpace(p.Name)) continue;
            bool inside = p.X >= form.West && p.X < form.West + form.Size && p.Z >= form.South && p.Z < form.South + form.Size;
            var at = ToScreen(p.X, p.Z);
            FormattedText Written(IBrush brush) => new(p.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 12, brush);
            var text = Written(inside ? Brushes.White : Brushes.Gray);
            var r = new Rect(at.X - text.Width / 2, at.Y - text.Height / 2, text.Width, text.Height);
            if (taken.Any(r.Intersects)) continue;
            taken.Add(r);
            dc.DrawText(Written(Shadow), r.TopLeft + new Point(1, 1));
            dc.DrawText(text, r.TopLeft);
        }
    }
}
