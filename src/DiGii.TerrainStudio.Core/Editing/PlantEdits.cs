using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>Other plants on the ground: another mix on a surface, or how close together they stand.</summary>
public sealed class ChangePlants(string name, PlantSettings? before, PlantSettings? after) : IEdit
{
    public string Name => name;
    public PlantSettings? Before => before;
    public PlantSettings? After => after;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, PlantSettings? plants)
    {
        world.Plants = plants;
        return new ObjectChange([], Plants: true);
    }
}
