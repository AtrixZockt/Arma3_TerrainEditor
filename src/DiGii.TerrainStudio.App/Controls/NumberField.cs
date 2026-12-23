using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// A value in one line: a letter before it, a unit after it, and for values with a range a slider in the field
/// itself. Click to type (Enter applies, Escape gives the value back); with a slider, drag left or right.
/// </summary>
[TemplatePart("PART_Box", typeof(TextBox))]
[TemplatePart("PART_Fill", typeof(Border))]
[PseudoClasses(":slider", ":editing", ":readonly")]
public sealed class NumberField : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<NumberField, string?>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<string?> UnitProperty = AvaloniaProperty.Register<NumberField, string?>(nameof(Unit));
    public static readonly StyledProperty<string?> PrefixProperty = AvaloniaProperty.Register<NumberField, string?>(nameof(Prefix));
    public static readonly StyledProperty<IBrush?> PrefixBrushProperty = AvaloniaProperty.Register<NumberField, IBrush?>(nameof(PrefixBrush));
    public static readonly StyledProperty<double> SliderProperty =
        AvaloniaProperty.Register<NumberField, double>(nameof(Slider), double.NaN, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<bool> IsReadOnlyProperty = AvaloniaProperty.Register<NumberField, bool>(nameof(IsReadOnly));
    public static readonly StyledProperty<TextAlignment> TextAlignmentProperty = AvaloniaProperty.Register<NumberField, TextAlignment>(nameof(TextAlignment));

    private TextBox? box;
    private Border? fill;
    private Point? press;
    private bool dragging;

    static NumberField()
    {
        FocusableProperty.OverrideDefaultValue<NumberField>(false);
    }

    /// <summary>The value as text. What is typed goes to the binding, which may turn it down: the field then shows the value in force.</summary>
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string? Unit { get => GetValue(UnitProperty); set => SetValue(UnitProperty, value); }
    public string? Prefix { get => GetValue(PrefixProperty); set => SetValue(PrefixProperty, value); }
    public IBrush? PrefixBrush { get => GetValue(PrefixBrushProperty); set => SetValue(PrefixBrushProperty, value); }

    /// <summary>Where the value lies in its range, 0 to 100; not set for a field without a slider.</summary>
    public double Slider { get => GetValue(SliderProperty); set => SetValue(SliderProperty, value); }
    public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
    public TextAlignment TextAlignment { get => GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    private bool HasSlider => !double.IsNaN(Slider);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (box is not null)
        {
            box.LostFocus -= OnBoxLostFocus;
            box.GotFocus -= OnBoxGotFocus;
            box.RemoveHandler(KeyDownEvent, OnBoxKey);
        }
        box = e.NameScope.Find<TextBox>("PART_Box");
        fill = e.NameScope.Find<Border>("PART_Fill");
        if (box is not null)
        {
            box.Text = Text;
            box.LostFocus += OnBoxLostFocus;
            box.GotFocus += OnBoxGotFocus;
            box.AddHandler(KeyDownEvent, OnBoxKey, RoutingStrategies.Tunnel);
        }
        Update();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            if (box is not null && !committing) box.Text = Text;
        }
        else if (change.Property == SliderProperty || change.Property == IsReadOnlyProperty || change.Property == BoundsProperty)
        {
            Update();
        }
    }

    private void Update()
    {
        PseudoClasses.Set(":slider", HasSlider);
        PseudoClasses.Set(":readonly", IsReadOnly);
        if (fill is not null) fill.Width = HasSlider ? Math.Max(0, Bounds.Width - 2) * Math.Clamp(Slider, 0, 100) / 100 : 0;
        // Over a slider the field takes the mouse itself, to tell a click from a drag.
        if (box is not null)
        {
            box.IsHitTestVisible = !HasSlider || PseudoClasses.Contains(":editing");
            box.IsReadOnly = IsReadOnly;
        }
    }

    private bool committing;

    private void Commit()
    {
        if (box is null || IsReadOnly || box.Text == Text) return;
        committing = true;
        try { SetCurrentValue(TextProperty, box.Text); }
        finally { committing = false; }
        // The source may have rounded, limited or refused it.
        BindingOperations.GetBindingExpressionBase(this, TextProperty)?.UpdateTarget();
        box.Text = Text;
    }

    private void OnBoxGotFocus(object? sender, FocusChangedEventArgs e)
    {
        PseudoClasses.Set(":editing", true);
        Update();
        if (e.NavigationMethod != NavigationMethod.Pointer) box?.SelectAll();
    }

    private void OnBoxLostFocus(object? sender, FocusChangedEventArgs e)
    {
        PseudoClasses.Set(":editing", false);
        Commit();
        Update();
    }

    private void OnBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            // In the editor the keys fly the camera again; in a form the next value may follow.
            if (TopLevel.GetTopLevel(this) is not Views.MainWindow editor || !editor.FocusScene()) box!.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && box!.Text != Text)
        {
            box.Text = Text;
            box.SelectAll();
            e.Handled = true;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!HasSlider || IsReadOnly || PseudoClasses.Contains(":editing") || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        press = e.GetPosition(this);
        dragging = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (press is not { } from) return;
        var at = e.GetPosition(this);
        if (!dragging && Math.Abs(at.X - from.X) < 3) return;
        dragging = true;
        SetCurrentValue(SliderProperty, Math.Clamp(100 * at.X / Math.Max(1, Bounds.Width), 0, 100));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (press is null) return;
        press = null;
        e.Pointer.Capture(null);
        e.Handled = true;
        if (dragging) RaiseEvent(new RoutedEventArgs(DragCompletedEvent));
        else if (box is not null)
        {
            box.IsHitTestVisible = true;
            box.Focus();
            box.SelectAll();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        press = null;
    }

    /// <summary>The slider was let go after a drag (work that is too much for every step waits for this).</summary>
    public static readonly RoutedEvent<RoutedEventArgs> DragCompletedEvent =
        RoutedEvent.Register<NumberField, RoutedEventArgs>("DragCompleted", RoutingStrategies.Bubble);

    /// <summary>A slider is being dragged somewhere in the window.</summary>
    internal bool IsDragging => press is not null && dragging;
}
