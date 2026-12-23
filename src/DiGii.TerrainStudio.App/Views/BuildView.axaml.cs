using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class BuildView : UserControl
{
    private BuildViewModel? model;
    private INotifyCollectionChanged? followed;
    private bool posted;

    public BuildView()
    {
        InitializeComponent();
        Lines.KeyDown += (_, e) =>
        {
            if (e.Key != Key.C || e.KeyModifiers != KeyModifiers.Control || model is null || Lines.SelectedItems is not { Count: > 0 }) return;
            e.Handled = true;
            _ = model.CopyAsync(Lines.Selection.SelectedIndexes.Order().Select(i => model.Log![i]).ToList());
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null) model.PropertyChanged -= OnModel;
        model = DataContext as BuildViewModel;
        if (model is not null) model.PropertyChanged += OnModel;
        Follow();
    }

    private void OnModel(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BuildViewModel.Log)) Follow();
    }

    /// <summary>The log stays at its end while it grows, unless somebody scrolled up to read.</summary>
    private void Follow()
    {
        if (followed is not null) followed.CollectionChanged -= OnLines;
        followed = model?.Log;
        if (followed is null) return;
        followed.CollectionChanged += OnLines;
        ToEnd();
    }

    private void OnLines(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var scroll = Lines.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is null || scroll.Offset.Y >= scroll.Extent.Height - scroll.Viewport.Height - 40) ToEnd();
    }

    private void ToEnd()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() =>
        {
            posted = false;
            if (model?.Log is { Count: > 0 } log) Lines.ScrollIntoView(log.Count - 1);
        }, DispatcherPriority.Background);
    }
}
