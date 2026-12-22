using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class StartView : UserControl
{
    public StartView() => InitializeComponent();

    private void OnOpenRow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel m) m.Start.OpenRecentCommand.Execute(null);
    }

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Delete) || DataContext is not MainWindowViewModel m) return;
        if (e.Key == Key.Enter) m.Start.OpenRecentCommand.Execute(null);
        else m.Start.ForgetCommand.Execute(null);
        e.Handled = true;
    }
}
