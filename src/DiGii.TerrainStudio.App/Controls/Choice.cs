using Avalonia.Controls.Primitives;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>One of several buttons of which one is always down: a click on that one leaves it down.</summary>
public sealed class Choice : ToggleButton
{
    protected override Type StyleKeyOverride => typeof(ToggleButton);
    protected override void Toggle() { if (IsChecked != true) base.Toggle(); }
}
