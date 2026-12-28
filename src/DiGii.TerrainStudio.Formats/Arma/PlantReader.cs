using System.Text;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>
/// Reads what the game lets grow on the ground from the configs of its maps on the project drive, and from those of mods
/// whose ground pictures a terrain uses. Nothing of it is kept in the editor: without these files there are no plants.
/// </summary>
public static class PlantReader
{
    /// <summary>Surfaces and mixes that several maps share.</summary>
    private const string Shared = "map_data";

    /// <param name="textures">Ground pictures that are not the game's: the configs beside them may know more surfaces.</param>
    /// <param name="own">The folder of a terrain whose config.cpp says itself what grows there.</param>
    /// <param name="problems">Configs that could not be read, for the console.</param>
    public static PlantCatalogue Read(ProjectDrive drive, IEnumerable<string> textures, string? own = null, ICollection<string>? problems = null)
    {
        var maps = new List<PlantMap>();
        var mixes = new List<PlantMix>();
        var rules = new List<SurfaceRule>();
        var shared = Open(Path.Combine(drive.Root, "a3", Shared), drive, problems);
        var common = MapOf(shared?.Class("CfgWorlds")?.Class("CAWorld"), "", null); // what a map has that says nothing itself
        foreach (var b in BaseMap.All)
        {
            var root = Open(Path.Combine(drive.Root, "a3", FolderOf(b)), drive, problems);
            if (root is null) continue;
            Take(root, b.Name);
            if (MapOf(root.Class("CfgWorlds")?.Class(b.Class), b.Name, common) is { } map) maps.Add(map);
        }
        if (shared is not null) Take(shared, "Altis");

        foreach (var folder in textures.Where(t => !IsGame(t)).Select(t => ConfigFolder(drive, t)).OfType<string>().Append(own).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Open(folder, drive, problems) is not { } root) continue;
            Take(root, null);
            foreach (var w in root.Class("CfgWorlds")?.Classes ?? [])
                if (maps.All(m => !m.Class.Equals(w.Name, StringComparison.OrdinalIgnoreCase)) && MapOf(w, w.Name, maps.Find(m => m.Class.Equals(w.Parent, StringComparison.OrdinalIgnoreCase)) ?? common) is { Plants.Count: > 0 } map) maps.Add(map);
        }
        // The game's own mixes name a few plants that no map has any more; it skips them.
        var known = maps.SelectMany(m => m.Plants.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new PlantCatalogue(maps, mixes.Select(m => m.Plants.All(p => known.Contains(p.Plant)) ? m : m with { Plants = [.. m.Plants.Where(p => known.Contains(p.Plant))] }), rules);

        void Take(GameClass root, string? map)
        {
            foreach (var c in root.Class("CfgSurfaceCharacters")?.Classes ?? [])
            {
                var (names, shares) = (c.Array("names") ?? [], c.Array("probability") ?? []);
                mixes.Add(new(c.Name, [.. names.Zip(shares, (n, p) => new PlantShare(n, Math.Clamp(GameClass.ToNumber(p), 0, 1)))], map is not null && c.Name.StartsWith("Stratis", StringComparison.OrdinalIgnoreCase) ? "Stratis" : map));
            }
            foreach (var c in root.Class("CfgSurfaces")?.Classes ?? [])
                if (c["files"] is { Length: > 0 } files)
                    rules.Add(new(c.Name, files, c["character"] ?? "Empty", c["soundEnviron"] ?? "", c.Number("dust", 0.15f), c.Number("maxSpeedCoef", 1)));
        }
    }

    public static bool IsGame(string texture) => texture.TrimStart('\\').StartsWith(@"a3\", StringComparison.OrdinalIgnoreCase);

    /// <summary>A3_Map_Tanoabuka lies in a3\map_tanoabuka.</summary>
    private static string FolderOf(BaseMap map) => map.Patch[3..].ToLowerInvariant();

    private static PlantMap? MapOf(GameClass? world, string name, PlantMap? parent)
    {
        if (world is null) return null;
        // A class of the same name without a parent takes the place of the one before; with one, or none at all, that still counts.
        var all = world.Class("Clutter");
        var plants = new Dictionary<string, GroundPlant>(all is { Parent: null } || parent is null ? [] : parent.Plants, StringComparer.OrdinalIgnoreCase);
        foreach (var c in all?.Classes ?? [])
            if (Value(c, "model") is { Length: > 0 } model)
                plants[c.Name] = new(c.Name, model.TrimStart('\\').ToLowerInvariant(), Number(c, "scaleMin", 0.5f), Number(c, "scaleMax", 1), Number(c, "affectedByWind", 0), Number(c, "swLighting", 1) != 0);
        return new(name, world.Name, plants, world.Number("clutterGrid", parent?.Spacing ?? 2), world.Number("clutterDist", parent?.Distance ?? 50));

        // A plant may be another one with something changed.
        string? Value(GameClass c, string key, int depth = 0) => c[key] ?? (depth < 8 && c.Parent is { } p && all!.Class(p) is { } of && of != c ? Value(of, key, depth + 1) : null);
        float Number(GameClass c, string key, float otherwise) => GameClass.ToNumber(Value(c, key), otherwise);
    }

    /// <summary>The nearest folder above a file that has a config.</summary>
    private static string? ConfigFolder(ProjectDrive drive, string path)
    {
        for (var folder = Path.GetDirectoryName(path.Replace('/', '\\').Trim('\\')); !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            if (drive.Exists(Path.Combine(folder, "config.cpp")) || drive.Exists(Path.Combine(folder, "config.bin"))) return drive.Resolve(folder);
        return null;
    }

    private static GameClass? Open(string folder, ProjectDrive drive, ICollection<string>? problems)
    {
        var (text, binary) = (Path.Combine(folder, "config.cpp"), Path.Combine(folder, "config.bin"));
        try
        {
            if (File.Exists(text))
                return GameConfig.Read(Encoding.UTF8.GetBytes(PlaceNames.WithIncludes(PlaceNames.WithoutComments(File.ReadAllText(text)), folder, drive, 0)));
            return File.Exists(binary) ? GameConfig.Read(binary) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            problems?.Add($"{(File.Exists(text) ? text : binary)}: {e.Message}");
            return null;
        }
    }
}
