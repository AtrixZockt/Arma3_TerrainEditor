using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class ObjectBrushView : UserControl
{
    private const double ColumnWidth = 270;

    public ObjectBrushView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>One column in a narrow place, two or three side by side in a wide one (the panel can be docked anywhere).</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        double width = e.NewSize.Width;
        int columns = Math.Clamp((int)(width / ColumnWidth), 1, 3);
        foreach (var section in Sections.Children) section.Width = Math.Max(120, Math.Floor(width / columns));
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (DataContext is not ObjectBrushViewModel { Scatter.HasDraggedAsset: true }) return; // a file: the window opens it
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not ObjectBrushViewModel { Scatter.HasDraggedAsset: true } vm) return;
        vm.Scatter.DropAsset();
        e.Handled = true;
    }
}
