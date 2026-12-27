using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.Zones;
using Dock.Model.Core;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Map tab in the editor window: the tools work on it, and it shares the terrain with the scene.</summary>
public class MapViewTests
{
    private const string Crate = @"my\crate.p3d";

    /// <summary>The editor window on a small terrain with one crate, with the map in front.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t, bool map = true)
        {
            Yard = new SnappingTests.Yard(t);
            CrateIndex = Yard.Add(Crate, 200, 200);
            Session = Yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            if (!map) return;
            View.Focus();
            Tap(PhysicalKey.M);
        }

        public SnappingTests.Yard Yard { get; }
        public int CrateIndex { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport[] Views => Window.GetVisualDescendants().OfType<TerrainViewport>().Where(v => v.IsEffectivelyVisible).ToArray();
        public TerrainViewport View => Views.Single();
        public Vector3 CrateAt => Session.Terrain!.World.Objects[CrateIndex].Position;

        public void Tap(PhysicalKey key)
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            HeadlessUi.Pump(20);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            HeadlessUi.Pump(5);
        }

        /// <summary>A place on the ground in the window's pixels.</summary>
        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new Vector3(x, Session.Terrain!.World.Heights.Sample(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void Click(Point p, MouseButton button = MouseButton.Left)
        {
            Window.MouseMove(p);
            Window.MouseDown(p, button);
            Window.MouseUp(p, button);
            HeadlessUi.Pump(2);
        }

        public void Drag(Point from, Point to, MouseButton button = MouseButton.Left)
        {
            Window.MouseMove(from);
            Window.MouseDown(from, button);
            for (int i = 1; i <= 8; i++) Window.MouseMove(from + (to - from) * (i / 8.0), button == MouseButton.Left ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton);
            Window.MouseUp(to, button);
            HeadlessUi.Pump(2);
        }
    }

    [Fact]
    public Task M_switches_between_scene_and_map() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, map: false);
        Assert.False(d.View.IsMap);
        d.View.Camera.LookAt(new Vector3(200, 6, 206), 0.4f, -0.9f, 26);
        var eye = d.View.Camera.Position;

        // Also while a panel has the keyboard, and held down it switches once.
        d.Window.GetVisualDescendants().OfType<AssetsView>().First().Focus();
        for (int i = 0; i < 5; i++) { d.Window.KeyPressQwerty(PhysicalKey.M, RawInputModifiers.None); HeadlessUi.Pump(20); }
        d.Window.KeyReleaseQwerty(PhysicalKey.M, RawInputModifiers.None);
        Assert.True(d.View.IsMap);
        Assert.True(d.View.IsFocused, "the map has no keyboard");
        Assert.Contains(d.Model.Hints, h => h.What == "back to the scene");
        Assert.DoesNotContain(d.Model.Hints, h => h.What is "look" or "fly");

