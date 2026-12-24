using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>A name on the map added, changed or deleted: another list of names.</summary>
public sealed class ChangePlaces(string name, IReadOnlyList<PlaceName> before, IReadOnlyList<PlaceName> after) : IEdit
{
    /// <summary>One name replaced by a changed copy, at its place in the list; one the list does not have yet is added.</summary>
    public static ChangePlaces Set(string name, TerrainWorld world, PlaceName place)
    {
        var after = world.Places.ToList();
        int k = after.FindIndex(p => p.Id == place.Id);
        if (k >= 0) after[k] = place;
        else after.Add(place);
        return new(name, world.Places, after);
    }

    public static ChangePlaces Remove(string name, TerrainWorld world, int id) => new(name, world.Places, world.Places.Where(p => p.Id != id).ToList());

    public string Name => name;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<PlaceName> places)
    {
        world.Places = places;
        return new ObjectChange([], Places: true);
    }
}
