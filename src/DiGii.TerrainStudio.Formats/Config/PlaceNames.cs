using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Config;

/// <summary>Reads the names on a terrain's map: <c>class Names</c> of its config.cpp, with the files that includes. Writes nothing.</summary>
public static partial class PlaceNames
{
    /// <summary>The terrain's names; none when it has no config.cpp yet.</summary>
    /// <exception cref="FormatException">The names are written in a way only Arma's own tools can read.</exception>
    public static IReadOnlyList<PlaceName> Find(TerrainWorld world, ProjectDrive drive)
    {
        if (world.AddonPath is not { Length: > 0 } addon) return [];
        var config = Path.Combine(drive.Resolve(addon), "config.cpp");
        return File.Exists(config) ? Read(config, drive) : [];
    }

    public static IReadOnlyList<PlaceName> Read(string config, ProjectDrive? drive = null)
    {
        var text = WithoutComments(File.ReadAllText(config));
        // The terrain's own class comes last; one it is derived from may stand before it.
        if (Opening().Matches(text) is not { Count: > 0 } m) return [];
        var body = Body(text, m[^1].Index + m[^1].Length);
        var names = new List<PlaceName>();
        foreach (var c in ConfigParser.Parse(WithIncludes(body, Path.GetDirectoryName(Path.GetFullPath(config))!, drive, 0)).Classes)
        {
            if (c.GetNumbers("position") is not { Length: >= 2 } at) continue;
            var name = c.GetString("name");
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('$')) name = name is { Length: > 0 } ? c.Name : ""; // a text of the game: its class says about the same
            names.Add(new PlaceName(name, c.GetString("type") ?? "", (float)at[0], (float)at[1]));
        }
        return names;
    }

    internal static string WithIncludes(string text, string folder, ProjectDrive? drive, int depth) =>
        Include().Replace(text, m =>
        {
            var path = m.Groups[1].Value;
            var file = path.StartsWith('\\') && drive is not null ? drive.Resolve(path.TrimStart('\\')) : Path.Combine(folder, path);
            return depth < 8 && File.Exists(file) ? "\n" + WithIncludes(WithoutComments(File.ReadAllText(file)), Path.GetDirectoryName(file)!, drive, depth + 1) + "\n" : "\n";
        });

    /// <summary>From behind an opening brace to the one that closes it.</summary>
    private static string Body(string text, int start)
    {
        int depth = 1;
        bool quoted = false;
        for (int i = start; i < text.Length; i++)
        {
            if (text[i] == '"') quoted = !quoted;
            else if (quoted) continue;
            else if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[start..i];
        }
        return text[start..];
    }

    internal static string WithoutComments(string text) => Comments().Replace(text, m => m.Value[0] == '"' ? m.Value : " ");

    [GeneratedRegex("""  "[^"\n]*" | //[^\n]* | /\*.*?\*/  """, RegexOptions.IgnorePatternWhitespace | RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"\bclass\s+Names\s*(:\s*\w+\s*)?\{", RegexOptions.IgnoreCase)]
    private static partial Regex Opening();

    [GeneratedRegex("""^[ \t]*\#include[ \t]*["<]([^">\r\n]+)[">]""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Include();
}