        d.View.ShowOnMap(new Vector3(120, 0, 90), 150);
        d.Tap(PhysicalKey.M);
        Assert.False(d.View.IsMap);
        Assert.True(d.View.IsFocused);
        Assert.Equal(eye, d.View.Camera.Position); // each view keeps its place while the other is in front
        Assert.Contains(d.Model.Hints, h => h.What == "look");
        d.Tap(PhysicalKey.M);
        Assert.Equal((120f, 90f, 150f), (d.View.Camera.Position.X, d.View.Camera.Position.Z, d.View.Camera.MapHeight));
        d.Window.Close();
    });

    [Fact]
    public Task The_map_opens_on_the_whole_terrain_and_zooms_about_the_mouse() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        float size = d.Session.Terrain!.World.SizeMeters;
        var view = d.View;
        Assert.True(view.Camera.IsMap);
        Assert.Equal(size / 2, view.Camera.Position.X);
        Assert.True(view.Camera.MapHeight >= size && view.MapScale * view.Bounds.Width >= size);

        // A panel made larger: still all of it.
        d.Window.Width = 1100;
        HeadlessUi.Pump(20);
        Assert.True(view.Camera.MapHeight >= size && view.MapScale * view.Bounds.Width >= size, "the narrow map cuts the terrain off");
        d.Window.Width = 1600;
        HeadlessUi.Pump(20);

        var at = d.On(200, 200);
        d.Window.MouseMove(at);
        d.Window.MouseWheel(at, new Avalonia.Vector(0, 6));
        HeadlessUi.Pump(2);
        Assert.True(view.Camera.MapHeight < size / 3);
        var after = d.On(200, 200);
        Assert.True(Point.Distance(at, after) < 1.5, $"what is under the mouse moved by {Point.Distance(at, after):0.0} px");

        // The right button takes the ground along.
        d.Drag(after, after + new Point(90, 40), MouseButton.Right);
        Assert.True(Point.Distance(d.On(200, 200), after + new Point(90, 40)) < 1.5);

        // The keys: W goes north, up and down zoom.
        view.Focus();
        var from = view.Camera.Position;
        d.Window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.None);
        Assert.True(view.Fly(0.1f));
        d.Window.KeyReleaseQwerty(PhysicalKey.W, RawInputModifiers.None);
        Assert.True(view.Camera.Position.Z > from.Z && view.Camera.Position.X == from.X);
        float metres = view.Camera.MapHeight;
        d.Window.KeyPressQwerty(PhysicalKey.Q, RawInputModifiers.None);
        view.Fly(0.1f);
        d.Window.KeyReleaseQwerty(PhysicalKey.Q, RawInputModifiers.None);
        Assert.True(view.Camera.MapHeight > metres);

        d.Tap(PhysicalKey.Home);
        Assert.True(view.Camera.MapHeight >= size);
        d.Window.Close();
    });

    [Fact]
    public Task Objects_are_selected_moved_and_turned_on_the_map() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.ShowOnMap(new Vector3(200, 0, 200), 40);
        d.Click(d.On(200, 200));
        Assert.Equal([d.CrateIndex], d.Session.Selection);
        d.Tap(PhysicalKey.F);
        Assert.Equal(200, d.View.Camera.Position.X, 1);

        d.Tap(PhysicalKey.Digit2);
        var gizmo = d.Session.Shared.MapView.Gizmo;
        Assert.Equal(GizmoMode.Move, gizmo?.Mode);
        Assert.Null(d.Session.View.Gizmo); // the scene is not in view

        // By the arrow to the north: only that way, by as much as the mouse went.
        d.View.ShowOnMap(new Vector3(200, 0, 200), 40);
        var middle = d.On(d.CrateAt.X, d.CrateAt.Z);
        double pixels = 1 / d.View.MapScale;
        var start = d.CrateAt;
        d.Drag(middle - new Point(0, 45), middle - new Point(0, 45 + 5 * pixels));
        Assert.Equal(start.X, d.CrateAt.X, 2);
        Assert.Equal(5, d.CrateAt.Z - start.Z, 1);

        // By the object itself.
        start = d.CrateAt;
        middle = d.On(start.X, start.Z);
        d.Drag(middle, middle + new Point(-3 * pixels, 2 * pixels));
        Assert.True(Vector2.Distance(new(d.CrateAt.X - start.X, d.CrateAt.Z - start.Z), new(-3, -2)) < 0.3f, $"moved by {d.CrateAt - start}");
        d.Session.Undo();
        d.Session.Undo();
        Assert.Equal(200, d.CrateAt.Z, 2);

        // Paste goes where the mouse is on the map.
        d.Session.Select([d.CrateIndex], SelectMode.Replace);
        d.Session.CopySelection();
        d.Window.MouseMove(d.On(212, 190));
        HeadlessUi.Pump(2);
        d.Session.Paste();
        var pasted = d.Session.Terrain!.World.Objects[d.Session.Selection.Single()].Position;
        Assert.True(Vector2.Distance(new(pasted.X, pasted.Z), new(212, 190)) < 0.5f, $"pasted at {pasted}");

        // A box takes in both.
        d.Tap(PhysicalKey.Digit1);
        d.Drag(d.On(192, 208), d.On(218, 184));
        Assert.Equal(2, d.Session.Selection.Count);
        d.Window.Close();
    });

    [Fact]
    public Task A_small_dot_on_the_far_map_can_still_be_clicked() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.ShowOnMap(new Vector3(200, 0, 200), d.Session.Terrain!.World.SizeMeters * 1.5f);
        if (d.View.MapScale < 0.3f) d.View.ShowOnMap(new Vector3(200, 0, 200), 1000);
        d.Click(d.On(200, 200) + new Point(3, 2));
        Assert.Equal([d.CrateIndex], d.Session.Selection);
        d.Click(d.On(200, 200) + new Point(-30, 30));
        Assert.Empty(d.Session.Selection);
        d.Window.Close();
    });

    [Fact]
    public Task Double_click_takes_the_scene_there() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.ShowOnMap(new Vector3(150, 0, 150), 300);
        var at = d.On(120, 170);
        d.Window.MouseMove(at);
        for (int i = 0; i < 2; i++) // nothing between the two: on a busy computer they would be two single clicks
        {
            d.Window.MouseDown(at, MouseButton.Left);
            d.Window.MouseUp(at, MouseButton.Left);
        }
        HeadlessUi.Pump(20);
        Assert.False(d.View.IsMap);
        Assert.True(d.View.IsFocused);
        var c = d.View.Camera;
        var middle = c.WorldToScreen(new Vector3(120, d.Session.Terrain!.World.Heights.Sample(120, 170), 170), 1000, 800);
        Assert.True(middle is { } m && Vector2.Distance(m, new(500, 400)) < 40, $"the scene looks elsewhere: {middle}");
        Assert.Empty(d.Session.Selection);
        d.Window.Close();
    });

    [Fact]
    public Task Zones_and_the_brush_work_on_the_map() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.View.ShowOnMap(new Vector3(200, 0, 200), 250);
        d.Tap(PhysicalKey.Digit6);
        d.Session.ZoneMode = ZoneMode.Draw;
        foreach (var (x, z) in new[] { (150f, 150f), (250f, 150f), (250f, 240f), (150f, 240f) }) { d.Click(d.On(x, z)); d.Window.MouseMove(d.On(200, 200)); HeadlessUi.Pump(2); }
        d.Tap(PhysicalKey.Enter);
        var zone = Assert.Single(d.Session.Terrain!.World.Zones);
        Assert.Equal(4, zone.Points.Length);
        Assert.True(Vector2.Distance(zone.Points[2], new(250, 240)) < 0.5f);
        d.Drag(d.On(250, 240), d.On(270, 230));
        Assert.True(Vector2.Distance(d.Session.Terrain.World.Zones[0].Points[2], new(270, 230)) < 0.6f);
        // A double-click while drawing closes the outline and does not leave the map.
        Assert.True(d.View.IsMap);

        d.Tap(PhysicalKey.Digit5);
        d.Window.MouseMove(d.On(180, 190));
        HeadlessUi.Pump(5);
        Assert.True(d.View.BrushGround is { } g && Vector2.Distance(new(g.X, g.Z), new(180, 190)) < 0.5f);
        d.Window.Close();
    });

    [Fact]
    public Task The_switches_of_the_map_are_its_own_and_remembered() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var map = (MapDocumentViewModel)d.Window.GetVisualDescendants().OfType<MapDocumentView>().Single().DataContext!;
        var drawn = d.Session.Shared.MapView;
        map.GroundSlope = true;
        Assert.False(map.GroundHeight);
        map.Map.Shapes = map.Map.Grid = true;
        Assert.Equal((GroundColour.Slope, true, true, false), (drawn.Ground, drawn.MapShapes, drawn.ShowGrid, drawn.ShowWater));
        Assert.Equal(GroundStop.ContourStepFor(d.View.MapScale), drawn.ContourStep);
        map.Map.Contours = map.Map.Objects = false;
        map.GroundSatellite = true;
        Assert.Equal((0f, false, true), (drawn.ContourStep, drawn.ShowObjects, drawn.ShowWater));
        Assert.True(d.Session.View.ShowObjects && !d.Session.View.ShowGrid);
        d.Click(d.On(200, 200));
        Assert.Empty(d.Session.Selection); // what is not shown cannot be picked

        var again = AppSettings.Load(d.Session.Settings.FilePath).Map;
        Assert.Equal((GroundColour.Satellite, false, true, false, true), (again.Ground, again.Contours, again.Shapes, again.Objects, again.Grid));
        d.Window.Close();
    });

    [Fact]
    public Task Side_by_side_both_follow_and_M_gives_the_keyboard_to_the_other() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var map = (IDockable)d.Window.GetVisualDescendants().OfType<MapDocumentView>().Single().DataContext!;
        var tabs = (IDock)map.Owner!;
        var side = new Dock.Model.Mvvm.Controls.DocumentDock { Id = "Side", VisibleDockables = d.Model.Factory.CreateList<IDockable>() };
        d.Model.Factory.SplitToDock(tabs, side, DockOperation.Right);
        d.Model.Factory.MoveDockable(tabs, side, map, null);
        HeadlessUi.Pump(40);
        Assert.Equal(2, d.Views.Length);
        var sheet = d.Views.Single(v => v.IsMap);
        var scene = d.Views.Single(v => !v.IsMap);
        sheet.Focus();
        d.Tap(PhysicalKey.M);
        Assert.True(scene.IsFocused);
        Assert.Equal(ViewKind.Scene, d.Session.Shared.Used);
        d.Tap(PhysicalKey.M);
        Assert.True(sheet.IsFocused);
        Assert.Equal(2, d.Views.Length);

        // Both have handles for the selection; the marker of the camera follows the scene.
        d.Session.Tool = EditTool.Move;
        d.Session.Select([d.CrateIndex], SelectMode.Replace);
        Assert.NotNull(d.Session.View.Gizmo);
        Assert.NotNull(d.Session.Shared.MapView.Gizmo);
        int told = 0;
        sheet.MapChanged += () => told++;
        scene.Camera.LookAt(new Vector3(60, 6, 60), 0.4f, -0.9f, 26);
        scene.RequestFrame();
        Assert.True(told > 0);

        // A double-click on the map moves the scene and leaves the keyboard.
        d.Session.Shared.LookAtInScene(new Vector3(100, 5, 100));
        HeadlessUi.Pump(10);
        Assert.True(sheet.IsFocused);
        Assert.True(Vector2.Distance(new(scene.Camera.Position.X, scene.Camera.Position.Z), new(100, 100)) < 121);
        d.Window.Close();
    });

    /// <summary>On the real graphics card: the terrain is uploaded once, and stays when the tab changes.</summary>
    [Fact]
    public Task Scene_and_map_share_one_copy_of_the_terrain() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, map: false);
        try { d.Session.Shared.Start(null); }
        catch (Exception) { Assert.Skip("No graphics card."); }
        await HeadlessUi.Until(() => d.Session.Shared.Scene is not null);
        var scene = d.Session.Shared.Scene;
        d.View.Focus();
        d.Tap(PhysicalKey.M);
        d.Tap(PhysicalKey.M);
        d.Tap(PhysicalKey.M);
        Assert.Same(scene, d.Session.Shared.Scene);
        using (var target = RenderTarget.Create(d.Session.Shared.Gpu!, 320, 200))
        {
            d.Session.Shared.Renderer!.Render(target, d.Session.Shared.SceneCamera, scene, d.Session.View);
            d.Session.Shared.Renderer.Render(target, d.View.Camera, scene, d.Session.Shared.MapView);
            Assert.Equal(1, scene!.Objects.LastDrawn);
        }
        d.Session.CloseTerrain();
        Assert.Null(d.Session.Shared.Scene);
        d.Window.Close();
    });

    [Fact]
    public Task Names_keep_clear_of_each_other() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Terrain!.World.Places = [new("Hamlet", "NameLocal", 200, 201), new("Chora", "NameCityCapital", 200, 200), new("Far bay", "NameMarine", 60, 60)];
        var sheet = d.Window.GetVisualDescendants().OfType<MapOverlay>().Single();
        d.View.ShowOnMap(new Vector3(180, 0, 180), 400);
        sheet.InvalidateVisual();
        HeadlessUi.Pump(5);
        d.Window.CaptureRenderedFrame();
        Assert.Equal(["Chora", "Far bay"], sheet.Written);
        d.View.ShowOnMap(new Vector3(200, 0, 200), 14); // close up there is room for both
        HeadlessUi.Pump(5);
        d.Window.CaptureRenderedFrame();
        Assert.Equal(["Chora", "Hamlet"], sheet.Written);
        d.Session.Map.Names = false;
        HeadlessUi.Pump(5);
        d.Window.CaptureRenderedFrame();
        Assert.Empty(sheet.Written);
        d.Window.Close();
    });

    [Fact]
    public Task Tool_options_fit_beside_the_switches_of_the_map() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        foreach (var (width, words) in new[] { (1600, false), (1900, true) })
        {
            d.Window.Width = width;
            HeadlessUi.Pump(20);
            var options = d.Window.GetVisualDescendants().OfType<ToolOptionsView>().Single();
            var last = options.GetVisualDescendants().OfType<ComboBox>().Last(c => c.IsEffectivelyVisible);
            double end = last.TranslatePoint(new Point(last.Bounds.Width, 0), options)!.Value.X;
            Assert.True(end <= options.Bounds.Width, $"at {width}: the last option ends at {end:0} of {options.Bounds.Width:0}");
            Assert.True(Texts.Language == "de" || words == options.GetVisualDescendants().OfType<TextBlock>().Any(b => b.Text == "Surfaces" && b.IsEffectivelyVisible), $"at {width}: {options.Bounds.Width:0} wide, the last ends at {end:0}");
            // The line tool has the most of them.
            d.Session.Tool = EditTool.Line;
            HeadlessUi.Pump(10);
            var again = options.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Last(b => b.IsEffectivelyVisible);
            end = again.TranslatePoint(new Point(again.Bounds.Width, 0), options)!.Value.X;
            Assert.True(end <= options.Bounds.Width, $"lines at {width}: the last option ends at {end:0} of {options.Bounds.Width:0}");
            d.Session.Tool = EditTool.Move;
            HeadlessUi.Pump(10);
        }
        d.Window.Close();
    });

    [Theory]
    [InlineData(1f, 150, 100f)]
    [InlineData(0.3f, 150, 20f)]
    [InlineData(19f, 150, 2000f)]
    [InlineData(4f, 150, 500f)]
    public void The_scale_bar_has_a_round_length(float metresPerPixel, float pixels, float metres) => Assert.Equal(metres, MapMarks.BarFor(metresPerPixel, pixels));

    /// <summary>The owner's terrain on the map, to look at: the picture beneath is a real one. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_on_the_map() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = new MainWindowViewModel(s, new FakeDialogs()) };
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        s.Shared.Start(null);
        await HeadlessUi.Until(() => s.Shared.Scene is not null);
        s.Shared.ShowView(ViewKind.Map);
        HeadlessUi.Pump(20);
        var world = s.Terrain!.World;
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        int house = Enumerable.Range(0, world.Objects.Count).Where(k => world.Models[world.Objects[k].ModelIndex].Name == "i_house_big_01_v2_f")
            .MinBy(k => Vector2.Distance(new(world.Objects[k].Position.X, world.Objects[k].Position.Z), new(6593, 5432)));
        s.Tool = EditTool.Move;
        s.Select([house], SelectMode.Replace);
        s.Shared.LookAtInScene(world.Objects[house].Position);
        s.Shared.ShowView(ViewKind.Map);
        HeadlessUi.Pump(20);
        view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        Shot("map-whole.png");
        view.ShowOnMap(new Vector3(6650, 0, 5600), 1500);
        Shot("map-town.png");
        s.Map.Ground = GroundColour.Slope;
        Shot("map-slope.png");
        s.Map.Ground = GroundColour.Satellite;
        view.ShowOnMap(new Vector3(6593, 0, 5440), 230);
        Shot("map-house.png");
        window.Close();

        void Shot(string file)
        {
            view.RequestFrame();
            HeadlessUi.Pump(10);
            int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
            s.Map.Grid = !s.Map.Grid; // an option changed: what is drawn follows the scale of now
            s.Map.Grid = !s.Map.Grid;
            using (var target = RenderTarget.Create(s.Shared.Gpu!, w, h))
            {
                for (int i = 0; i < 3; i++)
                {
                    s.Shared.Renderer!.Render(target, view.Camera, s.Shared.Scene, s.Shared.MapView);
                    if (i < 2) s.Shared.Scene!.Objects.Models.LoadWanted();
                }
                Formats.Images.PngWriter.WriteBgra(t.File(file), target.ReadPixels(s.Shared.Gpu!), w, h);
            }
            ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(t.File(file)));
            HeadlessUi.Pump(20);
            EditorWindowTests.Shot(window, file);
        }
    });
}
