using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Dock.Model.Core;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Find panel, the lasso, and the selections and views saved under names.</summary>
public class FindTests
{
    private const string Pine = @"a3\plants_f\tree\t_pine.p3d", Wall = @"a3\structures_f\walls\stone_8m_f.p3d";

    /// <summary>Trees in a row at x 180, 190, 200, 210 (oaks, the last a pine), a crate at 200 and a wall at 220, all near z 200; a road along x 180.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t)
        {
            Yard = new SnappingTests.Yard(t);
            Directory.CreateDirectory(Path.GetDirectoryName(Yard.Drive.Resolve(Pine))!);
            File.Copy(Yard.Drive.Resolve(SnappingTests.Tree), Yard.Drive.Resolve(Pine));
            Formats.Models.ModelBoundsReader.Read(Yard.World.Models[Yard.World.Models.GetOrAdd(Pine)], Yard.Drive);
            foreach (var (x, z, model) in new[] { (180f, 200f, SnappingTests.Tree), (190, 200, SnappingTests.Tree), (200, 200, SnappingTests.Tree), (210, 200, Pine), (200, 208, SnappingTests.Crate), (220, 200, Wall) })
                Yard.Add(model, x, z);
            Yard.World.Roads = new RoadNetwork([new RoadLine([new(180, 100), new(180, 300)], 8, 1)]);
            Session = Yard.Open();
            Model = new MainWindowViewModel(Session, Dialogs);
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View = Window.GetVisualDescendants().OfType<TerrainViewport>().Single();
            View.Camera.LookAt(new Vector3(200, 6, 206), 0, -0.9f, 60);
            HeadlessUi.Pump(5);
        }

        public SnappingTests.Yard Yard { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View { get; }
        public TerrainWorld World => Yard.World;
        public int[] Selected => [.. Session.Selection.Order()];

        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new(x, 5, z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void Draw(RawInputModifiers m, params (float X, float Z)[] corners)
        {
            Window.MouseDown(On(corners[0].X, corners[0].Z), MouseButton.Left, m);
            foreach (var (x, z) in corners[1..]) Window.MouseMove(On(x, z), m);
            Window.MouseUp(On(corners[^1].X, corners[^1].Z), MouseButton.Left, m);
            HeadlessUi.Pump(2);
        }

        public void Press(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None) { Window.KeyPressQwerty(key, m); Window.KeyReleaseQwerty(key, m); HeadlessUi.Pump(3); }
        public T Control<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        public void Click(string button)
        {
            var b = Control<Button>(button);
            Click(b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), Window)!.Value);
        }
        public void Click(Point at) { Window.MouseDown(at, MouseButton.Left); Window.MouseUp(at, MouseButton.Left); HeadlessUi.Pump(3); }
        public FindViewModel Panel => (FindViewModel)Control<TextBox>("NameField").DataContext!;
        public string? InFront => All(Model.Layout).OfType<IDock>().First(d => d.Id == "Right").ActiveDockable?.Id;
        public bool Has(string id) => All(Model.Layout).Any(d => d.Id == id);

        /// <summary>Opens a menu of the bar as a click does and gives what stands in it.</summary>
        public MenuItem Menu(string name)
        {
            var menu = Control<MenuItem>(name);
            menu.Open();
            HeadlessUi.Pump(3);
            return menu;
        }

        public static string Text(object? item) => item is not MenuItem m ? "-" : m.Header is DockPanel row ? string.Join(" ", row.Children.OfType<TextBlock>().Reverse().Select(b => b.Text)) : m.Header is TextBlock t ? t.Text! : m.Header?.ToString() ?? "";

