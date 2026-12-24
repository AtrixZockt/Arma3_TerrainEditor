using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Makes the heights of a terrain from a few settings. The view from the side is turned by dragging it.</summary>
public partial class GeneratorWindow : Window
{
    private GeneratorViewModel? form;
    private Point? held;

    public GeneratorWindow()
    {
        InitializeComponent();
        PictureArea.PointerPressed += (_, e) =>
        {
            if (form is not { IsSide: true }) return;
            held = e.GetPosition(this);
            e.Pointer.Capture(PictureArea);
        };
        PictureArea.PointerMoved += (_, e) =>
        {
            if (held is not { } from) return;
            var now = e.GetPosition(this);
            held = now;
            form?.Turn((now.X - from.X) * 0.4, (now.Y - from.Y) * 0.25);
        };
        PictureArea.PointerReleased += (_, e) => { held = null; e.Pointer.Capture(null); };
        PictureArea.PointerCaptureLost += (_, _) => held = null;
        PictureArea.PointerWheelChanged += (_, e) =>
        {
            if (form is not { IsSide: true }) return;
            form.Zoom(e.Delta.Y);
            e.Handled = true;
        };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as GeneratorViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }
}
