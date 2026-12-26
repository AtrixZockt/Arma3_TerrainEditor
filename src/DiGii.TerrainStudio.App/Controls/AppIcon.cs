using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>The picture of the program (Assets/icon.svg), drawn at any size.</summary>
public sealed class AppIcon : Control
{
    private static readonly Geometry Peaks = Geometry.Parse("M7 50L22 25l9 13 7-9 19 21z"), Snow = Geometry.Parse("M22 25l9 13-4 0-5-5-5 5-3 0z");
    private static readonly IBrush Plate = new SolidColorBrush(Color.Parse("#262626")), Orange = new SolidColorBrush(Color.Parse("#E8923A")), Light = new SolidColorBrush(Color.Parse("#FFD9AE"));

    public override void Render(DrawingContext context)
    {
        double s = Math.Min(Bounds.Width, Bounds.Height) / 64;
        using var _ = context.PushTransform(Matrix.CreateScale(s, s));
        context.DrawRectangle(Plate, null, new Rect(2, 2, 60, 60), 13, 13);
        context.DrawGeometry(Orange, null, Peaks);
        context.DrawGeometry(Light, null, Snow);
        context.DrawEllipse(Orange, null, new Point(44, 17), 6, 6);
    }
}
