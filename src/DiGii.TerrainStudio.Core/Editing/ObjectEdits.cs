using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>New transforms for some objects: moved, turned, scaled or set in the inspector.</summary>
public sealed class TransformObjects : IEdit
{
    private readonly int[] indices;
    private readonly Matrix4x4[] before, after;
    private int[]? zones; // the zone each object belonged to before

    public TransformObjects(string name, int[] indices, Matrix4x4[] before, Matrix4x4[] after)
    {
        if (indices.Length != before.Length || indices.Length != after.Length) throw new ArgumentException("one transform before and after per object");
        Name = name;
        this.indices = indices;
        this.before = before;
        this.after = after;
    }

    public string Name { get; }

    public ObjectChange Apply(TerrainWorld world)
    {
        LeaveZones(world);
        return Set(world, after, null);
    }

    public ObjectChange Revert(TerrainWorld world) => Set(world, before, zones);

    /// <summary>
    /// Objects changed by hand no longer belong to the zone that placed them. <see cref="Apply"/> does this; an
    /// edit whose transforms are in the world already (a drag) needs it before it is recorded.
    /// </summary>
    public void LeaveZones(TerrainWorld world) => zones = ObjectZones.Leave(world, indices);

    /// <summary>Some of the objects belonged to a zone, which now has fewer.</summary>
    public bool LeftZones => zones?.Any(z => z != 0) == true;

    private ObjectChange Set(TerrainWorld world, Matrix4x4[] transforms, int[]? zones)
    {
        var objects = world.Objects;
        for (int i = 0; i < indices.Length; i++)
        {
            var o = objects[indices[i]];
            o.Transform = transforms[i];
            if (zones is not null) o.Zone = zones[i];
            objects[indices[i]] = o;
        }
        return new ObjectChange(indices, Zones: LeftZones);
    }
}

/// <summary>Deletes objects (they stay in the list, marked, so undo brings them back unchanged).</summary>
public sealed class DeleteObjects(int[] indices, string verb = "Delete") : IEdit
{
    public string Name => indices.Length == 1 ? Tr($"{verb} object") : Tr($"{verb} {indices.Length:N0} objects");

    public ObjectChange Apply(TerrainWorld world) => Set(world, true);

    public ObjectChange Revert(TerrainWorld world) => Set(world, false);

    private ObjectChange Set(TerrainWorld world, bool deleted)
    {
        var objects = world.Objects;
        foreach (int k in indices)
        {
            var o = objects[k];
            o.Deleted = deleted;
            objects[k] = o;
        }
        return new ObjectChange(indices, Structure: true);
    }
}

/// <summary>Brings deleted objects back.</summary>
public sealed class RestoreObjects(int[] indices) : IEdit
{
    private readonly DeleteObjects other = new(indices);
    public string Name => indices.Length == 1 ? Tr("Restore object") : Tr($"Restore {indices.Length:N0} objects");
    public ObjectChange Apply(TerrainWorld world) => other.Revert(world);
    public ObjectChange Revert(TerrainWorld world) => other.Apply(world);
}

/// <summary>Adds objects (copies, pasted or placed ones) at the end of the list. Undo marks them deleted.</summary>
public sealed class AddObjects : IEdit
{
    private readonly WorldObject[] objects;
    private readonly PlacedPrefab[] placed;
    private int first = -1;

    /// <param name="objects">The new objects, with their ids already given (<see cref="TerrainWorld.NewObjectId"/>).</param>
    /// <param name="placed">The placed prefabs they belong to, which are new as well.</param>
    public AddObjects(string name, WorldObject[] objects, params PlacedPrefab[] placed)
    {
        Name = name;
        this.placed = placed;
        this.objects = objects;
    }

    /// <summary>Objects that were added to the end of the list already, one by one (a brush stroke), as one edit.</summary>
    public static AddObjects Added(string name, TerrainWorld world, int first) =>
        new(name, world.Objects.GetRange(first, world.Objects.Count - first).ToArray()) { first = first };

    public string Name { get; }

    /// <summary>Index of the first added object once applied; the others follow it.</summary>
    public int First => first;

    public int Count => objects.Length;

    public ObjectChange Apply(TerrainWorld world)
    {
        if (first < 0)
        {
            first = world.Objects.Count;
            world.Objects.AddRange(objects);
        }
        else
        {
            Mark(world, false);
        }
        if (placed.Length > 0) world.PlacedPrefabs = [.. world.PlacedPrefabs, .. placed];
        return new ObjectChange(Enumerable.Range(first, objects.Length).ToArray(), Structure: true, Prefabs: placed.Length > 0);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        Mark(world, true);
        if (placed.Length > 0) world.PlacedPrefabs = [.. world.PlacedPrefabs.Where(p => !placed.Any(n => n.Id == p.Id))];
        return new ObjectChange(Enumerable.Range(first, objects.Length).ToArray(), Structure: true, Prefabs: placed.Length > 0);
    }

    private void Mark(TerrainWorld world, bool deleted)
    {
        for (int k = first; k < first + objects.Length; k++)
        {
            var o = world.Objects[k];
            o.Deleted = deleted;
            world.Objects[k] = o;
        }
    }
}

/// <summary>Moves objects into another layer.</summary>
public sealed class MoveToLayer : IEdit
{
    private readonly int[] indices;
    private readonly int[] before;
    private readonly int layer;
    private int[]? zones;

