using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>What the game wants to know about the terrain: config.cpp and the files beside it.</summary>
public partial class TerrainSettingsWindow : Window
{
    private TerrainSettingsViewModel? form;

    public TerrainSettingsWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as TerrainSettingsViewModel;
        if (form is not null) form.Done += Close;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }
}
