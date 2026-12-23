using Avalonia.Controls;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class TemplateRows : UserControl
{
    public TemplateRows() => InitializeComponent();

    private void OnFill(object? sender, SelectionChangedEventArgs e) => Take(sender, (m, c) => m.PickFillCommand.Execute(c));
    private void OnOutline(object? sender, SelectionChangedEventArgs e) => Take(sender, (m, c) => m.PickOutlineCommand.Execute(c));

    /// <summary>A click on a colour sets it and closes the list; none stays marked, so the same one can be picked again.</summary>
    private void Take(object? sender, Action<TemplateViewModel, TemplateColour> set)
    {
        if (sender is not ListBox { SelectedItem: TemplateColour colour } list || DataContext is not TemplateViewModel m) return;
        list.SelectedItem = null;
        (list.FindAncestorOfType<FlyoutPresenter>()?.Parent as Avalonia.Controls.Primitives.Popup)?.Close();
        set(m, colour);
    }
}
