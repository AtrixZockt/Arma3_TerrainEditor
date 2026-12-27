using Avalonia.Controls;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Shown once, before the first terrain: what was found on this PC and what is missing.</summary>
public partial class FirstStartWindow : Window
{
    public FirstStartWindow()
    {
        InitializeComponent();
        Closed += (_, _) => (DataContext as FirstStartViewModel)?.Finish();
        DataContextChanged += (_, _) => { if (DataContext is FirstStartViewModel m) m.Leave += Close; };
    }

    private void OnStart(object? sender, RoutedEventArgs e) => Close();
}
