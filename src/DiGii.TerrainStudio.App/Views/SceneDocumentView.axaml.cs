using Avalonia;
using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Views;

public partial class SceneDocumentView : UserControl
{
    public SceneDocumentView()
    {
        InitializeComponent();
        Viewport.MarqueeChanged += box => ShowMarquee(Marquee, box);
        Viewport.LassoChanged += line => ShowLasso(Loop, line);
        Brush.Viewport = Viewport;
        Checks.Viewport = Viewport;
        Zones.Viewport = Viewport;
        Lattice.Viewport = Viewport;
        Lines.Viewport = Viewport;
        Areas.Viewport = Viewport;
        Streams.Viewport = Viewport;
        Sculpting.Viewport = Viewport;
        Roads.Viewport = Viewport;
        Names.Viewport = Viewport;
        Measuring.Viewport = Viewport;
        Airfields.Viewport = Viewport;
        Linked.Viewport = Viewport;
        Ball.Viewport = Viewport;
    }

    /// <summary>The line the lasso has drawn so far; its ends are joined.</summary>
    internal static void ShowLasso(Avalonia.Controls.Shapes.Polygon loop, IReadOnlyList<Point>? line)
    {
        loop.IsVisible = line is not null;
        loop.Points = line is null ? [] : [.. line];
    }

    /// <summary>Draws the selection box over the 3D image (the image is its own layer, so the box sits on top here).</summary>
    internal static void ShowMarquee(Border marquee, Rect? box)
    {
        marquee.IsVisible = box is not null;
        if (box is not { } r) return;
        Canvas.SetLeft(marquee, r.X);
        Canvas.SetTop(marquee, r.Y);
        marquee.Width = r.Width;
        marquee.Height = r.Height;
    }
}
