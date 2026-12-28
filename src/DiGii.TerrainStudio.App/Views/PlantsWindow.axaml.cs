using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>All mixes and plants of the game's maps, to take for a surface.</summary>
public partial class PlantsWindow : Window
{
    private PlantsWindowViewModel? form;

    public PlantsWindow()
    {
        InitializeComponent();
        // What is picked stays picked when only the plants of another map are shown.
        PlantList.SelectionChanged += (_, e) =>
        {
            if (form is null) return;
            foreach (var p in e.AddedItems.OfType<PlantTile>()) if (!form.Chosen.Contains(p)) form.Chosen.Add(p);
            foreach (var p in e.RemovedItems.OfType<PlantTile>()) if (form.Plants.Contains(p)) form.Chosen.Remove(p);
        };
        MixList.DoubleTapped += (_, e) => { if ((e.Source as Control)?.DataContext is MixTile or PlantTile) form?.TakeCommand.Execute(null); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (form is not null) form.Done -= Close;
        form = DataContext as PlantsWindowViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        form?.Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
