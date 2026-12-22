using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>Which way the camera looks: east, north and up as they lie on the screen, the nearer ones on top.</summary>
public sealed class DirectionBall : Control
{
    private const double Side = 74, Arm = 25;
    private static readonly IBrush Plate = new ImmutableSolidColorBrush(Color.Parse("#191919"), 0.45);
    private static readonly Typeface Face = new("Segoe UI", FontStyle.Normal, FontWeight.SemiBold);

    private static readonly (string Name, Vector3 Way, IPen Line, IBrush Knob)[] Axes =
    [
        ("E", Vector3.UnitX, Line("#E5534B"), Brush("#C9443D")),
        ("N", Vector3.UnitZ, Line("#7FC242"), Brush("#5F9A2C")),
        ("Z", Vector3.UnitY, Line("#4B8DF0"), Brush("#3F78D0")),
    ];

    private static IPen Line(string c) => new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse(c)), 2.5, lineCap: PenLineCap.Round);
    private static IBrush Brush(string c) => new ImmutableSolidColorBrush(Color.Parse(c));

    private TerrainViewport? viewport;

    public DirectionBall() => IsHitTestVisible = false;

    public TerrainViewport? Viewport
    {
        get => viewport;
        set
        {
            if (viewport is not null) viewport.CameraMoved -= InvalidateVisual;
            viewport = value;
            if (viewport is not null) viewport.CameraMoved += InvalidateVisual;
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Side, Side);

    public override void Render(DrawingContext context)
    {
        if (viewport is null) return;
        var camera = viewport.Camera;
        var middle = new Point(Side / 2, Side / 2);
        context.DrawEllipse(Plate, null, middle, Side / 2 - 2, Side / 2 - 2);
        // Far ends first, so the nearer lie over them.
        foreach (var (name, way, line, knob) in Axes.OrderByDescending(a => Vector3.Dot(a.Way, camera.Forward)))
        {
            var end = middle + new Point(Vector3.Dot(way, camera.Right) * Arm, -Vector3.Dot(way, camera.Up) * Arm);
            context.DrawLine(line, middle, end);
            context.DrawEllipse(knob, null, end, 7, 7);
            var text = new FormattedText(name, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Brushes.White);
            context.DrawText(text, end - new Point(text.Width / 2, text.Height / 2));
        }
    }
}
