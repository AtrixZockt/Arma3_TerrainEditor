using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>Placed prefabs that follow another version now, or have other changes of their own: another list. Those in both stay as they are.</summary>
public sealed class ChangePlacedPrefabs(string name, IReadOnlyList<PlacedPrefab> before, IReadOnlyList<PlacedPrefab> after) : IEdit
{
    /// <summary>The list with some of them replaced by changed copies.</summary>
    public static ChangePlacedPrefabs Set(string name, TerrainWorld world, IEnumerable<PlacedPrefab> changed)
    {
        var now = changed.ToDictionary(p => p.Id);
        return new(name, world.PlacedPrefabs, [.. world.PlacedPrefabs.Select(p => now.GetValueOrDefault(p.Id, p))]);
    }

    public string Name => name;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<PlacedPrefab> to)
    {
        world.PlacedPrefabs = to;
        return new ObjectChange([], Prefabs: true);
    }
}

/// <summary>Makes ordinary objects of those of placed prefabs. They stay where they are.</summary>
public sealed class ReleasePrefabs(string name, int[] indices) : IEdit
{
    private (int Group, int Part)[] before = [];

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world)
    {
        before = [.. indices.Select(k => (world.Objects[k].Group, world.Objects[k].Part))];
        return Set(world, _ => (0, 0));
    }

    public ObjectChange Revert(TerrainWorld world) => Set(world, i => before[i]);

    private ObjectChange Set(TerrainWorld world, Func<int, (int Group, int Part)> to)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            var o = world.Objects[indices[i]];
            (o.Group, o.Part) = to(i);
            world.Objects[indices[i]] = o;
        }
        return new ObjectChange(indices, Structure: true, Prefabs: true);
    }
}

/// <summary>
/// Placed prefabs made to follow a version of their prefab. Only the parts that differ between what they follow now and what they are to
/// follow are touched; what was changed, added or taken out in one of them stays so.
/// </summary>
public sealed class PrefabUpdate(TerrainWorld world, Func<string, int> modelOf)
{
    private readonly List<PlacedPrefab> placed = [];
    private readonly List<int> moved = [], replaced = [], models = [], gone = [];
    private readonly List<Matrix4x4> movedTo = [], replacedTo = [];
    private readonly List<WorldObject> added = [];

    /// <summary>How many placed prefabs are changed.</summary>
    public int Count => placed.Count;

    /// <summary>One whose objects are as they should be already.</summary>
    public void Take(PlacedPrefab changed) => placed.Add(changed);

    /// <param name="objects">Its objects.</param>
    /// <param name="anew">Without the changes made in this one: as the prefab is.</param>
    /// <returns>False when none of its objects is left to say where it stands.</returns>
    public bool Add(PlacedPrefab now, IReadOnlyList<int> objects, Prefab to, bool anew = false)
    {
        if (PrefabFrame.Of(world, now, objects) is not { } frame) return false;
        var items = to.Items.ToDictionary(i => i.Part);
        var next = new PlacedPrefab(now.Id, to) { Own = anew ? [] : [.. now.Own.Where(i => !items.TryGetValue(i.Part, out var same) || same != i)] };
        var there = new HashSet<int>();
        foreach (int k in objects)
        {
            var o = world.Objects[k];
            there.Add(o.Part);
            if (!next.Parts.TryGetValue(o.Part, out var item))
            {
                if (anew || now.Parts.ContainsKey(o.Part)) gone.Add(k);
                continue;
            }
            if (now.Parts.TryGetValue(o.Part, out var was) && was == item) continue;
            int model = modelOf(item.Model);
            var at = frame.Stand(item, world.Models[model].Center ?? Vector3.Zero, world.Heights);
            if (model == o.ModelIndex) { moved.Add(k); movedTo.Add(at); }
            else { replaced.Add(k); models.Add(model); replacedTo.Add(at); }
        }
        int layer = objects.Select(k => world.Objects[k].Layer).GroupBy(l => l).MaxBy(g => g.Count())!.Key;
        foreach (var item in next.Parts.Values)
        {
            if (there.Contains(item.Part) || !anew && now.Parts.ContainsKey(item.Part)) continue; // there, or taken out here
            int model = modelOf(item.Model);
            added.Add(new WorldObject(world.NewObjectId(), model, frame.Stand(item, world.Models[model].Center ?? Vector3.Zero, world.Heights), layer) { Group = now.Id, Part = item.Part });
        }
        placed.Add(next);
        return true;
    }

    /// <summary>The steps, to be done in this order.</summary>
    public IEnumerable<IEdit> Edits()
    {
        if (placed.Count > 0) yield return ChangePlacedPrefabs.Set("", world, placed);
        if (gone.Count > 0) yield return new DeleteObjects([.. gone]);
        if (moved.Count > 0) yield return new TransformObjects("", [.. moved], [.. moved.Select(k => world.Objects[k].Transform)], [.. movedTo]);
        if (replaced.Count > 0) yield return new ReplaceModels("", [.. replaced], [.. models], [.. replacedTo]);
        if (added.Count > 0) yield return new AddObjects("", [.. added]);
    }
}
