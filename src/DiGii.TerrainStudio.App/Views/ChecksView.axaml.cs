using Avalonia.Controls;
using Avalonia.Input;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class ChecksView : UserControl
{
    private ChecksViewModel? model;
    private bool following;

    public ChecksView()
    {
        InitializeComponent();
        Table.SelectionChanged += (_, _) =>
        {
            if (following || model is null) return;
            // In the order they were picked, so the one clicked last is the one shown.
            model.Pick(Table.SelectedItems!.OfType<FindingRow>().ToList());
        };
        Table.Tapped += (_, e) =>
        {
            // On the row that is picked already: back to it, wherever the camera went.
            if (e.KeyModifiers == KeyModifiers.None && (e.Source as Control)?.DataContext is FindingRow) model?.ShowPicked();
        };
        Table.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Delete || model is null) return;
            e.Handled = true;
            _ = model.DeletePicked();
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (model is not null) model.PickedChanged -= Follow;
        model = DataContext as ChecksViewModel;
        if (model is not null) model.PickedChanged += Follow;
        Follow();
    }

    private void Follow()
    {
        if (model is null) return;
        following = true;
        try
        {
            Table.SelectedItems!.Clear();
            foreach (var r in model.Picked) Table.SelectedItems.Add(r);
            if (model.Picked.Count > 0) Table.ScrollIntoView(model.Picked[^1]);
        }
        finally { following = false; }
    }
}
