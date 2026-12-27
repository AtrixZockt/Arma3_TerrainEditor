using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>A colour to choose with the mouse: a square from grey to strong and from dark to bright, and the hues beside it.</summary>
public sealed class ColourPicker : Control
{
    public static readonly StyledProperty<Color> ColourProperty = AvaloniaProperty.Register<ColourPicker, Color>(nameof(Colour), Colors.Black, defaultBindingMode: BindingMode.TwoWay);

    private const double Bar = 16, Gap = 8;
    private static readonly IBrush Darker = new LinearGradientBrush
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative),
        GradientStops = { new(Color.FromArgb(0, 0, 0, 0), 0), new(Colors.Black, 1) },
    }.ToImmutable();
    private static readonly IBrush Hues = new LinearGradientBrush
    {
        StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(0, 1, RelativeUnit.Relative),
        GradientStops = { new(Colors.Red, 0), new(Colors.Yellow, 1 / 6.0), new(Colors.Lime, 2 / 6.0), new(Colors.Cyan, 3 / 6.0), new(Colors.Blue, 4 / 6.0), new(Colors.Magenta, 5 / 6.0), new(Colors.Red, 1) },
    }.ToImmutable();
    private static readonly IPen Light = new Pen(Brushes.White, 1.5).ToImmutable(), Dark = new Pen(Brushes.Black, 3.5).ToImmutable();

    // Black and grey have no hue: it is kept here, so that the marks stay where they were put.
    private double hue, saturation, value;
    private bool setting, onHues;

    static ColourPicker() => AffectsRender<ColourPicker>(ColourProperty);

    public ColourPicker() => Cursor = new Cursor(StandardCursorType.Cross);

    public Color Colour { get => GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    protected override Size MeasureOverride(Size available) => new(180 + Gap + Bar, 180);

    private Rect Square => new(0, 0, Math.Max(1, Bounds.Width - Gap - Bar), Bounds.Height);
    private Rect Strip => new(Bounds.Width - Bar, 0, Bar, Bounds.Height);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ColourProperty || setting) return;
        var c = Colour.ToHsv();
        if (c.S > 0 && c.V > 0) hue = c.H;
        if (c.V > 0) saturation = c.S;
        value = c.V;
    }

    public override void Render(DrawingContext dc)
    {
        var (square, strip) = (Square, Strip);
        dc.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new(0, 0, RelativeUnit.Relative), EndPoint = new(1, 0, RelativeUnit.Relative),
            GradientStops = { new(Colors.White, 0), new(new HsvColor(1, hue, 1, 1).ToRgb(), 1) },
        }, square);
        dc.FillRectangle(Darker, square);
        dc.FillRectangle(Hues, strip);
        using (dc.PushClip(square))
        {
            var at = new Point(square.X + saturation * square.Width, square.Y + (1 - value) * square.Height);
            dc.DrawEllipse(null, Dark, at, 6, 6);
            dc.DrawEllipse(null, Light, at, 6, 6);
        }
        double y = Math.Clamp(hue / 360 * strip.Height, 2, strip.Height - 2);
        var mark = new Rect(strip.X + 1, y - 2, strip.Width - 2, 4);
        dc.DrawRectangle(null, Dark, mark);
        dc.DrawRectangle(null, Light, mark);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetCurrentPoint(this);
        if (!p.Properties.IsLeftButtonPressed) return;
        onHues = p.Position.X > Square.Right + Gap / 2;
        e.Pointer.Capture(this);
        Take(p.Position);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this) Take(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    private void Take(Point at)
    {
        if (onHues) hue = Math.Clamp(at.Y / Strip.Height, 0, 1) * 359.99;
        else (saturation, value) = (Math.Clamp(at.X / Square.Width, 0, 1), 1 - Math.Clamp(at.Y / Square.Height, 0, 1));
        setting = true;
        SetCurrentValue(ColourProperty, new HsvColor(1, hue, saturation, value).ToRgb());
        setting = false;
        InvalidateVisual();
    }
}

/// <summary>A patch of colour that opens the picker when clicked.</summary>
public sealed class ColourButton : Button
{
    public static readonly StyledProperty<Color> ColourProperty = AvaloniaProperty.Register<ColourButton, Color>(nameof(Colour), Colors.Black, defaultBindingMode: BindingMode.TwoWay);

    private readonly Border patch = new() { CornerRadius = new(2) };

    public ColourButton()
    {
        (Padding, MinHeight, Height, MinWidth) = (new(0), 20, 20, 28);
        (HorizontalAlignment, HorizontalContentAlignment, VerticalContentAlignment) = (HorizontalAlignment.Stretch, HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        Content = patch;
        ToolTip.SetTip(this, Tr("Choose a colour"));
        Flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = Picker };
        Picker.PropertyChanged += (_, e) => { if (e.Property == ColourPicker.ColourProperty) SetCurrentValue(ColourProperty, Picker.Colour); };
        Show();
    }

    protected override Type StyleKeyOverride => typeof(Button);
    internal ColourPicker Picker { get; } = new();
    public Color Colour { get => GetValue(ColourProperty); set => SetValue(ColourProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColourProperty) Show();
    }

    private void Show()
    {
        patch.Background = new SolidColorBrush(Colour).ToImmutable();
        if (Picker.Colour != Colour) Picker.Colour = Colour;
    }
}
