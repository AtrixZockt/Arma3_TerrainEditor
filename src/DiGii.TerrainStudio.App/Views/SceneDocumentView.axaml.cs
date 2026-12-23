using Avalonia;
using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Views;

public partial class SceneDocumentView : UserControl
{
    public SceneDocumentView()
    {
        InitializeComponent();
        Viewport.MarqueeChanged += ShowMarquee;
        Brush.Viewport = Viewport;
        Checks.Viewport = Viewport;
        Zones.Viewport = Viewport;
        Ball.Viewport = Viewport;
    }

    /// <summary>Draws the selection box over the 3D image (the image is its own layer, so the box sits on top here).</summary>
    private void ShowMarquee(Rect? box)
    {
        Marquee.IsVisible = box is not null;
        if (box is not { } r) return;
        Canvas.SetLeft(Marquee, r.X);
        Canvas.SetTop(Marquee, r.Y);
        Marquee.Width = r.Width;
        Marquee.Height = r.Height;
    }
}
