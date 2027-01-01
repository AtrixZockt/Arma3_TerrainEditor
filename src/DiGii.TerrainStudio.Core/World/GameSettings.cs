namespace DiGii.TerrainStudio.World;

/// <summary>What lies around the terrain.</summary>
public enum OutsideMap { Sea, Land }

/// <summary>What the map in the game shows as its picture.</summary>
public enum MapPicture { Satellite, Heights }

/// <summary>
/// A map of the game that new terrains are built upon: light, weather, grass and sounds come from it.
/// </summary>
/// <param name="Class">Its class in CfgWorlds.</param>
/// <param name="Patch">The addon config.cpp has to require for it.</param>
/// <param name="Folder">Its folder in the game's files, where the picture of the sea around it lies too.</param>
public sealed record BaseMap(string Name, string Class, string Patch, string Folder, double Latitude, double Longitude, string StartDate, string StartTime, string Ground)
{
    // Read from the configs of these maps. Malden has no picture of its surroundings of its own and is given that of Altis.
    public static IReadOnlyList<BaseMap> All { get; } =
    [
        new("Altis", "Altis", "A3_Map_Altis", "map_altis", 35.152, 16.661, "24/6/2035", "12:00", @"a3\map_data\gdt_strdrygrass"),
        new("Stratis", "Stratis", "A3_Map_Stratis", "map_stratis", 35.097, 16.482, "6/7/2035", "12:00", @"a3\map_data\gdt_strdrygrass"),
        new("Malden", "Malden", "A3_Map_Malden", "map_altis", 38.8, -20.7, "24/6/2035", "12:00", @"a3\map_data\gdt_strdrygrass"),
        new("Tanoa", "Tanoa", "A3_Map_Tanoabuka", "map_tanoabuka", -17.698, 178.783, "6/6/2035", "12:00", @"a3\map_data\gdt_strgreengrass"),
        new("Livonia", "Enoch", "A3_Map_Enoch", "map_enoch", 54, 23, "24/6/2035", "10:00", @"a3\map_enoch\data\gdt_engrass1"),
    ];

    public static BaseMap Of(string? name) => All.FirstOrDefault(b => string.Equals(b.Class, name, StringComparison.OrdinalIgnoreCase)) ?? All[0];
}

/// <summary>What the game wants to know about a terrain besides its ground: config.cpp and the files beside it are written from this.</summary>
public sealed record GameSettings
{
    /// <summary>The name players read; null for the terrain's own.</summary>
    public string? Title { get; init; }
    public string Author { get; init; } = "";

    /// <summary>The class of the map it takes light, weather and grass from.</summary>
    public string Base { get; init; } = "Altis";

    /// <summary>Degrees north and east; they make the height of the sun and the stars.</summary>
    public double Latitude { get; init; } = BaseMap.All[0].Latitude;
    public double Longitude { get; init; } = BaseMap.All[0].Longitude;

    /// <summary>When missions start that say nothing about it: day/month/year and hour:minute.</summary>
    public string StartDate { get; init; } = BaseMap.All[0].StartDate;
    public string StartTime { get; init; } = BaseMap.All[0].StartTime;

    public OutsideMap Outside { get; init; }

    /// <summary>All water looks like the river of Livonia, greener and less clear. The sea too, for the game knows no other water.</summary>
    public bool RiverWater { get; init; }

    /// <summary>That has to be written: a terrain built upon Livonia has it anyway.</summary>
    public bool WritesRiverWater => RiverWater && Base != "Enoch";
    public MapPicture Picture { get; init; }

    /// <summary>What is read while the terrain loads, one text a line.</summary>
    public string Loading { get; init; } = "Loading...";
}
