using Avalonia.Controls;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Adds a kind of road to the terrain, or changes one. Closes once that is done.</summary>
public partial class RoadTypeWindow : Window
{
    private RoadTypeFormViewModel? form;

    public RoadTypeWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as RoadTypeFormViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
