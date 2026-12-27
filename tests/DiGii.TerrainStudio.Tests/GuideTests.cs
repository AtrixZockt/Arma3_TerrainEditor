using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The manual: its pages in docs/guide, and the window that shows them.</summary>
public class GuideTests
{
    private static IEnumerable<GuideBlock> All(IEnumerable<GuideBlock> blocks) => blocks.SelectMany(b => b is GuideList l ? l.Items.SelectMany(All).Prepend(b) : [b]);

    private static IEnumerable<GuideInline> Words(GuideBlock block) => block switch
    {
        GuideHeading h => h.Text,
        GuideParagraph p => p.Text,
        GuideTable t => t.Rows.SelectMany(r => r).SelectMany(c => c),
        _ => [],
    };

    [Fact]
    public void Markdown_becomes_blocks()
    {
        var blocks = Guide.Blocks("""
            First line
            goes on with **bold `code` in it** and *slanted*.

            1. One <kbd>Ctrl+Z</kbd>
               - below
               - it
            2. **[Two](zones.md)** \* 2 * 3
            ## Heading
            ![A picture](../pictures/a.jpg)
            | A | B |
            | --- | --- |
            | <kbd>\\</kbd> | `P:\a3` |
            """.Split('\n').Select(l => l.TrimEnd('\r')).ToArray());
        Assert.Equal(["GuideParagraph", "GuideList", "GuideHeading", "GuidePicture", "GuideTable"], blocks.Select(b => b.GetType().Name));
        Assert.Equal([new GuideText("First line goes on with "), new GuideText("bold ", true), new GuideText("code", true, false, true), new GuideText(" in it", true), new GuideText(" and "), new GuideText("slanted", false, true), new GuideText(".")],
            ((GuideParagraph)blocks[0]).Text);
        var list = (GuideList)blocks[1];
        Assert.True(list.Numbered);
        Assert.Equal(2, list.Items.Count);
        Assert.Equal(2, Assert.IsType<GuideList>(list.Items[0][1]).Items.Count);
        Assert.Equal([new GuideLink("Two", "zones.md"), new GuideText(" "), new GuideText("*"), new GuideText(" 2 * 3")], ((GuideParagraph)list.Items[1][0]).Text);
        Assert.Equal(new GuidePicture("a.jpg", "A picture"), blocks[3]);
        var table = (GuideTable)blocks[4];
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal([new GuideKey(@"\")], table.Rows[1][0]);
        Assert.Equal([new GuideText(@"P:\a3", Code: true)], table.Rows[1][1]);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    public Task Every_page_is_whole(string language) => HeadlessUi.Run(() =>
    {
        var guide = Guide.Load(language);
        Assert.True(guide.Pages.Count > 20);
        var pictures = new HashSet<string>();
        foreach (var page in guide.Pages)
        {
            Assert.True(page.Blocks.Count > 2, page.Name);
            Assert.NotEqual("", page.Group);
            foreach (var block in All(page.Blocks))
            {
                if (block is GuidePicture p) { pictures.Add(p.File); Assert.True(AssetLoader.Exists(Guide.PictureAt(p.File)), page.Name + ": " + p.File); Assert.NotEqual("", p.Description); }
                foreach (var part in Words(block))
                {
                    if (part is GuideLink l) Assert.True(guide.Find(l.Target) is not null || l.Target.StartsWith("https://"), page.Name + ": " + l.Target);
                    // Marks left over were not understood.
                    if (part is GuideText { Code: false } t) Assert.False(Regex.IsMatch(t.Text, @"\*\*|</?\w+>|\]\(|`|!\["), page.Name + ": " + t.Text);
                }
            }
        }
        var folder = AssetLoader.GetAssets(new Uri("avares://DiGiiTerrainStudio/Assets/guide/pictures/"), null).Select(u => Path.GetFileName(u.LocalPath)).ToHashSet();
        Assert.Equal(folder.Order(), pictures.Order()); // none left over
        var files = AssetLoader.GetAssets(new Uri($"avares://DiGiiTerrainStudio/Assets/guide/{language}/"), null).Select(u => Path.GetFileNameWithoutExtension(u.LocalPath)).Where(f => f != "SUMMARY");
        Assert.Equal(files.Order(), guide.Pages.Select(p => p.Name).Order());
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_pages_are_the_same_in_every_language() => HeadlessUi.Run(() =>
    {
        // What a page is made of: its blocks, where its links and pictures lead, its keys in American English.
        static string Key(string key) => key.Replace("Strg", "Ctrl") switch { "Entf" => "Del", "Pos1" => "Home", "Rücktaste" => "Backspace", var k => k };
        static IEnumerable<string> Bones(GuidePage page) => All(page.Blocks).Select(b => b switch
        {
            GuidePicture p => p.File,
            GuideTable t => "table " + t.Rows.Count,
            GuideList l => "list " + l.Items.Count,
            _ => b.GetType().Name,
        });
        static IEnumerable<string> Marks(GuidePage page) => All(page.Blocks).SelectMany(Words).Select(w => w switch { GuideLink l => l.Target, GuideKey k => Key(k.Name), _ => "" }).Where(w => w.Length > 0).Order(StringComparer.Ordinal);
        var english = Guide.Load("en");
        foreach (var (code, _) in Texts.All)
        {
            var other = Guide.Load(code);
            Assert.Equal(english.Pages.Select(p => p.Name), other.Pages.Select(p => p.Name));
            foreach (var (a, b) in english.Pages.Zip(other.Pages))
            {
                Assert.Equal([a.Name, .. Bones(a)], [b.Name, .. Bones(b)]);
                Assert.Equal([a.Name, .. Marks(a)], [b.Name, .. Marks(b)]);
            }
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void Keys_on_the_pages_are_those_that_are_set()
    {
        Assert.Equal(KeyMap.Default.Text(StudioKey.Down), GuideKeys.Shown("Z", KeyMap.Default));
        Assert.Equal(KeyMap.Default.Text(StudioKey.VerticalMode), GuideKeys.Shown("'", KeyMap.Default));
        Assert.Equal("9", GuideKeys.Shown("9", KeyMap.Default));
        Assert.Equal("Enter", GuideKeys.Shown("Enter", KeyMap.Default));
        var own = KeyMap.Default.With(StudioKey.Terrain, KeyStroke.Of(Key.J)).With(StudioKey.Pack, KeyStroke.Of(Key.F9));
        Assert.Equal(("J", "F9", "F7"), (GuideKeys.Shown("T", own), GuideKeys.Shown("F8", own), GuideKeys.Shown("F7", own)));
    }

    [Fact]
    public Task The_window_searches_and_leads_from_page_to_page() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var dialogs = new FakeDialogs();
        var model = new MainWindowViewModel(new EditorSession(HeadlessUi.Settings(t)), dialogs);
        model.GuideCommand.Execute(null);
        var form = dialogs.GuideShown!;
        Assert.Equal("first-terrain", form.Page.Name); // nothing is open
        var w = new GuideWindow { DataContext = form };
        w.Show();
        HeadlessUi.Pump(5);
        Shoot(w, "guide-first");
        var view = w.FindControl<GuidePageView>("PageView")!;
        var list = w.FindControl<ListBox>("ContentsList")!;
        Assert.Equal(form.Selected, list.SelectedItem);

        // Every page can be drawn.
        form.Go("what-you-need");
        Assert.False(form.HasPrevious);
        int pages = 1;
        for (; form.HasNext; pages++)
        {
            form.NextCommand.Execute(null);
            HeadlessUi.Pump(2);
            Assert.True(view.Bounds.Height > 100, form.Page.Name);
            if (form.Page.Name is "filling-an-area" or "the-window" or "keys-and-mouse" or "import-and-export" or "when-something-goes-wrong" or "shapefiles" or "roads") Shoot(w, "guide-" + form.Page.Name);
        }
        Assert.Equal(Guide.Load().Pages.Count, pages);

        // A link leads to another page, from its top.
        form.Go("filling-an-area");
        HeadlessUi.Pump(3);
        var scroll = w.FindControl<ScrollViewer>("PageScroll")!;
        scroll.Offset = new Vector(0, 200);
        var link = view.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Zones");
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        HeadlessUi.Pump(3);
        Assert.Equal(("zones", 0), (form.Page.Name, scroll.Offset.Y));
        Assert.Equal("Zones", ((GuideEntry)list.SelectedItem!).Title);

        // A word is looked for on the pages, too.
        form.Find = "gate";
        HeadlessUi.Pump(3);
        Assert.Contains(form.Contents, e => e.Title == "Lines");
        Assert.DoesNotContain(form.Contents, e => e.Title == "Checks");
        Assert.Equal("zones", form.Page.Name); // reading goes on
        list.SelectedItem = form.Contents.First(e => e.Title == "Lines");
        HeadlessUi.Pump(3);
        Assert.Equal("lines", form.Page.Name);
        Shoot(w, "guide-found");
        form.Find = "qqq";
        HeadlessUi.Pump(3);
        Assert.True(form.FindsNothing);
        Assert.Equal("lines", form.Page.Name);
        form.Go("checks.md");
        Assert.Equal(("", "checks"), (form.Find, form.Page.Name));
        form.Go("https://hemtt.dev");
        Assert.Equal("https://hemtt.dev", dialogs.PageOpened);
        w.Close();
        return Task.CompletedTask;
    });

    [Fact]
    public Task F1_opens_the_page_about_the_window_it_is_pressed_in() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var w = new MainWindow { Width = 1200, Height = 800 };
        var model = new MainWindowViewModel(new EditorSession(HeadlessUi.Settings(t)), w);
        w.DataContext = model;
        w.Show();
        HeadlessUi.Pump(3);
        w.KeyPressQwerty(PhysicalKey.F1, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        var guide = Assert.Single(w.OwnedWindows.OfType<GuideWindow>());
        var form = (GuideViewModel)guide.DataContext!;
        Assert.Equal("first-terrain", form.Page.Name);

        model.SettingsCommand.Execute(null);
        HeadlessUi.Pump(3);
        var settings = w.OwnedWindows.OfType<SettingsWindow>().Single();
        settings.KeyPressQwerty(PhysicalKey.F1, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        Assert.Equal("settings", form.Page.Name);
        Assert.Single(w.OwnedWindows.OfType<GuideWindow>()); // the same one

        guide.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        Assert.Empty(w.OwnedWindows.OfType<GuideWindow>());
        settings.Close();
        w.Close();
        return Task.CompletedTask;
    });

    private static void Shoot(Window w, string name)
    {
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is not { Length: > 0 } folder) return;
        HeadlessUi.Pump(5);
        w.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
