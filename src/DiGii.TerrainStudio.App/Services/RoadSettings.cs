using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Roads;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What a new road gets, and how the ground looks while roads are worked on; kept between starts.</summary>
public sealed class RoadSettings
{
    public const float MinSteepest = 2, MaxSteepest = 40;

    /// <summary>The number of the kind drawn last.</summary>
    public int Type { get; set; } = 3;

    /// <summary>Ends snap to roads near them.</summary>
    public bool Join { get; set; } = true;

    /// <summary>The ground is fitted to a new road.</summary>
    public bool Fit { get; set; } = true;

    /// <summary>Plants and rocks are cleared off a new road.</summary>
    public bool Clear { get; set; } = true;

    /// <summary>The steepest a new road gets, in per cent; also what the search for a gentle way allows.</summary>
    public float Steepest { get; set; } = 12;

    /// <summary>What colours the ground: the satellite picture or its slope.</summary>
    public GroundColour Ground { get; set; } = GroundColour.Satellite;

    public void Clamp()
    {
        Steepest = float.IsFinite(Steepest) ? Math.Clamp(Steepest, MinSteepest, MaxSteepest) : 12;
        if (Ground is not (GroundColour.Satellite or GroundColour.Slope)) Ground = GroundColour.Satellite;
    }

    internal BedSettings Bed => new() { Steepest = Steepest };
}
