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
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Ground mode's page for the satellite picture: painting in the window, undo, the tiles and the project.</summary>
public class PictureModeTests
{
    private static readonly Vector3 Blue = new(40, 80, 140), Red = new(200, 40, 40), Green = new(40, 160, 40), Field = new(92, 107, 65);
    private static readonly (string Name, byte R, byte G, byte B)[] Kinds = [("my_grass", 0, 255, 0), ("my_dirt", 150, 90, 30), ("my_rock", 120, 120, 120)];

    /// <summary>The editor window on a flat terrain of 1,280 m: blue, with a red square of 80 m around 700, 700. Dirt in the west, grass in the east.</summary>
    private sealed class Desk
    {
        public static async Task<Desk> Open(TempFolder t, bool picture = true, bool page = true)
        {
            var w = LayerWriterTests.World(t, (x, _) => (byte)(x < 500 ? 1 : 0));
            w.SavedMask = new SurfaceMask(1280, 1, w.Mask!.Tiles, Kinds.Select(k => new GroundSurface(k.Name, null, @"a3\map_data\gdt_co.paa", k.R, k.G, k.B)), w.Mask.Pixels).Saved();
            w.Mask = null;
            var drive = new ProjectDrive(t.File("P"));
            Directory.CreateDirectory(drive.Root);
            var d = new Desk(new EditorSession(HeadlessUi.Settings(t)) { Terrain = new(w, null, drive, []) });
            await HeadlessUi.Until(() => d.Session.Terrain is not null);
            Assert.True(await d.Session.EnsureMaskAsync());
            if (picture)
            {
                Assert.True(await d.Session.UseSatelliteAsync(Plain(t, Blue, PictureSpot.Whole(1280))));
                Assert.True(await d.Session.UseSatelliteAsync(Plain(t, Red, new(660, 660, 80, 80))));
            }
            d.View.Camera.LookAt(new Vector3(600, 5, 600), 0, -0.9f, 200);
            d.View.Focus();
            d.Tap(PhysicalKey.G);
            if (page) d.Click(d.Named("PicturePage"));
            d.View.Focus();
            HeadlessUi.Pump(10);
            return d;
        }

        public static FileSource Plain(TempFolder t, Vector3 c, PictureSpot spot) =>
            new(PictureFile.Read(Photo.Save(t.File($"p{Guid.NewGuid():N}.png"), Photo.Plain(64, 64, (byte)c.X, (byte)c.Y, (byte)c.Z), 64, 64)), spot, null);

