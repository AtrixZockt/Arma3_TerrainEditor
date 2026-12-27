using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Terrain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>
/// The program in another language. The language is chosen once for a process, so the tests run in English;
/// with DTS_LANGUAGE=de they run in German: then <see cref="GermanTests"/> do their work, and DTS_TEST_SHOTS gets pictures of German windows.
/// </summary>
public class LanguageTests
{
    [ModuleInitializer]
    internal static void Choose() => Texts.Use(Environment.GetEnvironmentVariable("DTS_LANGUAGE") is { Length: > 0 } code ? code : "en");

    /// <summary>Texts asked for by a name that is only known while the program runs.</summary>
    private static readonly string[] ByName =
    [
        .. Enum.GetNames<LandKind>(), .. Enum.GetNames<Landscape>(),
        "Low", "Medium", "High", "General",
    ];

    private static string SourceFolder([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));

    /// <summary>Every text the code asks for, with the file it was seen in first.</summary>
    private static Dictionary<string, string> Asked()
    {
        var asked = new Dictionary<string, string>();
        foreach (var file in Directory.EnumerateFiles(SourceFolder(), "*.*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (Regex.IsMatch(file, @"[\\/](obj|bin)[\\/]") || name is "Texts.cs" or "TrExtension.cs") continue;
            if (name.EndsWith(".axaml"))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\{Tr '((?:[^'\\]|\\.)*)'\}")) asked.TryAdd(WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")), name);
            if (!name.EndsWith(".cs")) continue;
            foreach (var call in CSharpSyntaxTree.ParseText(File.ReadAllText(file).ReplaceLineEndings("\n"), new CSharpParseOptions(LanguageVersion.Preview)).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var args = call.ArgumentList.Arguments;
                if (call.Expression.ToString() == "Tr" && KeyOf(args[0].Expression) is { } key) asked.TryAdd(key, name);
                else if (call.Expression.ToString() is "Some" or "Many" or "N" or "Texts.Some" && args.Count > 1)
                    foreach (var word in args[1].DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>().Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))) asked.TryAdd("#" + word.Token.ValueText, name);
            }
        }
        return asked;
    }

    private static string? KeyOf(ExpressionSyntax text)
    {
        if (text is LiteralExpressionSyntax l && l.IsKind(SyntaxKind.StringLiteralExpression)) return l.Token.ValueText;
        if (text is not InterpolatedStringExpressionSyntax parts) return null;
        var key = new StringBuilder();
        int n = 0;
        foreach (var part in parts.Contents)
            if (part is InterpolatedStringTextSyntax t) key.Append(t.TextToken.ValueText.Replace("{", "{{").Replace("}", "}}"));
            else if (part is InterpolationSyntax hole) key.Append('{').Append(n++).Append(hole.AlignmentClause).Append(hole.FormatClause).Append('}');
        return key.ToString();
    }

    [Fact]
    public void Every_text_is_there_in_every_language()
    {
        var asked = Asked();
        Assert.True(asked.Count > 3000);
        foreach (var (code, _) in Texts.All.Where(l => l.Code != "en"))
        {
            var said = Texts.Read(code);
            Assert.Equal([], asked.Where(a => !said.ContainsKey(a.Key)).Select(a => $"{a.Value}: {a.Key}"));
            Assert.Equal([], ByName.Where(n => !said.ContainsKey(n)));
            Assert.Equal([], said.Keys.Where(k => k[0] != '#' && !asked.ContainsKey(k) && !ByName.Contains(k))); // nothing asks for it any more
        }
    }

    [Fact]
    public void A_translation_keeps_the_values_and_the_spaces()
    {
        static string Edge(string s) => $"[{s[..^s.TrimStart().Length]}][{s[s.TrimEnd().Length..]}]";
        var wrong = new List<string>();
        foreach (var (code, _) in Texts.All.Where(l => l.Code != "en"))
            foreach (var (english, other) in Texts.Read(code))
            {
                void Say(string what) => wrong.Add($"{code}, {what}: {english} = {other}");
                if (other.Length == 0 && english != " again") { Say("empty"); continue; } // German says it before the name
                if (english[0] == '#')
                {
                    if (other.Split('|') is not [{ Length: > 0 }, { Length: > 0 }]) Say("needs one and many");
                    continue;
                }
                var text = Texts.Shown(english);
                if (other.Length > 0 && Edge(text) != Edge(other)) Say("spaces at the ends");
                if (other.Contains("||")) Say("a mark is left");
                var values = Regex.Matches(text.Replace("{{", "").Replace("}}", ""), @"\{(\d+)([^}]*)\}").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
                foreach (Match m in Regex.Matches(other.Replace("{{", "").Replace("}}", ""), @"\{(\d+)([^}]*)\}"))
                {
                    var how = m.Groups[2].Value;
                    if (!values.TryGetValue(m.Groups[1].Value, out var format)) Say("a value too many");
                    else if (how.StartsWith('|')) { if (how.Split('|').Length != 3) Say("needs one and many"); }
                    else if (how != format && how != ":lower" && !format.Contains('M')) Say("another format"); // days are written in another order
                }
                if (!text.Contains("'{'") && !text.Contains("'}'") && Regex.Replace(other.Replace("{{", "").Replace("}}", ""), @"\{\d+[^{}]*\}", "") is var rest && (rest.Contains('{') || rest.Contains('}'))) Say("a brace is left");
            }
        Assert.Equal([], wrong);
    }

    [Fact]
    public void Values_are_put_into_a_translation()
    {
        Assert.Equal("1 Objekt, 2,000 Objekte", TextInterpolation.Fill("{0:N0} {0|Objekt|Objekte}, {1:N0} {1|Objekt|Objekte}", [1, 2000]));
        Assert.Equal("{a} eigene 1.5", TextInterpolation.Fill("{{a}} {0:lower} {1:0.0}", ["Eigene", 1.5]));
        Assert.Equal("Baum, Bäume", TextInterpolation.Fill("{0|Baum|Bäume}, {1|Baum|Bäume}", ["1", "12"])); // numbers that are written already
        Assert.Equal("Cut", Texts.Shown("Cut||and paste"));
        Assert.Equal("a || b", $"a {"||"} b");
    }

    [Fact]
    public void The_language_is_the_chosen_one_or_that_of_Windows()
    {
        Assert.Equal("de", Texts.For("", "de"));
        Assert.Equal("en", Texts.For("", "fr"));
        Assert.Equal("en", Texts.For("en", "de"));
        Assert.Equal("de", Texts.For("de", "en"));
        Assert.Equal("de", Texts.For("nonsense", "de")); // a settings file changed by hand
        Assert.Equal("en", Texts.For(null, "ja"));
    }

    [Fact]
    public Task Menus_name_the_keys_like_the_rest_of_the_program() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var w = new MainWindow { Width = 1200, Height = 800 };
        w.DataContext = new MainWindowViewModel(new EditorSession(HeadlessUi.Settings(t)), w);
        w.Show();
        HeadlessUi.Pump(3);
        var menu = w.GetVisualDescendants().OfType<MenuItem>().Single(m => m.Header as string == Tr("_File"));
        menu.Open();
        HeadlessUi.Pump(5);
        var keys = menu.Items.OfType<MenuItem>().SelectMany(m => m.GetVisualDescendants().OfType<TextBlock>()).Where(b => b.Name == "PART_InputGestureText").Select(b => b.Text).ToList();
        Assert.Contains(KeyMap.Default.Text(StudioKey.New), keys);
        Assert.Contains(KeyMap.Default.Text(StudioKey.SaveAs), keys);
        Assert.Equal((Tr("Del"), "Esc", "F2"), (KeyStroke.Of(Key.Delete).Text, KeyStroke.Of(Key.Escape).Text, KeyStroke.Of(Key.F2).Text));
        menu.Close();
        w.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task Settings_ask_for_a_restart() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var settings = HeadlessUi.Settings(t);
        settings.Language = Texts.Language;
        var form = new SettingsViewModel(new EditorSession(settings));
        var w = new SettingsWindow { DataContext = form };
        w.Show();
        HeadlessUi.Pump(3);
        var box = w.FindControl<ComboBox>("LanguageBox")!;
        var note = w.FindControl<Control>("LanguageNote")!;
        bool Seen() => TopLevel.GetTopLevel(note) is not null && note.IsEffectivelyVisible; // a hidden row does not even make its content
        int now = 1 + Texts.All.ToList().FindIndex(l => l.Code == Texts.Language), other = 3 - now;
        Assert.Equal((3, now, false), (box.ItemCount, box.SelectedIndex, Seen()));
        box.SelectedIndex = other;
        HeadlessUi.Pump(3);
        Assert.True(Seen());
        Assert.Equal(Texts.All[other - 1].Code, AppSettings.Load(settings.FilePath).Language);
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is { Length: > 0 } folder) w.CaptureRenderedFrame()?.Save(Path.Combine(folder, "language-settings.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        box.SelectedIndex = now;
        HeadlessUi.Pump(3);
        Assert.False(Seen());
        w.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_first_start_comes_again_in_the_other_language() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var settings = HeadlessUi.Settings(t);
        var dialogs = new FakeDialogs();
        dialogs.OnFirstStart = async form =>
        {
            var w = new FirstStartWindow { DataContext = form };
            bool closed = false;
            w.Closed += (_, _) => closed = true;
            w.Show();
            await form.Looked;
            HeadlessUi.Pump(3);
            var box = w.FindControl<ComboBox>("LanguageBox")!;
            Assert.Equal(form.LanguageIndex, box.SelectedIndex);
            box.SelectedIndex = 1 - box.SelectedIndex;
            HeadlessUi.Pump(3);
            Assert.True(closed);
        };
        var model = new MainWindowViewModel(new EditorSession(settings), dialogs);
        Assert.False(await model.FirstStartAsync()); // the program goes and comes back
        var kept = AppSettings.Load(settings.FilePath);
        Assert.False(kept.FirstStartDone);
        Assert.Equal(Texts.All.Single(l => l.Code != Texts.Language).Code, kept.Language);
    });
}

