using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the map shows. It has its own switches: with the satellite picture off in the scene it can still be on here.</summary>
public sealed partial class MapOptions : ObservableObject
{
    [ObservableProperty] private GroundColour ground = GroundColour.Height;
    [ObservableProperty] private bool contours = true;

    /// <summary>Every object as a coloured shape, also close up.</summary>
    [ObservableProperty] private bool shapes;
    [ObservableProperty] private bool objects = true;
    [ObservableProperty] private bool roads = true;
    [ObservableProperty] private bool names = true;
    [ObservableProperty] private bool grid;
}
