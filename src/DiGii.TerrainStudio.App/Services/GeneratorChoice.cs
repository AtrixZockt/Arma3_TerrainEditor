using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What was last chosen in the generator, for the next terrain. The numbers start out as the landscape has them.</summary>
public sealed class GeneratorChoice
{
    public LandKind Kind { get; set; }
    public Landscape Look { get; set; } = Landscape.Hills;
    public bool Advanced { get; set; }
    public bool Beaches { get; set; } = true;
    public bool Cliffs { get; set; }
    public bool Islets { get; set; }
    public bool ValleyFloors { get; set; } = true;
    public bool Airfield { get; set; }

    public void Clamp()
    {
        if (!Enum.IsDefined(Kind)) Kind = LandKind.Island;
        if (!Enum.IsDefined(Look)) Look = Landscape.Hills;
    }
}
