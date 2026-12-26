using System.Text.RegularExpressions;
using Avalonia.Input;
using Avalonia.Platform;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A piece of text of the manual that looks the same throughout.</summary>
public abstract record GuideInline;
public sealed record GuideText(string Text, bool Bold = false, bool Italic = false, bool Code = false) : GuideInline;
/// <summary>A key, named as on an American keyboard before anything was set differently.</summary>
public sealed record GuideKey(string Name) : GuideInline;
/// <summary>Leads to another page ("zones.md") or to a web page.</summary>
public sealed record GuideLink(string Text, string Target) : GuideInline;

public abstract record GuideBlock;
/// <param name="Level">2 or 3; the first line of a page, its title, is not among the blocks.</param>
public sealed record GuideHeading(int Level, IReadOnlyList<GuideInline> Text) : GuideBlock;
public sealed record GuideParagraph(IReadOnlyList<GuideInline> Text) : GuideBlock;
/// <summary>Each entry has its text first; a list below it may follow.</summary>
public sealed record GuideList(bool Numbered, IReadOnlyList<IReadOnlyList<GuideBlock>> Items) : GuideBlock;
/// <param name="File">Its name in the folder with the pictures.</param>
public sealed record GuidePicture(string File, string Description) : GuideBlock;
/// <summary>The first row holds the headings.</summary>
public sealed record GuideTable(IReadOnlyList<IReadOnlyList<IReadOnlyList<GuideInline>>> Rows) : GuideBlock;

/// <param name="Name">Its file without the ending: "zones".</param>
/// <param name="Words">Everything on it as plain text, to search in.</param>
public sealed record GuidePage(string Name, string Title, string Group, IReadOnlyList<GuideBlock> Blocks, string Words);

/// <summary>
/// The manual: the Markdown files of docs/guide, which are read on GitHub too. SUMMARY.md says which pages there are and in which order.
/// Only as much of Markdown is understood as the pages use.
/// </summary>
public sealed partial class Guide
{
    private const string Root = "avares://DiGiiTerrainStudio/Assets/guide/";

    public IReadOnlyList<GuidePage> Pages { get; }

    /// <param name="read">Gives the text of a file of the manual by its name.</param>
    public Guide(Func<string, string> read)
    {
        var pages = new List<GuidePage>();
        var group = "";
        foreach (var line in Lines(read("SUMMARY.md")))
        {
            if (line.StartsWith("## ")) group = line[3..].Trim();
            else if (Entry().Match(line) is { Success: true } m) pages.Add(Page(m.Groups[2].Value, m.Groups[1].Value, group, read(m.Groups[2].Value + ".md")));
        }
        Pages = pages;
    }

    /// <summary>The one that comes with the program.</summary>
    public static Guide Load(string language = "en") => new(file =>
    {
        using var reader = new StreamReader(AssetLoader.Open(new Uri($"{Root}{language}/{file}")));
        return reader.ReadToEnd();
    });

    public static Uri PictureAt(string file) => new($"{Root}pictures/{file}");

    /// <summary>The page a link leads to, or null: "zones", "zones.md" or "zones.md#clearings".</summary>
    public GuidePage? Find(string target)
    {
        var name = target.Split('#')[0];
        if (name.EndsWith(".md", StringComparison.Ordinal)) name = name[..^3];
        return Pages.FirstOrDefault(p => p.Name == name);
    }

