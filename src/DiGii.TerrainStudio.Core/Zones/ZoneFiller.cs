using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Zones;

/// <summary>What filling a zone did: the edit (already in the world, to be recorded), what it changed, and the objects of each layer.</summary>
public sealed record ZoneFill(IEdit Edit, ObjectChange Change, int Removed, IReadOnlyList<int> PlacedByLayer)
{
    public int Placed => PlacedByLayer.Sum();
}

/// <summary>
/// Fills zones. What a zone placed before is replaced, so an outline or a setting can be changed and the zone
/// filled again; what stands there from elsewhere, and what was moved by hand, stays and is given room.
/// </summary>
/// <param name="model">What is known of an item's model; null leaves the item out.</param>
public sealed class ZoneFiller(TerrainWorld world, ObjectIndex index, Func<BrushItem, ModelInfo?> model)
{
    /// <summary>Why the zone cannot be filled now, or null.</summary>
    public string? Problem(Zone zone)
    {
        if (zone.KeepClear) return Tr($"{zone.Name} is kept clear");
        if (zone.Points.Length < 3) return Tr("A zone needs at least three corners");
        var layers = zone.Recipe.Layers.Where(l => l.Enabled).ToList();
        if (layers.Count == 0) return Tr($"{zone.Name} has no layer to fill it with");
        if (!layers.Any(l => l.Fill.Items.Any(i => i.Share > 0 && model(i) is not null))) return Tr($"None of the models of {zone.Name} can be placed");
        if (layers.Select(l => l.Fill.SurfaceProblem(world)).FirstOrDefault(p => p is not null) is { } surfaces) return surfaces;
        // Its own objects are replaced wherever they are, so none of those layers may be locked either.
        var used = world.Objects.Where(o => o.Zone == zone.Id && !o.Deleted && (uint)o.Layer < (uint)world.Layers.Count).Select(o => world.Layers[o.Layer]).ToHashSet();
        foreach (var l in layers) if (Find(l) is { } target) used.Add(target);
        return used.FirstOrDefault(l => l.Locked) is { } locked ? Tr($"Layer {locked.Name} is locked") : null;
    }

    /// <summary>Replaces what the zone placed before. Call <see cref="Problem"/> first.</summary>
    public ZoneFill Fill(Zone zone)
    {
        var edits = new List<IEdit>();
        var changes = new List<ObjectChange>();
        var old = ObjectZones.Of(world, zone.Id);
        void Do(IEdit edit)
        {
            changes.Add(edit.Apply(world));
            edits.Add(edit);
        }
        if (old.Length > 0) Do(new DeleteObjects(old, Tr("Clear")));

        var clearings = world.Zones.Where(z => z.KeepClear && z.Id != zone.Id).Select(z => new Outline(z.Points)).ToList();
        var brush = new ObjectBrush(world, index);
        var counts = new int[zone.Recipe.Layers.Count];
        int first = world.Objects.Count;
        for (int l = 0; l < counts.Length; l++)
        {
            var layer = zone.Recipe.Layers[l];
            if (!layer.Enabled) continue;
            var models = layer.Fill.Items.Select(model).ToArray();
            var options = new ScatterOptions(layer.GroupMin, layer.GroupMax, layer.GroupRadius, layer.GroupOneKind, layer.FromTrees, zone.Id);
            var placed = brush.Fill(layer.Fill, models, new ZoneArea(zone, layer, clearings), CellRandom.Mix(zone.Seed + (ulong)layer.Id * 0x9E3779B97F4A7C15), options);
            if (placed.Count == 0) continue;
            var target = Find(layer);
            if (target is null)
            {
                target = new ObjectLayer(layer.Into ?? layer.Name);
                Do(new AddLayer(target));
            }
            layer.Target = target;
            int into = world.Layers.IndexOf(target);
            var known = models.Select(m => m is null ? -1 : world.Models.Adopt(m)).ToArray();
            foreach (var p in placed) world.Objects.Add(new WorldObject(world.NewObjectId(), known[p.Item], p.Transform, into) { Zone = zone.Id });
            index.Update([]); // the next layer keeps off these
            counts[l] = placed.Count;
        }
        int total = world.Objects.Count - first;
        if (total > 0)
        {
            edits.Add(AddObjects.Added(Tr("Fill"), world, first));
            changes.Add(new ObjectChange(Enumerable.Range(first, total).ToArray(), Structure: true));
        }
        return new ZoneFill(new CompositeEdit(Tr($"Fill {zone.Name}"), edits.ToArray()), CompositeEdit.Merge(changes), old.Length, counts);
    }

    /// <summary>The object layer a zone's layer goes into, when the terrain has it.</summary>
    private ObjectLayer? Find(ZoneLayer layer)
    {
        if (layer.Target is { } t && world.Layers.Contains(t)) return t;
        string name = layer.Into ?? layer.Name;
        return world.Layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
