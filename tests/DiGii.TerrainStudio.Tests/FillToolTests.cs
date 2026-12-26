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
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.Zones;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The tool for filled areas in the editor window: drawing, corners, its panel, the hierarchy, in the Terrain and in the Ground mode.</summary>
public class FillToolTests
{
    private static readonly (string Name, byte R, byte G, byte B)[] Kinds = [("my_grass", 0, 255, 0), ("my_dirt", 150, 90, 30), ("my_rock", 120, 120, 120), ("my_sand", 255, 230, 120), ("my_mud", 80, 50, 10), ("my_gravel", 200, 200, 200), ("my_forest", 0, 90, 0)];

    /// <summary>The editor window on a slope of 1 in 20 up to the east, on grass.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t, bool ground = false, Func<int, int, byte>? lies = null)
        {
            var pixels = new byte[1280 * 1280];
            if (lies is not null) for (int y = 0; y < 1280; y++) for (int x = 0; x < 1280; x++) pixels[x + y * 1280] = lies(x, y);
            var yard = new SnappingTests.Yard(t, slope: 0.05f);
            yard.World.SavedMask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), Kinds.Select(k => new GroundSurface(k.Name, null, null, k.R, k.G, k.B)), pixels).Saved();
            Session = yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(600, 35, 600), 0, -0.9f, 320);
            View.Focus();
            Tap(ground ? PhysicalKey.G : PhysicalKey.T);
        }

        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public FillOverlay Overlay => Window.GetVisualDescendants().OfType<FillOverlay>().Single(v => v.IsEffectivelyVisible);
        public FillViewModel Panel => (FillViewModel)Window.GetVisualDescendants().OfType<FillView>().Single(v => v.IsEffectivelyVisible).DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Window.GetVisualDescendants().OfType<HierarchyView>().First(v => v.IsEffectivelyVisible).DataContext!;
        public float At(float x, float z) => Session.Terrain!.World.Heights.Sample(x, z);
        public string SurfaceAt(float x, float z) { var m = Session.Mask!; var (px, py) = m.PixelAt(x, z); return m.Surfaces[m[px, py]].Name; }
        public FilledArea Area => Session.SelectedArea!;

        public async Task Ready()
        {
            await HeadlessUi.Until(() => Session.Mask is not null && !Session.IsGroundBusy);
            HeadlessUi.Pump(10);
        }

        public void Tap(PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, with);
            HeadlessUi.Pump(5);
            Window.KeyReleaseQwerty(key, with);
            HeadlessUi.Pump(5);
        }

        public Point On(float x, float z)
        {
            var h = Session.Terrain!.World.Heights;
            var q = View.Camera.WorldToScreen(new Vector3(x, h.SurfaceHeight(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void ClickAt(float x, float z, RawInputModifiers with = RawInputModifiers.None)
        {
            var p = On(x, z);
            Window.MouseMove(p, with);
            Window.MouseDown(p, MouseButton.Left, with);
            Window.MouseUp(p, MouseButton.Left, with);
            HeadlessUi.Pump(5);
        }

        public void Drag(float x, float z, float toX, float toZ, bool release = true)
        {
            var (a, b) = (On(x, z), On(toX, toZ));
            Window.MouseMove(a);
            Window.MouseDown(a, MouseButton.Left);
            for (int i = 1; i <= 5; i++) Window.MouseMove(a + (b - a) * (i / 5.0), RawInputModifiers.LeftMouseButton);
            if (release) Window.MouseUp(b, MouseButton.Left);
            HeadlessUi.Pump(5);
        }

        /// <summary>The options over the scene have the room they need.</summary>
        public void Fits()
        {
            var bar = Window.GetVisualDescendants().OfType<ToolOptionsView>().First(v => v.IsEffectivelyVisible);
            double right = bar.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or ToggleButton or ComboBox).Max(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), bar)!.Value.X);
            Assert.True(right <= bar.Bounds.Width, $"needs {right}, has {bar.Bounds.Width}");
        }

        public Control Named(string name) => Window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name && c.IsEffectivelyVisible);
        public void Click(string name)
        {
            var c = Named(name);
            var p = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value;
            Window.MouseMove(p);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            HeadlessUi.Pump(5);
        }

        /// <summary>Clicks the corners of a square of 80 m and its first corner again.</summary>
        public void Square(bool close = true)
        {
            ClickAt(560, 560);
            ClickAt(640, 560);
            ClickAt(640, 640);
            ClickAt(560, 640);
            if (close) ClickAt(560, 560);
        }
    }

    [Fact]
    public Task An_outline_is_drawn_closed_and_filled_and_undone() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.Digit9);
        Assert.True(d.Session is { IsFill: true, DrawsArea: true });
        Assert.Contains(d.Model.Hints, h => h is { Key: "Click", What: "first corner" });
        Assert.False(d.Named("NextButton").IsEffectivelyEnabled);

        d.Square(close: false);
        Assert.Equal(4, d.Session.AreaDrawing.Count);
        Assert.Equal("4 corners so far", d.Panel.SizeText);
        d.Tap(PhysicalKey.Backspace);
        Assert.Equal(3, d.Session.AreaDrawing.Count);
        d.ClickAt(560, 640);
        d.Window.MouseMove(d.On(600, 660));
        HeadlessUi.Pump(5);
        Assert.Equal((0, 4), d.Overlay.Drawn);
        EditorWindowTests.Shot(d.Window, "fill-drawing.png");
        Assert.False(d.Session.CanUndo);

        d.ClickAt(560, 560);
        Assert.False(d.Session.DrawsArea);
        Assert.Equal(4, d.Area.Points.Length);
        Assert.True(d.Area.IsFilled);
        Assert.Equal(35, d.Area.Height, 0.3f); // the average of its edge
        Assert.Equal(d.Area.Height, d.At(580, 600), 0.01f);
        Assert.Equal(d.Area.Height, d.At(620, 600), 0.01f);
        Assert.Equal(30, d.At(500, 600), 0.01f);
        Assert.StartsWith("0.6", d.Panel.SizeText);
        Assert.Contains("m³, up to", d.Panel.DugText);
        Assert.Contains("m³, up to", d.Panel.BankedText);
        Assert.Equal("Take back", d.Panel.TurnText);
        Assert.Equal((1, 4), d.Overlay.Drawn);
        Assert.Contains(d.Model.Hints, h => h is { Key: "Click an edge", What: "add a corner" });
        Assert.Equal("By hand", ((ComboBox)d.Named("AreaLayer")).SelectedItem);
        d.Fits();
        EditorWindowTests.Shot(d.Window, "fill-level.png");

        d.Tap(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(d.Session.AreaList);
        Assert.Null(d.Session.SelectedArea);
        Assert.True(d.Session.DrawsArea); // nothing left to pick
        Assert.Equal(34, d.At(580, 600), 0.01f);
        d.Tap(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Single(d.Session.AreaList);
        d.Window.Close();
    });

    [Fact]
    public Task Corners_are_dragged_added_and_removed() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.Digit9);
        d.Square();
        float before = d.At(660, 660);
        d.Drag(640, 640, 690, 690);
        Assert.Equal(690, d.Area.Points[2].X, 1f);
        Assert.NotEqual(before, d.At(660, 660));
        Assert.Equal(d.Area.Height, d.At(660, 660), 0.01f);
        d.Tap(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(640, d.Area.Points[2].X, 1f);
        Assert.Equal(before, d.At(660, 660), 0.001f);

        // On an edge: a new corner, which can be dragged on at once.
        d.Drag(600, 560, 600, 520);
        Assert.Equal(5, d.Area.Points.Length);
        Assert.Equal(520, d.Area.Points[1].Y, 1f);
        Assert.Equal(1, d.Session.AreaCorner);
        d.Tap(PhysicalKey.Delete);
        Assert.Equal(4, d.Area.Points.Length);

        // Escape while dragging leaves everything as it was.
        var points = d.Area.Points;
        d.Drag(640, 640, 690, 690, release: false);
        d.Tap(PhysicalKey.Escape);
        d.Window.MouseUp(d.On(690, 690), MouseButton.Left);
        HeadlessUi.Pump(5);
        Assert.Equal(points, d.Area.Points);
        Assert.True(d.Session.IsFill);

        // Beside it: none picked. On it: this one again.
        d.ClickAt(500, 700);
        Assert.Null(d.Session.SelectedArea);
        d.ClickAt(600, 600);
        Assert.NotNull(d.Session.SelectedArea);
        d.Tap(PhysicalKey.Delete);
        Assert.Empty(d.Session.AreaList);
        Assert.Equal(34, d.At(580, 600), 0.01f);
        d.Window.Close();
    });

    [Fact]
    public Task The_panel_changes_the_area() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.Digit9);
        d.Square();
        d.Panel.Height = "40";
        d.Session.CommitArea();
        Assert.Equal(40, d.At(600, 600), 0.01f);
        Assert.True(d.Panel.HasOwnHeight);

        // Ctrl and a click pick a height from the ground, as the button does.
        d.ClickAt(500, 600, RawInputModifiers.Control);
        d.Session.CommitArea();
        Assert.Equal(30, d.Area.Height, 0.2f);
        d.Click("PickButton");
        Assert.True(d.Session.IsPickingHeight);
        d.ClickAt(700, 600);
        d.Session.CommitArea();
        Assert.False(d.Session.IsPickingHeight);
        Assert.Equal(40, d.Area.Height, 0.2f);

        d.Click("ToRaise");
        d.Panel.By = "-3";
        d.Session.CommitArea();
        Assert.Equal(32, d.At(600, 600), 0.01f);
        Assert.Equal("nothing", d.Panel.BankedText);
        EditorWindowTests.Shot(d.Window, "fill-raise.png");
        d.Click("ToEven");
        d.Session.CommitArea();
        Assert.Equal(35, d.At(600, 600), 0.05f);
        EditorWindowTests.Shot(d.Window, "fill-even.png");
        d.Click("ToHeight");
        d.Panel.ResetCommand.Execute("height");
        d.Session.CommitArea();
        Assert.Equal(35, d.Area.Height, 0.3f);

        d.Click("TurnButton");
        Assert.Equal(34, d.At(580, 600), 0.01f);
        Assert.Equal("Fill", d.Panel.TurnText);
        d.Tap(PhysicalKey.Enter);
        d.View.Focus();
        if (!d.Area.IsFilled) d.Tap(PhysicalKey.Enter);
        Assert.Equal(d.Area.Height, d.At(580, 600), 0.01f);

        // Without filling again by itself the area waits for Enter.
        d.Session.RefillAreas = false;
        d.Panel.Height = "50";
        d.Session.CommitArea();
        Assert.True(d.Area.Stale);
        Assert.Equal(35, d.At(600, 600), 0.4f);
        d.View.Focus();
        d.Tap(PhysicalKey.Enter);
        Assert.Equal(50, d.At(600, 600), 0.01f);
        d.Click("NextButton");
        Assert.True(d.Session.DrawsArea);
        Assert.Equal("", d.Panel.Height); // the height was right for that place only
        d.Window.Close();
    });

    [Fact]
    public Task Areas_are_in_the_hierarchy() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.Digit9);
        d.Square();
        var row = d.Hierarchy.Rows.Single(r => r.Kind == HierarchyKind.Area);
        Assert.Equal("Area 1", row.Name);
        Assert.Same(row, d.Hierarchy.SelectedRow);
        d.Tap(PhysicalKey.Escape);
        Assert.Null(d.Session.SelectedArea);
        d.Hierarchy.SelectedRow = d.Hierarchy.Rows.Single(r => r.Kind == HierarchyKind.Area);
        Assert.Equal("Area 1", d.Area.Name);
        d.Panel.Name = "Helipad";
        HeadlessUi.Pump(5);
        Assert.Equal("Helipad", d.Hierarchy.Rows.Single(r => r.Kind == HierarchyKind.Area).Name);
        d.Hierarchy.TurnAreaCommand.Execute(d.Hierarchy.Rows.Single(r => r.Kind == HierarchyKind.Area));
        HeadlessUi.Pump(5);
        Assert.Equal("not filled", d.Hierarchy.Rows.Single(r => r.Kind == HierarchyKind.Area).CountText);
        d.Hierarchy.DeleteAreaCommand.Execute(d.Hierarchy.Rows.Single(r => r.Kind == HierarchyKind.Area));
        HeadlessUi.Pump(5);
        Assert.DoesNotContain(d.Hierarchy.Rows, r => r.Kind == HierarchyKind.Area);
        // Another brush: no areas on the list or in the scene.
        d.Tap(PhysicalKey.Digit1);
        Assert.False(d.Session.IsFill);
        Assert.False(d.Session.DrawsArea);
        d.Window.Close();
    });

    [Fact]
    public Task A_surface_fills_an_area_in_the_ground_mode() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, ground: true);
        await d.Ready();
        d.Tap(PhysicalKey.Digit7);
        Assert.True(d.Session is { IsFill: true, FillKind: AreaKind.Surface });
        d.Session.SetActiveSurface(1);
        d.Square();
        Assert.Equal(("my_dirt", "my_dirt", "my_grass"), (d.SurfaceAt(565, 565), d.SurfaceAt(635, 635), d.SurfaceAt(645, 600)));
        Assert.Contains("grass", d.Panel.WasText);
        Assert.Contains("this one is among them", d.Panel.TileText);
        Assert.Equal("Dirt", ((ComboBox)d.Named("AreaSurface")).SelectedItem);
        d.Fits();
        EditorWindowTests.Shot(d.Window, "fill-ground.png");

        // Another surface in the list, or picked from the ground, is another surface of the area.
        d.Panel.SurfaceIndex = 2;
        d.Session.CommitArea();
        Assert.Equal("my_rock", d.SurfaceAt(600, 600));
        d.ClickAt(500, 600, RawInputModifiers.Control);
        d.Session.CommitArea();
        Assert.Equal("my_grass", d.Area.Surface);
        d.Panel.SurfaceIndex = 1;
        d.Panel.Cover = "50";
        d.Session.CommitArea();
        int dirt = Enumerable.Range(0, 70).Sum(x => Enumerable.Range(0, 70).Count(z => d.SurfaceAt(565 + x, 565 + z) == "my_dirt"));
        Assert.InRange(dirt / 4900f, 0.35f, 0.65f);
        d.Click("TurnButton");
        Assert.Equal("my_grass", d.SurfaceAt(600, 600));
        d.Window.Close();
    });

    [Fact]
    public Task A_full_tile_is_said() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        // Six of the seven surfaces lie in every tile already.
        var d = new Desk(t, ground: true, (x, y) => (byte)(y % 40 == 0 && x % 40 < 5 ? x % 40 + 1 : 0));
        await d.Ready();
        d.Tap(PhysicalKey.Digit7);
        d.Session.SetActiveSurface(6);
        d.Session.EditArea(a => a with { GiveWay = 0 });
        d.Square();
        Assert.StartsWith("Not filled: ", d.Session.GroundText);
        Assert.Equal("not filled, no room", d.Panel.WasText);
        Assert.True(d.Panel.TileIsFull);
        d.Panel.MakeRoom = true;
        d.Session.CommitArea();
        Assert.Equal("my_forest", d.SurfaceAt(600, 600));
        Assert.Contains("gives way there", d.Panel.MakeRoomText);
        d.Window.Close();
    });

    [Fact]
    public Task Zones_and_measured_areas_give_their_outline() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Terrain!.World.Zones.Add(new Zone { Id = 1, Name = "Wood", Points = [new(560, 560), new(640, 560), new(600, 640)] });
        d.Tap(PhysicalKey.Digit9);
        Assert.True(d.Panel.HasZones);
        d.Panel.Zones.Single().Take.Execute(null);
        Assert.Equal(3, d.Area.Points.Length);
        Assert.True(d.Area.IsFilled);

        d.Session.Tool = EditTool.Measure;
        d.Session.MeasuresArea = true;
        foreach (var p in new Vector2[] { new(700, 560), new(760, 560), new(760, 620), new(700, 620) }) d.Session.AddMeasurePoint(new(p, null));
        d.Session.EndMeasure();
        HeadlessUi.Pump(10);
        Assert.True(d.Named("FillIt").IsEffectivelyVisible);
        EditorWindowTests.Shot(d.Window, "fill-measure.png");
        await d.Session.MeasureToFill(AreaKind.Height);
        Assert.Equal((2, 4), (d.Session.AreaList.Count(), d.Area.Points.Length));
        await d.Session.MeasureToFill(AreaKind.Surface);
        Assert.Equal(AreaKind.Surface, d.Area.Kind);
        d.Window.Close();
    });

    [Fact]
    public Task The_map_shows_and_changes_areas_too() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.Digit9);
        d.Session.AddAreas([[new(560, 560), new(640, 560), new(640, 640), new(560, 640)]]);
        d.Tap(PhysicalKey.M);
        HeadlessUi.Pump(20);
        Assert.True(d.View.IsMap);
        Assert.Equal((1, 4), d.Overlay.Drawn);
        EditorWindowTests.Shot(d.Window, "fill-map.png");
        d.Window.Close();
    });

    /// <summary>A place for houses and a field on the owner's island, to look at. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_filled() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        using var gpu = Rendering.GpuDevice.Create();
        using var renderer = new Rendering.SceneRenderer(gpu);
        void Shoot(string name)
        {
            HeadlessUi.Pump(20);
            int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
            using var scene = new Rendering.TerrainScene(gpu, s.Terrain!.World, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!));
            using var target = Rendering.RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, view.Camera, scene, s.View);
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            var file = t.File(name);
            Formats.Images.PngWriter.WriteBgra(file, target.ReadPixels(gpu), w, h);
            ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(file));
            EditorWindowTests.Shot(window, name);
        }
        Vector2[] place = [new(3070, 7530), new(3112, 7515), new(3158, 7528), new(3170, 7572), new(3150, 7612), new(3100, 7618), new(3064, 7580)];
        view.Camera.LookAt(new(3115, 12, 7568), 0.5f, -0.55f, 230);
        s.SetHeightTool(HeightTool.Area);
        s.AddAreas([place]);
        Shoot("fill-meravos-height.png");
        s.SetSurfaceTool(SurfaceTool.Area);
        await HeadlessUi.Until(() => s.Mask is not null && !s.IsGroundBusy);
        s.SetActiveSurface(s.Mask!.Surfaces.FindIndex(x => x.Name.Contains("dirt", StringComparison.OrdinalIgnoreCase)));
        s.AddAreas([place]);
        Shoot("fill-meravos-ground.png");
        window.Close();
    });
}
