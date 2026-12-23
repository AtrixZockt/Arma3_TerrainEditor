using Avalonia.Controls;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class SculptView : UserControl
{
    private const double ColumnWidth = 270;

    public SculptView()
    {
        InitializeComponent();
        LayerStrengthField.AddHandler(NumberField.DragCompletedEvent, (_, _) => (DataContext as SculptViewModel)?.Session.CommitHeights());
    }

    /// <summary>One column in a narrow place, two or three side by side in a wide one.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        int columns = Math.Clamp((int)(e.NewSize.Width / ColumnWidth), 1, 3);
        foreach (var section in Sections.Children) section.Width = Math.Max(120, Math.Floor(e.NewSize.Width / columns));
    }
}