        private static IEnumerable<IDockable> All(IDockable at) => at is IDock { VisibleDockables: { } inside } ? inside.SelectMany(All).Prepend(at) : [at];
    }

    [Fact]
    public Task The_panel_finds_lights_and_selects() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var s = d.Session;
        Assert.False(d.Has("Find"));
        d.View.Focus();
        s.Tool = EditTool.Move;
        d.Press(PhysicalKey.F, RawInputModifiers.Control);
        HeadlessUi.Pump(5);
        Assert.Equal((EditTool.Select, true, "Find"), (s.Tool, s.IsFinding, d.InFront));
        var name = d.Control<TextBox>("NameField");
        Assert.Same(name, d.Window.FocusManager!.GetFocusedElement());
        Assert.Equal("Choose what to look for", d.Panel.Nothing);
        Assert.False(d.Control<Button>("TakeButton").IsEffectivelyEnabled);

        d.Window.KeyTextInput("plants");
        HeadlessUi.Pump(3);
        Assert.Equal([0, 1, 2, 3], s.Found);
        Assert.Equal([0, 1, 2, 3], s.FoundLit);
        Assert.Equal(("Select 4", "Found 4 trees"), (d.Panel.SelectText, s.StatusText));
        Assert.Equal(["t_oak 3", "t_pine 1"], d.Panel.Models.Rows.Select(r => $"{r.Name} {r.Count}"));
        EditorWindowTests.Shot(d.Window, "find-panel.png");

        // One model of them, then the rest of the terrain near the road.
        d.Panel.Models.PickCommand.Execute(d.Panel.Models.Rows[1]);
        Assert.Equal([3], s.FoundLit);
        d.Click("TakeButton");
        Assert.Equal([3], d.Selected);
        Assert.Equal("Selected 1 tree", s.StatusText);
        d.Panel.Models.PickCommand.Execute(d.Panel.Models.Rows[1]);
        d.Panel.ByRoad = true;
        HeadlessUi.Pump(3);
        Assert.Equal([0], s.Found);
        d.Panel.RoadDistance = "7,5";
        HeadlessUi.Pump(3);
        Assert.Equal([0, 1], s.Found);
        d.Click("AddFoundButton");
        Assert.Equal([0, 1, 3], d.Selected);
        Assert.Equal("Added 2 trees, 3 selected", s.StatusText);
        d.Panel.ByRoad = false;
        d.Panel.Name = "oak";
        HeadlessUi.Pump(3);
        d.Click("OutButton");
        Assert.Equal([3], d.Selected);

        // Looked for again when the terrain changes; another tool puts the lights out, and its return lights them again.
        s.Select([0]);
        s.DeleteSelection();
        HeadlessUi.Pump(3);
        Assert.Equal([1, 2], s.Found);
        s.Undo();
        HeadlessUi.Pump(3);
        Assert.Equal([0, 1, 2], s.Found);
        s.Tool = EditTool.Move;
        HeadlessUi.Pump(3);
        Assert.Empty(s.FoundLit);
        Assert.False(d.Has("Find"));
        s.Tool = EditTool.Select;
        HeadlessUi.Pump(3);
        Assert.Equal([0, 1, 2], s.FoundLit);
        Assert.True(d.Has("Find"));
        s.IsFinding = false;
        HeadlessUi.Pump(3);
        Assert.Empty(s.FoundLit);
        Assert.False(d.Has("Find"));
        d.Window.Close();
    });

    [Fact]
    public Task It_looks_again_when_layers_zones_or_surfaces_change() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var s = d.Session;
        // Saved as in a project and not read yet: dirt west of 195, grass east of it.
        var pixels = new byte[1280 * 1280];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i % 1280 < 195 ? (byte)1 : (byte)0;
        d.World.SavedMask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), [new GroundSurface("my_grass", null, null, 0, 255, 0), new GroundSurface("my_dirt", null, null, 150, 90, 30)], pixels).Saved();
        s.StartFinding();
        s.SetQuery(new() { Surface = "my_dirt" });
        await HeadlessUi.Until(() => s.Mask is not null && s.Found.Count > 0, 20);
        HeadlessUi.Pump(5);
        Assert.Equal([0, 1], s.Found);
        Assert.Contains("irt", (string)d.Control<ComboBox>("SurfaceList").SelectedItem!);

        s.SetQuery(new() { Kind = ObjectCategory.Tree, Zone = "wood" });
        HeadlessUi.Pump(3);
        Assert.Empty(s.Found);
        s.History!.Do(new Editing.ChangeZones("New zone", [], [new Zones.Zone { Id = 9, Name = "Wood", Points = [new(185, 190), new(205, 190), new(205, 210), new(185, 210)] }]));
        HeadlessUi.Pump(3);
        Assert.Equal([1, 2], s.Found);

        s.SetQuery(new() { Kind = ObjectCategory.Tree });
        HeadlessUi.Pump(3);
        Assert.Equal(4, s.Found.Count);
        s.SetLayerVisible(1, false);
        HeadlessUi.Pump(3);
        Assert.Empty(s.Found);
        d.Window.Close();
    });

    [Fact]
    public Task A_condition_is_taken_back_with_its_arrow_and_empty_limits_are_none() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.StartFinding();
        HeadlessUi.Pump(5);
        var p = d.Panel;
        p.KindIndex = FindViewModel.IndexOf(ObjectCategory.Tree);
        p.BySlope = true;
        Assert.Equal((30f, "30"), (d.Session.Query.SlopeMin, p.Slope));
        p.Slope = "12";
        p.BySlope = false;
        Assert.Equal(0, d.Session.Query.SlopeMin);
        p.BySlope = true;
        Assert.Equal(12, d.Session.Query.SlopeMin);
        p.ResetCommand.Execute("slope");
        p.ByGround = true;
        p.GroundMin = "4";
        p.GroundMax = "6";
        Assert.Equal((4f, 6f), (d.Session.Query.GroundMin, d.Session.Query.GroundMax));
        p.GroundMin = "";
        Assert.Null(d.Session.Query.GroundMin);
        p.GroundMax = "abc";
        Assert.Equal("6", p.GroundMax);
        HeadlessUi.Pump(3);
        Assert.Equal([0, 1, 2, 3], d.Session.Found);
        p.GroundMax = "4";
        HeadlessUi.Pump(3);
        Assert.Equal("Nothing fits", p.Nothing);
        p.ResetCommand.Execute("ground");
        p.ResetCommand.Execute("kind");
        Assert.True(d.Session.Query.AsksNothing);
        // A layer of another terrain stays in the list, so that the search can be used there again.
        d.Session.SetQuery(new() { Layer = "Harbour" });
        HeadlessUi.Pump(3);
        Assert.Equal("Harbour", p.Layers[p.LayerIndex]);
        Assert.Equal("Harbour", d.Control<ComboBox>("LayerList").SelectedItem);
        Assert.Equal("Nothing fits", p.Nothing);
        d.Window.Close();
    });

    [Fact]
    public Task Searches_are_kept_under_names_for_every_terrain() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.StartFinding();
        HeadlessUi.Pump(5);
        var saved = d.Panel.Saved;
        Assert.Equal(["Trees beside roads", "Trees on steep ground"], saved.Names);
        saved.SavedName = "Trees beside roads";
        HeadlessUi.Pump(3);
        Assert.Equal([0], d.Session.Found);
        Assert.False(saved.CanSave);
        d.Panel.RoadDistance = "20";
        Assert.True(saved.CanSave);
        d.Dialogs.TextAnswers.Enqueue("Trees far from roads");
        await saved.SaveAsCommand.ExecuteAsync(null);
        Assert.Equal("Trees far from roads", d.Session.Settings.Search.Name);
        var again = AppSettings.Load(d.Session.Settings.FilePath);
        Assert.Equal(["Trees beside roads", "Trees far from roads", "Trees on steep ground"], again.Searches.Select(s => s.Name));
        Assert.Equal((4f, 20f), (again.Searches[0].Query.RoadDistance, again.Searches[1].Query.RoadDistance));
        Assert.Equal(again.Searches[1], again.Search);
        d.Session.DeleteSearch("Trees far from roads");
        Assert.Equal(("", 20f), (d.Session.Settings.Search.Name, d.Session.Query.RoadDistance));
        d.Window.Close();
    });

    [Fact]
    public void Settings_that_hold_nonsense_still_open()
    {
        using var t = new TempFolder();
        var path = t.File("settings.json");
        File.WriteAllText(path, """{ "Search": { "Name": null, "Query": null }, "Searches": [ { "Name": "a", "Query": null }, null, { "Name": "b", "Query": { "Model": "pine" } } ] }""");
        var s = AppSettings.Load(path);
        Assert.Equal(["b"], s.Searches.Select(x => x.Name));
        Assert.True(s.Search.Query.AsksNothing);
    }

    [Fact]
    public Task The_lasso_takes_what_it_goes_around() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var s = d.Session;
        s.Tool = EditTool.Select;
        HeadlessUi.Pump(5);
        d.Control<ToggleButton>("TakeLasso").IsChecked = true;
        Assert.True(s.UsesLasso);
        Assert.Contains(d.Model.Hints, h => h.What == "draw around them");

        // Around the middle of the row, with a notch that leaves out the tree at 200.
        (float, float)[] around = [(186, 196), (186, 212), (214, 212), (214, 196), (204, 196), (204, 203), (196, 203), (196, 196)];
        d.Window.MouseDown(d.On(186, 196), MouseButton.Left);
        foreach (var (x, z) in around[1..]) d.Window.MouseMove(d.On(x, z));
        var loop = d.Window.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Polygon>().Single(p => p.Name == "Loop");
        Assert.True(loop.IsVisible);
        Assert.Equal(8, loop.Points.Count);
        EditorWindowTests.Shot(d.Window, "find-lasso.png");
        d.Window.MouseUp(d.On(196, 196), MouseButton.Left);
        HeadlessUi.Pump(2);
        Assert.False(loop.IsVisible);
        Assert.Equal([1, 3, 4], d.Selected);
        Assert.Equal("Selected 3 objects", s.StatusText);

        // Shift adds, Ctrl takes out and never adds; Escape lets go of a line half drawn.
        d.Draw(RawInputModifiers.Shift, (176, 196), (176, 204), (184, 204), (184, 196));
        Assert.Equal([0, 1, 3, 4], d.Selected);
        d.Draw(RawInputModifiers.Control, (186, 196), (186, 204), (204, 204), (204, 196));
        Assert.Equal([0, 3, 4], d.Selected);
        d.Window.MouseDown(d.On(176, 196), MouseButton.Left);
        d.Window.MouseMove(d.On(176, 210));
        d.Window.MouseMove(d.On(230, 210));
        d.Press(PhysicalKey.Escape);
        Assert.False(loop.IsVisible);
        d.Window.MouseUp(d.On(230, 210), MouseButton.Left);
        Assert.Equal([0, 3, 4], d.Selected);

        // The other tools draw their box as before.
        s.Tool = EditTool.Move;
        HeadlessUi.Pump(2);
        s.ClearSelection();
        d.Draw(RawInputModifiers.None, (184, 212), (190, 208), (205, 206));
        Assert.Equal([4], d.Selected);
        d.Window.Close();
    });

    [Fact]
    public Task Only_the_chosen_kind_is_taken() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var s = d.Session;
        s.Tool = EditTool.Select;
        HeadlessUi.Pump(5);
        d.Control<ComboBox>("TakeOnlyList").SelectedItem = HierarchyViewModel.CategoryName(ObjectCategory.Wall);
        Assert.Equal(ObjectCategory.Wall, s.TakeOnly);
        d.Draw(RawInputModifiers.None, (174, 214), (200, 205), (228, 194));
        Assert.Equal([5], d.Selected);
        s.ClearSelection();
        var crate = d.On(200, 208);
        d.Click(crate);
        Assert.Empty(s.Selection);
        d.Control<ComboBox>("TakeOnlyList").SelectedIndex = 0;
        d.Click(crate);
        Assert.Equal([2], d.Selected); // a tree stands before it
        s.TakeOnly = d.World.Models[d.World.Objects[4].ModelIndex].Category;
        Assert.NotEqual(ObjectCategory.Tree, s.TakeOnly);
        d.Click(crate);
        Assert.Equal([4], d.Selected); // the click goes through the tree
        d.Window.Close();
    });

    [Fact]
    public Task One_model_of_the_selection_is_kept() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Select([0, 1, 2, 3, 4]);
        HeadlessUi.Pump(5);
        var inspector = (InspectorViewModel)d.Control<Button>("KeepButton").DataContext!;
        Assert.False(d.Control<Button>("KeepButton").IsEffectivelyEnabled);
        inspector.Group.PickCommand.Execute(inspector.Group.Rows[0]);
        HeadlessUi.Pump(2);
        Assert.Equal("Keep only t_oak", inspector.KeepText);
        EditorWindowTests.Shot(d.Window, "find-inspector.png");
        d.Click("KeepButton");
        Assert.Equal([0, 1, 2], d.Selected);
        Assert.False(inspector.CanKeep);
        d.Window.Close();
    });

    [Fact]
    public void A_long_list_of_models_unfolds()
    {
        var w = new TerrainWorld("w", new HeightField(3, 3, 10, new float[9]));
        for (int m = 0; m < 20; m++)
        {
            int model = w.Models.GetOrAdd($@"my\thing{m:00}.p3d");
            for (int i = 0; i < 20 - m; i++) w.Objects.Add(new WorldObject(w.NewObjectId(), model, Matrix4x4.Identity));
        }
        var all = Enumerable.Range(0, w.Objects.Count).ToList();
        var list = new ModelListViewModel("");
        list.Show(w, all, -1);
        Assert.Equal((13, "8 other models", "36"), (list.Rows.Count, list.Rows[12].Name, list.Rows[12].Count));
        list.PickCommand.Execute(list.Rows[12]);
        Assert.Equal((21, "Show fewer"), (list.Rows.Count, list.Rows[20].Name));
        int picks = 0;
        list.PickedChanged += () => picks++;
        list.PickCommand.Execute(list.Rows[19]);
        list.PickCommand.Execute(list.Rows[20]); // folded again, the one picked stays in sight
        Assert.Equal(["thing19", "7 other models"], list.Rows.Skip(12).Select(r => r.Name));
        Assert.Equal((1, true), (picks, list.Rows[12].IsPicked));
    }

    [Fact]
    public Task Selections_and_views_are_kept_in_the_project() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var s = d.Session;
        s.Select([1, 2, 4]);
        d.Dialogs.TextAnswers.Enqueue("Row_of trees");
        await s.AskSaveSelectionAsync();
        Assert.True(s.IsDirty);
        s.ClearSelection();
        var edit = d.Menu("EditMenu");
        Assert.Equal(["Save selection…", "Row_of trees 3", "Delete a saved selection"], edit.Items.TakeLast(3).Select(Desk.Text));
        EditorWindowTests.Shot(d.Window, "find-edit-menu.png");
        edit.Close();
        d.Model.UseSelectionCommand.Execute("Row_of trees");
        Assert.Equal([1, 2, 4], d.Selected);
        s.Select([2]);
        s.DeleteSelection();
        s.UseSelection("Row_of trees");
        Assert.Equal([1, 4], d.Selected);
        Assert.Equal("Selected 2 objects of “Row_of trees”, 1 is gone", s.StatusText);

        // The same name asks first.
        d.Dialogs.TextAnswers.Enqueue("row_of trees");
        d.Dialogs.ConfirmAnswers.Enqueue(false);
        await s.AskSaveSelectionAsync();
        Assert.Equal(3, s.SavedSelections.Single().Ids.Count);

        var eye = d.View.Camera.Position;
        d.Dialogs.TextAnswers.Enqueue("From the south");
        await s.AskSaveViewAsync();
        var path = t.File("p.dtsproj");
        ProjectFile.Save(path, d.World, null);
        var back = ProjectFile.Load(path).World;
        Assert.Equal("Row_of trees", back.SavedSelections.Single().Name);
        Assert.Equal([d.World.Objects[1].Id, d.World.Objects[2].Id, d.World.Objects[4].Id], back.SavedSelections.Single().Ids);
        Assert.Equal(d.World.SavedViews, back.SavedViews);

        d.View.Camera.Position = new(900, 300, 900);
        d.View.Camera.Yaw = 2;
        s.UseView("From the south");
        HeadlessUi.Pump(3);
        Assert.True(Vector3.Distance(eye, d.View.Camera.Position) < 0.01f);
        Assert.Equal(0, d.View.Camera.Yaw, 4);
        var view = d.Menu("ViewMenu");
        Assert.Equal(["Save this view…", "From the south", "Delete a saved view"], view.Items.TakeLast(3).Select(Desk.Text));
        view.Close();

        // Deleting is a step that can be undone; the menu has no trace of it then.
        s.DeleteView("From the south");
        Assert.Equal("Save this view…", Desk.Text(d.Menu("ViewMenu").Items[^1]));
        s.Undo();
        Assert.Single(s.SavedViews);
        s.DeleteSelectionNamed("Row_of trees");
        Assert.Empty(s.SavedSelections);
        d.Window.Close();
    });

    [Fact]
    public Task Several_objects_are_framed_together() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Select([0, 5]);
        d.Session.FocusSelected();
        HeadlessUi.Pump(30);
        foreach (int k in new[] { 0, 5 })
        {
            var q = d.View.Camera.WorldToScreen(d.Yard.At(k), (float)d.View.Bounds.Width, (float)d.View.Bounds.Height);
            Assert.True(q is { X: > 0, Y: > 0 } p && p.X < d.View.Bounds.Width && p.Y < d.View.Bounds.Height, $"{k} at {q}");
        }
        d.Window.Close();
    });

    /// <summary>The owner's terrain, for a person to compare with the approved mockup. Runs only when DTS_TEST_SHOTS names a folder; its files are only read.</summary>
    [Fact]
    public Task Meravos_searched_in_the_window() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        var world = s.Terrain!.World;
        s.StartFinding();
        s.LoadSearch("Trees beside roads");
        HeadlessUi.Pump(10);
        Assert.InRange(s.Found.Count, 1, 5000);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        s.SelectAll();
        long all = watch.ElapsedMilliseconds;
        s.Select([.. Enumerable.Range(0, 100_000)], SelectMode.Remove);
        TestContext.Current.TestOutputHelper?.WriteLine($"{s.Found.Count} found; all {world.Objects.Count} selected in {all} ms, 100,000 taken out in {watch.ElapsedMilliseconds - all} ms");
        s.ClearSelection();
        // Where most of them stand close together.
        var spot = s.Found.Select(k => world.Objects[k].Position).MaxBy(p => s.Found.Count(k => Vector3.Distance(world.Objects[k].Position, p) < 60));
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        view.Camera.LookAt(spot, 0.5f, -0.5f, 130);
        s.Select([.. s.Found.Where(k => Vector3.Distance(world.Objects[k].Position, spot) < 15)]);
        HeadlessUi.Pump(30);
        using var gpu = Rendering.GpuDevice.Create();
        using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!));
        scene.Objects.SetHighlights([], [.. s.FoundLit.Where(k => !s.Selection.Contains(k)).Select(k => new KeyValuePair<int, float>(k, 0.75f)), .. s.Selection.Select(k => new KeyValuePair<int, float>(k, 1))]);
        using var renderer = new Rendering.SceneRenderer(gpu);
        int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
        using var target = Rendering.RenderTarget.Create(gpu, w, h);
        for (int i = 0; i < 2; i++)
        {
            renderer.Render(target, view.Camera, scene, s.View);
            if (i < 1) scene.Objects.Models.LoadWanted();
        }
        var picture = t.File("scene.png");
        Formats.Images.PngWriter.WriteBgra(picture, target.ReadPixels(gpu), w, h);
        ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(picture));
        EditorWindowTests.Shot(window, "meravos-find.png");
        window.Close();
    });
}
