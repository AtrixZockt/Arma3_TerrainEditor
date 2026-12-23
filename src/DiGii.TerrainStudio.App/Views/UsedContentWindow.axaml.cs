using Avalonia.Controls;
using Avalonia.Interactivity;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Which mods and DLCs the terrain uses, and what config.cpp has to require for them.</summary>
public partial class UsedContentWindow : Window
{
    private UsedContentViewModel? form;

    public UsedContentWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as UsedContentViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
