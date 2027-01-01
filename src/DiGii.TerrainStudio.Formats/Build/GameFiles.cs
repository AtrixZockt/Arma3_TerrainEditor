using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Build;

/// <summary>What happens to one of the files the game needs beside the WRP.</summary>
public enum GameFileState
{
    /// <summary>It is missing, or what the editor wrote there is out of date.</summary>
    ToWrite,
    /// <summary>It is there as it should be.</summary>
    Current,
    /// <summary>Somebody wrote or changed it by hand: it stays as it is.</summary>
    Yours,
    /// <summary>The terrain does without it.</summary>
    NotNeeded,
}

/// <param name="Name">Its path inside the terrain's folder.</param>
/// <param name="Text">What is in it, for reading; of pictures what they show.</param>
public sealed record GameFile(string Name, GameFileState State, string Text)
{
    internal Func<byte[]>? Make { get; init; }

    /// <summary>What a picture is made from; see <see cref="WrittenFiles.MadeFrom"/>.</summary>
    internal string? From { get; init; }
}

/// <summary>The pictures of a terrain, made only when they are written.</summary>
/// <param name="Map">2048 x 2048 pixels as R, G, B, A.</param>
/// <param name="MapFrom">Changes when the picture would.</param>
/// <param name="Edge">The colour of the terrain's edge, for the land around it.</param>
/// <param name="Menu">1024 x 512 pixels as R, G, B, A: a new picture for the game's menus; null keeps the one there is.</param>
public sealed record GamePictures(Func<byte[]> Map, string MapFrom, Func<(byte R, byte G, byte B)> Edge, byte[]? Menu = null)
{
    public const int MapSize = 2048, MenuWidth = 1024, MenuHeight = 512;
}

/// <summary>
/// The files that make a WRP a terrain of the game: config.cpp with what it includes, the prefix, the road types and the
/// pictures. They are written for terrains that have none. A file of the owner's is never written, and with a config.cpp
/// of the owner's none is, but a missing prefix.
/// </summary>
public sealed partial class GameFiles
{
    public const string Config = "config.cpp", MapInfos = "mapinfos.hpp", Names = "names.hpp", Surfaces = "surfaces.hpp", Prefix = "$PBOPREFIX$",
        RoadTypes = @"data\roads\roadslib.cfg", MapPictureFile = @"data\picturemap_ca.paa", OutsideFile = @"data\satout_co.paa";

    private const string Roads = @"data\roads\roads.shp";

    private readonly WrittenFiles written;

    public string Folder { get; }
    public IReadOnlyList<GameFile> Files { get; }

    /// <summary>config.cpp was written by hand: the settings of the editor do not count.</summary>
    public bool ConfigIsYours { get; }

    public IEnumerable<GameFile> ToWrite => Files.Where(f => f.State == GameFileState.ToWrite);

    public static string MenuPictureFile(string name) => $@"data\ui_{name}_ca.paa";

    /// <summary>A name the game takes for the class of a terrain.</summary>
    public static bool IsClassName(string name) => ClassName().IsMatch(name);

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ClassName();

