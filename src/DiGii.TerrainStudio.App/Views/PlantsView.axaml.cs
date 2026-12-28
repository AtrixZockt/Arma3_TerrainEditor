using Avalonia;
using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>The grass and other plants on the surface picked in the Surfaces panel.</summary>
public partial class PlantsView : UserControl
{
    private PlantsViewModel? shown;

    public PlantsView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (VisualRoot is not null) Follow();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        shown?.Shown(false);
        shown = null;
    }

    private void Follow()
    {
        if (DataContext == shown) return;
        shown?.Shown(false);
        shown = DataContext as PlantsViewModel;
        shown?.Shown(true);
    }
}
