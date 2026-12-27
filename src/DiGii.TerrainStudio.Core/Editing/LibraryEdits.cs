using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>A library added, changed, moved or taken out: another list of libraries. The libraries in both lists stay as they are.</summary>
public sealed class ChangeLibraries(string name, IReadOnlyList<TemplateLibrary> before, IReadOnlyList<TemplateLibrary> after) : IEdit
{
    /// <summary>One library replaced by its changed copy, at its place in the list; one the terrain does not have yet is added.</summary>
    public static ChangeLibraries Set(string name, TerrainWorld world, TemplateLibrary library)
    {
        var after = world.Libraries.ToList();
        int k = after.FindIndex(l => l.Key == library.Key);
        if (k >= 0) after[k] = library;
        else after.Add(library);
        return new ChangeLibraries(name, world.Libraries.ToArray(), after);
    }

    public static ChangeLibraries Remove(TerrainWorld world, TemplateLibrary library) =>
        new(Tr($"Take out library {library.Name}"), world.Libraries.ToArray(), world.Libraries.Where(l => l.Key != library.Key).ToArray());

    /// <summary>Another place in the list: the first library with a template's name is the one that counts. Null when it cannot move further.</summary>
    public static ChangeLibraries? Move(TerrainWorld world, TemplateLibrary library, int by)
    {
        var after = world.Libraries.ToList();
        int k = after.FindIndex(l => l.Key == library.Key), to = Math.Clamp(k + by, 0, after.Count - 1);
        if (k < 0 || to == k) return null;
        var moved = after[k];
        after.RemoveAt(k);
        after.Insert(to, moved);
        return new ChangeLibraries(Tr($"Move library {library.Name}"), world.Libraries.ToArray(), after);
    }

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world) => Set(world, after);

    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<TemplateLibrary> libraries)
    {
        world.Libraries.Clear();
        world.Libraries.AddRange(libraries);
        return new ObjectChange([], Libraries: true);
    }
}

/// <summary>What to know about templates before they are changed or tidied up.</summary>
public static class TemplateUse
{
    /// <summary>How many objects of each model stand on the terrain, by model path.</summary>
    public static Dictionary<string, int> CountByModel(TerrainWorld world)
    {
        var counts = new int[world.Models.Count];
        foreach (var o in world.Objects) if (!o.Deleted) counts[o.ModelIndex]++;
        var by = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int m = 0; m < counts.Length; m++) if (counts[m] > 0) by[world.Models[m].Path] = counts[m];
        return by;
    }

    /// <summary>The templates of a library whose model stands nowhere on the terrain.</summary>
    public static List<ObjectTemplate> NotPlaced(TerrainWorld world, TemplateLibrary library)
    {
        var placed = CountByModel(world);
        return library.Templates.Where(t => !placed.ContainsKey(t.ModelPath)).ToList();
    }

    /// <summary>
    /// The other libraries that have a template of the same name, by name. Terrain Builder takes the one from the first
    /// library in the list, so of two with different settings one does nothing.
    /// </summary>
    public static Dictionary<string, List<TemplateLibrary>> SameNameElsewhere(TerrainWorld world, TemplateLibrary library)
    {
        var names = new Dictionary<string, List<TemplateLibrary>>(StringComparer.OrdinalIgnoreCase);
        var own = library.Templates.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var other in world.Libraries)
        {
            if (other.Key == library.Key) continue;
            foreach (var name in other.Templates.Select(t => t.Name).Where(own.Contains).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!names.TryGetValue(name, out var list)) names[name] = list = new();
                list.Add(other);
            }
        }
        return names;
    }
}
