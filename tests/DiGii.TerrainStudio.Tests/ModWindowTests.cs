using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Compositions;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.World;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The windows that import compositions, put mods on the project drive, and tell which of them a terrain uses.</summary>
public class ModWindowTests
{
    private static int number;
    private static string Thing(string type, float x, float y, float z) => FormattableString.Invariant($"class Item{number++} {{ dataType=\"Object\"; class PositionInfo {{ position[]={{{x},{y},{z}}}; }}; side=\"Empty\"; type=\"{type}\"; }};\n");

    private static void Composition(string folder, string name, string author, string items, string addons = "")
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "composition.sqe"), $"version=54;\ncenter[]={{100,5,200}};\nclass items\n{{\n{items}\n}};\n");
        File.WriteAllText(Path.Combine(folder, "header.sqe"), $"version=54;\nname=\"{name}\";\nauthor=\"{author}\";\nrequiredAddons[]={{{addons}}};\n");
    }

    /// <summary>
    /// The computer of <see cref="ModTests.Install"/> with a profile and two Workshop compositions, a project drive that has only
    /// the game's shed, and a terrain with three sheds, two of the mod's houses that are missing and a bunker of an encrypted DLC.
    /// </summary>
    private static (EditorSession Session, TerrainWorld World, FakeDialogs Dialogs, ProjectDrive Drive) Open(TempFolder t)
    {
        ModTests.Install(t);
        string steam = t.File("steam"), items = Path.Combine(steam, "steamapps", "workshop", "content", "107410");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common"));
        Directory.Move(t.File("game"), Path.Combine(steam, "steamapps", "common", "Arma 3"));
        Directory.CreateDirectory(items);
        Directory.Move(t.File("workshop/77"), Path.Combine(items, "77"));
        string sheds = Thing("Land_Shed", 0, 1.5f, 0) + Thing("Land_Shed", 10, 1.5f, 0);
        Composition(Path.Combine(items, "501"), "Farm", "Ann", sheds + Thing("Land_My_House", 20, 2, 0) + Thing("Land_My_House", 30, 2, 5) + Thing("Land_gm_wall", 5, 1, 5) + Thing("Land_Strange", 6, 1, 5), "\"A3_Structures\",\"My_Houses\",\"Strange_Addon\"");
        Composition(Path.Combine(items, "502"), "Village", "Bob", Thing("Land_My_House", 0, 2, 0));
        string profile = Path.Combine(t.File("docs"), "Arma 3 - Other Profiles", "Me", "compositions");
        Composition(Path.Combine(profile, "Sheds"), "Sheds", "Me", sheds);

        var drive = ModTests.Drive(t);
        File.WriteAllBytes(drive.Resolve(ModTests.Shed), Box(4, 3, 4));
        var w = ModTests.Island((ModTests.Shed, 3), (ModTests.House, 2), (ModTests.Bunker, 1));
        w.Models[0].BoundsMin = new(-2, 0, -2);
        w.Models[0].BoundsMax = new(2, 3, 2);
        w.Models[0].Center = new(0, 0, 0);
        w.Models[1].Problem = w.Models[2].Problem = "not found";
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = drive.Root;
        var dialogs = new FakeDialogs();
        var s = new EditorSession(settings) { Terrain = new LoadedTerrain(w, null, drive, []), Dialogs = dialogs, Arma = new ArmaLibrary(t.File("docs"), [steam], t.File("arma-cache")) };
        return (s, w, dialogs, drive);
    }

    private static void Click(Window view, Control c, int times = 1)
    {
        var at = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), view)!.Value;
        for (int i = 0; i < times; i++) { view.MouseDown(at, MouseButton.Left); view.MouseUp(at, MouseButton.Left); }
        HeadlessUi.Pump(3);
    }

    private static ListBoxItem Row<T>(Window view, string list, Func<T, bool> which) where T : class =>
        view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == list).GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.DataContext is T d && which(d));

    [Fact]
    public Task Compositions_are_listed_with_what_they_need_and_become_prefabs() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, _, dialogs, drive) = Open(t);
        dialogs.OnUnpack = _ => throw new InvalidOperationException("Nothing is missing that was asked for.");
        dialogs.OnCompositions = async form =>
        {
            var view = new CompositionsWindow { DataContext = form };
            view.Show();
            await form.Loaded;
            HeadlessUi.Pump(8);
            Assert.False(form.IsBusy);
            Assert.Equal(["Farm", "Sheds", "Village"], form.Rows.Select(r => r.Name)); // all from today: by name
            Assert.Equal([("Everything", "3"), ("Arma 3 profiles", "0"), ("Me", "1"), ("Steam", "0"), ("Workshop", "2")], form.Sources.Select(x => (x.Name, x.CountText)));

            // What the farm holds and lacks.
            Click(view, Row<CompositionRow>(view, "Table", r => r.Name == "Farm"));
            var farm = form.Selected!;
            Assert.Equal(("2 of 6", true, "My mod +1", true), (farm.CountText, farm.IsFew, farm.NeedText, farm.CanImport));
            Assert.Equal([("2", "will be imported"), ("2", "models are not on the project drive"), ("2", "mods are missing or encrypted")], form.Counts.Select(c => (c.Count, c.Text)));
            Assert.Equal([("2", "Arma 3 and its DLCs", "", false), ("2", "My mod", "not on the project drive", true), ("1", "Global Mobilization", "encrypted, cannot be read", false), ("1", "Strange_Addon", "not installed", false)],
                form.MadeWith.Select(m => (m.Count, m.Name, m.Gap, m.Add)));
            Assert.StartsWith("by Ann", form.AboutText);
            form.OpenPlaceCommand.Execute(null);
            Assert.Equal("https://steamcommunity.com/sharedfiles/filedetails/?id=501", dialogs.PageOpened);

            // Looking for something: by a mod's name, only complete ones, only one place.
            form.Search = "my MOD";
            Assert.Equal(["Farm", "Village"], form.Rows.Select(r => r.Name));
            form.Search = "";
            form.ShowCommand.Execute(CompositionFilter.Complete);
            Assert.Equal("Sheds", Assert.Single(form.Rows).Name);
            form.ShowCommand.Execute(CompositionFilter.All);
            Click(view, Row<CompositionSource>(view, "SourceList", x => x.Name == "Workshop"));
            Assert.Equal(["Farm", "Village"], form.Rows.Select(r => r.Name));
            form.SortCommand.Execute(CompositionOrder.Name);
            form.SortCommand.Execute(CompositionOrder.Name);
            Assert.Equal(["Village", "Farm"], form.Rows.Select(r => r.Name));
            Click(view, Row<CompositionSource>(view, "SourceList", x => x.Name == "Me"));
            form.OpenPlaceCommand.Execute(null);
            Assert.EndsWith(@"Sheds\composition.sqe", dialogs.FolderShown);
            Click(view, Row<CompositionSource>(view, "SourceList", x => x.Name == "Everything"));

            // Ticking with the box, a double click, the space bar and all at once.
            Assert.False(form.ImportCommand.CanExecute(null));
            var row = Row<CompositionRow>(view, "Table", r => r.Name == "Sheds");
            Click(view, row.GetVisualDescendants().OfType<CheckBox>().Single());
            Assert.Equal("1 ticked, 2 objects", form.TickedText);
            Assert.Null(form.AllTicked);
            view.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            HeadlessUi.Pump(2);
            Click(view, view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "TickAll"));
            Assert.All(form.Rows, r => Assert.True(r.IsTicked));
            Assert.Equal("3 ticked, 4 objects, 3 more with their mods", form.TickedText);
            Assert.Contains("other people", form.NoteText);
            EditorWindowTests.Shot(view, "compositions-small.png");
            Click(view, view.GetVisualDescendants().OfType<CheckBox>().Single(c => c.Name == "TickAll"));
            Assert.All(form.Rows, r => Assert.False(r.IsTicked));

            form.Rows.Single(r => r.Name == "Sheds").IsTicked = true;
            Assert.Equal("Import as prefab", form.ImportText);
            await form.ImportCommand.ExecuteAsync(null);
            Assert.Equal("Sheds is in Assets \u203a Prefabs now.", form.NoteText);
            Assert.True(form.Rows.Single(r => r.Name == "Sheds").IsImported);
            form.ShowCommand.Execute(CompositionFilter.New);
            Assert.DoesNotContain(form.Rows, r => r.Name == "Sheds");
            view.Close();
        };
        await s.AskCompositionsAsync();
        var made = Assert.Single(s.Prefabs.All);
        Assert.Equal(("Sheds", "Me", "Sheds", 2), (made.Name, made.Prefab.Author, made.Prefab.Composition, made.Prefab.Items.Count));
        Assert.All(made.Prefab.Items, i => Assert.Equal(0, i.Height, 2)); // the zero point of these boxes is on the ground
        Assert.DoesNotContain(drive.Files(), f => f.StartsWith("my"));
    });

    [Fact]
    public Task Importing_asks_whether_to_add_the_mods_and_the_terrain_gets_its_missing_models() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w, dialogs, drive) = Open(t);
        int asked = 0, arrived = 0;
        s.ModelsArrived += () => arrived++;
        var answers = new Queue<Func<UnpackViewModel, Task>>();
        dialogs.OnUnpack = async form =>
        {
            asked++;
            var view = new UnpackWindow { DataContext = form };
            bool closed = false;
            view.Closed += (_, _) => closed = true;
            view.Show();
            await form.Planned;
            HeadlessUi.Pump(5);
            var mod = Assert.Single(form.Rows);
            Assert.Equal("My mod", mod.Name);
            EditorWindowTests.Shot(view, "unpack-window.png");
            await answers.Dequeue()(form);
            HeadlessUi.Pump(3);
            Assert.True(closed);
        };
        dialogs.OnCompositions = async form =>
        {
            await form.Loaded;
            var farm = form.Rows.Single(r => r.Name == "Farm");
            form.Selected = farm;
            farm.IsTicked = true;

            // Never mind: nothing happens at all.
            answers.Enqueue(f => { Assert.Equal(("Add and import", "Import without"), (f.AddText, f.SkipText)); f.CancelCommand.Execute(null); return Task.CompletedTask; });
            await form.ImportCommand.ExecuteAsync(null);
            Assert.Empty(s.Prefabs.All);
            Assert.True(farm.IsTicked);

            // Without: only what can be used.
            answers.Enqueue(f => { f.SkipCommand.Execute(null); return Task.CompletedTask; });
            await form.ImportCommand.ExecuteAsync(null);
            Assert.Equal(2, Assert.Single(s.Prefabs.All).Prefab.Items.Count);

            // With: the files come, everything is counted anew, and the prefab from before is replaced.
            s.Prefabs.Rename(s.Prefabs.All[0], "My farm");
            farm.IsTicked = true;
            Assert.Equal("1 already a prefab, will be replaced", form.NoteText);
            answers.Enqueue(async f =>
            {
                f.Rows[0].IsTicked = false;
                Assert.False(f.AddCommand.CanExecute(null));
                f.Rows[0].IsTicked = true;
                await f.AddCommand.ExecuteAsync(null);
            });
            await form.ImportCommand.ExecuteAsync(null);
            var made = Assert.Single(s.Prefabs.All);
            Assert.Equal(("My farm", 4, 501ul), (made.Name, made.Prefab.Items.Count, made.Prefab.WorkshopId));
            Assert.Equal("4 of 6", farm.CountText);
            Assert.DoesNotContain(form.MadeWith, m => m.Add);

            // Now there is nothing to ask about.
            form.Rows.Single(r => r.Name == "Village").IsTicked = true;
            await form.ImportCommand.ExecuteAsync(null);
        };
        await s.AskCompositionsAsync();
        Assert.Equal((3, 1), (asked, arrived));
        Assert.Equal(["My farm", "Village"], s.Prefabs.All.Select(p => p.Name));
        Assert.True(drive.Exists(@"my\houses\data\wall_co.paa"));
        Assert.False(drive.Exists(@"my\houses\unused.p3d")); // only what was needed

        // The two houses of the terrain that were missing have their size now.
        Assert.Null(w.Models[1].Problem);
        Assert.Equal(8, w.Models[1].BoundsMax!.Value.X - w.Models[1].BoundsMin!.Value.X, 3);
        Assert.Contains("missing are there now", string.Join("\n", s.Log.Select(l => l.Text)));
        Assert.False(s.IsDirty); // the terrain itself did not change
    });

    [Fact]
    public Task A_mod_can_be_added_from_its_row_whole_and_stopped() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, _, dialogs, drive) = Open(t);
        dialogs.OnCompositions = async form =>
        {
            var view = new CompositionsWindow { DataContext = form };
            view.Show();
            await form.Loaded;
            form.Selected = form.Rows.Single(r => r.Name == "Village");
            HeadlessUi.Pump(8);
            Assert.Equal(("0 of 1", true), (form.Selected.CountText, form.Selected.CanImport)); // once the mod is there
            Assert.Equal("Nothing in it can be shown", form.NoPictureText);
            dialogs.OnUnpack = async f =>
            {
                await f.Planned;
                Assert.Equal(("Add", false), (f.AddText, f.CanSkip));
                var needed = f.SumText;
                f.Whole = true;
                Assert.NotEqual(needed, f.SumText);
                await f.AddCommand.ExecuteAsync(null);
                Assert.Equal(UnpackOutcome.Done, f.Outcome);
            };
            var add = view.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "Mods").GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Command == form.AddModCommand);
            Click(view, add);
            await HeadlessUi.Until(() => form.Selected.CountText == "1");
            view.Close();
        };
        await s.AskCompositionsAsync();
        Assert.True(drive.Exists(@"my\houses\unused.p3d"));
        Assert.True(drive.Exists(@"my\mats\config.bin"));

        // No question when nothing installed has the files, or there is nothing to add.
        dialogs.OnUnpack = _ => throw new InvalidOperationException();
        var classes = await s.Arma.LoadAsync(stop: TestContext.Current.CancellationToken);
        Assert.Equal(UnpackOutcome.Nothing, await s.AskUnpackAsync(classes, [ModTests.Bunker, @"nowhere\x.p3d"]));
        Assert.Equal(UnpackOutcome.Nothing, await s.AskUnpackAsync(classes, []));
    });

    [Fact]
    public Task A_folder_with_compositions_is_added_and_remembered() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, _, dialogs, _) = Open(t);
        Composition(Path.Combine(t.File("download"), "pack", "one"), "Downloaded", "Eve", Thing("Land_Shed", 0, 1.5f, 0));
        Directory.CreateDirectory(t.File("empty"));
        using (var form = new CompositionsViewModel(s))
        {
            await form.Loaded;
            dialogs.Answers.Enqueue(t.File("empty"));
            await form.AddFolderCommand.ExecuteAsync(null);
            Assert.StartsWith("There are no compositions", form.NoteText);
            dialogs.Answers.Enqueue(t.File("download"));
            await form.AddFolderCommand.ExecuteAsync(null);
            Assert.Equal(("download", "Downloaded"), (form.Source!.Name, Assert.Single(form.Rows).Name));
        }
        Assert.Equal([t.File("download")], AppSettings.Load(s.Settings.FilePath).CompositionFolders);
        using var again = new CompositionsViewModel(s);
        await again.Loaded;
        Assert.Contains(again.Rows, r => r.Name == "Downloaded");
    });

    [Fact]
    public void An_import_never_takes_the_place_of_ones_own_prefab()
    {
        using var t = new TempFolder();
        var store = new PrefabStore(t.File("prefabs"));
        Prefab Made(string name, int items, string? author = "Ann", ulong? id = null) => new() { Name = name, Author = author, WorkshopId = id, Composition = name, Items = Enumerable.Range(0, items).Select(i => new PrefabItem { Model = ModTests.Shed, X = i }).ToList() };
        store.Save(new Prefab { Name = "Camp", Items = { new PrefabItem { Model = ModTests.Shed } } });
        Assert.Equal(["Camp 2", "Camp 3", "Tower"], store.Import([Made("Camp", 2), Made("Camp", 3, id: 7), Made("Tower", 4)]).Select(p => p.Name));
        Assert.Single(store.Find("Camp")!.Prefab.Items);

        // Again: each takes its own place, also under a new name; two that cannot be told apart both stay.
        store.Rename(store.Find("Camp 3")!, "Mine");
        Assert.Equal(["Camp 2", "Mine"], store.Import([Made("Camp", 5), Made("Camp", 6, id: 7)]).Select(p => p.Name));
        Assert.Equal((5, 6, 4), (store.Find("Camp 2")!.Prefab.Items.Count, store.Find("Mine")!.Prefab.Items.Count, store.All.Count));
        Assert.Equal(["Tower", "Tower 2"], store.Import([Made("Tower", 1), Made("Tower", 2)]).Select(p => p.Name));
    }

    [Fact]
    public Task The_overview_tells_what_players_and_config_need() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w, dialogs, drive) = Open(t);
        var window = new MainWindow { Width = 1600, Height = 940 };
        var main = new MainWindowViewModel(s, dialogs);
        window.DataContext = main;
        window.Show();
        HeadlessUi.Pump(10);
        var config = File.ReadAllBytes(drive.Resolve(@"z\me\addons\island\config.cpp"));
        bool closed = false;
        dialogs.OnUsedContent = async form =>
        {
            var view = new UsedContentWindow { DataContext = form };
            view.Closed += (_, _) => closed = true;
            view.Show();
            await form.Loaded;
            HeadlessUi.Pump(5);
            Assert.Equal("Players need 1 mod and 1 DLC besides the terrain.", form.Summary);
            Assert.Equal(["Mods and DLCs", "My mod", "Global Mobilization", "Part of every Arma 3 installation", "Arma 3"], form.Rows.Select(r => r.Name));
            Assert.Equal(("My mod", "Workshop", "2", "3 files not on the project drive"), (form.Selected!.Name, form.Selected.KindText, form.Selected.ObjectsText, form.Selected.StateText));
            Assert.Equal([("My_Houses", false), ("My_Mats", true)], form.Addons.Select(a => (a.Name, a.IsThere)).Order());
            Assert.Equal("config.cpp lacks 2 addons. With them the line reads:", form.ConfigText);
            await form.CopyLineCommand.ExecuteAsync(null);
            Assert.Equal("requiredAddons[] = { \"A3_Structures\", \"My_Mats\", \"My_Houses\", \"gm_structures\" };", dialogs.Copied);
            await form.CopyModsCommand.ExecuteAsync(null);
            Assert.Contains("?id=77", dialogs.Copied);
            form.OpenPageCommand.Execute(null);
            Assert.EndsWith("?id=77", dialogs.PageOpened);
            EditorWindowTests.Shot(view, "used-content-small.png");

            // The missing files are added from here.
            dialogs.OnUnpack = async f => { await f.Planned; await f.AddCommand.ExecuteAsync(null); };
            Assert.True(form.CanAdd);
            await form.AddCommand.ExecuteAsync(null);
            Assert.Equal(("My mod", "not in config.cpp", false), (form.Selected!.Name, form.Selected.StateText, form.CanAdd));

            // An encrypted DLC: its models cannot come, its addon's name is a guess.
            Click(view, Row<UsedRow>(view, "Table", r => r.Name == "Global Mobilization"));
            Assert.Equal((false, true, "Creator DLC: players need to own it"), (form.CanAdd, Assert.Single(form.Addons).IsGuess, form.AboutText));
            Assert.Contains("encrypted", form.LackText);

            Click(view, Row<UsedRow>(view, "Table", r => r.Name == "My mod"));
            form.SelectObjectsCommand.Execute(null);
        };
        await main.ShowUsedContentCommand.ExecuteAsync(null);
        Assert.True(closed);
        Assert.Equal([3, 4], s.Selection);
        Assert.Equal(config, File.ReadAllBytes(drive.Resolve(@"z\me\addons\island\config.cpp"))); // only read

        // Without mods it says so, and there is nothing to copy.
        for (int k = 3; k < 6; k++) { var o = w.Objects[k]; o.Deleted = true; w.Objects[k] = o; }
        File.Delete(drive.Resolve(@"z\me\addons\island\data\gdt\layers.cfg"));
        using (var form = new UsedContentViewModel(s))
        {
            await form.Loaded;
            Assert.StartsWith("Everything comes from Arma 3 itself", form.Summary);
            Assert.Equal((true, false, false), (form.IsConfigFine, form.HasConfigLine, form.CopyModsCommand.CanExecute(null)));
        }
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        window.Close();
    });

    [Fact]
    public Task The_menus_open_the_windows() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, _, dialogs, _) = Open(t);
        var window = new MainWindow { Width = 1600, Height = 940 };
        var main = new MainWindowViewModel(s, dialogs);
        window.DataContext = main;
        window.Show();
        HeadlessUi.Pump(10);
        int opened = 0;
        dialogs.OnCompositions = async form => { opened++; await form.Loaded; };
        await main.ImportCompositionsCommand.ExecuteAsync(null);
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        Assert.False(assets.IsPrefabs);
        assets.SourceIndex = 1;
        HeadlessUi.Pump(5);
        Assert.Contains("import compositions", assets.NothingText);
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Command == assets.ImportCompositionsCommand);
        Click(window, button);
        await HeadlessUi.Until(() => opened == 2);
        EditorWindowTests.Shot(window, "assets-prefabs-empty.png");

        // The real windows, on top of the editor.
        using var form = new UsedContentViewModel(s);
        var shown = window.UsedContentAsync(form);
        HeadlessUi.Pump(3);
        window.OwnedWindows.Single().Close();
        await shown;
        using var list = new CompositionsViewModel(s);
        shown = window.CompositionsAsync(list);
        await list.Loaded;
        HeadlessUi.Pump(3);
        using var ask = new UnpackViewModel(await s.Arma.LoadAsync(), [ModTests.House], s.Drive!, null, "import");
        var asking = window.UnpackAsync(ask);
        await ask.Planned;
        HeadlessUi.Pump(3);
        Assert.IsType<CompositionsWindow>(Assert.Single(window.OwnedWindows));
        var question = Assert.IsType<UnpackWindow>(Assert.Single(window.OwnedWindows[0].OwnedWindows)); // in front of the list, not behind it
        question.Close();
        await asking;
        Assert.Equal(UnpackOutcome.Cancelled, ask.Outcome);
        window.OwnedWindows.Single().Close();
        await shown;
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        window.Close();
    });

    /// <summary>Pictures of the windows with what is on this computer, only when they are asked for. Reads the project drive; nothing is written to it.</summary>
    [Fact]
    public Task Pictures_of_the_windows_with_real_compositions() => HeadlessUi.Run(async () =>
    {
        var library = new ArmaLibrary();
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is null || !Directory.Exists(@"E:\PDrive\a3") || !library.HasGame) Assert.Skip("No pictures asked for, or no game here.");
        using var t = new TempFolder();
        var w = ModTests.Island((@"a3\structures_f\households\house_big01\i_house_big_01_v1_f.p3d", 40), (@"ca\structures\house\housev2\housev2_04_interier.p3d", 12), (@"gm\structures_gm\gm_structures_euro_60\gm_x.p3d", 3));
        var dialogs = new FakeDialogs();
        var s = new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(w, null, new ProjectDrive(@"E:\PDrive"), []), Dialogs = dialogs, Arma = library };
        dialogs.OnUnpack = async f =>
        {
            var view = new UnpackWindow { DataContext = f };
            view.Show();
            await f.Planned;
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(view, "real-unpack.png");
            f.CancelCommand.Execute(null);
        };
        dialogs.OnCompositions = async form =>
        {
            var view = new CompositionsWindow { DataContext = form };
            view.Show();
            HeadlessUi.Pump(3);
            EditorWindowTests.Shot(view, "real-compositions-busy.png");
            await form.Loaded;
            HeadlessUi.Pump(8);
            form.Selected = form.Rows.First(r => r.NeedText.StartsWith("CUP", StringComparison.Ordinal) && !r.IsFew);
            form.Selected.IsTicked = form.Rows[2].IsTicked = true;
            await HeadlessUi.Until(() => form.Picture is not null || form.NoPictureText.StartsWith("Nothing", StringComparison.Ordinal));
            HeadlessUi.Pump(8);
            EditorWindowTests.Shot(view, "real-compositions.png");
            await form.ImportCommand.ExecuteAsync(null);
            view.Close();
        };
        await s.AskCompositionsAsync();
        dialogs.OnUsedContent = async form =>
        {
            var view = new UsedContentWindow { DataContext = form };
            view.Show();
            await form.Loaded;
            HeadlessUi.Pump(8);
            EditorWindowTests.Shot(view, "real-used.png");
            view.Close();
        };
        await s.ShowUsedContentAsync();
        Assert.Empty(s.Prefabs.All);
    });

    [Fact]
    public void An_object_belongs_to_the_mod_that_has_its_model()
    {
        using var t = new TempFolder();
        Pbo(Path.Combine(t.File("a"), "addons", "chairs.pbo"), @"chairs", [("chair.p3d", [1]), ("config.bin", Config("Chairs", Class("House")))]);
        File.WriteAllText(Path.Combine(t.File("a"), "mod.cpp"), "name = \"Chairs\";\n");
        Pbo(Path.Combine(t.File("b"), "addons", "sit.pbo"), @"sit", [("config.bin", Config("Sit", Class("House"), Class("Land_Chair", "House", @"\chairs\chair.p3d")))]);
        File.WriteAllText(Path.Combine(t.File("b"), "mod.cpp"), "name = \"Sitting\";\n");
        var g = GameClasses.Load(null, [(1ul, t.File("a")), (2ul, t.File("b"))], null, stop: TestContext.Current.CancellationToken);
        Assert.Equal("Sitting", g.Find("Land_Chair")!.Source.Name);
        Composition(t.File("c"), "Chairs", "Ann", Thing("Land_Chair", 0, 0, 0));
        var report = new CompositionReport(DiGii.TerrainStudio.Formats.Compositions.Composition.Read(t.File("c")), g, _ => false);
        Assert.Equal(new CompositionNeed("Chairs", 1, false, 1, 0, true, 1), Assert.Single(report.Needs));
        Assert.Equal([@"chairs\chair.p3d"], report.ModelsNotOnDrive("Chairs"));
    }

    [Theory]
    [InlineData("EdSubcat_Military", "Military"), InlineData("EdSubcat_Residential_Village", "Residential Village"), InlineData("EdSubcat_Default", ""), InlineData("gm_edsubcat_wall_euro_80", ""), InlineData("", "")]
    public void Categories_read_like_words(string category, string shown) => Assert.Equal(shown, CompositionsViewModel.CategoryText(category));

    [Fact]
    public void The_Contact_expansion_is_no_part_every_player_has()
    {
        using var t = new TempFolder();
        string game = t.File("game");
        Pbo(Path.Combine(game, "Enoch", "Addons", "props.pbo"), @"a3\props_f_enoch", [("a.p3d", [1]), ("config.bin", Config("A3_Props_F_Enoch"))]);
        Pbo(Path.Combine(game, "Contact", "Addons", "alien.pbo"), @"a3\props_f_contact", [("b.p3d", [1]), ("config.bin", Config("A3_Props_F_Contact"))]);
        var g = GameClasses.Load(game, [], null, stop: TestContext.Current.CancellationToken);
        var u = new UsedContent(ModTests.Island((@"a3\props_f_enoch\a.p3d", 5), (@"a3\props_f_contact\b.p3d", 1)), g, new ProjectDrive(t.File("P")), TestContext.Current.CancellationToken);
        Assert.Equal([(ArmaMod.ContactExpansion, false, true), ("Contact", true, false)], u.Sources.Select(x => (x.Name, x.IsGame, x.IsExpansion)));
        Assert.Equal(["A3_Props_F_Contact"], u.NotRequired);
        Assert.Contains("launcher", u.ModList());
    }
}
