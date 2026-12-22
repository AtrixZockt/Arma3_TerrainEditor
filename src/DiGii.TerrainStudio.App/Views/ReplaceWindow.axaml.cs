using Avalonia.Controls;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Picks what objects are replaced with, from the same lists as the Assets panel. Closes once they are replaced.</summary>
public partial class ReplaceWindow : Window
{
    private ReplaceViewModel? form;

    public ReplaceWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as ReplaceViewModel;
        if (form is not null) form.Done += Close;
        Picker.FocusSearch();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
