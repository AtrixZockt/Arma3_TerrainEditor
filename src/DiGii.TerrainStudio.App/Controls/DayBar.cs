using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>A day from midnight to midnight in the colours its sky has, with a knob at the time chosen.</summary>
public sealed class DayBar : Control
{
    public static readonly StyledProperty<double> HourProperty = AvaloniaProperty.Register<DayBar, double>(nameof(Hour), 12, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> LatitudeProperty = AvaloniaProperty.Register<DayBar, double>(nameof(Latitude));
    public static readonly StyledProperty<int> DayOfYearProperty = AvaloniaProperty.Register<DayBar, int>(nameof(DayOfYear), 172);

    private const double Step = 0.25, Last = 24 - Step, Knob = 10;
    private static readonly IBrush Face = new ImmutableSolidColorBrush(Color.Parse("#F2F2F2"));
    private static readonly IPen Edge = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#191919")));
    private static readonly IPen Focus1 = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#4A90D0")), 1.5);
    private IBrush? sky;

    static DayBar()
    {
        AffectsRender<DayBar>(HourProperty, LatitudeProperty, DayOfYearProperty, IsFocusedProperty);
        FocusableProperty.OverrideDefaultValue<DayBar>(true);
    }

    public DayBar() => Cursor = new Cursor(StandardCursorType.SizeWestEast);

    public double Hour { get => GetValue(HourProperty); set => SetValue(HourProperty, value); }
    public double Latitude { get => GetValue(LatitudeProperty); set => SetValue(LatitudeProperty, value); }
    public int DayOfYear { get => GetValue(DayOfYearProperty); set => SetValue(DayOfYearProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LatitudeProperty || change.Property == DayOfYearProperty) sky = null;
    }

    private double Across => Math.Max(1, Bounds.Width - Knob);

    public override void Render(DrawingContext dc)
    {
        sky ??= Sky();
        double h = Bounds.Height, x = Knob / 2 + Math.Clamp(Hour / 24, 0, 1) * Across;
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        dc.DrawRectangle(sky, Edge, new Rect(0.5, 3.5, Bounds.Width - 1, h - 7), 3, 3);
        dc.DrawRectangle(Face, IsFocused ? Focus1 : Edge, new Rect(x - Knob / 2 + 0.5, 0.5, Knob - 1, h - 1), 3, 3);
    }

    private IBrush Sky()
    {
        const int Parts = 96;
        var stops = new ImmutableGradientStop[Parts + 1];
        double left = Knob / 2, all = Across + Knob;
        for (int i = 0; i <= Parts; i++)
        {
            var c = DayLight.At(24.0 * i / Parts, Latitude, DayOfYear).Air;
            stops[i] = new((left + Across * i / Parts) / all, Color.FromRgb((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255)));
        }
        return new ImmutableLinearGradientBrush(stops, startPoint: RelativePoint.TopLeft, endPoint: new RelativePoint(1, 0, RelativeUnit.Relative));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        sky = null;
    }

    private void Take(double x) => Set((x - Knob / 2) / Across * 24);
    private void Set(double hour) => SetCurrentValue(HourProperty, Math.Clamp(Math.Round(hour / Step) * Step, 0, Last));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        Take(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this) Take(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Set(Hour + Math.Sign(e.Delta.Y) * Step);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyModifiers != KeyModifiers.None) return;
        double? to = e.Key switch
        {
            Key.Left or Key.Down => Hour - Step, Key.Right or Key.Up => Hour + Step,
            Key.PageDown => Hour - 1, Key.PageUp => Hour + 1, Key.Home => 0, Key.End => Last, _ => null,
        };
        if (to is not { } hour) return;
        Set(hour);
        e.Handled = true;
    }
}
