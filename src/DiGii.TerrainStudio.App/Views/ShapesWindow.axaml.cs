using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Shapefiles into the terrain, and out of it.</summary>
public partial class ShapesWindow : Window
{
    private ShapesViewModel? form;

    public ShapesWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as ShapesViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }
}
