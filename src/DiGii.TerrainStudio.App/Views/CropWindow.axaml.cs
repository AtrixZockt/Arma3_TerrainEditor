using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Makes a smaller or larger terrain out of the open one.</summary>
public partial class CropWindow : Window
{
    private CropViewModel? form;

    public CropWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as CropViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }
}
