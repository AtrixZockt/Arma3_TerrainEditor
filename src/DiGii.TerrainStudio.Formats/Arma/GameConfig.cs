using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>A class of one of the game's text formats (config, mission, composition), with what stands in it. Names ignore case.</summary>
public sealed class GameClass(string name, string? parent = null)
{
    private Dictionary<string, string>? values;
    private Dictionary<string, string[]>? arrays;

    public string Name { get; } = name;
    public string? Parent { get; } = parent;
    public List<GameClass> Classes { get; } = new();

    public string? this[string key] => values?.GetValueOrDefault(key);
    public string[]? Array(string key) => arrays?.GetValueOrDefault(key);
    public GameClass? Class(string name) => Classes.Find(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public float Number(string key, float otherwise = 0) => ToNumber(this[key], otherwise);
    public static float ToNumber(string? text, float otherwise = 0) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f) ? f : otherwise;

    internal void Set(string key, string value) => (values ??= new(StringComparer.OrdinalIgnoreCase))[key] = value;
    internal void Set(string key, string[] items) => (arrays ??= new(StringComparer.OrdinalIgnoreCase))[key] = items;
}

/// <summary>
/// Reads the game's class files: as text, as the editor writes missions and compositions, or binarized ("raP").
/// Lenient, since the files come from other people: no preprocessor, and nested arrays are laid flat.
/// </summary>
public static class GameConfig
{
    public static bool IsBinary(ReadOnlySpan<byte> data) => data.Length > 16 && data[0] == 0 && data[1] == 'r' && data[2] == 'a' && data[3] == 'P';

    public static GameClass Read(string path) => Read(File.ReadAllBytes(path));

    /// <summary>Throws <see cref="InvalidDataException"/> for what is neither.</summary>
    public static GameClass Read(byte[] data) => IsBinary(data) ? new BinaryConfig(data).Class("", 16, null) : new TextParser(Encoding.UTF8.GetString(data)).File();

    private ref struct TextParser(string text)
    {
        private readonly string s = text;
        private int p = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;

        public GameClass File()
        {
            var root = new GameClass("");
            Body(root, 0);
            Skip();
            if (p < s.Length) throw Wrong("unexpected '}'");
            return root;
        }

        private readonly InvalidDataException Wrong(string what) => new(Tr($"{what} in line {s.AsSpan(0, Math.Min(p, s.Length)).Count('\n') + 1}"));

        private void Skip()
        {
            while (p < s.Length)
            {
                char c = s[p];
                if (char.IsWhiteSpace(c) || c == ';') p++;
                else if (c == '/' && p + 1 < s.Length && s[p + 1] == '/') Line();
                else if (c == '/' && p + 1 < s.Length && s[p + 1] == '*') { int e = s.IndexOf("*/", p + 2, StringComparison.Ordinal); p = e < 0 ? s.Length : e + 2; }
                else if (c == '#') Line();
                else return;
            }
        }

        private void Line() { int e = s.IndexOf('\n', p); p = e < 0 ? s.Length : e + 1; }

        private string Word()
        {
            int from = p;
            while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] == '_')) p++;
            return p > from ? s[from..p] : throw Wrong(p < s.Length ? Tr($"unexpected '{s[p]}'") : Tr("the file ends"));
        }

        private bool Is(char c)
        {
            Skip();
            if (p >= s.Length || s[p] != c) return false;
            p++;
            return true;
        }

        private void Body(GameClass into, int depth)
        {
            if (depth > 200) throw Wrong(Tr("nested too deep"));
            while (true)
            {
                Skip();
                if (p >= s.Length) { if (depth > 0) throw Wrong(Tr("the file ends")); return; }
                if (s[p] == '}') return;
                var word = Word();
                if (word is "class" or "delete")
                {
                    Skip();
                    var name = Word();
                    string? parent = null;
                    if (Is(':')) { Skip(); parent = Word(); }
                    if (word == "delete" || !Is('{')) continue; // only named here
                    var c = new GameClass(name, parent);
                    Body(c, depth + 1);
                    if (!Is('}')) throw Wrong(Tr("missing '}'"));
                    into.Classes.Add(c);
                }
                else if (word == "enum") { int e = s.IndexOf('}', p); p = e < 0 ? s.Length : e + 1; } // names for numbers, as debinarized configs have them
                else if (Is('['))
                {
                    if (!Is(']')) throw Wrong(Tr("missing ']'"));
                    Is('+');
                    if (!Is('=') || !Is('{')) throw Wrong(Tr("missing '{'"));
                    var items = new List<string>();
                    Items(items, 0);
                    into.Set(word, items.ToArray());
                }
                else if (Is('=')) into.Set(word, Value(";\n\r}"));
                else throw Wrong(Tr($"'{word}' is followed by nothing known"));
            }
        }

        private void Items(List<string> into, int depth)
        {
            if (depth > 50) throw Wrong(Tr("nested too deep"));
            while (true)
            {
                Skip();
                if (p >= s.Length) throw Wrong(Tr("the file ends"));
                if (s[p] == '}') { p++; return; }
                if (s[p] == ',') { p++; continue; }
                if (s[p] == '{') { p++; Items(into, depth + 1); continue; }
                into.Add(Value(",;}"));
            }
        }

        /// <summary>A string (with "" for a quote, and \n between its lines), or whatever stands there up to the end.</summary>
        private string Value(string ends)
        {
            while (p < s.Length && s[p] is ' ' or '\t') p++;
            if (p >= s.Length || s[p] != '"')
            {
                int from = p;
                while (p < s.Length && !ends.Contains(s[p])) p++;
                return s[from..p].Trim();
            }
            StringBuilder? b = null;
            while (true)
            {
                int from = ++p;
                while (true)
                {
                    int e = s.IndexOf('"', p);
                    if (e < 0) throw Wrong(Tr("a text without end"));
                    if (e + 1 < s.Length && s[e + 1] == '"') { (b ??= new()).Append(s, from, e + 1 - from); from = p = e + 2; continue; }
                    p = e + 1;
                    int next = p;
                    while (next < s.Length && char.IsWhiteSpace(s[next])) next++;
                    if (next + 1 < s.Length && s[next] == '\\' && s[next + 1] == 'n')
                    {
                        next += 2;
                        while (next < s.Length && char.IsWhiteSpace(s[next])) next++;
                        if (next < s.Length && s[next] == '"') { (b ??= new()).Append(s, from, e - from).Append('\n'); p = next; break; }
                    }
                    return b is null ? s[from..e] : b.Append(s, from, e - from).ToString();
                }
            }
        }
    }
}

