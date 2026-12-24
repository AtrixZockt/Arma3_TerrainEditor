using Avalonia;
using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Views;

public partial class SceneDocumentView : UserControl
{
    public SceneDocumentView()
    {
        InitializeComponent();
        Viewport.MarqueeChanged += box => ShowMarquee(Marquee, box);
        Brush.Viewport = Viewport;
        Checks.Viewport = Viewport;
        Zones.Viewport = Viewport;
        Lines.Viewport = Viewport;
        Sculpting.Viewport = Viewport;
        Roads.Viewport = Viewport;
        Names.Viewport = Viewport;
        Ball.Viewport = Viewport;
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
