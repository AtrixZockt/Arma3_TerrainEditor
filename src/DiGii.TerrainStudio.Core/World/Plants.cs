using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.World;

/// <summary>A plant the game strews on the ground around the player: a class in the <c>Clutter</c> of a map.</summary>
/// <param name="ScaleMin">How large it is, from this to <paramref name="ScaleMax"/>.</param>
/// <param name="Wind">How much the wind moves it, 0 to 1.</param>
/// <param name="Soft">Lit as the ground below it is.</param>
public sealed record GroundPlant(string Name, string Model, float ScaleMin = 0.5f, float ScaleMax = 1, float Wind = 0, bool Soft = true);

/// <summary>A plant in a mix. Sizes and wind are those of the plant itself where they are not given.</summary>
/// <param name="Share">The share of the spots it grows on, 0 to 1; what is left over stays bare.</param>
public sealed record PlantShare(string Plant, float Share, float? ScaleMin = null, float? ScaleMax = null, float? Wind = null);

/// <summary>What the game lets grow on a surface: a class in <c>CfgSurfaceCharacters</c>.</summary>
/// <param name="Map">The map it comes from, as players know it; null when it is none of the game's.</param>
public sealed record PlantMix(string Name, IReadOnlyList<PlantShare> Plants, string? Map = null)
{
    public float Covered => Math.Min(1, Plants.Sum(p => p.Share));
}

/// <summary>What the game knows about a surface: a class in <c>CfgSurfaces</c>. It finds it by the name of the picture.</summary>
/// <param name="Files">The names of the pictures it is for, as in <c>gdt_strgrass_*</c>.</param>
/// <param name="Mix">The name of what grows there.</param>
public sealed record SurfaceRule(string Name, string Files, string Mix, string Footsteps, float Dust, float Speed);

/// <summary>The plants a map has, and how close together they stand.</summary>
/// <param name="Class">Its class in CfgWorlds.</param>
public sealed record PlantMap(string Name, string Class, IReadOnlyDictionary<string, GroundPlant> Plants, float Spacing, float Distance);

/// <summary>What the owner of a terrain lets grow on a ground picture of his own, and how it is to walk and drive there.</summary>
public sealed record SurfacePlants
{
    /// <summary>Empty: nothing grows there.</summary>
    public IReadOnlyList<PlantShare> Plants { get; init; } = [];
    public string Footsteps { get; init; } = "drygrass";
    public float Dust { get; init; } = 0.15f;

    /// <summary>The share of their speed vehicles reach there.</summary>
    public float Speed { get; init; } = 0.9f;
}

/// <summary>The plants on the ground of a terrain, as far as they are not simply those of the game.</summary>
public sealed record PlantSettings
{
    public const float LeastSpacing = 0.5f, MostSpacing = 5, LeastDistance = 20, MostDistance = 250;

    /// <summary>Metres between two spots a plant can stand on; null as the map it is built upon has it.</summary>
    public float? Spacing { get; init; }

    /// <summary>Metres up to which the game draws them; null as the map it is built upon has it.</summary>
    public float? Distance { get; init; }

    /// <summary>By the path of the ground picture in small letters: the game knows a surface by it, whatever it is called here.</summary>
    public IReadOnlyDictionary<string, SurfacePlants> Surfaces { get; init; } = new Dictionary<string, SurfacePlants>();

    public static string Key(string texture) => texture.Trim().TrimStart('\\').ToLowerInvariant();

    public SurfacePlants? Of(string? texture) => texture is null ? null : Surfaces.GetValueOrDefault(Key(texture));

    /// <summary>The same with other plants on one surface; null takes them away again.</summary>
    public PlantSettings With(string texture, SurfacePlants? plants)
    {
        var all = Surfaces.ToDictionary(p => p.Key, p => p.Value);
        if (plants is null) all.Remove(Key(texture));
        else all[Key(texture)] = plants;
        return this with { Surfaces = all };
    }
}

/// <summary>All plants, mixes and surfaces the game (and mods the ground is from) has.</summary>
public sealed class PlantCatalogue
{
    private readonly Dictionary<string, PlantMix> mixes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SurfaceRule?> found = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(SurfaceRule Rule, Regex Files)> rules = [];