    public MoveToLayer(TerrainWorld world, int[] indices, int layer)
    {
        this.indices = indices;
        this.layer = layer;
        before = indices.Select(k => world.Objects[k].Layer).ToArray();
        Name = Tr($"Move {(indices.Length == 1 ? Tr("object") : Tr($"{indices.Length:N0} objects"))} to layer {world.Layers[layer].Name}");
    }

    public string Name { get; }

    public ObjectChange Apply(TerrainWorld world)
    {
        zones = ObjectZones.Leave(world, indices);
        foreach (int k in indices)
        {
            var o = world.Objects[k];
            o.Layer = layer;
            world.Objects[k] = o;
        }
        return new ObjectChange(indices, Layers: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            var o = world.Objects[indices[i]];
            o.Layer = before[i];
            o.Zone = zones![i];
            world.Objects[indices[i]] = o;
        }
        return new ObjectChange(indices, Layers: true);
    }
}

/// <summary>A new, empty layer at the end of the list.</summary>
public sealed class AddLayer(ObjectLayer layer) : IEdit
{
    public string Name => Tr($"New layer {layer.Name}");

    public ObjectChange Apply(TerrainWorld world)
    {
        world.Layers.Add(layer);
        return new ObjectChange(Array.Empty<int>(), Layers: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        // Edits are undone in order, so the layer is the last one again.
        if (world.Layers.Count > 0 && ReferenceEquals(world.Layers[^1], layer)) world.Layers.RemoveAt(world.Layers.Count - 1);
        return new ObjectChange(Array.Empty<int>(), Layers: true);
    }
}

/// <summary>Deletes a layer and its objects, as Terrain Builder does. The objects of later layers keep their layer.</summary>
public sealed class DeleteLayer : IEdit
{
    private readonly int index;
    private ObjectLayer? layer;
    private int[] inLayer = Array.Empty<int>();   // every object of the layer, deleted ones too
    private int[] deleted = Array.Empty<int>();   // those this edit deleted

    public DeleteLayer(TerrainWorld world, int index)
    {
        if (world.Layers.Count < 2) throw new InvalidOperationException(Tr("A terrain keeps at least one layer."));
        this.index = index;
        Name = Tr($"Delete layer {world.Layers[index].Name}");
    }

    public string Name { get; }

    public ObjectChange Apply(TerrainWorld world)
    {
        var objects = world.Objects;
        var all = new List<int>();
        var live = new List<int>();
        for (int k = 0; k < objects.Count; k++)
        {
            var o = objects[k];
            if (o.Layer == index)
            {
                all.Add(k);
                if (!o.Deleted) { o.Deleted = true; live.Add(k); }
            }
            else if (o.Layer > index)
            {
                o.Layer--;
            }
            objects[k] = o;
        }
        inLayer = all.ToArray();
        deleted = live.ToArray();
        layer = world.Layers[index];
        world.Layers.RemoveAt(index);
        return new ObjectChange(deleted, Structure: true, Layers: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        world.Layers.Insert(index, layer!);
        var objects = world.Objects;
        var members = new HashSet<int>(inLayer);
        for (int k = 0; k < objects.Count; k++)
        {
            var o = objects[k];
            if (members.Contains(k)) o.Layer = index;
            else if (o.Layer >= index) o.Layer++;
            objects[k] = o;
        }
        foreach (int k in deleted)
        {
            var o = objects[k];
            o.Deleted = false;
            objects[k] = o;
        }
        return new ObjectChange(deleted, Structure: true, Layers: true);
    }
}

/// <summary>Several edits as one undo step, undone in reverse order.</summary>
public sealed class CompositeEdit(string name, params IEdit[] edits) : IEdit
{
    public string Name => name;

    public ObjectChange Apply(TerrainWorld world) => Merge(edits.Select(e => e.Apply(world)).ToList());

    public ObjectChange Revert(TerrainWorld world) => Merge(edits.Reverse().Select(e => e.Revert(world)).ToList());

    /// <summary>What several edits changed together.</summary>
    public static ObjectChange Merge(IReadOnlyCollection<ObjectChange> changes) => new(
        changes.SelectMany(c => c.Objects).Distinct().ToArray(),
        changes.Any(c => c.Structure),
        changes.Any(c => c.Layers),
        changes.Any(c => c.Zones),
        changes.Any(c => c.Libraries),
        changes.Aggregate((Terrain.GridArea?)null, (all, c) => c.Ground is { } g ? (all ?? Terrain.GridArea.Empty).With(g) : all),
        changes.Aggregate((Terrain.PixelArea?)null, (all, c) => c.Surface is { } s ? (all ?? Terrain.PixelArea.Empty).With(s) : all),
        changes.Any(c => c.Satellite),
        changes.Any(c => c.Roads),
        changes.Any(c => c.Lines),
        changes.Any(c => c.Places),
        Areas: changes.Any(c => c.Areas),
        Plants: changes.Any(c => c.Plants),
        GroundPictures: changes.Any(c => c.GroundPictures),
        Airfields: changes.Any(c => c.Airfields),
        Prefabs: changes.Any(c => c.Prefabs),
        Rivers: changes.Any(c => c.Rivers));
}
