using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Asks how much of the mods to put on the project drive, and shows how far it is.</summary>
public partial class UnpackWindow : Window
{
    private UnpackViewModel? form;

    public UnpackWindow() => InitializeComponent();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        form = DataContext as UnpackViewModel;
        if (form is not null) form.Done += Close;
        AddButton.Focus();
    }

    /// <summary>While files are written the window first stops that, then closes by itself.</summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (form is not { IsBusy: true }) return;
        e.Cancel = true;
        form.CancelCommand.Execute(null);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (form is not null) form.Done -= Close;
        base.OnClosed(e);
    }
}