    /// <param name="folder">The terrain's folder on the project drive; it need not be there yet.</param>
    /// <param name="addons">What config.cpp has to require besides the map it is built upon.</param>
    /// <param name="surfaces">The surfaces of the ground, when they are known.</param>
    /// <param name="catalogue">What the game lets grow on the ground; without it nothing is said about plants.</param>
    public GameFiles(TerrainWorld world, string folder, GameSettings settings, WrittenFiles written, GamePictures pictures, IReadOnlyList<string> addons, IReadOnlyList<GroundSurface> surfaces, PlantCatalogue? catalogue = null)
    {
        this.written = written;
        Folder = folder;
        var addon = (world.AddonPath ?? world.Name).Trim('\\');
        var config = Path.Combine(folder, Config);
        // While pboProject works, it has another name.
        ConfigIsYours = File.Exists(config) ? !written.IsOurs(config) : File.Exists(config + ".ignore");

        bool Exists(string name) => File.Exists(Path.Combine(folder, name));
        var menu = MenuPictureFile(world.Name);
        var plants = new PlantTexts(world, addon, settings, surfaces, catalogue ?? PlantCatalogue.Empty);
        bool land = settings.Outside == OutsideMap.Land;

        var files = new List<GameFile>
        {
            Text(Config, ConfigText(world, addon, settings, addons, roads: Exists(Roads), menu: pictures.Menu is not null || Exists(menu) ? menu : null, surfaces: plants.Own.Count > 0, plants: plants.World is not null || Exists(Plants))),
            Text(MapInfos, MapInfosText(world, addon, settings)),
            Text(Names, NamesText(world)),
            plants.Own.Count == 0 && !Exists(Surfaces) ? new(Surfaces, GameFileState.NotNeeded, "// Footsteps, dust and grass of surfaces with textures of your own.\n// All surfaces of this terrain are the game's: it knows them.") : Text(Surfaces, plants.Surfaces),
            plants.World is null && !Exists(Plants) ? new(Plants, GameFileState.NotNeeded, "// Grass and other plants on the ground.\n// They are those of the map this terrain is built upon.") : Text(Plants, plants.World ?? "// The plants on the ground are those of the map this terrain is built upon.\n"),
            Text(Prefix, addon),
            Text(RoadTypes, RoadShapes.LibraryText(world.RoadTypes.Values)),
            Picture(MapPictureFile, settings.Picture == MapPicture.Satellite ? Tr("The picture of the map, 2048 x 2048, made from the satellite picture.") : Tr("The picture of the map, 2048 x 2048, made from the heights."),
                pictures.MapFrom, () => PaaWriter.Encode(pictures.Map(), GamePictures.MapSize, alpha: true)),
        };
        if (land) files.Add(Picture(OutsideFile, Tr("The ground around the terrain from far away, in the colour of its edge."), pictures.MapFrom, () => PaaWriter.Encode(Plain(pictures.Edge()), 64, alpha: false)));
        if (pictures.Menu is { } shot)
            files.Add(Picture(menu, Tr("The picture in the game's menus, 1024 x 512: what the 3D camera sees."), null, () => PaaWriter.Encode(shot, GamePictures.MenuWidth, GamePictures.MenuHeight, alpha: true)));
        else if (Exists(menu)) files.Add(new(menu, written.IsOurs(Path.Combine(folder, menu)) ? GameFileState.Current : GameFileState.Yours, Tr("The picture in the game's menus.")));
        Files = files;

        GameFile Text(string name, string text)
        {
            var file = Path.Combine(folder, name);
            if (File.Exists(file))
            {
                var there = File.ReadAllText(file);
                if (!ConfigIsYours && Same(there, text)) return new(name, GameFileState.Current, there);
                if (ConfigIsYours || !written.IsOurs(file)) return new(name, GameFileState.Yours, there);
            }
            else if (ConfigIsYours && name != Prefix)
                return new(name, name == Config ? GameFileState.Yours : GameFileState.NotNeeded, name == Config ? Tr("It is being packed right now.") : Tr("Your config.cpp says what it needs."));
            return new(name, GameFileState.ToWrite, text) { Make = () => new UTF8Encoding(false).GetBytes(name == Prefix ? text : text.ReplaceLineEndings("\r\n")) };
        }

        GameFile Picture(string name, string about, string? from, Func<byte[]> make)
        {
            var file = Path.Combine(folder, name);
            if (File.Exists(file))
            {
                // How a picture of theirs was made is not known here: only say what it is for.
                if (ConfigIsYours || !written.IsOurs(file)) return new(name, GameFileState.Yours, about.Split(',')[0] + ".");
                if (from is not null && written.MadeFrom(file) == from) return new(name, GameFileState.Current, about);
            }
            else if (ConfigIsYours) return new(name, GameFileState.NotNeeded, Tr("Your config.cpp says what it needs."));
            return new(name, GameFileState.ToWrite, about) { Make = make, From = from };
        }
    }

    private static bool Same(string a, string b) => a.ReplaceLineEndings("\n").Trim() == b.ReplaceLineEndings("\n").Trim();

