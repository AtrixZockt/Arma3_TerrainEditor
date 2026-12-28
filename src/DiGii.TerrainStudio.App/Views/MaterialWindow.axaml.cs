using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Makes a ground material out of the pictures of a texture, with a view of it.</summary>
public partial class MaterialWindow : Window
{
    private MaterialFormViewModel? form;

    public MaterialWindow()
    {
        InitializeComponent();
        Stage.SizeChanged += (_, _) => Fit();
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (form is not null) form.Done -= Close;
        form = DataContext as MaterialFormViewModel;
        if (form is not null) form.Done += Close;
        Fit();
    }

    private void Fit()
    {
        if (Stage.Bounds is { Width: > 0, Height: > 0 } b) form?.Fit((int)Math.Round(b.Width * RenderScaling), (int)Math.Round(b.Height * RenderScaling));
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (form is { IsSaving: true }) e.Cancel = true; // it is being written
        base.OnClosing(e);
    }

    private static string[] Dropped(DragEventArgs e) => e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? [];

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = form is { IsSaving: false } && Dropped(e).Length > 0 ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (form is not { IsSaving: false } || Dropped(e) is not { Length: > 0 } paths) return;
        // On one of the tiles it is that picture, whatever its name says.
        var tile = (e.Source as Avalonia.StyledElement)?.DataContext as MaterialTile;
        if (tile is { CanChoose: true } && form.HasPictures && paths.Length == 1 && File.Exists(paths[0])) await form.SetAsync(tile.Part, paths[0]);
        else await form.OpenAsync(paths);
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
