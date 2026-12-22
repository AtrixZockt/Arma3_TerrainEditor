using Avalonia.Controls;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Describes a new terrain: a mapframe as Terrain Builder has it, checked while it is filled in. Closes once the terrain is made.</summary>
public partial class NewTerrainWindow : Window
{
    private NewTerrainViewModel? form;

    public NewTerrainWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as NewTerrainViewModel;
        if (form is not null) form.Created += Close;
        NameBox.Focus();
        NameBox.SelectAll();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Created -= Close;
        base.OnClosed(e);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
