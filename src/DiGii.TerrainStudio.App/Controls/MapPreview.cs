using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>A terrain seen from above, with a scale along its edges or the grid of its satellite tiles.</summary>
public sealed class MapPreview : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty = AvaloniaProperty.Register<MapPreview, IImage?>(nameof(Source));
    public static readonly StyledProperty<double> MetersProperty = AvaloniaProperty.Register<MapPreview, double>(nameof(Meters));
    public static readonly StyledProperty<double> TileMetersProperty = AvaloniaProperty.Register<MapPreview, double>(nameof(TileMeters));
    public static readonly StyledProperty<double> TileStepMetersProperty = AvaloniaProperty.Register<MapPreview, double>(nameof(TileStepMeters));
    public static readonly StyledProperty<bool> ShowScaleProperty = AvaloniaProperty.Register<MapPreview, bool>(nameof(ShowScale));

    private static readonly IBrush Sea = new SolidColorBrush(Color.Parse("#263F52")).ToImmutable();
    private static readonly IPen Tick = new Pen(new SolidColorBrush(Colors.White, 0.65).ToImmutable()).ToImmutable();
    private static readonly IPen TileLine = new Pen(new SolidColorBrush(Colors.White, 0.17).ToImmutable()).ToImmutable();
    private static readonly IPen TileMark = new Pen(new SolidColorBrush(Color.Parse("#FF9D3C")).ToImmutable(), 1.4).ToImmutable();
    private static readonly IBrush TileFill = new SolidColorBrush(Color.Parse("#FF9D3C"), 0.18).ToImmutable();
    private static readonly IBrush Letter = new SolidColorBrush(Colors.White, 0.85).ToImmutable();

    static MapPreview() => AffectsRender<MapPreview>(SourceProperty, MetersProperty, TileMetersProperty, TileStepMetersProperty, ShowScaleProperty);

    public IImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>Width of the terrain.</summary>
    public double Meters { get => GetValue(MetersProperty); set => SetValue(MetersProperty, value); }

    /// <summary>Width of one satellite tile with its overlap; 0 for no grid.</summary>
    public double TileMeters { get => GetValue(TileMetersProperty); set => SetValue(TileMetersProperty, value); }

    /// <summary>From one tile to the next.</summary>
    public double TileStepMeters { get => GetValue(TileStepMetersProperty); set => SetValue(TileStepMetersProperty, value); }
    public bool ShowScale { get => GetValue(ShowScaleProperty); set => SetValue(ShowScaleProperty, value); }

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height;
        var all = new Rect(0, 0, w, h);
        dc.FillRectangle(Sea, all);
        if (Source is { } image) dc.DrawImage(image, new Rect(image.Size), all);
        if (Meters <= 0 || w < 10) return;
        double px = w / Meters;
        using var clip = dc.PushClip(all);

        if (TileStepMeters > 0 && Meters / TileStepMeters is var count && count < 200)
        {
            double overlap = TileMeters - TileStepMeters;
            for (int i = 1; i * TileStepMeters - overlap / 2 < Meters; i++)
            {
                double at = Math.Round((i * TileStepMeters - overlap / 2) * px) + 0.5;
                dc.DrawLine(TileLine, new Point(at, 0), new Point(at, h));
                dc.DrawLine(TileLine, new Point(0, at), new Point(w, at));
            }
            double mark = (Math.Floor(count / 2) * TileStepMeters - overlap / 2) * px;
            dc.DrawRectangle(TileFill, TileMark, new Rect(mark, mark, TileMeters * px, TileMeters * px));
        }

        if (ShowScale)
        {
            // A tick each kilometre, a longer one with its number each fifth (on small terrains each one).
            double step = Meters < 2000 ? 100 : Meters < 40_000 ? 1000 : 5000;
            for (int i = 1; i * step < Meters; i++)
            {
                double at = Math.Round(i * step * px) + 0.5;
                bool big = i % 5 == 0;
                double length = big ? 10 : 5;
                dc.DrawLine(Tick, new Point(at, h), new Point(at, h - length));
                dc.DrawLine(Tick, new Point(0, h - at), new Point(length, h - at));
                if (!big || at > w - 40) continue;
                string name = step >= 1000 ? (i * step / 1000).ToString("0", CultureInfo.InvariantCulture) + " km" : (i * step).ToString("0", CultureInfo.InvariantCulture) + " m";
                var text = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, 10, Letter);
                dc.DrawText(text, new Point(at + 3, h - 6 - text.Height));
            }
        }
    }
}