        private Desk(EditorSession session)
        {
            Session = session;
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
        }

        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public bool Shows<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible);
        public PictureViewModel Panel => ((GroundViewModel)Find<GroundView>().DataContext!).Picture;
        public ColoursViewModel Colours => (ColoursViewModel)Find<ColoursView>().DataContext!;
        public HierarchyRow Row(string name) => ((HierarchyViewModel)Find<HierarchyView>().DataContext!).Rows.Single(r => r.Name == name);
        public Control Named(string name) => Window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name && c.IsEffectivelyVisible);
        public NewSatellite Now => Session.Terrain!.World.NewSatellite!;

        /// <summary>What the views draw there, decoded from the tiles for the graphics card.</summary>
        public Vector3 At(float x, float z) => Session.PictureColourAt(new(x, 5, z))!.Value;

        public void Tap(PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, with);
            HeadlessUi.Pump(5);
            Window.KeyReleaseQwerty(key, with);
            HeadlessUi.Pump(5);
        }

        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new Vector3(x, 5, z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void Stroke(float x, float z, float toX, float toZ, RawInputModifiers with = RawInputModifiers.None, bool release = true)
        {
            var (a, b) = (On(x, z), On(toX, toZ));
            Window.MouseMove(a, with);
            Window.MouseDown(a, MouseButton.Left, with);
            for (int i = 1; i <= 10; i++) Window.MouseMove(a + (b - a) * (i / 10.0), with | RawInputModifiers.LeftMouseButton);
            if (release) Window.MouseUp(b, MouseButton.Left, with);
            HeadlessUi.Pump(5);
        }

        public void ClickOn(float x, float z, RawInputModifiers with = RawInputModifiers.None)
        {
            Window.MouseMove(On(x, z), with);
            Window.MouseDown(On(x, z), MouseButton.Left, with);
            Window.MouseUp(On(x, z), MouseButton.Left, with);
            HeadlessUi.Pump(5);
        }

        public void Click(Control c)
        {
            var p = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value;
            Window.MouseMove(p);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            HeadlessUi.Pump(5);
        }

        /// <summary>None but that there is no 3D picture off the screen.</summary>
        public void NoErrors() => Assert.DoesNotContain(Session.Log, l => l.Level == LogLevel.Error && !l.Text.Contains("Direct3D"));

        /// <summary>Full, plain colour.</summary>
        public void Flat()
        {
            var p = Session.Picture;
            (p.Detail, p.Variation, p.Edge) = (0, 0, 0);
            Session.PaintEdited();
        }
    }

    private static void Near(Vector3 want, Vector3 got, float off = 9) => Assert.True(Vector3.Distance(want, got) <= off, $"{got} instead of {want}");

    [Fact]
    public Task The_page_is_beside_the_surfaces_and_brings_its_own_tools_and_colours() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t, page: false);
        Assert.False(d.Session.IsPicture);
        Assert.True(d.Shows<SurfacesView>());
        Assert.False(d.Shows<ColoursView>());

        d.Click(d.Named("PicturePage"));
        Assert.True(d.Session.IsPicture);
        Assert.True(d.Shows<PictureView>());
        Assert.True(d.Shows<ColoursView>());
        Assert.False(d.Shows<SurfacesView>());
        Assert.Contains(d.Model.Hints, h => h.ToString()!.Contains("colour"));
        Assert.True(d.Row("Imported picture").IsLocked);
        Assert.Equal("1,280 px, 1 m a pixel", d.Panel.SizeText);
        Assert.Equal("9 to write when you pack", d.Panel.TilesText);
        Assert.Equal(["Grass", "Dirt", "Rock"], d.Colours.Items.Select(i => i.Name.Replace("My ", "")).Select(n => char.ToUpper(n[0]) + n[1..]));

        // The keys pick the tools; 7 and 8 do nothing here.
        d.View.Focus();
        foreach (var (key, tool) in new[] { (PhysicalKey.Digit2, PictureTool.Copy), (PhysicalKey.Digit3, PictureTool.Adjust), (PhysicalKey.Digit4, PictureTool.Soften),
                     (PhysicalKey.Digit5, PictureTool.Ground), (PhysicalKey.Digit6, PictureTool.Restore), (PhysicalKey.Digit7, PictureTool.Restore), (PhysicalKey.Digit1, PictureTool.Colour) })
        {
            d.Tap(key);
            Assert.Equal(tool, d.Session.Picture.Tool);
            Assert.True(d.Panel.Tools.Single(i => i.IsActive).Tool == tool);
            EditorWindowTests.Shot(d.Window, $"picture-tool-{tool}.png");
        }
        d.Click(d.Named("SurfacePage"));
        Assert.False(d.Session.IsPicture);
        Assert.True(d.Session.IsGround);
        Assert.True(d.Shows<SurfacesView>());
        Assert.False(d.Shows<ColoursView>());

        // The page is kept while the objects are at work.
        d.Click(d.Named("PicturePage"));
        d.View.Focus();
        d.Tap(PhysicalKey.G);
        Assert.False(d.Session.IsPicture);
        Assert.False(d.Shows<ColoursView>());
        d.Tap(PhysicalKey.G);
        Assert.True(d.Session.IsPicture);
        Assert.True(d.Shows<ColoursView>());
    });

    [Fact]
    public Task A_colour_is_painted_undone_restored_and_given_up() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        d.Stroke(560, 600, 620, 600);
        Near(Field, d.At(590, 600));
        Near(Blue, d.At(590, 640));
        Assert.StartsWith("Paint a colour: 1,", d.Session.GroundText); // 60 m by 22 m and the two ends: about 1,700 m²
        Assert.Contains("m²", d.Row("Painted by hand").CountText);
        Assert.Equal(["#5C6B41"], d.Session.Terrain!.World.PictureColours);
        Assert.Equal("1", d.Colours.Lists[1].CountText);

        d.Tap(PhysicalKey.Z, RawInputModifiers.Control);
        if (Vector3.Distance(d.At(590, 600), Blue) > 9) d.Session.Undo(); // Ctrl+Z may lie on another key of this keyboard
        Near(Blue, d.At(590, 600));
        Assert.Null(d.Now.Under);
        Assert.Equal("", d.Row("Painted by hand").CountText);
        d.Session.Redo();
        Near(Field, d.At(590, 600));

        // Shift takes it back under the brush, and only there.
        d.Stroke(560, 600, 575, 600, RawInputModifiers.Shift);
        Near(Blue, d.At(565, 600));
        Near(Field, d.At(612, 600));

        // Esc while the button is down.
        d.Stroke(560, 560, 620, 560, release: false);
        Assert.True(d.Session.IsPainting);
        d.Tap(PhysicalKey.Escape);
        Assert.False(d.Session.IsPainting);
        d.Window.MouseUp(d.On(620, 560), MouseButton.Left);
        Near(Blue, d.At(590, 560));
        Assert.Equal(PictureTool.Colour, d.Session.Picture.Tool);
        d.NoErrors();
    });

    /// <summary>On a real graphics card: textures of another size put the terrain there anew, with what was painted meanwhile.</summary>
    [Fact]
    public Task Another_texture_size_keeps_what_was_painted() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        d.Stroke(560, 600, 620, 600);
        var s = d.Session;
        var form = new SettingsViewModel(s) { LookIndex = 1 };
        try { s.Shared.Start(null); }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { Assert.Skip("No graphics card: " + e.Message); }
        await HeadlessUi.Until(() => s.Shared.Scene is not null);
        d.View.Camera.LookAt(new Vector3(590, 5, 600), 0, -1.2f, 60);
        s.View.ShowSatellite = true;
        Vector3 Middle(int samples)
        {
            using var target = DiGii.TerrainStudio.Rendering.RenderTarget.Create(s.Shared.Gpu!, 320, 200, samples: (uint)samples);
            s.Shared.Renderer!.Render(target, d.View.Camera, s.Shared.Scene!, s.View);
            var p = target.ReadPixels(s.Shared.Gpu!);
            int k = (160 + 100 * 320) * 4;
            return new(p[k + 2], p[k + 1], p[k]);
        }
        var first = s.Shared.Scene!;
        var (painted, bytes) = (Middle(4), first.SatelliteBytes);
        Assert.True(painted.Z < painted.Y, $"the green stroke is not to be seen: {painted}");
        form.PictureIndex = 1;
        Assert.NotSame(first, s.Shared.Scene);
        Assert.InRange(s.Shared.Scene!.SatelliteBytes, bytes / 4 - 100_000, bytes / 4 + 100_000);
        foreach (int samples in new[] { 1, 2, 4, 8 }) Assert.True(Vector3.Distance(painted, Middle(samples)) < 12, $"{samples} samples: {painted} became {Middle(samples)}");
        // Painting goes on in the smaller picture, and what needs no other textures leaves the scene alone.
        var smaller = s.Shared.Scene!;
        form.Distance = "5000";
        Assert.Same(smaller, s.Shared.Scene);
        s.Undo();
        Assert.True(Middle(4).Z > Middle(4).Y, "the undone stroke is still to be seen");
        form.ResetCommand.Execute("picture");
        Assert.Equal(bytes, s.Shared.Scene!.SatelliteBytes);
        Assert.True(Middle(4).Z > Middle(4).Y);
        d.NoErrors();
        d.Window.Close();
    });

    [Fact]
    public Task A_colour_is_taken_from_the_scene_and_kept() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.ClickOn(700, 690, RawInputModifiers.Control);
        Near(Red, SatelliteSettings.Read(d.Session.Picture.Colour)!.Value, 6);
        Assert.Null(d.Now.Under); // nothing was painted

        // The button does the same with a plain click, once.
        d.Click(d.Named("PickButton"));
        Assert.True(d.Session.IsPicking);
        d.ClickOn(600, 600);
        Near(Blue, SatelliteSettings.Read(d.Session.Picture.Colour)!.Value, 6);
        Assert.False(d.Session.IsPicking);
        Assert.Null(d.Now.Under);
        d.Click(d.Named("PickButton"));
        d.View.Focus();
        d.Tap(PhysicalKey.Escape);
        Assert.False(d.Session.IsPicking);

        d.Dialogs.TextAnswers.Enqueue("Deep water");
        await d.Colours.KeepCommand.ExecuteAsync(null);
        Assert.Equal(2, d.Colours.ListIndex);
        Assert.Equal("Deep water", d.Colours.Items.Single().Name);
        Assert.Equal(d.Colours.Items[0], d.Colours.Selected);
        EditorWindowTests.Shot(d.Window, "picture-own-colour.png");
        d.Colours.ListIndex = 0;
        d.Colours.Selected = d.Colours.Items[1];
        Assert.Equal(d.Colours.Items[1].Colour, d.Session.Picture.Colour);
        d.Colours.ListIndex = 2;
        d.Colours.DropCommand.Execute(d.Colours.Items[0]);
        Assert.Empty(d.Colours.Items);
    });

    [Fact]
    public Task Another_spot_is_copied_once_it_is_set() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Tap(PhysicalKey.Digit2);
        d.Session.Picture.Match = false;
        d.Session.Picture.Edge = 0;
        d.Session.Picture.Radius = 15;
        d.ClickOn(580, 580);
        Assert.Contains("copy from", d.Session.GroundText);
        Assert.Null(d.Now.Under);
        Assert.Equal("not set", d.Panel.SourceText);

        d.Click(d.Named("SetSource"));
        Assert.True(d.Session.IsPicking);
        d.ClickOn(700, 700);
        Assert.False(d.Session.IsPicking);
        d.Stroke(600, 600, 610, 600);
        Near(Red, d.At(600, 600));
        Near(Red, d.At(610, 600));
        Near(Blue, d.At(600, 625));
        Assert.Equal("141 m to the north-east", d.Panel.SourceText);
        Assert.True(Vector2.Distance(new(660, 640), d.Session.CopySourceAt(new(560, 540))!.Value) < 0.1f);
        EditorWindowTests.Shot(d.Window, "picture-copy.png");
        d.Session.Picture.Along = false;
        Assert.True(Vector2.Distance(new(700, 700), d.Session.CopySourceAt(new(560, 540))!.Value) < 0.1f);
    });

    [Fact]
    public Task Without_a_picture_the_brush_says_what_to_do() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t, picture: false);
        Assert.Equal("none yet", d.Panel.SizeText);
        d.Stroke(560, 600, 620, 600);
        Assert.Contains("no satellite picture yet", d.Session.GroundText);
        Assert.False(d.Session.CanUndo);
        EditorWindowTests.Shot(d.Window, "picture-none.png");
    });

    [Fact]
    public Task Its_bars_fit_beside_a_docked_map() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        foreach (var width in new[] { 1920, 1600, 1500, 1280 })
        {
            d.Window.Width = width;
            foreach (var key in new[] { PhysicalKey.Digit1, PhysicalKey.Digit2, PhysicalKey.Digit6 })
            {
                d.Tap(key);
                HeadlessUi.Pump(10);
                Fits(d, $"scene {width} {key}");
            }
            d.Session.ShowPicturePage(false);
            HeadlessUi.Pump(10);
            Fits(d, $"scene {width} surfaces");
            d.Tap(PhysicalKey.M);
            HeadlessUi.Pump(10);
            Assert.True(d.View.IsMap);
            Fits(d, $"map {width} surfaces");
            d.Session.ShowPicturePage(true);
            HeadlessUi.Pump(10);
            Fits(d, $"map {width}");
            EditorWindowTests.Shot(d.Window, $"picture-map-{width}.png");
            d.Click(d.Named("PicturePage")); // a click on the page in use changes nothing
            Assert.True(((Avalonia.Controls.Primitives.ToggleButton)d.Named("PicturePage")).IsChecked);
            d.View.Focus();
            d.Tap(PhysicalKey.M);
            HeadlessUi.Pump(10);
        }

        static void Fits(Desk d, string where)
        {
            var bar = d.Find<ToolOptionsView>();
            foreach (var c in bar.GetVisualDescendants().OfType<Control>().Where(c => c is Button or NumberField && c.IsEffectivelyVisible))
            {
                var right = c.TranslatePoint(new Point(c.Bounds.Width, 0), bar)!.Value.X;
                Assert.True(right <= bar.Bounds.Width + 0.5, $"{where}: {c.Name ?? c.GetType().Name} ends at {right:0}, the bar at {bar.Bounds.Width:0}");
            }
        }
    });

    // ---- Beside the window ----

    private static void Stroke(EditorSession s, float x, float z, float toX, bool restore = false)
    {
        Assert.True(s.BeginPaint(new(x, 5, z), restore), s.GroundText);
        for (float at = x; at < toX; at += 7) s.PaintTo(new(at, z));
        s.PaintTo(new(toX, z));
        s.EndPaint();
    }

    [Fact]
    public Task Hand_painting_goes_into_the_tiles_and_comes_back_after_them() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        var (s, layers) = (d.Session, t.File(@"P\z\t\addons\yard\data\layers"));
        async Task<int> Write()
        {
            var plan = await s.PlanLayersAsync(layers, everything: false);
            Assert.True(plan is not null, s.Log.LastOrDefault()?.Text);
            int n = plan.SatelliteTiles;
            Assert.True(await s.WriteLayersAsync(s.Terrain!, plan), s.Log.LastOrDefault()?.Text);
            return n;
        }
        Vector3 Tile(int x, int z) // tile 1, 1 has the middle of the terrain
        {
            var tile = PngReader.ReadRgba(new MemoryStream(File.ReadAllBytes(Path.Combine(layers, "S_001_001_lco.png")))).Rgba;
            int i = (x - 464 + (1280 - z - 464) * 512) * 4;
            return new(tile[i], tile[i + 1], tile[i + 2]);
        }
        Assert.Equal(9, await Write());
        Assert.Null(d.Now.Sheet);

        // Only what the stroke touches is written, and undone before that nothing is.
        Stroke(s, 600, 600, 660);
        s.Undo();
        Assert.Null(d.Now.Sheet);
        s.Redo();
        Assert.Equal(1, await Write());
        Near(Field, Tile(630, 600), 3);
        Near(Blue, Tile(630, 640), 3);
        Near(Field, d.At(630, 600));
        Assert.NotNull(d.Now.Under);

        // Undone afterwards the tiles have to be written again.
        s.Undo();
        Near(Blue, d.At(630, 600));
        Assert.Equal(1, await Write());
        Near(Blue, Tile(630, 600), 3);

        // Restore still knows what was there after the tiles have the paint.
        s.Redo();
        Near(Field, d.At(630, 600));
        await Write();
        s.SetPictureTool(PictureTool.Restore);
        s.Picture.Edge = 0;
        s.Picture.Radius = 40;
        Stroke(s, 600, 600, 660);
        Near(Blue, d.At(630, 600));
        Assert.Equal(1, await Write());
        Near(Blue, Tile(630, 600), 3);
        d.NoErrors();
    });

    [Fact]
    public Task Over_a_painted_surface_the_last_brush_counts() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        var (s, mask) = (d.Session, d.Session.Mask!);
        s.SetSurfaceTool(SurfaceTool.Paint);
        s.SetActiveSurface(2);
        s.Paint.Radius = 30;
        Assert.True(s.BeginPaint(new(600, 5, 600)));
        s.EndPaint();
        Assert.Equal((2, 0), (mask[600, 680], mask.Shown(600, 680))); // the tint is laid over the picture

        s.SetPictureTool(PictureTool.Colour);
        s.Picture.Radius = 10;
        Stroke(s, 600, 600, 604);
        Near(Field, d.At(600, 600));
        Assert.Equal((2, 2), (mask[600, 680], mask.Shown(600, 680))); // the paint is final: no tint over it
        Assert.Equal((2, 0), (mask[620, 680], mask.Shown(620, 680)));
        s.Undo();
        Near(Blue, d.At(600, 600));
        Assert.Equal((2, 0), (mask[600, 680], mask.Shown(600, 680)));
        s.Undo();
        Assert.Equal((0, 0), (mask[600, 680], mask.Shown(600, 680)));
        s.Redo();
        s.Redo();
        Near(Field, d.At(600, 600));
        Assert.Equal((2, 2), (mask[600, 680], mask.Shown(600, 680)));
    });

    [Fact]
    public Task A_new_picture_can_be_undone_with_the_paint_that_was_on_the_old_one() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        Stroke(d.Session, 600, 600, 640);
        Assert.True(await d.Session.UseSatelliteAsync(Desk.Plain(t, Green, PictureSpot.Whole(1280))));
        Near(Green, d.At(620, 600));
        Assert.Null(d.Now.Under);
        Assert.Equal("", d.Row("Painted by hand").CountText);
        d.Session.Undo();
        Near(Field, d.At(620, 600));
        Assert.NotNull(d.Now.Under);
        d.Session.Undo();
        Near(Blue, d.At(620, 600));
        d.Session.Redo();
        d.Session.Redo();
        Near(Green, d.At(620, 600));
        Stroke(d.Session, 600, 600, 640);
        Near(Field, d.At(620, 600));
        Near(Green, d.At(620, 640));
    });

    [Fact]
    public Task The_project_keeps_the_paint_what_was_under_it_and_the_colours() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        Stroke(d.Session, 600, 600, 640);
        Assert.True(await d.Session.SaveAsync(t.File("yard.dtsproj")));
        var w = ProjectFile.Load(t.File("yard.dtsproj")).World;
        Assert.Equal(["#5C6B41"], w.PictureColours);
        Assert.Equal(d.Now.Painted.OrderBy(p => p.Key), w.NewSatellite!.Painted.OrderBy(p => p.Key));
        foreach (int b in d.Now.Under!.Blocks) Assert.Equal(d.Now.Under.Get(b), w.NewSatellite.Under!.Get(b));
        foreach (int b in d.Now.Sheet!.Blocks) Assert.Equal(d.Now.Sheet.Get(b), w.NewSatellite.Sheet!.Get(b));

        // The tiles have the paint: only what was under it is still needed.
        var plan = await d.Session.PlanLayersAsync(t.File(@"P\z\t\addons\yard\data\layers"), everything: false);
        Assert.True(plan is not null && await d.Session.WriteLayersAsync(d.Session.Terrain!, plan), d.Session.Log.LastOrDefault()?.Text);
        Assert.True(await d.Session.SaveAsync(t.File("yard.dtsproj")));
        w = ProjectFile.Load(t.File("yard.dtsproj")).World;
        Assert.Null(w.NewSatellite!.Sheet);
        Assert.Equal(d.Now.Under.Blocks.Order(), w.NewSatellite.Under!.Blocks.Order());

        // Opened again the paint can still be taken back.
        await d.Session.OpenAsync(t.File("yard.dtsproj"));
        await HeadlessUi.Until(() => !d.Session.IsLoading);
        Assert.True(await d.Session.EnsureMaskAsync());
        Near(Field, d.At(620, 600));
        d.Session.SetPictureTool(PictureTool.Restore);
        d.Session.Picture.Edge = 0;
        d.Session.Picture.Radius = 40;
        Stroke(d.Session, 600, 600, 640);
        Near(Blue, d.At(620, 600));
        d.NoErrors();
    });

    /// <summary>What the views get while a stroke goes on is what they would get from the whole picture packed anew.</summary>
    [Fact]
    public Task The_views_see_exactly_what_was_painted() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        var parts = new List<TilePart>();
        d.Session.PicturePainted += (p, _) => parts.AddRange(p);
        d.Session.Picture.Radius = 25;
        Stroke(d.Session, 940, 700, 990); // over the seam of two tiles
        var look = d.Session.Terrain!.Satellite!;
        Assert.Equal([(1, 1), (2, 1)], parts.Select(p => (p.Column, p.Row)).Distinct().Order());
        Assert.Equal(Enumerable.Range(0, look.MipLevels), parts.Select(p => p.Level).Distinct().Order());
        int block = look.Format == BlockFormat.Bc1 ? 8 : 16;
        foreach (var last in parts.GroupBy(p => (p.Column, p.Row, p.Level, X: p.X, p.Y, p.Width, p.Height)).Select(g => g.Last()).TakeLast(4))
            for (int y = 0; y < last.Height / 4; y++)
                Assert.True(look.Data[last.Column, last.Row]![last.Level].AsSpan((last.X / 4 + (last.Y / 4 + y) * ((look.Width >> last.Level) / 4)) * block, last.Width / 4 * block)
                    .SequenceEqual(last.Data.AsSpan(y * last.Width / 4 * block, last.Width / 4 * block)));
        // Both tiles have the same colours where they overlap.
        var picture = SatellitePicture.Render(look, 1280, 1280);
        var (left, right) = (BlockColours.Decode(look.Data[1, 1]![0], 512, 512, look.Format), BlockColours.Decode(look.Data[2, 1]![0], 512, 512, look.Format));
        for (int y = 100; y < 400; y++)
            for (int x = 0; x < 32; x++)
                Assert.True(left.AsSpan((480 + x + y * 512) * 4, 4).SequenceEqual(right.AsSpan((x + y * 512) * 4, 4)), $"the two tiles differ at {x}, {y}");
        for (int x = 945; x < 985; x++)
        {
            var c = d.At(x + 0.5f, 700.5f);
            int i = (x + (1279 - 700) * 1280) * 4;
            Near(new(picture[i], picture[i + 1], picture[i + 2]), c, x < 960 ? 1 : 2);
            Assert.True(Vector3.Distance(c, Blue) > 25, $"{c} at {x}");
        }
    });

    /// <summary>On request (DTS_TEST_SHOTS): the page on a real terrain with the picture of the graphics card. Its files are only read.</summary>
    [Fact]
    public Task Meravos_on_the_picture_page() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        for (int i = 0; i < 3; i++) dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        s.Shared.Start(null);
        await HeadlessUi.Until(() => s.Shared.Scene is not null);
        HeadlessUi.Pump(20);
        s.SwitchGround();
        await HeadlessUi.Until(() => s.Mask is not null && !s.IsGroundBusy);
        s.ShowPicturePage(true);
        HeadlessUi.Pump(40);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        var mask = s.Mask!;
        var heights = s.Terrain!.World.Heights;
        var (px, pz) = (from r in Enumerable.Range(4, 14) from c in Enumerable.Range(4, 14)
                        where mask.SurfacesIn(c, r) is > 3 and < 6
                        let at = mask.WorldAt(c * mask.Tiles.StepPx + 240, r * mask.Tiles.StepPx + 240)
                        where heights.Sample(at.Item1, at.Item2) > 8 select at).First();
        view.Camera.LookAt(new Vector3(px, heights.Sample(px, pz), pz), 0.4f, -0.75f, 160);
        HeadlessUi.Pump(5);
        s.Shared.WantGameLook(); // a view asks for it when it draws, which it does not without a screen
        await HeadlessUi.Until(() => { s.Shared.Scene!.Objects.Models.LoadWanted(); return s.Shared.Scene.MiddleView is not null; }, 80); // the models come first, for up to 60 s
        var times = new List<double>();
        void Drag(double x0, double y0, double x1, double y1)
        {
            var a = view.TranslatePoint(new Point(view.Bounds.Width * x0, view.Bounds.Height * y0), window)!.Value;
            var b = view.TranslatePoint(new Point(view.Bounds.Width * x1, view.Bounds.Height * y1), window)!.Value;
            window.MouseMove(a);
            window.MouseDown(a, MouseButton.Left);
            for (int i = 1; i <= 40; i++)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                window.MouseMove(a + (b - a) * (i / 40.0) + new Point(0, 18 * Math.Sin(i / 5.0)), RawInputModifiers.LeftMouseButton);
                view.PaintOn();
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            var end = System.Diagnostics.Stopwatch.StartNew();
            window.MouseUp(b, MouseButton.Left);
            times.Add(end.Elapsed.TotalMilliseconds);
            HeadlessUi.Pump(5);
        }
        string Lap(string what)
        {
            var text = $"{what}: first {times[0]:0} ms, then {times.Skip(1).Take(39).Average():0.0} ms, most {times.Skip(1).Take(39).Max():0} ms, end {times[^1]:0} ms";
            times.Clear();
            return text;
        }
        var laps = new List<string>();
        {
            var a = view.TranslatePoint(new Point(300, 300), window)!.Value;
            var hover = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 40; i++) window.MouseMove(a + new Point(i * 5, 0));
            laps.Add($"only moving: {hover.Elapsed.TotalMilliseconds / 40:0.0} ms");
            Assert.True(s.BeginPaint(s.CursorGround!.Value));
            var at = s.CursorGround.Value;
            hover.Restart();
            for (int i = 0; i < 40; i++) s.PaintTo(new(at.X + i * 1.5f, at.Z));
            laps.Add($"only the brush: {hover.Elapsed.TotalMilliseconds / 40:0.0} ms");
            s.CancelPaint();
        }
        Drag(0.25, 0.65, 0.75, 0.45);
        laps.Add(Lap("11 m"));
        Assert.StartsWith("Paint a colour", s.GroundText);
        Shot("picture-page.png");
        s.Picture.Only = true;
        s.PaintEdited();
        Shot("picture-page-plain.png");
        s.Picture.Only = false;
        s.Undo();
        foreach (var radius in new[] { 60f, 250f })
        {
            s.Picture.Radius = radius;
            s.PaintEdited();
            Drag(0.3, 0.6, 0.7, 0.5);
            laps.Add(Lap($"{radius} m"));
            s.Undo();
        }
        s.Picture.Radius = 17;
        s.SetPictureTool(PictureTool.Copy);
        s.SetCopySource(new(px + 60, pz + 40));
        Drag(0.3, 0.6, 0.6, 0.5);
        Shot("picture-page-copy.png");
        File.WriteAllLines(Path.Combine(folder!, "picture-times.txt"), laps);
        Assert.DoesNotContain(s.Log, l => l.Level == LogLevel.Error && !l.Text.Contains("Direct3D"));

        void Shot(string file)
        {
            HeadlessUi.Pump(10);
            int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
            view.PrepareScene();
            using (var target = RenderTarget.Create(s.Shared.Gpu!, w, h))
            {
                for (int i = 0; i < 3; i++)
                {
                    s.Shared.Renderer!.Render(target, view.Camera, s.Shared.Scene, s.View);
                    if (i < 2) s.Shared.Scene!.Objects.Models.LoadWanted();
                }
                PngWriter.WriteBgra(t.File(file), target.ReadPixels(s.Shared.Gpu!), w, h);
            }
            ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(t.File(file)));
            HeadlessUi.Pump(20);
            EditorWindowTests.Shot(window, file);
        }
    });

    [Fact]
    public Task The_scene_shows_the_paint_at_once_and_the_grain_of_the_game() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.Flat();
        try { d.Session.Shared.Start(null); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); }
        await HeadlessUi.Until(() => d.Session.Shared.Scene is not null);
        HeadlessUi.Pump(20);
        d.View.Camera.LookAt(new Vector3(600, 5, 600), 0, -0.9f, 200); // it went to its start view
        var shared = d.Session.Shared;
        byte[] Seen()
        {
            d.View.PrepareScene();
            using var target = RenderTarget.Create(shared.Gpu!, 400, 200);
            shared.Renderer!.Render(target, d.View.Camera, shared.Scene, d.Session.View);
            return target.ReadPixels(shared.Gpu!);
        }
        static int Other(byte[] a, byte[] b) => Enumerable.Range(0, a.Length / 4).Count(i => Math.Abs(a[i * 4] - b[i * 4]) + Math.Abs(a[i * 4 + 1] - b[i * 4 + 1]) + Math.Abs(a[i * 4 + 2] - b[i * 4 + 2]) > 12);

        // Grain: dark and light lines, one block of four pixels.
        shared.Scene!.SetMiddle(4, [[0xFF, 0xFF, 0x00, 0x00, 0x00, 0x55, 0x00, 0x55]]);
        d.Session.Picture.Only = true;
        d.Session.PaintEdited();
        var plain = Seen();
        d.Session.Picture.Only = false;
        d.Session.PaintEdited();
        Assert.True(Other(plain, Seen()) > 5000, "the grain does not show");
        d.Session.Picture.Only = true;
        d.Session.PaintEdited();
        Assert.Equal(0, Other(plain, Seen()));

        // While the button is still down.
        Assert.True(d.Session.BeginPaint(new(600, 5, 600)));
        d.Session.PaintTo(new(630, 600));
        var painting = Seen();
        Assert.InRange(Other(plain, painting), 300, 40000);
        d.Session.CancelPaint();
        Assert.Equal(0, Other(plain, Seen()));
        Stroke(d.Session, 600, 600, 630);
        Assert.InRange(Other(plain, Seen()), 300, 40000);
        d.Session.Undo();
        Assert.Equal(0, Other(plain, Seen()));
        d.Session.Redo();
        Assert.InRange(Other(plain, Seen()), 300, 40000);
    });

    [Fact]
    public void Blocks_are_taken_out_of_a_sheet_and_a_new_one_keeps_them_apart()
    {
        var a = new PixelSheet(600, 600);
        byte[] Fill(byte v) { var p = new byte[256 * 256 * 3]; Array.Fill(p, v); return p; }
        a.Put(0, Fill(1));
        a.Put(4, Fill(2));
        var b = a.Another();
        b.Put(0, Fill(3));
        Assert.Equal([0], b.Blocks);
        Assert.Equal((1, 3), (a.Get(0)![0], b.Get(0)![0]));
        var c = a.Without([0]);
        Assert.Equal([4], c.Blocks);
        Assert.True(a.Has(0));
        Assert.False(c.Has(0));
        Assert.Equal([0, 4], b.Over(c).Blocks.Order());
    }
}
