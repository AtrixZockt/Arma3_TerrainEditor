using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// A label and its value or values in a panel. A value that differs from the saved one has a bold label and an
/// arrow that puts it back.
/// </summary>
[PseudoClasses(":changed")]
public sealed class PropertyRow : ContentControl
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<PropertyRow, string?>(nameof(Label));
    public static readonly StyledProperty<double> LabelWidthProperty = AvaloniaProperty.Register<PropertyRow, double>(nameof(LabelWidth), 94, inherits: true);
    public static readonly StyledProperty<bool> IsChangedProperty = AvaloniaProperty.Register<PropertyRow, bool>(nameof(IsChanged));
    public static readonly StyledProperty<ICommand?> ResetCommandProperty = AvaloniaProperty.Register<PropertyRow, ICommand?>(nameof(ResetCommand));
    public static readonly StyledProperty<object?> ResetParameterProperty = AvaloniaProperty.Register<PropertyRow, object?>(nameof(ResetParameter));

    public static readonly StyledProperty<string?> ResetTipProperty = AvaloniaProperty.Register<PropertyRow, string?>(nameof(ResetTip), Tr("Back to the saved value"));

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public double LabelWidth { get => GetValue(LabelWidthProperty); set => SetValue(LabelWidthProperty, value); }
    public bool IsChanged { get => GetValue(IsChangedProperty); set => SetValue(IsChangedProperty, value); }
    public ICommand? ResetCommand { get => GetValue(ResetCommandProperty); set => SetValue(ResetCommandProperty, value); }
    public string? ResetTip { get => GetValue(ResetTipProperty); set => SetValue(ResetTipProperty, value); }
    public object? ResetParameter { get => GetValue(ResetParameterProperty); set => SetValue(ResetParameterProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsChangedProperty) PseudoClasses.Set(":changed", IsChanged);
    }
}

/// <summary>A part of a panel under a header that folds it; the header can carry a check box, a map symbol, a note and a menu.</summary>
[PseudoClasses(":expanded", ":check")]
[TemplatePart("PART_Header", typeof(Control))]
public sealed class Section : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<Section, string?>(nameof(Title));
    public static readonly StyledProperty<string?> NoteProperty = AvaloniaProperty.Register<Section, string?>(nameof(Note));
    public static readonly StyledProperty<bool> IsExpandedProperty =
        AvaloniaProperty.Register<Section, bool>(nameof(IsExpanded), true, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<Geometry?> SymbolProperty = AvaloniaProperty.Register<Section, Geometry?>(nameof(Symbol));
    public static readonly StyledProperty<IBrush?> SymbolBrushProperty = AvaloniaProperty.Register<Section, IBrush?>(nameof(SymbolBrush));
    public static readonly StyledProperty<bool> HasCheckProperty = AvaloniaProperty.Register<Section, bool>(nameof(HasCheck));
    public static readonly StyledProperty<bool> IsCheckedProperty =
        AvaloniaProperty.Register<Section, bool>(nameof(IsChecked), true, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<Avalonia.Controls.Primitives.FlyoutBase?> MenuProperty = AvaloniaProperty.Register<Section, Avalonia.Controls.Primitives.FlyoutBase?>(nameof(Menu));

    private Control? header;

    public Section()
    {
        PseudoClasses.Set(":expanded", true);
    }

    public string? Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string? Note { get => GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
    public bool IsExpanded { get => GetValue(IsExpandedProperty); set => SetValue(IsExpandedProperty, value); }
    public Geometry? Symbol { get => GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public IBrush? SymbolBrush { get => GetValue(SymbolBrushProperty); set => SetValue(SymbolBrushProperty, value); }
    public bool HasCheck { get => GetValue(HasCheckProperty); set => SetValue(HasCheckProperty, value); }
    public bool IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }

    /// <summary>Opened by the dots at the right end of the header.</summary>
    public Avalonia.Controls.Primitives.FlyoutBase? Menu { get => GetValue(MenuProperty); set => SetValue(MenuProperty, value); }

    protected override void OnApplyTemplate(Avalonia.Controls.Primitives.TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (header is not null) header.PointerPressed -= OnHeaderPressed;
        header = e.NameScope.Find<Control>("PART_Header");
        if (header is not null) header.PointerPressed += OnHeaderPressed;
    }

    private void OnHeaderPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        SetCurrentValue(IsExpandedProperty, !IsExpanded);
        e.Handled = true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsExpandedProperty) PseudoClasses.Set(":expanded", IsExpanded);
        else if (change.Property == HasCheckProperty) PseudoClasses.Set(":check", HasCheck);
    }
}