    private static GuidePage Page(string name, string title, string group, string text)
    {
        var lines = Lines(text);
        int start = Array.FindIndex(lines, l => l.StartsWith("# "));
        var blocks = Blocks(lines[(start + 1)..]);
        return new(name, start < 0 ? title : lines[start][2..].Trim(), group, blocks, string.Join('\n', blocks.Select(Plain)));
    }

    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    public static IReadOnlyList<GuideBlock> Blocks(IReadOnlyList<string> lines)
    {
        var blocks = new List<GuideBlock>();
        for (int i = 0; i < lines.Count;)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) { i++; continue; }
            if (Heading().Match(line) is { Success: true } h) { blocks.Add(new GuideHeading(h.Groups[1].Length, Inlines(h.Groups[2].Value))); i++; }
            else if (Picture().Match(line) is { Success: true } p) { blocks.Add(new GuidePicture(p.Groups[2].Value, p.Groups[1].Value)); i++; }
            else if (line.StartsWith('|'))
            {
                var rows = new List<IReadOnlyList<IReadOnlyList<GuideInline>>>();
                for (; i < lines.Count && lines[i].StartsWith('|'); i++)
                    if (!TableLine().IsMatch(lines[i])) rows.Add([.. lines[i].Trim().Trim('|').Split('|').Select(c => Inlines(c.Trim()))]);
                blocks.Add(new GuideTable(rows));
            }
            else if (Item().Match(line) is { Success: true } first)
            {
                bool numbered = char.IsDigit(first.Groups[1].Value[0]);
                var items = new List<IReadOnlyList<GuideBlock>>();
                while (i < lines.Count && Item().Match(lines[i]) is { Success: true } m && char.IsDigit(m.Groups[1].Value[0]) == numbered)
                {
                    // What is set in below an entry belongs to it.
                    var inside = new List<string> { m.Groups[2].Value };
                    for (i++; i < lines.Count && (lines[i].StartsWith("  ") || lines[i].Length == 0 && i + 1 < lines.Count && lines[i + 1].StartsWith("  ")); i++) inside.Add(lines[i].TrimStart());
                    items.Add(Blocks(inside));
                }
                blocks.Add(new GuideList(numbered, items));
            }
            else
            {
                var words = new List<string>();
                for (; i < lines.Count && !string.IsNullOrWhiteSpace(lines[i]) && (words.Count == 0 || !StartsBlock(lines[i])); i++) words.Add(lines[i].Trim());
                blocks.Add(new GuideParagraph(Inlines(string.Join(' ', words))));
            }
        }
        return blocks;
    }

    private static bool StartsBlock(string line) => line.StartsWith('|') || Heading().IsMatch(line) || Picture().IsMatch(line) || Item().IsMatch(line);

    public static IReadOnlyList<GuideInline> Inlines(string text) => [.. Parts(text, false, false)];

    private static IEnumerable<GuideInline> Parts(string text, bool bold, bool italic)
    {
        int at = 0;
        foreach (Match m in Mark().Matches(text))
        {
            if (m.Index > at) yield return new GuideText(text[at..m.Index], bold, italic);
            at = m.Index + m.Length;
            if (m.Groups["code"].Success) yield return new GuideText(m.Groups["code"].Value, bold, italic, true);
            else if (m.Groups["key"].Success) yield return new GuideKey(m.Groups["key"].Value.Replace(@"\\", @"\"));
            else if (m.Groups["link"].Success) yield return new GuideLink(m.Groups["link"].Value, m.Groups["to"].Value);
            else if (m.Groups["escaped"].Success) yield return new GuideText(m.Groups["escaped"].Value, bold, italic);
            else foreach (var part in m.Groups["bold"].Success ? Parts(m.Groups["bold"].Value, true, italic) : Parts(m.Groups["italic"].Value, bold, true)) yield return part;
        }
        if (at < text.Length) yield return new GuideText(text[at..], bold, italic);
    }

    private static string Plain(GuideBlock block) => block switch
    {
        GuideHeading h => Plain(h.Text),
        GuideParagraph p => Plain(p.Text),
        GuideList l => string.Join('\n', l.Items.SelectMany(i => i).Select(Plain)),
        GuideTable t => string.Join('\n', t.Rows.SelectMany(r => r).Select(Plain)),
        _ => "",
    };

    private static string Plain(IReadOnlyList<GuideInline> text) => string.Concat(text.Select(t => t switch { GuideText x => x.Text, GuideKey k => k.Name, GuideLink l => l.Text, _ => "" }));

    [GeneratedRegex(@"^[*-] \[(.+?)\]\((.+?)\.md\)")] private static partial Regex Entry();
    [GeneratedRegex(@"^(#{2,3}) (.+)$")] private static partial Regex Heading();
    [GeneratedRegex(@"^!\[(.*?)\]\(\.\./pictures/(.+?)\)$")] private static partial Regex Picture();
    [GeneratedRegex(@"^\|[\s:|-]+$")] private static partial Regex TableLine();
    [GeneratedRegex(@"^([*-]|\d+\.) +(.+)$")] private static partial Regex Item();
    [GeneratedRegex(@"`(?<code>[^`]+)`|\*\*(?<bold>\S(?:.*?\S)?)\*\*|\*(?<italic>[^\s*](?:[^*]*[^\s*])?)\*|<kbd>(?<key>.+?)</kbd>|\[(?<link>[^\]]+)\]\((?<to>[^)]+)\)|\\(?<escaped>[\\*_\[\]`|<])")] private static partial Regex Mark();
}

/// <summary>Finds the command that belongs to a key of the manual, so that the page shows the key as it is set and as it is printed.</summary>
public static class GuideKeys
{
    private static readonly Dictionary<string, StudioKey> Named = KeyMap.All.Where(k => k != StudioKey.Faster).GroupBy(American).ToDictionary(g => g.Key, g => g.First());

    /// <summary>What stands on the key: "Y" for "Z" (down) on a German keyboard, or whatever was set instead.</summary>
    public static string Shown(string name, KeyMap keys) => Named.TryGetValue(name, out var key) ? keys.Text(key) : name;

    private static string American(StudioKey key)
    {
        var s = KeyMap.FirstOf(key);
        return !s.ByPosition ? s.Text : s.Position switch
        {
            PhysicalKey.Quote => "'",
            PhysicalKey.Backslash => @"\",
            >= PhysicalKey.Digit0 and <= PhysicalKey.Digit9 => s.Position.ToString()[5..],
            _ => s.Position.ToString(),
        };
    }
}
