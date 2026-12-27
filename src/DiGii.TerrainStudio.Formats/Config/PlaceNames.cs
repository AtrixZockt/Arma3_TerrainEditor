using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Config;

/// <summary>
/// Reads the names on a terrain's map, <c>class Names</c> of its config.cpp with the files that includes, and changes single ones
/// in them: everything else in those files, comments and layout too, stays as its owner wrote it.
/// </summary>
public static partial class PlaceNames
{
    /// <summary>The terrain's names; null when it has no config.cpp yet.</summary>
    /// <exception cref="FormatException">The names are written in a way only Arma's own tools can read.</exception>
    public static IReadOnlyList<PlaceName>? Find(TerrainWorld world, ProjectDrive drive)
    {
        if (world.AddonPath is not { Length: > 0 } addon) return null;
        var config = Path.Combine(drive.Resolve(addon), "config.cpp");
        return File.Exists(config) ? Read(config, drive) : null;
    }

    /// <summary>
    /// Reads the terrain's names and brings them together with those the project has: what was changed here stays, and what
    /// somebody changed in the files meanwhile is taken over.
    /// </summary>
    /// <param name="both">Places changed on both sides.</param>
    public static void Refresh(TerrainWorld world, ProjectDrive drive, out IReadOnlyList<string> both)
    {
        both = [];
        if (Find(world, drive) is not { } theirs) return;
        // A file that suddenly has none is more likely being worked on than meant that way.
        if (theirs.Count > 0) world.Places = PlaceMerge.Merge(world.FilePlaces ?? [], world.Places, theirs, out both);
        world.FilePlaces = theirs;
    }

    public static IReadOnlyList<PlaceName> Read(string config, ProjectDrive? drive = null) => new Scan(drive, null).Of(config).Places();

    /// <summary>What has to change in the files for them to have exactly these names. Nothing is written yet.</summary>
    /// <exception cref="FormatException">The config has no <c>class Names</c>, or it cannot be changed safely.</exception>
    public static NamesPlan Plan(string config, IReadOnlyList<PlaceName> places, ProjectDrive? drive = null)
    {
        var scan = new Scan(drive, null).Of(config);
        if (scan.Room is not { } room) throw new FormatException(Tr("config.cpp has no class Names for them."));
        var there = scan.Places();
        var (added, changed, removed) = PlaceMerge.Differences(there, places);
        var edits = new List<(Source File, int Start, int End, string Text)>();
        var old = there.ToDictionary(p => p.Class, StringComparer.OrdinalIgnoreCase);
        var here = places.ToDictionary(p => p.Class, StringComparer.OrdinalIgnoreCase);

        foreach (var e in scan.Entries)
        {
            if (e.Place is null || !old.ContainsKey(e.Class)) continue;
            if (!here.TryGetValue(e.Class, out var p)) edits.Add((e.File, LineStart(e.File.Text, e.Start), LineEnd(e.File.Text, e.Start, e.End), ""));
            else if (!p.SaysAs(e.Place)) edits.AddRange(Changes(e, e.Place, p).Select(c => (e.File, c.Start, c.End, c.Text)));
        }

        var fresh = places.Where(p => !old.ContainsKey(p.Class)).ToList();
        if (fresh.Count > 0)
        {
            var model = scan.Entries.LastOrDefault(e => e.Place is not null && e.IsPlain);
            var last = scan.Entries.Count > 0 ? scan.Entries[^1] : null;
            var file = last?.File ?? room.File;
            var line = file.NewLine;
            var indent = last is not null ? Indent(last.File.Text, last.Start) : room.Indent;
            // As far apart as the last two stand.
            var between = line + indent;
            if (scan.Entries.Count > 1 && scan.Entries[^2] is var one && one.File == last!.File && file.Text[one.End..last.Start] is var gap && gap.Contains('\n') && gap.Trim().Length == 0) between = gap;
            var text = new StringBuilder();
            foreach (var p in fresh) text.Append(between).Append(model is not null ? Like(model, p) : Fresh(p, line, indent));
            int at = last?.End ?? room.At;
            // Behind the last one, but not between it and a comment on its line.
            int end = at;
            while (end < file.Text.Length && file.Text[end] is not ('\n' or '\r')) end++;
            if (last is not null && file.Masked[at..end].Trim().Length == 0) at = end;
            if (last is { IsClosed: false }) edits.Add((file, last.End, last.End, ";"));
            if (last is null && (at == 0 || file.Text[at - 1] == '\n')) text.Remove(0, line.Length).Append(line);
            else if (last is null && file.Text[at..end].Trim().Length > 0) text.Append(line).Append(indent.Length >= 4 ? indent[..^4] : "");
            edits.Add((file, at, at, text.ToString()));
        }

        var made = new Dictionary<string, (string Text, byte[] Bytes)>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in edits.GroupBy(e => e.File))
        {
            var text = new StringBuilder(g.Key.Text);
            // From the back, so that the places in front stay where they are; what was asked for first stands first.
            foreach (var e in g.Select((e, n) => (e, n)).OrderByDescending(x => x.e.Start).ThenByDescending(x => x.n).Select(x => x.e))
                text.Remove(e.Start, e.End - e.Start).Insert(e.Start, e.Text);
            made[g.Key.Path] = (text.ToString(), g.Key.Encode(text.ToString(), g.Any(e => !Ascii.IsValid(e.Text))));
        }

