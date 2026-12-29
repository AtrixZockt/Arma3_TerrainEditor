using System.Numerics;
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

        var clearings = Clearings(world, zone);
        var strip = Strip(world, index, zone, clearings);
        var free = KeptPlace.Check(zone);
        var brush = new ObjectBrush(world, index);
        var counts = new int[zone.Recipe.Layers.Count];
        int first = world.Objects.Count;
        for (int l = 0; l < counts.Length; l++)
        {
            var layer = zone.Recipe.Layers[l];
            if (!layer.Enabled) continue;
            if (layer.Edge is not null && layer != strip?.Layer) continue; // one edge is enough
            var (mix, models, swap) = Blended(layer, strip);
            var options = new ScatterOptions(layer.GroupMin, layer.GroupMax, layer.GroupRadius, layer.GroupOneKind, layer.FromTrees, zone.Id, swap);
            var placed = brush.Fill(mix, models, new ZoneArea(zone, layer, clearings, strip), CellRandom.Mix(zone.Seed + (ulong)layer.Id * 0x9E3779B97F4A7C15), options);
            placed.RemoveAll(p => free(new Vector2(p.Ground.X, p.Ground.Z))); // only now, so nothing else moves into the gap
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

    /// <summary>The clearings that reach into a zone.</summary>
    public static List<Outline> Clearings(TerrainWorld world, Zone zone)
    {
        var self = new Outline(zone.Points);
        return world.Zones.Where(z => z.KeepClear && z.Id != zone.Id).Select(z => new Outline(z.Points)).Where(c => self.Meets(c)).ToList();
    }

    /// <summary>Where the zone's edge grows; null when none of its layers is one.</summary>
    public static ZoneEdgeStrip? Strip(TerrainWorld world, ObjectIndex index, Zone zone, IReadOnlyList<Outline> clearings) =>
        zone.Recipe.EdgeLayer is { } edge ? new ZoneEdgeStrip(world, index, zone, edge, clearings) : null;

    /// <summary>
    /// A layer's mix, and with it the trees of the forests beside the zone when those are to blend: they have no share
    /// of their own but take the place of a tree near the border, half of them there and fewer further in.
    /// </summary>
    private (BrushSettings Mix, ModelInfo?[] Models, Func<Vector2, int, float, float, int>? Swap) Blended(ZoneLayer layer, ZoneEdgeStrip? strip)
    {
        var models = layer.Fill.Items.Select(model).ToArray();
        if (strip is not { Edge: { Beside: BesideForest.Blend } edge } || layer.Edge is not null || !models.Any(m => m?.Category == ObjectCategory.Tree)) return (layer.Fill, models, null);
        var mix = layer.Fill.Copy();
        var all = models.ToList();
        var trees = new Dictionary<ZoneBorder.Piece, List<(int Item, float Part)>>();
        var known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var piece in strip.Border.Pieces)
        {
            if (piece.Forest is null) continue;
            var theirs = trees[piece] = [];
            foreach (var (item, part) in piece.Forest)
            {
                if (!known.TryGetValue(item.Path, out int at))
                {
                    known[item.Path] = at = all.Count;
                    mix.Items.Add(item with { Share = 0 });
                    all.Add(model(item));
                }
                if (all[at] is not null) theirs.Add((at, part));
            }
        }
        if (trees.Values.All(t => t.Count == 0)) return (layer.Fill, models, null);
        return (mix, all.ToArray(), (p, kind, whether, which) =>
        {
            if (all[kind]?.Category != ObjectCategory.Tree) return kind;
            var (d, piece) = strip.Border.Nearest(p, b => b.Forest is not null);
            if (piece is null || whether >= 0.5f * (1 - d / edge.BlendOver) || trees[piece] is not { Count: > 0 } theirs) return kind;
            float draw = which * theirs.Sum(t => t.Part);
            foreach (var (item, part) in theirs) if ((draw -= part) < 0) return item;
            return theirs[^1].Item;
        });
    }

    /// <summary>The object layer a zone's layer goes into, when the terrain has it.</summary>
    private ObjectLayer? Find(ZoneLayer layer)
    {
        if (layer.Target is { } t && world.Layers.Contains(t)) return t;
        string name = layer.Into ?? layer.Name;
        return world.Layers.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
