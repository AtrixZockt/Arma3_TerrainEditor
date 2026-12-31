using Avalonia.Controls;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class LinkedRows : UserControl
{
    public LinkedRows() => InitializeComponent();

    private LinkedViewModel? Model => DataContext as LinkedViewModel;

    /// <summary>The menu shown last, for tests.</summary>
    internal MenuFlyout? Menu { get; private set; }

    private void OnToGround(object? sender, RoutedEventArgs e) => Model?.Session.PutOnGround();
    private void OnOntoGrid(object? sender, RoutedEventArgs e) => Model?.Session.PutOnGrid();

    private void OnOther(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } m) return;
        Menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var p in m.Others) Menu.Items.Add(new MenuItem { Header = new TextBlock { Text = p.Name }, Command = new RelayCommand(() => m.Swap(p)) });
        if (Menu.Items.Count == 0) Menu.Items.Add(new MenuItem { Header = Tr("There is no other prefab"), IsEnabled = false });
        Menu.ShowAt((Control)sender!);
    }
}
