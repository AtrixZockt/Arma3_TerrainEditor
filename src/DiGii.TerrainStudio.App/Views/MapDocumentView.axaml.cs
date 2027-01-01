using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DiGii.TerrainStudio.App.Views;

public partial class MapDocumentView : UserControl
{
    public MapDocumentView()
    {
        InitializeComponent();
        Viewport.MarqueeChanged += box => SceneDocumentView.ShowMarquee(Marquee, box);
        Viewport.LassoChanged += line => SceneDocumentView.ShowLasso(Loop, line);
        Sheet.Viewport = Viewport;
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
    }

    private void OnCloser(object? sender, RoutedEventArgs e) => Viewport.ZoomMap(2);
    private void OnFurther(object? sender, RoutedEventArgs e) => Viewport.ZoomMap(-2);
    private void OnWhole(object? sender, RoutedEventArgs e) => Viewport.ViewWholeTerrain();
    private void OnCamera(object? sender, RoutedEventArgs e) => Viewport.ShowSceneCamera();
}
