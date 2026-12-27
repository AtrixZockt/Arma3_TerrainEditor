using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.Editing;

/// <summary>Which zone the objects belong to.</summary>
public static class ObjectZones
{
    /// <summary>The objects a zone placed that are still there and still its own.</summary>
    public static int[] Of(TerrainWorld world, int zone)
    {
        var found = new List<int>();
        for (int k = 0; k < world.Objects.Count; k++)
        {
            var o = world.Objects[k];
            if (o.Zone == zone && !o.Deleted) found.Add(k);
        }
        return found.ToArray();
    }

    /// <summary>Takes objects out of their zones and returns which those were.</summary>
    public static int[] Leave(TerrainWorld world, int[] indices)
    {
        var zones = new int[indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            var o = world.Objects[indices[i]];
            zones[i] = o.Zone;
            if (o.Zone == 0) continue;
            o.Zone = 0;
            world.Objects[indices[i]] = o;
        }
        return zones;
    }
}

/// <summary>A zone added, changed or deleted: another list of zones. The zones in both lists stay as they are.</summary>
public sealed class ChangeZones(string name, IReadOnlyList<Zone> before, IReadOnlyList<Zone> after) : IEdit
{
    /// <summary>One zone replaced by a changed copy, at its place in the list; a zone the list does not have yet is added.</summary>
    public static ChangeZones Set(string name, TerrainWorld world, Zone zone)
    {
        var after = world.Zones.ToList();
        int k = after.FindIndex(z => z.Id == zone.Id);
        if (k >= 0) after[k] = zone;
        else after.Add(zone);
        return new ChangeZones(name, world.Zones.ToArray(), after);
    }

    public static ChangeZones Remove(TerrainWorld world, Zone zone) =>
        new(Tr($"Delete zone {zone.Name}"), world.Zones.ToArray(), world.Zones.Where(z => z.Id != zone.Id).ToArray());

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world) => Set(world, after);

    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<Zone> zones)
    {
        world.Zones.Clear();
        world.Zones.AddRange(zones);
        return new ObjectChange([], Zones: true);
    }
}

/// <summary>Objects become ordinary ones that no zone replaces any more.</summary>
public sealed class ReleaseObjects(string name, int[] indices) : IEdit
{
    private int[]? zones;

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world)
    {
        zones = ObjectZones.Leave(world, indices);
        return new ObjectChange(indices, Zones: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            var o = world.Objects[indices[i]];
            o.Zone = zones![i];
            world.Objects[indices[i]] = o;
        }
        return new ObjectChange(indices, Zones: true);
    }
}