/// <summary>A binarized config. Classes say where their body is, so only those asked for are read.</summary>
public sealed class BinaryConfig
{
    private readonly byte[] d;
    private int p;

    public BinaryConfig(byte[] data)
    {
        if (!GameConfig.IsBinary(data)) throw new InvalidDataException(Tr("not a binarized config"));
        d = data;
    }

    /// <summary>The body of a class at an offset, 16 for that of the file.</summary>
    /// <param name="wanted">Says which classes inside to read, by their names and how deep they lie; null for all.</param>
    public GameClass Class(string name, int offset, Func<string, int, bool>? wanted) => Class(name, offset, wanted, 0);

    private GameClass Class(string name, int offset, Func<string, int, bool>? wanted, int depth)
    {
        if (depth > 100 || offset < 16 || offset >= d.Length) throw new InvalidDataException("a class lies outside the file");
        p = offset;
        var parent = Text();
        var c = new GameClass(name, parent.Length > 0 ? parent : null);
        var inside = new List<(string Name, int Offset)>();
        for (int n = Count(); n > 0; n--)
        {
            switch (Byte())
            {
                case 0: inside.Add((Text(), Int())); break;
                case 1: { int type = Byte(); var key = Text(); c.Set(key, Value(type)); break; }
                case 2: { var key = Text(); var items = new List<string>(); Items(items); c.Set(key, items.ToArray()); break; }
                case 3 or 4: Text(); break; // only named, or deleted
                case 5: { Int(); var key = Text(); var items = new List<string>(); Items(items); c.Set(key, items.ToArray()); break; }
                case var other: throw new InvalidDataException($"an entry of unknown type {other}");
            }
        }
        foreach (var (n, at) in inside)
            if (wanted is null || wanted(n, depth)) c.Classes.Add(Class(n, at, wanted, depth + 1));
        return c;
    }

    private void Items(List<string> into)
    {
        for (int n = Count(); n > 0; n--)
        {
            int type = Byte();
            if (type == 3) Items(into);
            else into.Add(Value(type));
        }
    }

    private string Value(int type) => type switch
    {
        0 or 4 => Text(),
        1 => BitConverter.Int32BitsToSingle(Int()).ToString("R", CultureInfo.InvariantCulture),
        2 => Int().ToString(CultureInfo.InvariantCulture),
        6 => Long().ToString(CultureInfo.InvariantCulture),
        _ => throw new InvalidDataException($"a value of unknown type {type}"),
    };

    private int Byte() => p < d.Length ? d[p++] : throw new InvalidDataException(Tr("the file ends"));

    private int Int()
    {
        if (p + 4 > d.Length) throw new InvalidDataException(Tr("the file ends"));
        p += 4;
        return BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p - 4));
    }

    private long Long() { uint low = (uint)Int(); return (long)Int() << 32 | low; }

    private int Count()
    {
        int n = 0;
        for (int shift = 0; shift < 32; shift += 7)
        {
            int b = Byte();
            n |= (b & 0x7f) << shift;
            if (b < 0x80) return n;
        }
        throw new InvalidDataException("a count that does not end");
    }

    private string Text()
    {
        int e = System.Array.IndexOf(d, (byte)0, p);
        if (e < 0) throw new InvalidDataException(Tr("the file ends"));
        var s = Encoding.UTF8.GetString(d, p, e - p);
        p = e + 1;
        return s;
    }
}
