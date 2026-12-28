using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// A ground material of the terrain's own was added or made anew. Files that were there before come back when it is undone; those of
/// a new material stay, as nothing names them any more.
/// </summary>
/// <param name="files">The files written over, with what they held before and hold now.</param>
/// <param name="write">Writes a file; tells the user itself when that fails.</param>
public sealed class ChangeMaterials(string name, IReadOnlyList<GroundMaterial> before, IReadOnlyList<GroundMaterial> after, IReadOnlyList<(string Path, byte[]? Before, byte[] After)> files, Action<string, byte[]> write) : IEdit
{
    public string Name => name;

    public ObjectChange Apply(TerrainWorld world)
    {
        foreach (var f in files) write(f.Path, f.After);
        return Set(world, after);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        foreach (var f in files) if (f.Before is not null) write(f.Path, f.Before);
        return Set(world, before);
    }

    private ObjectChange Set(TerrainWorld world, IReadOnlyList<GroundMaterial> materials)
    {
        world.Materials = materials;
        return new ObjectChange([], Surface: PixelArea.Empty, GroundPictures: files.Count > 0);
    }
}
