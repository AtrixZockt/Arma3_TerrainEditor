using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Views;

public partial class GroundView : UserControl
{
    private const double ColumnWidth = 270;

    public GroundView() => InitializeComponent();

    /// <summary>One column in a narrow place, two or three side by side in a wide one.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        int columns = Math.Clamp((int)(e.NewSize.Width / ColumnWidth), 1, 3);
        foreach (var section in Sections.Children.Concat(PicturePage.Sections.Children)) section.Width = Math.Max(120, Math.Floor(e.NewSize.Width / columns));
    }
}
