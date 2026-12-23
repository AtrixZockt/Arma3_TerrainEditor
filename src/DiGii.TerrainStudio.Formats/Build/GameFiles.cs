using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Textures;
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
    public GameFiles(TerrainWorld world, string folder, GameSettings settings, WrittenFiles written, GamePictures pictures, IReadOnlyList<string> addons, IReadOnlyList<GroundSurface> surfaces)
    {
        this.written = written;
        Folder = folder;
        var addon = (world.AddonPath ?? world.Name).Trim('\\');
        var config = Path.Combine(folder, Config);
        // While pboProject works, it has another name.
        ConfigIsYours = File.Exists(config) ? !written.IsOurs(config) : File.Exists(config + ".ignore");

        bool Exists(string name) => File.Exists(Path.Combine(folder, name));
        var menu = MenuPictureFile(world.Name);
        var own = surfaces.Select(s => s.Texture).OfType<string>().Where(t => t.StartsWith(addon + "\\", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool land = settings.Outside == OutsideMap.Land;

        var files = new List<GameFile>
        {
            Text(Config, ConfigText(world, addon, settings, addons, roads: Exists(Roads), menu: pictures.Menu is not null || Exists(menu) ? menu : null, surfaces: own.Count > 0)),
            Text(MapInfos, MapInfosText(world, addon, settings)),
            Text(Names, NamesText(world)),
            own.Count == 0 && !Exists(Surfaces) ? new(Surfaces, GameFileState.NotNeeded, "// Footsteps, dust and grass of surfaces with textures of your own.\n// All surfaces of this terrain are the game's: it knows them.") : Text(Surfaces, SurfacesText(own)),
            Text(Prefix, addon),
            Text(RoadTypes, RoadTypesText()),
            Picture(MapPictureFile, settings.Picture == MapPicture.Satellite ? "The picture of the map, 2048 x 2048, made from the satellite picture." : "The picture of the map, 2048 x 2048, made from the heights.",
                pictures.MapFrom, () => PaaWriter.Encode(pictures.Map(), GamePictures.MapSize, alpha: true)),
        };
        if (land) files.Add(Picture(OutsideFile, "The ground around the terrain from far away, in the colour of its edge.", pictures.MapFrom, () => PaaWriter.Encode(Plain(pictures.Edge()), 64, alpha: false)));
        if (pictures.Menu is { } shot)
            files.Add(Picture(menu, "The picture in the game's menus, 1024 x 512: what the 3D camera sees.", null, () => PaaWriter.Encode(shot, GamePictures.MenuWidth, GamePictures.MenuHeight, alpha: true)));
        else if (Exists(menu)) files.Add(new(menu, written.IsOurs(Path.Combine(folder, menu)) ? GameFileState.Current : GameFileState.Yours, "The picture in the game's menus."));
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
                return new(name, name == Config ? GameFileState.Yours : GameFileState.NotNeeded, name == Config ? "It is being packed right now." : "Your config.cpp says what it needs.");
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
            else if (ConfigIsYours) return new(name, GameFileState.NotNeeded, "Your config.cpp says what it needs.");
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

    private static string ConfigText(TerrainWorld world, string addon, GameSettings s, IReadOnlyList<string> addons, bool roads, string? menu, bool surfaces)
    {
        var map = BaseMap.Of(s.Base);
        var name = world.Name;
        var texts = s.Loading.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).DefaultIfEmpty("Loading...").Select(Quoted);
        var required = new[] { map.Patch }.Concat(addons).Distinct(StringComparer.OrdinalIgnoreCase).Select(Quoted);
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
                class {{map.Class}};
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
                    ilsPosition[] = { 0, 0 };
                    ilsDirection[] = { 0, 0.08, 1 };
                    ilsTaxiIn[] = {};
                    ilsTaxiOff[] = {};
                    drawTaxiway = 0;
                    class SecondaryAirports {};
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
                    #include "mapinfos.hpp"
                    loadingTexts[] = { {{string.Join(", ", texts)}} };
                };
            };{{(surfaces ? "\n#include \"surfaces.hpp\"" : "")}}

            """;
    }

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

    private static string NamesText(TerrainWorld world)
    {
        var text = new StringBuilder("// The names on the map.\n");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in world.Places)
        {
            var name = Regex.Replace(p.Name, "[^A-Za-z0-9_]", "_").Trim('_');
            if (name.Length == 0 || char.IsAsciiDigit(name[0])) name = "Place_" + name;
            var free = name;
            for (int n = 2; !used.Add(free); n++) free = $"{name}_{n}";
            text.Append($$"""
                class {{free}}
                {
                    name = {{Quoted(p.Name)}};
                    position[] = { {{F($"{p.X:0.0}")}}, {{F($"{p.Z:0.0}")}} };
                    type = {{Quoted(p.Type)}};
                    radiusA = 100;
                    radiusB = 100;
                    angle = 0;
                };

                """);
        }
        return text.ToString();
    }

    private static string SurfacesText(IReadOnlyList<string> textures)
    {
        // Known by the name of its texture. Character "Empty": no grass until there is a class for it.
        var text = new StringBuilder("// Footsteps, dust and grass of your own surfaces. The game knows a surface by the name of its texture.\nclass CfgSurfaces\n{\n    class Default;\n");
        foreach (var t in textures)
        {
            var file = Path.GetFileNameWithoutExtension(t);
            text.Append($$"""
                    class {{Regex.Replace("Surf_" + Regex.Replace(file, "_co$", "", RegexOptions.IgnoreCase), "[^A-Za-z0-9_]", "_")}}: Default
                    {
                        access = 0;
                        files = "{{Regex.Replace(file, "_co$", "", RegexOptions.IgnoreCase)}}_*";
                        rough = 0.08;
                        maxSpeedCoef = 0.9;
                        dust = 0.15;
                        soundEnviron = "drygrass";
                        character = "Empty";
                        soundHit = "soft_ground";
                        lucidity = 1;
                        grassCover = 0;
                    };

                """);
        }
        return text.Append("};\n").ToString();
    }

    // The types every terrain can start with; the numbers are the ids in roads.shp.
    private static readonly (string About, double Width, string Texture, string Map, double Offset)[] Types =
    [
        ("Highway", 12.5, @"a3\roads_f\roads_ae\data\surf_roadtarmac_highway", "main road", 1),
        ("Main road", 12.5, @"a3\roads_f\roads_ae\data\surf_roadtarmac_highway", "main road", 1),
        ("Asphalt road", 9, @"a3\roads_f\roads_ae\data\surf_roadtarmac_main_road", "road", 1.5),
        ("Town street", 8.5, @"a3\roads_f\roads_ae\data\surf_roadconcrete_city_road", "track", 1.5),
        ("Town lane", 5, @"a3\roads_f\roads_ae\data\surf_roadconcrete_city_road", "track", 0),
        ("Dirt road", 5, @"a3\roads_f\roads_ae\data\surf_roaddirt_road", "track", 2),
        ("Dirt path", 4.5, @"a3\roads_f\roads_ae\data\surf_roaddirt_path", "track", 2.5),
        ("Paved footpath", 2.5, @"a3\roads_f\roads_ae\data\surf_roadconcrete_city_road", "trail", 0),
        ("Trail", 2, @"a3\structures_f_exp\data\roads\surf_exp_traildirt_trail", "trail", 0),
    ];

    private static string RoadTypesText()
    {
        var text = new StringBuilder("// Road types. The number of a class is the ID a road has in roads.shp: Road0003 = ID 3.\nclass RoadTypesLibrary\n{\n");
        for (int i = 0; i < Types.Length; i++)
        {
            var t = Types[i];
            text.Append($$"""
                    // {{t.About}}
                    class Road{{i + 1:0000}}
                    {
                        width = {{F($"{t.Width}")}};
                        mainStrTex = "{{t.Texture}}_ca.paa";
                        mainTerTex = "{{t.Texture}}_end_ca.paa";
                        mainMat = "{{t.Texture}}.rvmat";
                        map = "{{t.Map}}";
                        AIpathOffset = {{F($"{t.Offset}")}};
                    };

                """);
        }
        return text.Append("};\n").ToString();
    }
}