    public static readonly PlantCatalogue Empty = new([], [], []);

    public PlantCatalogue(IReadOnlyList<PlantMap> maps, IEnumerable<PlantMix> mixes, IEnumerable<SurfaceRule> rules)
    {
        Maps = maps;
        foreach (var m in mixes) this.mixes.TryAdd(m.Name, m);
        // The longer pattern first: gdt_grass_dry_* also fits gdt_grass_*.
        foreach (var r in rules.OrderByDescending(r => r.Files.Length))
            this.rules.Add((r, new Regex("^" + Regex.Escape(r.Files).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));
    }

    public IReadOnlyList<PlantMap> Maps { get; }
    public IReadOnlyCollection<PlantMix> Mixes => mixes.Values;
    public bool IsEmpty => Maps.Count == 0;

    public PlantMap? Map(string? worldClass) => Maps.FirstOrDefault(m => string.Equals(m.Class, worldClass, StringComparison.OrdinalIgnoreCase));

    /// <summary>What the game knows about a ground picture; null when nothing.</summary>
    public SurfaceRule? RuleOf(string? texture)
    {
        if (texture is null) return null;
        lock (found)
        {
            var name = Path.GetFileNameWithoutExtension(texture.Replace('\\', '/'));
            if (!found.TryGetValue(name, out var rule)) found[name] = rule = rules.FirstOrDefault(r => r.Files.IsMatch(name)).Rule;
            return rule;
        }
    }

    public PlantMix? Mix(string? name) => name is null ? null : mixes.GetValueOrDefault(name);

    /// <summary>A plant as the map a terrain is built upon has it, else as another map has it.</summary>
    public GroundPlant? Plant(string name, string? worldClass = null) =>
        Map(worldClass)?.Plants.GetValueOrDefault(name) ?? Maps.Select(m => m.Plants.GetValueOrDefault(name)).FirstOrDefault(p => p is not null);
}

/// <summary>What grows on a surface of a terrain, whoever decided it.</summary>
public enum PlantSource
{
    /// <summary>As the game, or the owner's config.cpp, says.</summary>
    Game,
    /// <summary>A mix made here.</summary>
    Own,
    /// <summary>Nothing grows there.</summary>
    Nothing,
}

/// <param name="Plants">What grows, each with its size and wind filled in.</param>
/// <param name="Rule">What the game knows about the surface, if anything.</param>
public sealed record GrownSurface(PlantSource Source, IReadOnlyList<(GroundPlant Plant, float Share)> Plants, SurfaceRule? Rule)
{
    public float Covered => Math.Min(1, Plants.Sum(p => p.Share));

    /// <summary>What grows on a surface: as set here, else as the game has it.</summary>
    public static GrownSurface Of(GroundSurface surface, PlantSettings? settings, PlantCatalogue catalogue, string? worldClass)
    {
        var rule = catalogue.RuleOf(surface.Texture);
        var own = settings?.Of(surface.Texture);
        var plants = Filled(own?.Plants ?? catalogue.Mix(rule?.Mix)?.Plants ?? [], catalogue, worldClass);
        return new(own is null ? plants.Count > 0 || rule is not null ? PlantSource.Game : PlantSource.Nothing : own.Plants.Count > 0 ? PlantSource.Own : PlantSource.Nothing, plants, rule);
    }

    /// <summary>The plants of a mix with their sizes and wind; those nobody knows are left out.</summary>
    public static List<(GroundPlant Plant, float Share)> Filled(IReadOnlyList<PlantShare> plants, PlantCatalogue catalogue, string? worldClass)
    {
        var made = new List<(GroundPlant, float)>();
        foreach (var p in plants)
            if (catalogue.Plant(p.Plant, worldClass) is { } plant && p.Share > 0)
                made.Add((plant with { ScaleMin = p.ScaleMin ?? plant.ScaleMin, ScaleMax = p.ScaleMax ?? plant.ScaleMax, Wind = p.Wind ?? plant.Wind }, p.Share));
        return made;
    }
}
