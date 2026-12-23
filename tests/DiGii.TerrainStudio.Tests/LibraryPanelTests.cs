using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Template libraries in the editor: the commands, the Assets panel, the Inspector and placing.</summary>
public class LibraryPanelTests
{
    private const string Houses = @"my\houses\";

    /// <summary>A drive with five box models; three houses and a wall stand on the terrain, the wall's file is missing.</summary>
    private static (EditorSession Session, TerrainWorld World, FakeDialogs Dialogs) Open(TempFolder t, bool slope = false)
    {
        var root = t.File("drive");
        foreach (var (name, size) in new[] { ("house_a", 8f), ("house_b", 10), ("shed", 4), (@"more\barn", 14), (@"more\silo", 5) })
        {
            var file = Path.Combine(root, Houses + name + ".p3d");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, TestAddons.Box(size, 4, size + 2));
        }
        var drive = new ProjectDrive(root);
        var w = new TerrainWorld("Libs", new HeightField(256, 256, 10, Enumerable.Range(0, 256 * 256).Select(i => slope ? i % 256 * 2f : 5f).ToArray()));
        foreach (var path in new[] { "house_a", "house_b", "gone" }) ModelBoundsReader.Read(w.Models[w.Models.GetOrAdd(Houses + path + ".p3d")], drive);
        foreach (int model in new[] { 0, 0, 1, 2 }) w.Objects.Add(new WorldObject(w.Objects.Count + 1, model, Matrix4x4.CreateTranslation(1000 + 30 * w.Objects.Count, 5, 1000)));
        var dialogs = new FakeDialogs();
        return (new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(w, null, drive, []), Dialogs = dialogs }, w, dialogs);
    }

    private static string[] Names(TemplateLibrary l) => l.Templates.Select(t => t.Name).ToArray();

    [Fact]
    public Task Libraries_are_made_filled_changed_and_undone() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w, d) = Open(t);
        d.TextAnswers.Enqueue("my houses");
        var lib = (await s.NewLibraryAsync())!;
        d.TextAnswers.Enqueue("My Houses");
        Assert.Null(await s.NewLibraryAsync()); // taken

        Assert.Equal(2, await s.AddToLibraryAsync(lib, [(Houses + "house_a.p3d", null), (Houses + "gone.p3d", null), (Houses + "house_a.p3d", null)]));
        Assert.Equal(["house_a", "gone"], Names(w.Libraries[0]));
        var a = w.Libraries[0].Templates[0];
        Assert.Equal((Houses + "house_a.p3d", 5f, 0.8f, 1), (a.File, a.BBRadius, a.BBHScale, a.AutoCenter));
        Assert.Equal((new Vector3(-4, 0, -5), new Vector3(4, 4, 5), new Vector3(0, 2, 0)), (a.BoundingMin, a.BoundingMax, a.BoundingCenter));
        Assert.Null(w.Libraries[0].Templates[1].KnownCenter);
        Assert.Contains("could not be read", s.LastMessage);
        Assert.Equal(0, await s.AddToLibraryAsync(lib, [(Houses + "house_a.p3d", null)]));

        // Changed: what is selected follows, also when it is renamed, undone and done again.
        s.SelectTemplates(w.Libraries[0], [a]);
        s.ChangeTemplates(lib, [a], "Scale of house_a", x => x with { Scale = 1.5f });
        Assert.Equal(1.5f, s.SelectedTemplates.Single().Scale);
        Assert.False(s.RenameTemplate(lib, s.SelectedTemplates[0], "GONE"));
        Assert.False(s.RenameTemplate(lib, s.SelectedTemplates[0], "a;b"));
        Assert.True(s.RenameTemplate(lib, s.SelectedTemplates[0], "villa"));
        Assert.Equal(("villa", TemplateHash.Of("villa")), (s.SelectedTemplates.Single().Name, s.SelectedTemplates[0].Hash));
        var copy = s.DuplicateTemplates(lib, s.SelectedTemplates);
        Assert.Equal(["villa", "villa_2", "gone"], Names(w.Libraries[0]));
        Assert.Equal(1.5f, copy.Single().Scale);
        s.DeleteTemplates(lib, [s.SelectedTemplates[0]]);
        Assert.Equal(["villa_2", "gone"], Names(w.Libraries[0]));
        s.Undo();
        s.Undo();
        s.Undo();
        Assert.Equal(["house_a", "gone"], Names(w.Libraries[0]));
        Assert.True(s.IsDirty);

        // Not placed: only what stands nowhere goes.
        await s.AddToLibraryAsync(lib, [(Houses + "shed.p3d", null), (Houses + "house_b.p3d", null)]);
        s.DeleteNotPlaced(lib);
        Assert.Equal(["house_a", "gone", "house_b"], Names(w.Libraries[0]));

        s.RemoveLibrary(lib);
        Assert.Empty(w.Libraries);
        Assert.Contains("Ctrl+Z", s.LastMessage);
        s.Undo();
        Assert.Equal("my houses", w.Libraries.Single().Name);
        while (s.CanUndo) s.Undo();
        Assert.Empty(w.Libraries);
        Assert.Equal(4, w.LiveObjectCount);
    });

    [Fact]
    public Task A_folder_becomes_a_library_and_a_missing_model_is_resolved() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w, d) = Open(t);
        d.Answers.Enqueue(t.File(@"drive\my\houses"));
        await s.AddModelFolderAsync(null);
        var lib = Assert.Single(w.Libraries);
        Assert.Equal("houses", lib.Name);
        Assert.Equal(["house_a", "house_b", "barn", "silo", "shed"], Names(lib));
        Assert.Equal(Houses + @"more\barn.p3d", lib.Templates[2].File);
        Directory.CreateDirectory(t.File("elsewhere"));
        d.Answers.Enqueue(t.File("elsewhere"));
        await s.AddModelFolderAsync(lib);
        Assert.Contains("not a folder of the project drive", s.LastMessage);

        // "gone" gets a model that is there, and its object follows.
        await s.AddToLibraryAsync(lib, [(Houses + "gone.p3d", null)]);
        lib = w.Libraries[0];
        Assert.Equal(Houses + "gone.p3d", Assert.Single(await s.MissingModelsAsync(lib)));
        d.Answers.Enqueue(t.File(@"drive\my\houses\more\silo.p3d"));
        d.ConfirmAnswers.Enqueue(true);
        await s.PickModelAsync(lib, lib.Find("gone")!);
        var solved = w.Libraries[0].Find("gone")!;
        Assert.Equal((Houses + @"more\silo.p3d", 3.5f), (solved.ModelPath, solved.BBRadius));
        Assert.StartsWith("1 object on the terrain has the old model gone.p3d", d.Confirmed);
        Assert.Equal(solved.ModelPath, w.Models[w.Objects[3].ModelIndex].Path);
        Assert.Empty(await s.MissingModelsAsync(w.Libraries[0]));
    });

    [Fact]
    public Task Tml_files_are_loaded_and_saved_only_when_asked() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w, d) = Open(t);
        string first = t.File("first.tml"), second = t.File("second.tml");
        TemplateLibrary One(string name, params string[] of) { var l = new TemplateLibrary { Name = name }; l.Templates.AddRange(of.Select(n => LibraryTests.Template(n, Houses + n + ".p3d"))); return l; }
        TmlFile.Save(One("first", "house_a", "shed"), first);
        TmlFile.Save(One("second", "house_b"), second);
        var original = File.ReadAllBytes(first);

        d.Answers.Enqueue(first + "|" + second);
        await s.LoadLibrariesAsync();
        Assert.Equal(["first", "second"], w.Libraries.Select(l => l.Name));
        Assert.Equal("Load 2 libraries", s.History!.UndoName);
        d.Answers.Enqueue(first);
        await s.LoadLibrariesAsync();
        Assert.Contains("loaded already", s.LastMessage);
        Assert.Equal(2, w.Libraries.Count);

        // Changing leaves the file alone; saving asks when Terrain Builder would lose a template that is in use.
        var lib = w.Libraries[0];
        s.RenameTemplate(lib, lib.Templates[0], "villa");
        Assert.Equal(original, File.ReadAllBytes(first));
        Assert.True(LibraryStore.IsChanged(w, w.Libraries[0]));
        d.ConfirmAnswers.Enqueue(false);
        Assert.False(await s.SaveLibraryAsync(lib));
        Assert.Contains("house_a", d.Confirmed);
        Assert.Equal(original, File.ReadAllBytes(first));
        d.ConfirmAnswers.Enqueue(true);
        Assert.True(await s.SaveLibraryAsync(lib));
        Assert.Equal(["villa", "shed"], Names(TmlFile.Load(first)));
        Assert.Equal(original, File.ReadAllBytes(Directory.GetFiles(t.File("backups"), "first_*.tml").Single()));
        Assert.False(LibraryStore.IsChanged(w, w.Libraries[0]));

        // Terrain Builder saved the file in between.
        TmlFile.Save(One("first", "villa", "shed", "house_b"), first);
        s.DeleteTemplates(lib, [w.Libraries[0].Templates[1]]);
        d.ConfirmAnswers.Enqueue(false);
        Assert.False(await s.SaveLibraryAsync(lib));
        Assert.Contains("Another program changed first.tml", d.Confirmed);
        d.Answers.Enqueue(first);
        d.ConfirmAnswers.Enqueue(true); // drop what was changed here
        await s.LoadLibrariesAsync();
        Assert.Equal(["villa", "shed", "house_b"], Names(w.Libraries[0]));
        s.Undo();
        Assert.Equal(["villa"], Names(w.Libraries[0]));

        // Saved elsewhere, the library belongs to the new file, whatever is undone after.
        d.Answers.Enqueue(second);
        Assert.False(await s.SaveLibraryAsync(lib, elsewhere: true));
        Assert.Contains("the file of the library second", s.LastMessage);
        d.Answers.Enqueue(t.File("third.tml"));
        Assert.True(await s.SaveLibraryAsync(lib, elsewhere: true));
        s.Undo();
        Assert.Equal(t.File("third.tml"), w.Libraries[0].Path);
        Assert.True(LibraryStore.IsChanged(w, w.Libraries[0]));

        // All of it survives the project.
        Assert.True(await s.SaveAsync(t.File("p.dtsproj")));
        var back = Formats.Project.ProjectFile.Load(t.File("p.dtsproj")).World;
        Assert.Equal(["villa", "shed"], Names(back.Libraries[0]));
        Assert.True(LibraryStore.IsChanged(back, back.Libraries[0]));
        Assert.False(LibraryStore.IsChanged(back, back.Libraries[1]));
    });

    [Fact]
    public Task Placing_a_template_uses_its_random_ranges_and_its_slope() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, w, _) = Open(t, slope: true);
        var plain = LibraryTests.Template("house_a", Houses + "house_a.p3d");
        List<(double Heading, double Pitch, double Roll, double Scale)> Place(ObjectTemplate template, int times)
        {
            var angles = new List<(double Heading, double Pitch, double Roll, double Scale)>();
            for (int i = 0; i < times; i++)
            {
                s.DraggedAsset = (template.ModelPath, template);
                Assert.True(s.PlaceAt(new Vector3(700 + i, 0, 700)));
                s.EndPlacing();
                s.DraggedAsset = null;
                angles.Add(ObjectRotation.Angles(w.Objects[^1].Transform));
            }
            return angles;
        }
        Assert.All(Place(plain, 3), a => Assert.Equal((0d, 0d, 0d, 1d), (Math.Round(a.Heading) % 360, Math.Round(a.Pitch, 2), Math.Round(a.Roll, 2), Math.Round(a.Scale, 3))));

        var random = Place(plain with { Scale = 2, ScaleRandMin = -0.5f, ScaleRandMax = 0.25f, YawRandMin = 10, YawRandMax = 50, PitchRandMin = -3, PitchRandMax = -1, RollRandMin = 2, RollRandMax = 4 }, 40);
        Assert.All(random, a =>
        {
            Assert.InRange(a.Scale, 1.499, 2.251);
            Assert.InRange(a.Heading, 9.9, 50.1);
            Assert.InRange(a.Pitch, -3.01, -0.99);
            Assert.InRange(a.Roll, 1.99, 4.01);
        });
        Assert.True(random.Max(a => a.Scale) - random.Min(a => a.Scale) > 0.3);
        Assert.True(random.Max(a => a.Heading) - random.Min(a => a.Heading) > 15);

        // The ground falls 2 m over 10 m to the west.
        var laid = Place(plain with { Placement = ObjectTemplate.OnSlope }, 1)[0];
        Assert.Equal(Math.Atan(0.2) * 180 / Math.PI, Math.Abs(laid.Roll), 1);
        Assert.False(s.TiltWithSlope);
    });

    [Fact]
    public Task The_panel_and_the_inspector_edit_templates() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w, dialogs) = Open(t);
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<AssetsView>().First();
        var assets = (AssetsViewModel)view.DataContext!;
        var inspector = window.GetVisualDescendants().OfType<InspectorView>().First();
        var shown = (InspectorViewModel)inspector.DataContext!;

        Point Middle(Control c) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;
        ListBoxItem Tile(string name) => view.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.IsEffectivelyVisible && (i.DataContext as AssetItem)?.Name == name);
        ListBoxItem Row(string name) => view.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.DataContext as AssetSource)?.Name == name);
        void Click(Control c, MouseButton button = MouseButton.Left, RawInputModifiers keys = RawInputModifiers.None)
        {
            window.MouseDown(Middle(c), button, keys);
            window.MouseUp(Middle(c), button, keys);
            HeadlessUi.Pump(3);
        }
        string[] Menu(Control c)
        {
            Click(c, MouseButton.Right);
            return view.Menu!.Items.OfType<MenuItem>().Select(i => (string)i.Header!).ToArray();
        }
        void Choose(string header)
        {
            var item = view.Menu!.Items.OfType<MenuItem>().Single(i => (string)i.Header! == header);
            Assert.True(item.IsEnabled);
            item.Command!.Execute(item.CommandParameter);
            view.Menu.Hide();
            HeadlessUi.Pump(5);
        }

        // Two models in use go into a new library by the menu.
        Click(Tile("house_a"));
        Click(Tile("house_b"), keys: RawInputModifiers.Control);
        Assert.Equal(["Add to the object brush", "Add to library", "Replace the one placed…"], Menu(Tile("house_b")));
        view.Menu!.Hide();
        Assert.Equal(2, assets.Picked.Count); // the right click kept both
        dialogs.TextAnswers.Enqueue("my_houses");
        await assets.AddToLibraryAsync(null, assets.Items.Single(i => i.Name == "house_b"));
        await s.AddToLibraryAsync(w.Libraries[0], [(Houses + "gone.p3d", null), (Houses + "shed.p3d", null)]);
        HeadlessUi.Pump(10);
        Assert.True(assets.IsLibrary);
        Assert.Equal(["house_a", "house_b", "gone", "shed"], assets.Items.Select(i => i.Name));
        await HeadlessUi.Until(() => assets.Items.Single(i => i.Name == "gone").IsMissing);
        Assert.True(assets.CanSaveLibrary);
        Assert.Contains("Not saved to a .tml file yet", assets.Sources[2].Tip);

        // One template in the Inspector, then two at once.
        Click(Tile("house_a"));
        Assert.True(shown.HasTemplate && shown.Template.IsOne && !shown.HasNothing && !shown.ShowModel);
        Assert.Equal(("house_a", "Template in my_houses", "2", "1"), (shown.Heading, shown.Template.LibraryText, shown.Template.PlacedText, shown.Template.Scale));
        shown.Template.Scale = "1,25";
        shown.Template.TurnTo = "180";
        shown.Template.TurnFrom = "-180";
        shown.Template.SizeFrom = "0.2"; // pushes the other end along
        shown.Template.FollowsSlope = true;
        shown.Template.Fill = "#0080ff";
        shown.Template.Outline = "nonsense";
        var a = w.Libraries[0].Templates[0];
        Assert.Equal((1.25f, -180f, 180f, 0.2f, 0.2f, "slopelandcontact"), (a.Scale, a.YawRandMin, a.YawRandMax, a.ScaleRandMin, a.ScaleRandMax, a.Placement));
        Assert.Equal((unchecked((int)0xFF0080FF), -65536), (a.Fill, a.Outline));
        Assert.Equal("Fill colour of house_a", s.History!.UndoName);
        Assert.Equal("house_a", assets.Selected?.Name); // the tile stayed selected
        HeadlessUi.Pump(5);
        EditorWindowTests.Shot(window, "library-template.png");

        Click(Tile("house_b"), keys: RawInputModifiers.Control);
        Assert.Equal(("2 templates", "", "0"), (shown.Heading, shown.Template.Scale, shown.Template.PitchTo));
        Assert.Null(shown.Template.FollowsSlope);
        Assert.Equal("3", shown.Template.PlacedText);
        shown.Template.Scale = "2";
        Assert.Equal([2, 2, 1, 1], w.Libraries[0].Templates.Select(x => x.Scale));
        Assert.Equal("Scale of 2 templates", s.History.UndoName);
        EditorWindowTests.Shot(window, "library-several.png");
        s.Undo();
        Assert.Equal(2, assets.Picked.Count);

        // Renamed in the Inspector the tile is still the selected one.
        Click(Tile("shed"));
        shown.Template.Name = "hut";
        HeadlessUi.Pump(5);
        Assert.Equal("hut", assets.Selected?.Name);
        Assert.Equal("hut", shown.Heading);
        shown.Template.Name = "house_a"; // taken
        Assert.Equal("hut", shown.Template.Name);

        // The menus, F2 and Del.
        Assert.Equal(["Add to the object brush", "Copy to library", "Rename…", "Duplicate", "Another model…", "Delete"], Menu(Tile("hut")));
        Choose("Duplicate");
        Assert.Equal("hut_2", assets.Selected?.Name);
        Click(Tile("hut_2"));
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        HeadlessUi.Pump(5);
        Assert.Equal(["house_a", "house_b", "gone", "hut"], Names(w.Libraries[0]));
        Assert.Equal(4, w.LiveObjectCount); // it was not the scene that took the key
        Click(Tile("hut"));
        dialogs.TextAnswers.Enqueue("cabin");
        window.KeyPressQwerty(PhysicalKey.F2, RawInputModifiers.None);
        HeadlessUi.Pump(5);
        Assert.Equal("cabin", w.Libraries[0].Templates[3].Name);

        // What to look for.
        assets.StateIndex = 2;
        Assert.Equal(["cabin"], assets.Items.Select(i => i.Name));
        assets.StateIndex = 3;
        Assert.Equal(["gone"], assets.Items.Select(i => i.Name));
        assets.StateIndex = 4;
        Assert.Empty(assets.Items);
        Assert.StartsWith("No other library", assets.NothingText);
        assets.StateIndex = 0;

        // A library's own menu; a second library, and the first one with a name counts.
        Assert.Equal(["Rename…", "Add a folder of models…", "Delete 1 templates not placed", "Save as .tml…", "Move up", "Move down", "Take out of the terrain"], Menu(Row("my_houses")));
        view.Menu.Hide();
        dialogs.TextAnswers.Enqueue("others");
        await assets.NewLibraryCommand.ExecuteAsync(null);
        Assert.StartsWith("No templates yet", assets.NothingText);
        Assert.True(assets.TakesDrop(assets.Sources[2], new AssetItem(0, "x", "x", "", 0, "")));
        Assert.False(assets.TakesDrop(assets.Sources[3], new AssetItem(0, "x", "x", "", 0, "")));
        Assert.False(assets.TakesDrop(assets.Sources[0], new AssetItem(0, "x", "x", "", 0, "")));
        await s.AddToLibraryAsync(w.Libraries[1], [(a.File, a)]);
        HeadlessUi.Pump(5);
        assets.StateIndex = 4;
        Assert.Equal("my_houses", assets.Items.Single().AlsoIn);
        Menu(Row("others"));
        Choose("Move up");
        Assert.Equal(["others", "my_houses"], w.Libraries.Select(l => l.Name));
        Assert.Equal("others", assets.Sources[assets.SourceIndex].Name); // still the one shown

        // Saved: the star goes, and comes back with undo.
        dialogs.Answers.Enqueue(t.File("others.tml"));
        await assets.SaveLibraryCommand.ExecuteAsync(null);
        Assert.False(assets.CanSaveLibrary);
        Assert.False(assets.Sources[2].IsChanged);
        EditorWindowTests.Shot(window, "library-panel.png");

        // An object of the scene takes the Inspector over; its template is a click away.
        s.Select([0]);
        HeadlessUi.Pump(5);
        Assert.True(shown.HasObject && !shown.HasTemplate && shown.HasLibraries);
        Assert.Null(assets.Selected);
        shown.ShowTemplateCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.Equal(("others", "house_a", true), (shown.Template.LibraryText[12..], shown.Heading, shown.HasTemplate));
        shown.Template.SelectPlacedCommand.Execute(null);
        Assert.Equal([0, 1], s.Selection);

        // Out of the terrain: the panel shows the one that took its place.
        assets.RemoveLibraryCommand.Execute(assets.Sources[2]);
        HeadlessUi.Pump(5);
        Assert.Equal(["In use", "Prefabs", "my_houses"], assets.Sources.Select(x => x.Name));
        Assert.Equal(4, assets.Items.Count);
        window.Close();
        HeadlessUi.Pump(5);
    });

    /// <summary>
    /// The owner's terrain and its libraries, to look at. Runs only when DTS_TEST_SHOTS names a folder. The terrain's
    /// files are only read; saving is tried on copies.
    /// </summary>
    [Fact]
    public Task Meravos_libraries() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var output = TestContext.Current.TestOutputHelper;
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        var w = s.Terrain!.World;
        Assert.All(w.Libraries, l => Assert.False(LibraryStore.IsChanged(w, l)));
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        foreach (var l in w.Libraries)
        {
            var missing = await s.MissingModelsAsync(l);
            output?.WriteLine($"{l.Name}: {l.Templates.Count} templates, {TemplateUse.NotPlaced(w, l).Count} not placed, {missing.Count} missing, {TemplateUse.SameNameElsewhere(w, l).Count} also elsewhere");
        }

        var big = w.Libraries.MaxBy(l => l.Templates.Count)!;
        s.ShowTemplate(big, big.Templates[1]);
        s.Thumbnails.Paused = false;
        for (int i = 0; i < 100 && assets.Items.Take(30).Count(x => x.HasThumbnail) < 27; i++) { await Task.Delay(100); HeadlessUi.Pump(1); } // some models have nothing to see
        var watch = System.Diagnostics.Stopwatch.StartNew();
        s.ChangeTemplates(big, s.SelectedTemplates, "Scale", x => x with { Scale = 1.2f, YawRandMin = -180, YawRandMax = 180 });
        output?.WriteLine($"a change took {watch.ElapsedMilliseconds} ms with {big.Templates.Count} templates");
        Assert.True(watch.ElapsedMilliseconds < 300);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, "meravos-library.png");
        s.Undo();

        // A copy of a library: what was changed is all that differs in its file.
        var copy = t.File("copy.tml");
        File.Copy(big.Path!, copy);
        dialogs.Answers.Enqueue(copy);
        await s.LoadLibrariesAsync();
        var mine = w.Libraries[^1];
        s.ChangeTemplates(mine, [mine.Templates[3]], "Scale", x => x with { Scale = 1.2f });
        Assert.True(await s.SaveLibraryAsync(mine));
        var differ = File.ReadAllLines(copy).Zip(File.ReadAllLines(big.Path!)).Where(p => p.First != p.Second).ToList();
        Assert.Equal("        <Scale>1.200000</Scale>", Assert.Single(differ).First);
        Assert.All(w.Libraries, l => Assert.False(LibraryStore.IsChanged(w, l)));
        window.Close();
        HeadlessUi.Pump(5);
    });
}