/// <summary>Only when the tests run in German (DTS_LANGUAGE=de).</summary>
public class GermanTests
{
    public static bool English => Texts.Language != "de";

    [Fact(Skip = "The tests run in English.", SkipWhen = nameof(English))]
    public Task Words_numbers_and_days() => HeadlessUi.Run(() =>
    {
        int n = 1;
        Assert.Equal("1 Baum", Texts.Some(1, "tree"));
        Assert.Equal("1,200 Bäume", Texts.Some(1200, "tree"));
        Assert.Equal("Wald", Texts.Lower("Wald"));
        Assert.Equal("Ausschneiden", Tr("Cut||and paste"));
        Assert.Equal("Nobody asks for this", Tr("Nobody asks for this"));
        Assert.Equal($"nothing {n}", Tr($"nothing {n}"));
        Assert.Contains("Dez", new DateTime(2026, 12, 27).ToString("d MMM", Texts.Culture));
        Assert.Equal("Strg+S", KeyMap.Default.Text(StudioKey.Save));
        Assert.Equal("Ctrl+S", KeyMap.FirstOf(StudioKey.Save).Stored); // the settings file is the same in every language
        Assert.Equal("Dein erstes Terrain", Guide.Load(Texts.Language).Find("first-terrain")!.Title);
        return Task.CompletedTask;
    });

    [Fact(Skip = "The tests run in English.", SkipWhen = nameof(English))]
    public Task Panels_are_found_by_their_id_not_their_title() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var session = new SnappingTests.Yard(t).Open();
        var asked = new List<string>();
        session.PanelWanted += asked.Add;
        session.StartFinding();
        Assert.Equal("Find", Assert.Single(asked));
        return Task.CompletedTask;
    });
}
