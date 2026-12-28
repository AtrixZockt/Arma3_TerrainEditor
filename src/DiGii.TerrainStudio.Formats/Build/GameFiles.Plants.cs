using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Build;

/// <summary>The grass and other plants on the ground, as the game wants to be told about them.</summary>
public sealed partial class GameFiles
{
    public const string Plants = "plants.hpp";

    /// <summary>
    /// Whether a terrain can say what grows on a ground picture. The game knows a surface by the name of its picture, and what is said about
    /// it holds on every map. So it can only for pictures of its own, or ones nobody has said anything about.
    /// </summary>
    public static bool CanOwn(string? texture, string? addon, PlantCatalogue catalogue) => texture is not null && !PlantReader.IsGame(texture)
        && (IsIn(texture, addon) || catalogue.RuleOf(texture) is null);

    private static bool IsIn(string texture, string? addon) => addon is { Length: > 0 } a && texture.TrimStart('\\').StartsWith(a.Trim('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>What a terrain says about its plants, for a config.cpp written by hand: what goes into its class in CfgWorlds, and what goes below.</summary>
    public static (string World, string Surfaces) PlantLines(TerrainWorld world, GameSettings settings, IReadOnlyList<GroundSurface> surfaces, PlantCatalogue catalogue)
    {
        var made = new PlantTexts(world, (world.AddonPath ?? world.Name).Trim('\\'), settings, surfaces, catalogue);
        return (made.World ?? "", made.Own.Count > 0 ? made.Surfaces : "");
    }

    private sealed class PlantTexts
    {
        /// <summary>The ground pictures the terrain says something about.</summary>
        public List<string> Own { get; }

        /// <summary>What goes into the terrain's class in CfgWorlds; null when it is as on the map it is built upon.</summary>
        public string? World { get; }
        public string Surfaces { get; }

        public PlantTexts(TerrainWorld world, string addon, GameSettings settings, IReadOnlyList<GroundSurface> surfaces, PlantCatalogue catalogue)
        {
            var (tag, map, plants) = (PatchName(addon), BaseMap.Of(settings.Base), world.Plants);
            var there = catalogue.Map(map.Class);
            var write = new Dictionary<string, GroundPlant>(StringComparer.OrdinalIgnoreCase);
            Own = [.. surfaces.Select(s => s.Texture).OfType<string>().Where(t => IsIn(t, addon) || plants?.Of(t) is not null && CanOwn(t, addon, catalogue)).Distinct(StringComparer.OrdinalIgnoreCase)];

            var mixes = new StringBuilder();
            var rules = new StringBuilder();
            foreach (var t in Own)
            {
                var file = Regex.Replace(Path.GetFileNameWithoutExtension(t), "_co$", "", RegexOptions.IgnoreCase);
                var name = Regex.Replace(file, "[^A-Za-z0-9_]", "_");
                var own = plants?.Of(t);
                var grown = GrownSurface.Filled(own?.Plants ?? [], catalogue, map.Class);
                float all = Math.Max(1, grown.Sum(p => p.Share)); // more than every spot there is none
                if (grown.Count > 0)
                    mixes.Append($$"""
                            class {{tag}}_{{name}}
                            {
                                probability[] = { {{string.Join(", ", grown.Select(p => F($"{p.Share / all:0.####}")))}} };
                                names[] = { {{string.Join(", ", grown.Select(p => Quoted(NameOf(p.Plant))))}} };
                            };

                        """);
                var feel = own ?? new SurfacePlants();
                rules.Append($$"""
                        class {{"Surf_" + name}}: Default
                        {
                            access = 0;
                            files = "{{file}}_*";
                            rough = 0.08;
                            maxSpeedCoef = {{F($"{feel.Speed:0.##}")}};
                            dust = {{F($"{feel.Dust:0.##}")}};
                            soundEnviron = {{Quoted(feel.Footsteps)}};
                            character = "{{(grown.Count > 0 ? $"{tag}_{name}" : "Empty")}}";
                            soundHit = "soft_ground";
                            lucidity = 1;
                            grassCover = 0;{{(grown.Count > 0 ? "\n        maxClutterColoringCoef = 1.35;" : "")}}
                        };

                    """);
            }
            Surfaces = "// Footsteps, dust and grass of your own surfaces. The game knows a surface by the name of its texture.\nclass CfgSurfaces\n{\n    class Default;\n" + rules + "};\n"
                + (mixes.Length > 0 ? "class CfgSurfaceCharacters\n{\n" + mixes + "};\n" : "");

            // The game's surfaces bring their mixes along, but not the plants in them: every map has only its own.
            if (there is not null)
                foreach (var s in surfaces)
                    if (s.Texture is { } t && !Own.Contains(t, StringComparer.OrdinalIgnoreCase))
                        foreach (var p in catalogue.Mix(catalogue.RuleOf(t)?.Mix)?.Plants ?? [])
                            if (!there.Plants.ContainsKey(p.Plant) && catalogue.Plant(p.Plant) is { } plant) write.TryAdd(plant.Name, plant);

            var text = new StringBuilder();
            if (plants?.Spacing is { } spacing) text.Append(F($"clutterGrid = {spacing:0.##}; // metres from plant to plant\n"));
            if (plants?.Distance is { } distance) text.Append(F($"clutterDist = {distance:0.##}; // metres up to which they are drawn\n"));
            if (write.Count > 0)
            {
                text.Append($"// Plants {map.Name} does not have, or not like this.\nclass DefaultClutter;\nclass Clutter: Clutter\n{{\n");
                foreach (var (name, p) in write)
                    text.Append($$"""
                            class {{name}}: DefaultClutter
                            {
                                model = "{{p.Model}}";
                                affectedByWind = {{F($"{p.Wind:0.##}")}};
                                swLighting = {{(p.Soft ? 1 : 0)}};
                                scaleMin = {{F($"{p.ScaleMin:0.##}")}};
                                scaleMax = {{F($"{p.ScaleMax:0.##}")}};
                            };

                        """);
                text.Append("};\n");
            }
            World = text.Length == 0 ? null : "// Grass and other plants on the ground.\n" + text;

            // A plant as the map has it goes by its name there; one with another size or more wind gets a name of its own.
            string NameOf(GroundPlant p)
            {
                if (there?.Plants.GetValueOrDefault(p.Name) == p) return p.Name;
                if (there?.Plants.ContainsKey(p.Name) != true && catalogue.Plant(p.Name) == p) { write[p.Name] = p; return p.Name; }
                var name = $"{tag}_{p.Name}";
                for (int n = 2; write.TryGetValue(name, out var other) && other != p; n++) name = $"{tag}_{p.Name}_{n}";
                write[name] = p;
                return name;
            }
        }
    }
}