    /// <summary>Writes what is missing or out of date. Returns the names of the files.</summary>
    public IReadOnlyList<string> Write()
    {
        var made = new List<string>();
        foreach (var f in ToWrite)
        {
            var file = Path.Combine(Folder, f.Name);
            // Between looking and writing its owner may have changed it.
            if (File.Exists(file) && !written.IsOurs(file)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file + ".saving", f.Make!());
            File.Move(file + ".saving", file, overwrite: true);
            written.Note(file, f.From);
            made.Add(f.Name);
        }
        return made;
    }

    private static byte[] Plain((byte R, byte G, byte B) c)
    {
        var made = new byte[64 * 64 * 4];
        for (int i = 0; i < made.Length; i += 4) (made[i], made[i + 1], made[i + 2], made[i + 3]) = (c.R, c.G, c.B, 255);
        return made;
    }

    // ---- What is in them ----

    private static string Quoted(string text) => "\"" + text.Replace("\"", "\"\"").ReplaceLineEndings(" ").Trim() + "\"";
    private static string F(FormattableString text) => FormattableString.Invariant(text);

    /// <summary>arm_Meravos for z\arm\addons\Meravos.</summary>
    internal static string PatchName(string addon)
    {
        var parts = addon.Split('\\');
        var tag = parts.Length == 4 && parts[2].Equals("addons", StringComparison.OrdinalIgnoreCase) ? parts[1] : "terrain";
        return Regex.Replace(tag + "_" + parts[^1], "[^A-Za-z0-9_]", "_");
    }

