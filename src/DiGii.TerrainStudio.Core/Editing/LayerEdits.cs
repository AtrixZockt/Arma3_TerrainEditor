using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// Puts layers into a folder, or out of any. From then on every layer stays in the folder it was shown in, so taking one
/// out does not break up the rest, and every folder stays until it is removed. Without layers it makes or removes a folder.
/// </summary>
/// <param name="remove">A folder that goes: it was renamed or removed.</param>
public sealed class PutInFolder(IReadOnlyCollection<ObjectLayer> layers, string folder, string name, string? remove = null) : IEdit
{
    private (ObjectLayer Layer, string? Folder)[] before = [];
    private IReadOnlyList<string> foldersBefore = [];

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world)
    {
        before = world.Layers.Select(l => (l, l.Folder)).ToArray();
        foldersBefore = world.Folders;
        var now = LayerFolders.Of(world.Layers, world.Folders);
        for (int i = 0; i < now.Length; i++) world.Layers[i].Folder = now[i];
        foreach (var l in layers) l.Folder = folder;
        world.Folders = [.. foldersBefore.Concat(now).Where(f => !string.Equals(f, remove, StringComparison.OrdinalIgnoreCase)).Append(folder)
            .Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        return new ObjectChange([], Layers: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        foreach (var (l, f) in before) l.Folder = f;
        world.Folders = foldersBefore;
        return new ObjectChange([], Layers: true);
    }
}

/// <summary>
/// Moves objects of one layer into new layers, one for each part. The old layer goes when nothing is left in it.
/// Objects of zones and lines stay, because those set them again in the layer they name.
/// </summary>
public sealed class SplitLayer : IEdit
{
    private readonly int index;
    private readonly (ObjectLayer Layer, int[] Objects)[] parts;
    private readonly bool remove;
    private DeleteLayer? deleted;

    public SplitLayer(TerrainWorld world, int index, IReadOnlyList<(ObjectLayer Layer, int[] Objects)> parts)
    {
        this.index = index;
        this.parts = parts.ToArray();
        var layer = world.Layers[index];
        Name = Tr($"Split layer {layer.Name}");
        int moved = parts.Sum(p => p.Objects.Length), live = 0;
        foreach (var o in world.Objects) if (o.Layer == index && !o.Deleted) live++;
        bool Named(ObjectLayer? target, string? into) => target is not null ? target == layer : string.Equals(into, layer.Name, StringComparison.OrdinalIgnoreCase);
        remove = moved == live && !world.Lines.Any(l => Named(l.Target, l.Into)) && !world.Zones.Any(z => z.Recipe.Layers.Any(l => Named(l.Target, l.Into ?? l.Name)));
    }

    public string Name { get; }

    public ObjectChange Apply(TerrainWorld world)
    {
        foreach (var (layer, objects) in parts)
        {
            Put(world, objects, world.Layers.Count);
            world.Layers.Add(layer);
        }
        if (remove) (deleted = new DeleteLayer(world, index)).Apply(world);
        return Change();
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        deleted?.Revert(world);
        deleted = null;
        foreach (var (_, objects) in parts) Put(world, objects, index);
        world.Layers.RemoveRange(world.Layers.Count - parts.Length, parts.Length);
        return Change();
    }

    private ObjectChange Change() => new(parts.SelectMany(p => p.Objects).ToArray(), Layers: true);

    private static void Put(TerrainWorld world, int[] objects, int layer)
    {
        foreach (int k in objects)
        {
            var o = world.Objects[k];
            o.Layer = layer;
            world.Objects[k] = o;
        }
    }
}

/// <summary>
/// Puts everything of one layer into another and removes the empty one. Zones and lines that filled the old layer fill the
/// other from then on, and their objects stay theirs.
/// </summary>
public sealed class MergeLayer : IEdit
{
    private readonly ObjectLayer from, into;
    private readonly int[] objects;
    private readonly List<(ZoneLayer Layer, string? Into, ObjectLayer? Target)> zones = [];
    private readonly List<(int Index, ObjectLine Line)> lines = [];
    private DeleteLayer? deleted;

    public MergeLayer(TerrainWorld world, int from, int into)
    {
        (this.from, this.into) = (world.Layers[from], world.Layers[into]);
        Name = Tr($"Merge layer {this.from.Name} into {this.into.Name}");
        objects = [.. Enumerable.Range(0, world.Objects.Count).Where(k => world.Objects[k].Layer == from)]; // deleted ones too: undo brings them back
    }

    public string Name { get; }

    public ObjectChange Apply(TerrainWorld world)
    {
        bool Named(ObjectLayer? target, string? name) => target is not null && world.Layers.Contains(target) ? target == from : string.Equals(name, from.Name, StringComparison.OrdinalIgnoreCase);
        zones.Clear();
        foreach (var l in world.Zones.SelectMany(z => z.Recipe.Layers).Where(l => Named(l.Target, l.Into ?? l.Name)))
        {
            zones.Add((l, l.Into, l.Target));
            l.Into = into.Name;
            l.Target = into;
        }
        lines.Clear();
        for (int i = 0; i < world.Lines.Count; i++)
        {
            var l = world.Lines[i];
            if (!Named(l.Target, l.Into)) continue;
            lines.Add((i, l));
            world.Lines[i] = l with { Into = into.Name, Target = into };
        }
        Put(world, world.Layers.IndexOf(into));
        (deleted = new DeleteLayer(world, world.Layers.IndexOf(from))).Apply(world);
        return new ObjectChange(objects, Layers: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        deleted?.Revert(world);
        deleted = null;
        Put(world, world.Layers.IndexOf(from));
        foreach (var (l, name, target) in zones)
        {
            l.Into = name;
            l.Target = target;
        }
        foreach (var (i, l) in lines) world.Lines[i] = l;
        return new ObjectChange(objects, Layers: true);
    }

    private void Put(TerrainWorld world, int layer)
    {
        foreach (int k in objects)
        {
            var o = world.Objects[k];
            o.Layer = layer;
            world.Objects[k] = o;
        }
    }
}