        // Read again as the game would, before anything is written.
        var again = new Scan(drive, made.ToDictionary(m => m.Key, m => m.Value.Text, StringComparer.OrdinalIgnoreCase)).Of(config).Places();
        if (PlaceMerge.Differences(again, places) != (0, 0, 0)) throw new FormatException(Tr("The names are written in a way that cannot be changed safely."));
        return new NamesPlan(made.Select(m => (m.Key, m.Value.Bytes)).ToList(), added, changed, removed);
    }

    /// <summary>The names as text to paste into <c>class Names</c>, as Terrain Studio writes them itself.</summary>
    public static string Text(IEnumerable<PlaceName> places)
    {
        var text = new StringBuilder();
        foreach (var p in places) text.Append(Fresh(p, "\n", "")).Append('\n');
        return text.ToString();
    }

    private static string Fresh(PlaceName p, string line, string indent) =>
        $"class {p.Class}{line}{indent}{{{line}" + string.Concat(Keys.Select(k => $"{indent}    {k}{(k == "position" ? "[]" : "")} = {Value(p, k)};{line}")) + $"{indent}}};";

    private static readonly string[] Keys = ["name", "position", "type", "radiusA", "radiusB", "angle"];

    private static string Value(PlaceName p, string key) => key switch
    {
        "name" => Quoted(p.Name),
        "position" => $"{{{Metres(p.X)},{Metres(p.Z)}}}",
        "type" => Quoted(p.Type),
        "radiusA" => Number(p.RadiusA),
        "radiusB" => Number(p.RadiusB),
        _ => Number(p.Angle),
    };

    private static string Quoted(string s) => "\"" + s.ReplaceLineEndings(" ").Replace("\"", "\"\"") + "\"";
    private static string Metres(float v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Number(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>What to replace in an entry's file so that it says <paramref name="p"/> instead of <paramref name="was"/>.</summary>
    private static IEnumerable<(int Start, int End, string Text)> Changes(Entry e, PlaceName was, PlaceName p)
    {
        foreach (var key in Keys)
        {
            bool same = key switch
            {
                "name" => was.Name == p.Name,
                "position" => PlaceName.Near(was.X, p.X) && PlaceName.Near(was.Z, p.Z),
                "type" => string.Equals(was.Type, p.Type, StringComparison.OrdinalIgnoreCase),
                "radiusA" => PlaceName.Near(was.RadiusA, p.RadiusA),
                "radiusB" => PlaceName.Near(was.RadiusB, p.RadiusB),
                _ => PlaceName.Near(was.Angle, p.Angle),
            };
            if (same) continue;
            if (e.Values.TryGetValue(key, out var v))
            {
                var there = e.File.Text[v.Start..v.End];
                var value = Value(p, key);
                // Spaces between the two numbers, and a height behind them, stay.
                if (key == "position" && Position().Match(there) is { Success: true } m)
                    value = there[..m.Groups[1].Index] + Metres(p.X) + there[(m.Groups[1].Index + m.Groups[1].Length)..m.Groups[2].Index] + Metres(p.Z) + there[(m.Groups[2].Index + m.Groups[2].Length)..];
                yield return (v.Start, v.End, value);
            }
            else
            {
                var behind = e.Values.Values.MaxBy(x => x.End);
                int at = e.File.Masked.IndexOf(';', behind.End) + 1;
                bool ownLine = e.File.Text[(e.File.Text.LastIndexOf('\n', behind.Line) + 1)..behind.Line].Trim().Length == 0;
                bool spaced = Regex.IsMatch(e.File.Text[behind.Line..behind.Start], @"\s=");
                yield return (at, at, (ownLine ? e.File.NewLine + Indent(e.File.Text, behind.Line) : " ") + key + (key == "position" ? "[]" : "") + (spaced ? " = " : "=") + Value(p, key) + ";");
            }
        }
    }

    /// <summary>A new entry in the manner of an existing one.</summary>
    private static string Like(Entry model, PlaceName p)
    {
        var text = new StringBuilder(model.File.Text[model.Start..model.End]);
        // The old values must count as changed, all of them.
        var none = new PlaceName("\0", "\0", float.MinValue, float.MinValue) { RadiusA = float.MinValue, RadiusB = float.MinValue, Angle = float.MinValue };
        foreach (var c in Changes(model, none, p).Select((c, n) => (c, n)).OrderByDescending(x => x.c.Start).ThenByDescending(x => x.n).Select(x => x.c))
            text.Remove(c.Start - model.Start, c.End - c.Start).Insert(c.Start - model.Start, c.Text);
        text.Remove(model.NameAt - model.Start, model.Class.Length).Insert(model.NameAt - model.Start, p.Class);
        return model.IsClosed ? text.ToString() : text.Append(';').ToString();
    }

    private static string Indent(string text, int at)
    {
        int start = text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1, end = start;
        while (end < at && text[end] is ' ' or '\t') end++;
        return text[start..Math.Min(end, at)];
    }

    /// <summary>The start of the line when nothing stands before this place in it.</summary>
    private static int LineStart(string text, int at)
    {
        int start = at;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return start == 0 || text[start - 1] == '\n' ? start : at;
    }

    /// <summary>Behind the line's end when what stands from <paramref name="from"/> to <paramref name="at"/> has its lines for itself.</summary>
    private static int LineEnd(string text, int from, int at)
    {
        int end = at;
        while (end < text.Length && text[end] is ' ' or '\t' or '\r') end++;
        int start = LineStart(text, from);
        bool alone = start == 0 || text[start - 1] == '\n';
        return alone && end < text.Length && text[end] == '\n' ? end + 1 : alone && end == text.Length ? end : at;
    }

    /// <summary>One of the files, with a copy of the same length in which comments are blanks.</summary>
    private sealed class Source
    {
        private readonly bool mark, latin;

        public string Path { get; }
        public string Text { get; }
        public string Masked { get; }

        /// <summary>The same with the insides of texts blank too.</summary>
        public string Bare { get; }
        public string NewLine => Text.Contains("\r\n") || !Text.Contains('\n') ? "\r\n" : "\n";

        public Source(string path, string? instead)
        {
            Path = path;
            if (instead is not null) Text = instead;
            else
            {
                var bytes = File.ReadAllBytes(path);
                mark = bytes.AsSpan().StartsWith("\uFEFF"u8);
                try { Text = new UTF8Encoding(false, true).GetString(bytes.AsSpan(mark ? 3 : 0)); }
                catch (DecoderFallbackException) { (Text, latin) = (Encoding.Latin1.GetString(bytes), true); }
            }
            Masked = Comments().Replace(Text, m => m.Value[0] == '"' ? m.Value : Blank(m.Value));
            Bare = Regex.Replace(Masked, "\"[^\"\n]*\"", m => "\"" + Blank(m.Value[1..^1]) + "\"");
        }

        private static string Blank(string s) => Regex.Replace(s, "[^\r\n]", " ");

        /// <summary>As the file was written; the game reads letters like ä only as UTF-8, so a file that gets new ones becomes that.</summary>
        public byte[] Encode(string text, bool letters) =>
            latin && !letters ? Encoding.Latin1.GetBytes(text) : mark ? [.. "\uFEFF"u8, .. Encoding.UTF8.GetBytes(text)] : new UTF8Encoding(false).GetBytes(text);
    }

    /// <summary>One class in <c>class Names</c> and where it stands.</summary>
    /// <param name="NameAt">Where the name of its class starts.</param>
    /// <param name="Values">By property: where it starts (Line), and from where to where its value goes.</param>
    /// <param name="IsPlain">It has nothing but what Terrain Studio knows, so a new one can be made after it.</param>
    private sealed record Entry(Source File, string Class, int Start, int End, int NameAt, bool IsClosed, IReadOnlyDictionary<string, (int Line, int Start, int End)> Values, bool IsPlain, PlaceName? Place);

    private sealed class Scan(ProjectDrive? drive, IReadOnlyDictionary<string, string>? instead)
    {
        public List<Entry> Entries { get; } = [];

        /// <summary>Where the first name would go when there is none; null when there is no <c>class Names</c>.</summary>
        public (Source File, int At, string Indent)? Room { get; private set; }

        public IReadOnlyList<PlaceName> Places()
        {
            // The game refuses a class that is there twice; the first one counts here.
            var made = new List<PlaceName>();
            foreach (var e in Entries) if (e.Place is not null && !made.Any(p => p.Class.Equals(e.Class, StringComparison.OrdinalIgnoreCase))) made.Add(e.Place);
            return PlaceName.Numbered(made);
        }

        public Scan Of(string config)
        {
            Find(Open(Path.GetFullPath(config)), 0);
            return this;
        }

        private Source Open(string path) => new(path, instead?.GetValueOrDefault(path));

        private string? Included(Source file, Match m)
        {
            var path = m.Groups[1].Value;
            var found = Path.GetFullPath(path.StartsWith('\\') && drive is not null ? drive.Resolve(path.TrimStart('\\')) : Path.Combine(Path.GetDirectoryName(file.Path)!, path));
            return File.Exists(found) ? found : null;
        }

        private bool Find(Source file, int depth)
        {
            // The terrain's own class comes last; one it is derived from may stand before it.
            if (Opening().Matches(file.Bare) is { Count: > 0 } m)
            {
                int at = m[^1].Index + m[^1].Length;
                Room = (file, at, Indent(file.Text, m[^1].Index) + "    ");
                Body(file, at, Close(file.Bare, at), 0);
                return true;
            }
            if (depth < 8)
                foreach (Match i in Include().Matches(file.Masked).Reverse())
                    if (Included(file, i) is { } path && Find(Open(path), depth + 1)) return true;
            return false;
        }

        /// <summary>Reads the classes between two places of a file.</summary>
        private void Body(Source file, int from, int to, int depth)
        {
            var includes = Include().Matches(file.Masked[from..to]).ToDictionary(m => from + m.Index + m.Value.IndexOf('#'));
            for (int i = from; i < to;)
            {
                if (char.IsWhiteSpace(file.Bare[i]) || file.Bare[i] is ';' or '}') { i++; continue; }
                if (file.Bare[i] == '#')
                {
                    if (includes.TryGetValue(i, out var m) && depth < 8 && Included(file, m) is { } full)
                    {
                        var inner = Open(full);
                        if (Entries.Count == 0) Room = (inner, inner.Text.Length, "");
                        Body(inner, 0, inner.Text.Length, depth + 1);
                    }
                    while (i < to && file.Bare[i] != '\n') i++;
                    continue;
                }
                if (Class().Match(file.Bare, i, to - i) is { Success: true } c)
                {
                    int open = c.Index + c.Length;
                    if (c.Value[^1] == ';') { i = open; continue; }
                    int close = Close(file.Bare, open), end = Math.Min(close + 1, to);
                    int semi = end;
                    while (semi < to && char.IsWhiteSpace(file.Bare[semi])) semi++;
                    bool closed = semi < to && file.Bare[semi] == ';';
                    if (closed) end = semi + 1;
                    Entries.Add(Read(file, c.Groups[1], i, open, close, end, closed));
                    i = end;
                    continue;
                }
                int next = file.Bare.IndexOf(';', i);
                i = next < 0 || next >= to ? to : next + 1;
            }
        }

        private static Entry Read(Source file, Group name, int start, int open, int close, int end, bool closed)
        {
            var values = new Dictionary<string, (int, int, int)>(StringComparer.OrdinalIgnoreCase);
            int depth = 0, line = -1, equals = -1;
            for (int i = open; i < close; i++)
            {
                char c = file.Bare[i];
                if (line < 0 && !char.IsWhiteSpace(c)) line = i;
                if (c == '{') depth++;
                else if (c == '}') depth--;
                else if (depth == 0 && c == '=' && equals < 0) equals = i;
                else if (depth == 0 && c == ';')
                {
                    if (equals >= 0 && Property().Match(file.Bare[line..equals]) is { Success: true } p)
                    {
                        int a = equals + 1, b = i;
                        while (a < b && char.IsWhiteSpace(file.Bare[a])) a++;
                        while (b > a && char.IsWhiteSpace(file.Bare[b - 1])) b--;
                        values[p.Groups[1].Value] = (line, a, b);
                    }
                    (line, equals) = (-1, -1);
                }
            }
            var body = file.Text[open..close];
            bool plain = values.Keys.All(k => Keys.Contains(k, StringComparer.OrdinalIgnoreCase)) && values.ContainsKey("name") && values.ContainsKey("type") && values.ContainsKey("position")
                && body == file.Masked[open..close] && !body.Contains('#') && !Regex.IsMatch(file.Bare[open..close], @"\bclass\b");

            PlaceName? place = null;
            if (ConfigParser.Parse($"class {name.Value} {{{Include().Replace(file.Masked[open..close], "")}}};").Classes.FirstOrDefault() is { } k && k.GetNumbers("position") is { Length: >= 2 } at)
            {
                var said = k.GetString("name");
                if (string.IsNullOrWhiteSpace(said) || said.StartsWith('$')) said = said is { Length: > 0 } ? k.Name : ""; // a text of the game: its class says about the same
                place = new PlaceName(said, k.GetString("type") ?? "", (float)at[0], (float)at[1])
                {
                    Class = k.Name,
                    RadiusA = (float)(k.GetNumber("radiusA") ?? 100),
                    RadiusB = (float)(k.GetNumber("radiusB") ?? 100),
                    Angle = (float)(k.GetNumber("angle") ?? 0),
                };
            }
            return new Entry(file, name.Value, start, end, name.Index, closed, values, plain, place);
        }

        /// <summary>The brace that closes the one before <paramref name="start"/>.</summary>
        private static int Close(string bare, int start)
        {
            int depth = 1;
            for (int i = start; i < bare.Length; i++)
            {
                if (bare[i] == '{') depth++;
                else if (bare[i] == '}' && --depth == 0) return i;
            }
            return bare.Length;
        }
    }

    internal static string WithIncludes(string text, string folder, ProjectDrive? drive, int depth) =>
        Include().Replace(text, m =>
        {
            var path = m.Groups[1].Value;
            var file = path.StartsWith('\\') && drive is not null ? drive.Resolve(path.TrimStart('\\')) : Path.Combine(folder, path);
            return depth < 8 && File.Exists(file) ? "\n" + WithIncludes(WithoutComments(File.ReadAllText(file)), Path.GetDirectoryName(file)!, drive, depth + 1) + "\n" : "\n";
        });

    internal static string WithoutComments(string text) => Comments().Replace(text, m => m.Value[0] == '"' ? m.Value : " ");

    [GeneratedRegex("""  "[^"\n]*" | //[^\n]* | /\*.*?\*/  """, RegexOptions.IgnorePatternWhitespace | RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"\bclass\s+Names\s*(:\s*\w+\s*)?\{", RegexOptions.IgnoreCase)]
    private static partial Regex Opening();

    [GeneratedRegex("""^[ \t]*\#include[ \t]*["<]([^">\r\n]+)[">]""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Include();

    [GeneratedRegex(@"\Gclass\s+(\w+)\s*(?::\s*\w+\s*)?[{;]", RegexOptions.IgnoreCase)]
    private static partial Regex Class();

    [GeneratedRegex(@"^(\w+)\s*(?:\[\s*\]\s*)?$")]
    private static partial Regex Property();

    [GeneratedRegex(@"^\{\s*([-+]?[0-9.]+)\s*,\s*([-+]?[0-9.]+)\s*(?=[,}])")]
    private static partial Regex Position();
}

/// <summary>Files that get other names on the map, ready to be written.</summary>
public sealed record NamesPlan(IReadOnlyList<(string Path, byte[] Bytes)> Files, int Added, int Changed, int Removed)
{
    /// <param name="backupFolder">Where the files as they were are kept.</param>
    /// <param name="keep">So many of a terrain stay there, the newest ones.</param>
    /// <returns>The folder they were copied to; null when nothing had to change.</returns>
    public string? Write(string backupFolder, string terrain, int keep = 5)
    {
        if (Files.Count == 0) return null;
        var start = $"names_{terrain}_";
        var kept = Path.Combine(backupFolder, start + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(kept);
        foreach (var (path, _) in Files) File.Copy(path, Path.Combine(kept, Path.GetFileName(path)), overwrite: true);
        foreach (var (path, bytes) in Files)
        {
            File.WriteAllBytes(path + ".tmp", bytes);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        foreach (var old in Directory.GetDirectories(backupFolder, start + "????????_??????_???").Order(StringComparer.OrdinalIgnoreCase).SkipLast(Math.Max(1, keep))) Directory.Delete(old, recursive: true);
        return kept;
    }
}
