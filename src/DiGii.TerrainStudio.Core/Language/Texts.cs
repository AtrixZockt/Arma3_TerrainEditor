using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace DiGii.TerrainStudio;

/// <summary>
/// The language of the program. The English texts stand in the code, as <c>Tr("Pick a model")</c> or <c>Tr($"{n:N0} objects")</c>; the other languages
/// are files beside this one (<c>de.json</c>) that say them again: "Pick a model" and "{0:N0} objects". A text that is missing there stays English.
/// In a translation <c>{0|Objekt|Objekte}</c> is the word for one and for more of number 0, <c>{0:lower}</c> its value beginning small, and a value may be left out.
/// What follows <c>||</c> in the English text tells two uses of the same words apart and is not shown.
/// </summary>
public static class Texts
{
    /// <summary>The languages there are: their code, and their name in themselves.</summary>
    public static IReadOnlyList<(string Code, string Name)> All { get; } = [("en", "English"), ("de", "Deutsch")];

    private static FrozenDictionary<string, string>? said;

    /// <summary>The language in use. It is chosen once at the start: many texts are made only once.</summary>
    public static string Language { get; private set; } = "en";

    /// <summary>For days and months; numbers are written the same way in every language, as the game's own files have them.</summary>
    public static CultureInfo Culture { get; private set; } = CultureInfo.InvariantCulture;

    /// <summary>The language for what was chosen: "" is the one of Windows, English when there is none for it.</summary>
    public static string For(string? chosen, string windows) =>
        All.FirstOrDefault(l => l.Code == chosen).Code ?? All.FirstOrDefault(l => l.Code == windows).Code ?? "en";

    public static void Use(string code)
    {
        said = code == "en" ? null : Read(code).ToFrozenDictionary(StringComparer.Ordinal);
        Language = code;
        Culture = code == "en" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(code);
    }

    /// <summary>All texts of a language by their English ones.</summary>
    public static IReadOnlyDictionary<string, string> Read(string code)
    {
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream($"language.{code}.json") ?? throw new ArgumentException($"There is no language {code}.", nameof(code));
        return JsonSerializer.Deserialize<Dictionary<string, string>>(file)!;
    }

    public static string Tr(string text) => said is not null && said.TryGetValue(text, out var other) ? other : Shown(text);

    public static string Tr(TextInterpolation text) => text.Say(said);

    /// <summary>"1 tree", "12 trees"; the words of other languages are kept as "#tree".</summary>
    public static string Some(int count, string one, string? many = null) =>
        $"{count.ToString("N0", CultureInfo.InvariantCulture)} {(said is not null && said.TryGetValue("#" + one, out var words) ? words.Split('|')[count == 1 ? 0 : 1] : count == 1 ? one : many ?? one + "s")}";

    /// <summary>A name in the middle of a sentence. German keeps the capital of its nouns.</summary>
    public static string Lower(string name) => Language == "de" ? name : name.ToLowerInvariant();

    /// <summary>A phrase in the middle of a sentence: only its first letter.</summary>
    public static string LowerFirst(string text) => Language == "de" || text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    internal static string Shown(string text) => text.IndexOf("||", StringComparison.Ordinal) is > 0 and var at ? text[..at] : text;
}

/// <summary>Takes <c>Tr($"…")</c> apart: the text with {0}, {1} for its values, as the language files have it, and the values.</summary>
[InterpolatedStringHandler]
public ref struct TextInterpolation(int literal, int holes)
{
    private readonly StringBuilder key = new(literal + holes * 8);
    private readonly List<object?> values = new(holes);

    public readonly void AppendLiteral(string text) => key.Append(text.Replace("{", "{{").Replace("}", "}}"));

    public readonly void AppendFormatted<T>(T value, string? format = null) => AppendFormatted(value, 0, format);

    public readonly void AppendFormatted<T>(T value, int alignment, string? format = null)
    {
        key.Append('{').Append(values.Count);
        if (alignment != 0) key.Append(',').Append(alignment);
        if (format is not null) key.Append(':').Append(format);
        key.Append('}');
        values.Add(value);
    }

    public readonly void AppendFormatted(ReadOnlySpan<char> value) => AppendFormatted(value.ToString());

    internal readonly string Say(FrozenDictionary<string, string>? said)
    {
        var text = key.ToString();
        return Fill(said is not null && said.TryGetValue(text, out var other) ? other : Texts.Shown(text), values);
    }

    /// <summary>Puts the values in: {0}, {0:N0}, {0|one|many}.</summary>
    internal static string Fill(string text, IReadOnlyList<object?> values)
    {
        var made = new StringBuilder(text.Length + 32);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '{' or '}' && i + 1 < text.Length && text[i + 1] == c) { made.Append(c); i++; continue; }
            if (c != '{') { made.Append(c); continue; }
            int end = text.IndexOf('}', i), n = 0, at = i + 1;
            for (; at < end && char.IsAsciiDigit(text[at]); at++) n = n * 10 + text[at] - '0';
            var value = values[n];
            var how = text[at..end];
            i = end;
            if (how.StartsWith('|')) made.Append(how.Split('|')[IsOne(value) ? 1 : 2]);
            else if (how == ":lower") made.Append(value?.ToString() is { Length: > 0 } s ? char.ToLowerInvariant(s[0]) + s[1..] : "");
            else made.AppendFormat(value is DateTime or DateOnly ? Texts.Culture : CultureInfo.InvariantCulture, "{0" + how + "}", value);
        }
        return made.ToString();
    }

    /// <summary>Also of a number that is written already: "1".</summary>
    private static bool IsOne(object? value) => value is string s ? s == "1" : value is IConvertible n && n.ToDouble(CultureInfo.InvariantCulture) == 1;
}
