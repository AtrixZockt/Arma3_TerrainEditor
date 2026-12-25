using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Compositions;
using Microsoft.Win32;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>A profile of the game: a name to play under, with its own missions and compositions.</summary>
public sealed record ArmaProfile(string Name, string Folder)
{
    public string Compositions => Path.Combine(Folder, "compositions");
}

/// <summary>A mod on this computer, or a part of the game.</summary>
/// <param name="WorkshopId">0 when it does not come from the Workshop.</param>
/// <param name="IsGame">A part everybody who has the game has too.</param>
/// <param name="IsCreatorDlc">Sold by itself; its addons are encrypted.</param>
public sealed record ArmaMod(string Name, string Folder, ulong WorkshopId, bool IsGame, bool IsCreatorDlc = false)
{
    /// <summary>
    /// The aliens and their things. The rest of Contact is loaded with the game for everybody, this only when it was bought and
    /// is switched on in the launcher.
    /// </summary>
    public const string ContactExpansion = "Contact expansion";
}

/// <summary>The DLCs of other makers. Their addons are encrypted, so only names tell what belongs to them.</summary>
public static class CreatorDlcs
{
    // The folder in the game, the first folders of their game paths, the mark in their class names.
    private static readonly (string Folder, string Path, string Mark, string Name)[] Known =
    [
        ("GM", "gm", "gm", "Global Mobilization"), ("vn", "vn", "vn", "S.O.G. Prairie Fire"), ("WS", "lxws", "lxws", "Western Sahara"),
        ("SPE", @"ww2\spe_", "spe", "Spearhead 1944"), ("CSLA", "csla", "csla", "CSLA Iron Curtain"), ("CSLA", "us85", "us85", "CSLA Iron Curtain"),
        ("EF", "ef", "ef", "Expeditionary Forces"), ("RF", "lxrf", "rf", "Reaction Forces"),
    ];

    public static string? OfFolder(string folder) => Known.FirstOrDefault(k => k.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase)).Name;

    public static string? OfPath(string gamePath) => Known.FirstOrDefault(k => gamePath.StartsWith(k.Path, StringComparison.OrdinalIgnoreCase)
        && (k.Path.EndsWith('_') || gamePath.Length > k.Path.Length && gamePath[k.Path.Length] == '\\')).Name;

    public static string? OfClass(string name)
    {
        var n = name.ToLowerInvariant();
        return Known.FirstOrDefault(k => n.StartsWith(k.Mark + "_") || n.Contains("_" + k.Mark + "_") || n.EndsWith("_" + k.Mark)).Name;
    }
}

/// <summary>Where the game, its Workshop items and its profiles are on this computer. Only reads.</summary>
public static partial class ArmaFolders
{
    public const string AppId = "107410";

    /// <summary>Folders with the default profile and with the others.</summary>
    public static IReadOnlyList<ArmaProfile> Profiles(string? documents = null)
    {
        documents ??= Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var found = new List<ArmaProfile>();
        // The default profile, named after the Windows user, has its file in the game's own folder.
        var main = Path.Combine(documents, "Arma 3");
        if (Directory.Exists(main) && (Directory.EnumerateFiles(main, "*.Arma3Profile").FirstOrDefault() is { } file ? Path.GetFileNameWithoutExtension(file)
            : Directory.Exists(Path.Combine(main, "compositions")) ? Environment.UserName : null) is { } own)
            found.Add(new ArmaProfile(Decode(own), main));
        var others = Path.Combine(documents, "Arma 3 - Other Profiles");
        if (Directory.Exists(others))
            foreach (var folder in Directory.EnumerateDirectories(others).Order(StringComparer.OrdinalIgnoreCase))
                if (Directory.EnumerateFiles(folder, "*.Arma3Profile").Any() || Directory.Exists(Path.Combine(folder, "compositions")))
                    found.Add(new ArmaProfile(Decode(Path.GetFileName(folder)), folder));
        return found;
    }

    /// <summary>The game writes names for folders with % and two hex digits for each byte it does not like.</summary>
    public static string Decode(string name)
    {
        if (!name.Contains('%')) return name;
        var from = Encoding.UTF8.GetBytes(name);
        var to = new List<byte>(from.Length);
        for (int i = 0; i < from.Length; i++)
            if (from[i] == '%' && i + 2 < from.Length && byte.TryParse(from.AsSpan(i + 1, 2), System.Globalization.NumberStyles.AllowHexSpecifier, null, out byte b)) { to.Add(b); i += 2; }
            else to.Add(from[i]);
        return Encoding.UTF8.GetString(to.ToArray());
    }

    /// <summary>The folders Steam keeps games in.</summary>
    public static IReadOnlyList<string> SteamLibraries()
    {
        var steam = OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null;
        steam ??= @"C:\Program Files (x86)\Steam";
        var found = new List<string> { Path.GetFullPath(steam) };
        var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        try
        {
            if (File.Exists(list)) found.AddRange(LibraryPath().Matches(File.ReadAllText(list)).Select(m => Path.GetFullPath(m.Groups[1].Value.Replace(@"\\", @"\"))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return found.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
    }

    [GeneratedRegex("\"path\"\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex LibraryPath();

    public static string? Game(IEnumerable<string> libraries) => libraries.Select(l => Path.Combine(l, "steamapps", "common", "Arma 3")).FirstOrDefault(IsGame);

    public static bool IsGame(string folder) => Directory.Exists(Path.Combine(folder, "Addons"));

    /// <summary>The Workshop items of the game that are downloaded: their numbers and folders.</summary>
    public static IEnumerable<(ulong Id, string Folder)> WorkshopItems(IEnumerable<string> libraries)
    {
        foreach (var library in libraries)
        {
            var content = Path.Combine(library, "steamapps", "workshop", "content", AppId);
            if (!Directory.Exists(content)) continue;
            foreach (var folder in Directory.EnumerateDirectories(content))
                if (ulong.TryParse(Path.GetFileName(folder), out ulong id)) yield return (id, folder);
        }
    }

    /// <summary>The page of a Workshop item.</summary>
    public static string WorkshopPage(ulong id) => $"https://steamcommunity.com/sharedfiles/filedetails/?id={id}";

    public static bool IsComposition(string folder) => File.Exists(Path.Combine(folder, Composition.FileName));
}
