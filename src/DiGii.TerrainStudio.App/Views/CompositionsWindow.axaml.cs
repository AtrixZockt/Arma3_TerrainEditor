using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>The compositions of the Arma 3 profiles and the Workshop, to tick and import as prefabs.</summary>
public partial class CompositionsWindow : Window
{
    public CompositionsWindow()
    {
        InitializeComponent();
        // Space ticks the picked row, as a double click does.
        Table.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Space) { Tick(); e.Handled = true; } }, RoutingStrategies.Tunnel);
        Table.DoubleTapped += (_, e) => { if ((e.Source as Control)?.DataContext is CompositionRow && e.Source is not CheckBox) Tick(); };
    }

    private void Tick() { if ((DataContext as CompositionsViewModel)?.Selected is { CanImport: true } row) row.IsTicked = !row.IsTicked; }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        SearchBox.Focus();
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
