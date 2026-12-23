using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>The terrain got another satellite picture.</summary>
/// <param name="shown">Per block of the mask, which painted surfaces the picture shows now; null for none.</param>
public sealed class ChangeSatellite(string name, NewSatellite before, NewSatellite after, SurfaceMask mask, IReadOnlyDictionary<int, byte[]?> shown) : IEdit
{
    private readonly Dictionary<int, byte[]?> shownBefore = mask.ShownIn(shown.Keys);

    public string Name { get; } = name;
    public NewSatellite Before => before;
    public NewSatellite After => after;
    public ObjectChange Apply(TerrainWorld world) => Put(world, after, shown);
    public ObjectChange Revert(TerrainWorld world) => Put(world, before, shownBefore);

    private static ObjectChange Put(TerrainWorld world, NewSatellite picture, IReadOnlyDictionary<int, byte[]?> shown)
    {
        world.NewSatellite = picture;
        world.Mask?.SetShown(shown);
        return new ObjectChange([], Satellite: true);
    }
}