    private static string ConfigText(TerrainWorld world, string addon, GameSettings s, IReadOnlyList<string> addons, bool roads, string? menu, bool surfaces, bool plants)
    {
        var map = BaseMap.Of(s.Base);
        var name = world.Name;
        var texts = s.Loading.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).DefaultIfEmpty("Loading...").Select(Quoted);
        bool river = s.WritesRiverWater;
        var used = string.Concat(plants ? "\n        class Clutter;" : "", river ? "\n        class Sea;\n        class Underwater;\n        class WaterExPars;" : "");
        var required = new[] { map.Patch }.Concat(river ? [BaseMap.Of("Enoch").Patch] : []).Concat(addons).Distinct(StringComparer.OrdinalIgnoreCase).Select(Quoted);
        return $$"""
            // Written by DiGii Terrain Studio. Change it and it is yours: the editor only reads it from then on.
            class CfgPatches
            {
                class {{PatchName(addon)}}
                {
                    units[] = {};
                    weapons[] = {};
                    requiredVersion = 1;
                    requiredAddons[] = { {{string.Join(", ", required)}} };
                    author = {{Quoted(s.Author)}};
                };
            };
            class CfgWorldList
            {
                class {{name}} {};
            };
            class CfgWorlds
            {
                {{(used.Length > 0 ? $"class CAWorld;\n    class {map.Class}: CAWorld\n    {{{used}\n    }};" : $"class {map.Class};")}}
                class {{name}}: {{map.Class}}
                {
                    cutscenes[] = {};
                    description = {{Quoted(s.Title is { Length: > 0 } t ? t : name)}};
                    author = {{Quoted(s.Author)}};
                    worldName = "{{addon}}\{{name}}.wrp";
                    pictureMap = "{{addon}}\{{MapPictureFile}}";
                    pictureShot = "{{(menu is null ? "" : addon + "\\" + menu)}}";
                    icon = "";
                    previewVideo = "";
                    startDate = {{Quoted(s.StartDate)}};
                    startTime = {{Quoted(s.StartTime)}};
                    newRoadsShape = "{{(roads ? addon + "\\" + Roads : "")}}";
                    {{AirfieldConfig.Text(world.Airfields, "        ")}}
                    class ReplaceObjects {};
                    class Sounds
                    {
                        sounds[] = {};
                    };
                    class Animation
                    {
                        vehicles[] = {};
                    };
                    minTreesInForestSquare = 5;
                    minRocksInRockSquare = 10;
                    class Subdivision {};
                    class Names
                    {
                        #include "names.hpp"
                    };
                    #include "mapinfos.hpp"{{(plants ? "\n        #include \"plants.hpp\"" : "")}}{{(river ? RiverWater : "")}}
                    loadingTexts[] = { {{string.Join(", ", texts)}} };
                };
            };{{(surfaces ? "\n#include \"surfaces.hpp\"" : "")}}

            """;
    }

    /// <summary>What Livonia's water has other than that of the other maps (read from its config). The material itself lies in its addon.</summary>
    private const string RiverWater = """

                // All water like the river of Livonia.
                class Sea: Sea
                {
                    seaMaterial = "#waterriver";
                };
                class Underwater: Underwater
                {
                    deepWaterFog = 60;
                    waterFogDistanceNear = -10;
                    waterFogDistance = 90;
                    waterColor[] = { 0, 0.04, 0.03 };
                    surfaceColor[] = { 0, 0.04, 0.03 };
                };
                class WaterExPars: WaterExPars
                {
                    fogDensity = 0.25;
                    fogColor[] = { 0.04925, 0.0625, 0.02 };
                    fogColorExtinctionSpeed[] = { 0.3, 0.3, 0.0511 };
                    ligtExtinctionSpeed[] = { 0.32, 0.32, 0.0711 };
                    diffuseLigtExtinctionSpeed[] = { 1.12, 0.82, 1.3711 };
                    specularMaxIntensity = 75;
                    specularPowerOvercast0 = 300;
                    specularPowerOvercast1 = 3;
                    specularNormalModifyCoef = 0.001;
                    foamAroundObjectsIntensity = 0.2;
                    shoreDarkeningMaxCoef = 0.55;
                    shoreDarkeningOffset = 0.02;
                    shoreDarkeningGradient = 0.2;
                    shoreFoamIntensity = 0.5;
                    shoreMaxWaveHeight = 0.046;
                };
        """;

    private static string MapInfosText(TerrainWorld world, string addon, GameSettings s)
    {
        var map = BaseMap.Of(s.Base);
        double size = world.SizeMeters, half = size / 2;
        double up = half / 111320, across = half / (111320 * Math.Max(0.05, Math.Cos(s.Latitude * Math.PI / 180)));
        int zone = Math.Clamp((int)Math.Floor((s.Longitude + 180) / 6) + 1, 1, 60);
        bool land = s.Outside == OutsideMap.Land;
        var ground = land ? map.Ground : @"a3\map_data\gdt_seabed";
        return $$"""
            latitude = {{F($"{-s.Latitude:0.0000}")}}; // positive is south
            longitude = {{F($"{s.Longitude:0.0000}")}}; // positive is east
            mapArea[] =
            {
                {{F($"{s.Latitude - up:0.000000}")}}, {{F($"{s.Longitude - across:0.000000}")}}, // south-west
                {{F($"{s.Latitude + up:0.000000}")}}, {{F($"{s.Longitude + across:0.000000}")}} // north-east
            };
            mapSize = {{F($"{size:0.###}")}};
            mapZone = {{zone}};
            centerPosition[] = { {{F($"{half:0.###}")}}, {{F($"{half:0.###}")}} };
            class OutsideTerrain
            {
                colorOutside[] = { 0.227451, 0.27451, 0.384314, 1 };
                enableTerrainSynth = {{(land ? 1 : 0)}};
                satellite = "{{(land ? addon + "\\" + OutsideFile : $@"a3\{map.Folder}\data\s_satout_co.paa")}}";
                class Layers
                {
                    class Layer0
                    {
                        nopx = "{{ground}}_nopx.paa";
                        texture = "{{ground}}_co.paa";
                    };
                };
            };
            class Grid
            {
                offsetX = 0;
                offsetY = {{F($"{size:0.###}")}};
                class Zoom1
                {
                    zoomMax = {{F($"{1536 / size:0.0000}")}};
                    format = "XY";
                    formatX = "000";
                    formatY = "000";
                    stepX = 100;
                    stepY = -100;
                };
                class Zoom2
                {
                    zoomMax = {{F($"{15360 / size:0.0000}")}};
                    format = "XY";
                    formatX = "00";
                    formatY = "00";
                    stepX = 1000;
                    stepY = -1000;
                };
                class Zoom3
                {
                    zoomMax = 1e+030;
                    format = "XY";
                    formatX = "0";
                    formatY = "0";
                    stepX = 10000;
                    stepY = -10000;
                };
            };

            """;
    }

    private static string NamesText(TerrainWorld world) => "// The names on the map.\n" + PlaceNames.Text(world.Places);
}
