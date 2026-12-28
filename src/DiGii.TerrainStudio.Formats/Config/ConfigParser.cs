using System.Globalization;
using System.Text;

namespace DiGii.TerrainStudio.Formats.Config;

/// <summary>
/// A class in an Arma text config (config.cpp, layers.cfg, .rvmat).
/// Values are <see cref="string"/>, <see cref="double"/> or <see cref="List{Object}"/> (arrays, nested).
/// Names compare case-insensitively, as the game compares them.
/// </summary>
public sealed class ConfigClass
{
    private readonly Dictionary<string, object> values = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ConfigClass> classes = new();

    public ConfigClass(string name, string? baseName = null)
    {
        Name = name;
        BaseName = baseName;
    }

    public string Name { get; }
    public string? BaseName { get; }

    public IReadOnlyDictionary<string, object> Values => values;
    public IReadOnlyList<ConfigClass> Classes => classes;

    internal void Set(string name, object value) => values[name] = value;

    internal void Append(string name, List<object> items)
    {
        if (values.TryGetValue(name, out var existing) && existing is List<object> list)
            list.AddRange(items);
        else
            values[name] = items;
    }

    internal ConfigClass AddClass(ConfigClass c)
    {
        var existing = Class(c.Name);
        if (existing is not null)
            classes.Remove(existing);
        classes.Add(c);
        return c;
    }

    public ConfigClass? Class(string name) => classes.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Follows a path such as "CfgWorlds/Meravos".</summary>
    public ConfigClass? ClassAt(string path)
    {
        ConfigClass? current = this;
        foreach (var part in path.Split('/', '\\'))
        {
            current = current?.Class(part);
            if (current is null) return null;
        }
        return current;
    }

    public string? GetString(string name) => values.TryGetValue(name, out var v) ? v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

    public double? GetNumber(string name) => values.TryGetValue(name, out var v) && v is double d ? d : null;

    public List<object>? GetArray(string name) => values.TryGetValue(name, out var v) ? v as List<object> : null;

    /// <summary>A flat numeric array such as <c>aside[]={0.0019,0,0};</c>.</summary>
    public double[]? GetNumbers(string name) => GetArray(name)?.Select(o => o is double d ? d : double.Parse(Convert.ToString(o, CultureInfo.InvariantCulture)!, CultureInfo.InvariantCulture)).ToArray();
}

