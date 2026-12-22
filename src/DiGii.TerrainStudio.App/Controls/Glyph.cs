using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// An icon on a 16 × 16 grid: drawn as lines in the text colour, or filled when <see cref="Fill"/> is set (the map symbols).
/// </summary>
public sealed class Glyph : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Glyph, Geometry?>(nameof(Data));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Glyph, double>(nameof(Size), 16);
    public static readonly StyledProperty<double> StrokeProperty = AvaloniaProperty.Register<Glyph, double>(nameof(Stroke), 1.25);
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Glyph, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Glyph>();

    static Glyph()
    {
        AffectsMeasure<Glyph>(SizeProperty);
        AffectsRender<Glyph>(DataProperty, SizeProperty, StrokeProperty, FillProperty, ForegroundProperty);
        VerticalAlignmentProperty.OverrideDefaultValue<Glyph>(Avalonia.Layout.VerticalAlignment.Center);
        HorizontalAlignmentProperty.OverrideDefaultValue<Glyph>(Avalonia.Layout.HorizontalAlignment.Center);
        IsHitTestVisibleProperty.OverrideDefaultValue<Glyph>(false);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    /// <summary>Line width on the 16 px grid; it scales with the icon.</summary>
    public double Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data) return;
        using (context.PushTransform(Matrix.CreateScale(Size / 16, Size / 16)))
        {
            if (Fill is { } fill) context.DrawGeometry(fill, null, data);
            else context.DrawGeometry(null, new Pen(Foreground, Stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), data);
        }
    }
}
