using Avalonia.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

public partial class RoadProfileView : UserControl
{
    public RoadProfileView()
    {
        InitializeComponent();
        Chart.PointPicked += index => (DataContext as RoadProfileViewModel)?.PickPoint(index);
    }
}
