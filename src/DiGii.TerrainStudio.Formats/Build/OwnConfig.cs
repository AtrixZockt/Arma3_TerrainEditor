using System.Globalization;
using DiGii.TerrainStudio.Formats.Config;

namespace DiGii.TerrainStudio.Formats.Build;

/// <summary>What a terrain's config.cpp says about it. Only read.</summary>
/// <param name="Class">Its class in CfgWorlds: the name scripts and <c>-world</c> use.</param>
/// <param name="WorldFile">Its WRP as the game finds it: <c>z\arm\addons\Meravos\Meravos.wrp</c>.</param>
/// <param name="Base">The class it is derived from.</param>
public sealed record OwnConfig(string Class, string? Base, string? Title, string? Author, double? Latitude, double? Longitude,
    string? StartDate, string? StartTime, bool? LandOutside, string? MapPicture, string? MenuPicture, int LoadingTexts, string? WorldFile = null, string? Water = null)
{
    /// <summary>Null when there is none, or it is written in a way only Arma's own tools can read.</summary>
    public static OwnConfig? Read(string file, ProjectDrive? drive)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var text = PlaceNames.WithIncludes(PlaceNames.WithoutComments(File.ReadAllText(file)), Path.GetDirectoryName(Path.GetFullPath(file))!, drive, 0);
            var root = ConfigParser.Parse(text);
            var worlds = root.Class("CfgWorlds");
            var name = root.Class("CfgWorldList")?.Classes.LastOrDefault()?.Name;
            var w = name is null ? worlds?.Classes.LastOrDefault(c => c.GetString("worldName") is not null) : worlds?.Class(name);
            if (w is null) return null;
            string? Text(string key) => w.GetString(key) is { Length: > 0 } v ? v : null;
            return new OwnConfig(w.Name, w.BaseName, Text("description"), Text("author"), -w.GetNumber("latitude"), w.GetNumber("longitude"), Text("startDate"), Text("startTime"),
                w.Class("OutsideTerrain")?.GetNumber("enableTerrainSynth") is { } synth ? synth != 0 : null, Text("pictureMap"), Text("pictureShot"), w.GetArray("loadingTexts")?.Count ?? 0, Text("worldName"),
                w.Class("Sea")?.GetString("seaMaterial"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or InvalidDataException) { return null; }
    }

    /// <summary>"36.1000° N, 26.1000° E".</summary>
    public static string Position(double latitude, double longitude) => string.Create(CultureInfo.InvariantCulture,
        $"{Math.Abs(latitude):0.0000}° {(latitude < 0 ? "S" : "N")}, {Math.Abs(longitude):0.0000}° {(longitude < 0 ? "W" : "E")}");
}
