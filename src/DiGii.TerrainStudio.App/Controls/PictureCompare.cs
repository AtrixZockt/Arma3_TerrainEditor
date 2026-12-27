using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>Two pictures of the same place in one square, with a line between them that can be dragged.</summary>
public sealed class PictureCompare : Control
{
    public static readonly StyledProperty<IImage?> BeforeProperty = AvaloniaProperty.Register<PictureCompare, IImage?>(nameof(Before));
    public static readonly StyledProperty<IImage?> AfterProperty = AvaloniaProperty.Register<PictureCompare, IImage?>(nameof(After));
    public static readonly StyledProperty<double> SplitProperty = AvaloniaProperty.Register<PictureCompare, double>(nameof(Split), 0.5, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private static readonly IBrush Empty = new SolidColorBrush(Color.Parse("#1E1E1E")).ToImmutable(), Line = new SolidColorBrush(Color.Parse("#E2E2E2")).ToImmutable(),
        Plate = new SolidColorBrush(Color.Parse("#262626"), 0.82).ToImmutable(), Letter = new SolidColorBrush(Color.Parse("#D2D2D2")).ToImmutable();

    static PictureCompare() => AffectsRender<PictureCompare>(BeforeProperty, AfterProperty, SplitProperty);

    public PictureCompare()
    {
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
    }

    public IImage? Before { get => GetValue(BeforeProperty); set => SetValue(BeforeProperty, value); }
    public IImage? After { get => GetValue(AfterProperty); set => SetValue(AfterProperty, value); }

    /// <summary>Where the line is, from the left: 0 to 1.</summary>
    public double Split { get => GetValue(SplitProperty); set => SetValue(SplitProperty, value); }

    protected override Size MeasureOverride(Size available)
    {
        double side = Math.Min(available.Width, available.Height);
        return double.IsFinite(side) ? new(side, side) : new(640, 640);
    }

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, h = Bounds.Height, at = Math.Round(w * Math.Clamp(Split, 0, 1));
        var all = new Rect(0, 0, w, h);
        dc.FillRectangle(Empty, all);
        if (Before is { } before) dc.DrawImage(before, new Rect(before.Size), all);
        if (After is { } after)
            using (dc.PushClip(new Rect(at, 0, Math.Max(0, w - at), h))) dc.DrawImage(after, new Rect(after.Size), all);
        dc.FillRectangle(Line, new Rect(Math.Min(at, w - 1), 0, 1, h));
        // Each name goes when the line comes over it.
        Tag(Tr("Now||picture"), false);
        Tag(Tr("New||picture"), true);

        void Tag(string text, bool right)
        {
            var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default), 11, Letter);
            var r = new Rect(right ? w - 8 - t.Width - 12 : 8, 8, t.Width + 12, 18);
            if (right ? at > r.Left : at < r.Right) return;
            dc.DrawRectangle(Plate, null, r, 3, 3);
            dc.DrawText(t, new Point(r.X + 6, r.Y + (18 - t.Height) / 2));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        To(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this) To(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this) e.Pointer.Capture(null);
    }

    private void To(PointerEventArgs e)
    {
        if (Bounds.Width > 0) SetCurrentValue(SplitProperty, Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1));
    }
}
