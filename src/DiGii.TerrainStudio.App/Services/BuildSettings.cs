using System.Globalization;
using DiGii.TerrainStudio.Formats.Build;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>How terrains are packed, and how the game is started on them. One set for all terrains, but for the mod each goes into.</summary>
public sealed class BuildSettings
{
    /// <summary>HEMTT packs instead of pboProject.</summary>
    public bool Hemtt { get; set; }

    /// <summary>The mod each terrain is packed into, by its folder on the project drive.</summary>
    public Dictionary<string, string> Mods { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Sign { get; set; }
    /// <summary>The .biprivatekey; only its path is kept.</summary>
    public string? KeyFile { get; set; }

    public bool Check { get; set; } = true;
    public bool StopAtErrors { get; set; }
    public bool WriteTiles { get; set; } = true;

    public PlayStart Start { get; set; }
    public string Time { get; set; } = "09:00";
    public PlayWeather Weather { get; set; }
    public bool Windowed { get; set; } = true;

    /// <summary>Folders of the mods the game is started with besides the terrain's own.</summary>
    public List<string> PlayWith { get; set; } = new();

    public void Clamp()
    {
        Mods = new(Mods ?? new(), StringComparer.OrdinalIgnoreCase);
        PlayWith ??= new();
        if (!Enum.IsDefined(Start)) Start = PlayStart.OnFoot;
        if (!Enum.IsDefined(Weather)) Weather = PlayWeather.Clear;
        Time = Read(Time) is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : "09:00";
    }

    /// <summary>"9", "9:30" or "0930" as a time of day.</summary>
    public static TimeOnly? Read(string? text)
    {
        text = text?.Trim().Replace('.', ':') ?? "";
        if (text.Length is 3 or 4 && text.All(char.IsAsciiDigit)) text = text[..^2] + ":" + text[^2..];
        else if (text.Length is 1 or 2 && text.All(char.IsAsciiDigit)) text += ":00";
        return TimeOnly.TryParseExact(text, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
    }
}
