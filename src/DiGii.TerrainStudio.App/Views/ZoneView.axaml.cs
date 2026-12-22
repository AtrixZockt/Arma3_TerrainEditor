using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class ZoneView : UserControl
{
    public ZoneView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>The layer under the mouse; beside them the only one that is open.</summary>
    private ZoneLayerViewModel? LayerAt(object? source)
    {
        for (var v = source as Visual; v is not null && v != this; v = v.GetVisualParent())
            if (v.DataContext is ZoneLayerViewModel layer) return layer;
        return DataContext is ZoneViewModel { IsFilled: true } vm && vm.Layers.Where(l => l.IsOpen).ToList() is [var only] ? only : null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (DataContext is not ZoneViewModel { Session.DraggedAsset: not null }) return; // a file: the window opens it
        e.DragEffects = LayerAt(e.Source) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not ZoneViewModel { Session.DraggedAsset: not null }) return;
        if (LayerAt(e.Source) is { } layer)
        {
            layer.Scatter.DropAsset();
            layer.IsOpen = true;
        }
        e.Handled = true;
    }
}
