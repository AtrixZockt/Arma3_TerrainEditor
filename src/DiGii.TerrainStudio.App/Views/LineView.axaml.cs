using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class LineView : UserControl
{
    private const double ColumnWidth = 270;

    public LineView()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    /// <summary>One column in a narrow place, two or three side by side in a wide one.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        int columns = Math.Clamp((int)(e.NewSize.Width / ColumnWidth), 1, 3);
        foreach (var section in Sections.Children) section.Width = Math.Max(120, Math.Floor(e.NewSize.Width / columns));
    }

    /// <summary>The row of the gate, the post or the shorter piece under the mouse.</summary>
    private LinePartViewModel? PartAt(object? source)
    {
        for (var v = source as Visual; v is not null && v != this; v = v.GetVisualParent())
            if (v.DataContext is LinePartViewModel part) return part;
        return null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (DataContext is not LineViewModel { Session.DraggedAsset: not null } m) return; // a file: the window opens it
        e.DragEffects = m.HasMix ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not LineViewModel { Session.DraggedAsset: { } asset } m) return;
        if (PartAt(e.Source) is { } part) part.Take(asset.Path);
        else if (m.HasMix) m.Mix.DropAsset();
        e.Handled = true;
    }
}
