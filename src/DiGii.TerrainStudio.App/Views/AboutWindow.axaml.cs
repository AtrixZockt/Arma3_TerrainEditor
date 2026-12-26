using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Help › About.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow() => InitializeComponent();

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
