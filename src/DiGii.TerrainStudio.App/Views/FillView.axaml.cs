using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class FillView : UserControl
{
    private const double ColumnWidth = 270;

    /// <summary>The menu shown last, for tests.</summary>
    internal MenuFlyout? Menu { get; private set; }

    public FillView()
    {
        InitializeComponent();
        TakeZone.Click += (_, _) =>
        {
            if (DataContext is not FillViewModel m) return;
            Menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var z in m.Zones) Menu.Items.Add(new MenuItem { Header = new TextBlock { Text = z.Name }, Command = z.Take });
            Menu.ShowAt(TakeZone);
        };
    }

    /// <summary>One column in a narrow place, two or three side by side in a wide one.</summary>
    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        int columns = Math.Clamp((int)(e.NewSize.Width / ColumnWidth), 1, 3);
        foreach (var section in Sections.Children) section.Width = Math.Max(120, Math.Floor(e.NewSize.Width / columns));
    }
}