/// <summary>
/// Parses Arma text configs without running the preprocessor: comments are skipped,
/// lines starting with '#' are ignored, macros are not expanded. That is enough for
/// generated files (layers.cfg, RVMATs) and for reading most hand-written configs.
/// </summary>
public static class ConfigParser
{
    public static ConfigClass ParseFile(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    public static ConfigClass Parse(string text)
    {
        var tokens = new Tokenizer(text);
        var root = new ConfigClass("");
        ParseBody(tokens, root, topLevel: true);
        return root;
    }

    private static void ParseBody(Tokenizer t, ConfigClass target, bool topLevel)
    {
        while (true)
        {
            var tok = t.Next();
            if (tok is null)
            {
                if (!topLevel) throw t.Error("unexpected end of file inside class " + target.Name);
                return;
            }
            if (tok == "}")
            {
                if (topLevel) throw t.Error("unexpected '}'");
                t.Accept(";");
                return;
            }
            if (tok == ";")
                continue;

            if (tok.Equals("class", StringComparison.OrdinalIgnoreCase))
            {
                var name = t.Expect();
                string? baseName = null;
                if (t.Accept(":")) baseName = t.Expect();
                if (t.Accept(";")) // forward declaration
                {
                    target.AddClass(new ConfigClass(name, baseName));
                    continue;
                }
                t.Require("{");
                var c = target.AddClass(new ConfigClass(name, baseName));
                ParseBody(t, c, topLevel: false);
                continue;
            }
            if (tok.Equals("delete", StringComparison.OrdinalIgnoreCase))
            {
                t.Expect();
                t.Accept(";");
                continue;
            }

            if (tok.Equals("enum", StringComparison.OrdinalIgnoreCase) && t.Accept("{")) // at the top of configs that were unpacked
            {
                while (t.Expect() != "}") { }
                t.Accept(";");
                continue;
            }

            var key = tok;
            bool isArray = false;
            if (t.Accept("["))
            {
                t.Require("]");
                isArray = true;
            }
            bool append = false;
            if (t.Accept("+"))
            {
                append = true;
                t.Require("=");
            }
            else
            {
                t.Require("=");
            }

            if (isArray)
            {
                t.Require("{");
                var items = ParseArray(t);
                if (append) target.Append(key, items); else target.Set(key, items);
            }
            else
            {
                target.Set(key, ParseScalar(t));
            }
            t.Accept(";");
        }
    }

    private static List<object> ParseArray(Tokenizer t)
    {
        var items = new List<object>();
        while (true)
        {
            if (t.Accept("}")) return items;
            if (t.Accept("{"))
                items.Add(ParseArray(t));
            else
                items.Add(ParseScalar(t));
            if (t.Accept(",")) continue;
            t.Require("}");
            return items;
        }
    }

    private static object ParseScalar(Tokenizer t)
    {
        var tok = t.Expect();
        if (t.LastWasString) return tok;
        // Unquoted values: numbers, or bare words the game accepts as strings. Join simple expressions.
        var sb = new StringBuilder(tok);
        while (t.Peek() is { } p && p != ";" && p != "," && p != "}" && p != "{" && !t.PeekIsNewStatement())
            sb.Append(t.Next());
        var s = sb.ToString();
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : s;
    }

    private sealed class Tokenizer
    {
        private readonly string s;
        private int pos;
        private string? peeked;
        private bool peekedString;
        private int line = 1;

        public Tokenizer(string text) { s = text; }

        public bool LastWasString { get; private set; }

        public string? Peek()
        {
            if (peeked is null)
            {
                peeked = Read(out peekedString);
            }
            return peeked;
        }

        public bool PeekIsNewStatement() => false;

        public string? Next()
        {
            if (peeked is not null)
            {
                var p = peeked;
                LastWasString = peekedString;
                peeked = null;
                return p;
            }
            var tok = Read(out bool isString);
            LastWasString = isString;
            return tok;
        }

        public string Expect() => Next() ?? throw Error("unexpected end of file");

        public bool Accept(string token)
        {
            if (Peek() == token && !peekedString)
            {
                Next();
                return true;
            }
            return false;
        }

        public void Require(string token)
        {
            var tok = Next();
            if (tok != token) throw Error($"expected '{token}' but found '{tok ?? "end of file"}'");
        }

        public FormatException Error(string message) => new(Tr($"Config line {line}: {message}"));

        private string? Read(out bool isString)
        {
            isString = false;
            SkipTrivia();
            if (pos >= s.Length) return null;

            char c = s[pos];
            if (c == '"')
            {
                isString = true;
                var sb = new StringBuilder();
                pos++;
                while (pos < s.Length)
                {
                    char ch = s[pos++];
                    if (ch == '"')
                    {
                        if (pos < s.Length && s[pos] == '"') { sb.Append('"'); pos++; continue; }
                        break;
                    }
                    if (ch == '\n') line++;
                    sb.Append(ch);
                }
                return sb.ToString();
            }
            if ("{}[];=,:+".IndexOf(c) >= 0)
            {
                pos++;
                return c.ToString();
            }
            int start = pos;
            while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && "{}[];=,:\"".IndexOf(s[pos]) < 0)
            {
                // '+' only splits when it starts "+=" (keeps numbers like 1e+5 together)
                if (s[pos] == '+' && pos + 1 < s.Length && s[pos + 1] == '=') break;
                pos++;
            }
            return s[start..pos];
        }

        private void SkipTrivia()
        {
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == '\n') { line++; pos++; continue; }
                if (char.IsWhiteSpace(c)) { pos++; continue; }
                if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
                {
                    while (pos < s.Length && s[pos] != '\n') pos++;
                    continue;
                }
                if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '*')
                {
                    int end = s.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                    for (int k = pos; k < (end < 0 ? s.Length : end); k++) if (s[k] == '\n') line++;
                    pos = end < 0 ? s.Length : end + 2;
                    continue;
                }
                if (c == '#' && AtLineStart())
                {
                    // preprocessor directive, possibly continued with '\'
                    while (pos < s.Length && s[pos] != '\n')
                    {
                        if (s[pos] == '\\' && pos + 1 < s.Length && s[pos + 1] == '\n') { pos += 2; line++; continue; }
                        pos++;
                    }
                    continue;
                }
                break;
            }
        }

        private bool AtLineStart()
        {
            for (int k = pos - 1; k >= 0; k--)
            {
                if (s[k] == '\n') return true;
                if (!char.IsWhiteSpace(s[k])) return false;
            }
            return true;
        }
    }
}
