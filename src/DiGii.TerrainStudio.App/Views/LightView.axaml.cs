using Avalonia.Controls;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>The panel over the scene that sets its light.</summary>
public partial class LightView : UserControl
{
    public LightView() => InitializeComponent();

    private void OnDayKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not SceneLight light) return;
        light.DayText = DayBox.Text ?? "";
        DayBox.Text = light.DayText;
        e.Handled = true;
    }
}
