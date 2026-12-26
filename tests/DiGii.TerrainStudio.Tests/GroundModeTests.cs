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
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Ground mode in the editor window: painting, the two panels, masks that come in and go out, and the project.</summary>
public class GroundModeTests
{
    private static readonly (string Name, byte R, byte G, byte B)[] Kinds =
        [("my_grass", 0, 255, 0), ("my_dirt", 150, 90, 30), ("my_rock", 120, 120, 120), ("my_sand", 255, 230, 120), ("my_forest", 0, 90, 0), ("my_gravel", 200, 200, 200), ("my_mud", 80, 50, 10), ("my_dry_grass", 200, 220, 0)];

    /// <summary>The editor window on a flat terrain of 1,280 m whose ground is grass, but for what a test lays on it.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t, bool ground = true, Func<int, int, byte>? lies = null)
        {
            var yard = new SnappingTests.Yard(t);
            var pixels = new byte[1280 * 1280];
            if (lies is not null) for (int y = 0; y < 1280; y++) for (int x = 0; x < 1280; x++) pixels[x + y * 1280] = lies(x, y);
            yard.World.SavedMask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), Kinds.Select(k => new GroundSurface(k.Name, null, null, k.R, k.G, k.B)), pixels).Saved();
            Session = yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(600, 5, 600), 0, -0.9f, 200);
            View.Focus();
            if (ground) Tap(PhysicalKey.G);
        }

        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public bool Shows<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible);
        public GroundViewModel Panel => (GroundViewModel)Find<GroundView>().DataContext!;
        public SurfacesViewModel Surfaces => (SurfacesViewModel)Find<SurfacesView>().DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Find<HierarchyView>().DataContext!;
        public SurfaceMask Mask => Session.Mask!;
        public string At(float x, float z) { var (px, py) = Mask.PixelAt(x, z); return Mask.Surfaces[Mask[px, py]].Name; }

        /// <summary>The mask is read beside the window's work, the first time it is needed.</summary>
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

        public void Click(Control c)
        {
            var p = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value;
            Window.MouseMove(p);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            HeadlessUi.Pump(5);
        }

        public Control Named(string name) => Window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name && c.IsEffectivelyVisible);
        public int Surface(string name) => Mask.Surfaces.FindIndex(s => s.Name == name);
    }

    [Fact]
    public Task The_object_brush_asks_for_the_surfaces_and_paints_only_there() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, ground: false, lies: (x, _) => (byte)(x < 600 ? 0 : 1));
        var world = d.Session.Terrain!.World;
        d.Session.Tool = EditTool.Brush;
        d.Session.AddToBrush(world.Models[0].Path, "thing", null);
        d.Session.Brush.Radius = 40;
        d.Session.Brush.Density = 200;
        HeadlessUi.Pump(10);
        var where = ((ObjectBrushViewModel)d.Find<ObjectBrushView>().DataContext!).Scatter;
        d.Find<ObjectBrushView>().GetVisualDescendants().OfType<Control>().First(c => c.Name == "BySurface").BringIntoView();
        HeadlessUi.Pump(5);
        d.Click(d.Named("BySurface"));
        Assert.True(where.BySurface);
        await d.Ready();
        Assert.Equal("All", where.SurfacesText);
        Assert.Equal(Kinds.Length, where.Surfaces.Count);
        Assert.True(where.CanChooseSurfaces);

        where.Surfaces.Single(s => s.Id == "my_dirt").IsOn = true;
        Assert.Equal(["my_dirt"], d.Session.Brush.Surfaces);
        Assert.Contains(where.SurfacesText.ToLowerInvariant(), where.WhereText.ToLowerInvariant());
        Assert.Null(d.Session.BrushProblem(BrushMode.Paint));
        d.Click(d.Named("SurfacesButton"));
        EditorWindowTests.Shot(d.Window, "brush-surfaces.png");
        d.Tap(PhysicalKey.Escape);

        int before = world.Objects.Count;
        d.Stroke(600, 560, 600, 640);
        var placed = world.Objects.Skip(before).Where(o => !o.Deleted).ToList();
        Assert.NotEmpty(placed);
        Assert.All(placed, o => Assert.Equal("my_dirt", d.At(o.Transform.M41 + 1, o.Transform.M43)));

        where.Surfaces.Single(s => s.Id == "my_dirt").IsOn = false;
        d.Session.Brush.Surfaces = ["of_another_terrain"];
        Assert.NotNull(d.Session.BrushProblem(BrushMode.Paint));
        Assert.Null(d.Session.BrushProblem(BrushMode.EraseMix)); // taking out goes everywhere
        d.Session.Brush.Surfaces = [];
        where.BySurface = false;
        Assert.DoesNotContain("dirt", where.WhereText.ToLowerInvariant());
        d.Window.Close();
    });

    [Fact]
    public Task G_and_the_buttons_switch_between_objects_terrain_and_ground() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, ground: false);
        d.Tap(PhysicalKey.Digit3);
        Assert.False(d.Shows<GroundView>() || d.Shows<SurfacesView>());
        d.Tap(PhysicalKey.G);
        await d.Ready();
        Assert.True(d.Session.IsGround && d.Shows<GroundView>() && d.Shows<SurfacesView>());
        Assert.Contains(d.Model.Hints, h => h is { Key: "Drag", What: "paint" });
        EditorWindowTests.Shot(d.Window, "ground-window.png");

        SurfaceTool[] order = [SurfaceTool.Paint, SurfaceTool.Blend, SurfaceTool.Fill, SurfaceTool.Roads, SurfaceTool.Everywhere, SurfaceTool.Restore, SurfaceTool.Area];
        for (int i = 0; i < 7; i++)
        {
            d.Tap(PhysicalKey.Digit1 + i);
            Assert.Equal(order[i], d.Session.Paint.Tool);
            Assert.Equal(d.Panel.ToolName, d.Panel.Tools.Single(x => x.IsActive).Name);
        }
        d.Tap(PhysicalKey.Digit8);
        Assert.Equal(SurfaceTool.Area, d.Session.Paint.Tool);

        // From the ground to the terrain and back to the objects: their tool and both panels are as before.
        d.Tap(PhysicalKey.T);
        Assert.True(d.Session.IsSculpt && !d.Shows<GroundView>() && !d.Shows<SurfacesView>());
        d.Click(d.Named("GroundMode"));
        Assert.True(d.Session.IsGround && d.Shows<SurfacesView>());
        d.Click(d.Named("ObjectsMode"));
        Assert.Equal(EditTool.Rotate, d.Session.Tool);
        Assert.True(!d.Shows<GroundView>() && d.Shows<AssetsView>());
        d.Tap(PhysicalKey.G);
        d.Tap(PhysicalKey.G);
        Assert.Equal(EditTool.Rotate, d.Session.Tool);
        d.Window.Close();
    });

    [Fact]
    public Task Every_tool_shows_its_own_settings() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        string[] Labels() => [.. d.Find<GroundView>().GetVisualDescendants().OfType<PropertyRow>().Where(r => r.IsEffectivelyVisible && !string.IsNullOrEmpty(r.Label)).Select(r => r.Label!).TakeWhile(l => l != "Make room")];
        string[] where = ["Slope", "Height", "Over surfaces"];
        var expected = new Dictionary<PhysicalKey, string[]>
        {
            [PhysicalKey.Digit1] = ["Surface", "Soft edge", "Cover", "Patches of", .. where],
            [PhysicalKey.Digit2] = ["Reach", "Soft edge"],
            [PhysicalKey.Digit3] = ["Surface", "Cover", "Largest patch", .. where],
            [PhysicalKey.Digit4] = ["Surface", "Beside the road", "Soft edge", .. where],
            [PhysicalKey.Digit5] = ["Surface", "Cover", "Patches of", .. where],
            [PhysicalKey.Digit6] = ["Soft edge"],
        };
        foreach (var (key, labels) in expected)
        {
            d.Tap(key);
            HeadlessUi.Pump(5);
            Assert.Equal(labels, Labels());
        }

        // The rules have conditions of their own; a value changed is marked and goes back by the arrow.
        d.Tap(PhysicalKey.Digit5);
        var p = d.Panel;
        Assert.True(p.BySlope && p.SlopeFrom == "14" && !p.SlopeChanged);
        d.Tap(PhysicalKey.Digit1);
        Assert.False(p.BySlope);
        p.Cover = "40";
        Assert.True(p.CoverChanged);
        p.ResetCommand.Execute("cover");
        Assert.Equal("100", p.Cover);
        p.Cover = "nonsense";
        Assert.Equal("100", p.Cover);
        d.Tap(PhysicalKey.BracketRight);
        Assert.Equal("5.75", p.Radius);
        d.Tap(PhysicalKey.Digit6);
        Assert.Equal("14", p.Radius);
        d.Window.Close();
    });

    [Fact]
    public Task A_stroke_paints_and_is_one_step() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Session.SetActiveSurface(d.Surface("my_dirt"));
        d.Panel.Edge = "0";
        d.Stroke(580, 600, 620, 600);
        Assert.Equal(["my_dirt", "my_dirt", "my_dirt", "my_grass"], new[] { d.At(580, 600), d.At(600, 600), d.At(620, 600), d.At(600, 620) });
        Assert.StartsWith("Paint: ", d.Session.GroundText);
        Assert.EndsWith(" m²", d.Session.GroundText);
        Assert.True(d.Session.IsDirty);

        // Shift takes it back in part, Ctrl and a click pick a surface.
        d.Stroke(600, 600, 601, 600, RawInputModifiers.Shift);
        Assert.Equal(("my_grass", "my_dirt"), (d.At(600, 600), d.At(580, 600)));
        d.Session.Undo();
        Assert.Equal("my_dirt", d.At(600, 600));
        d.Stroke(660, 600, 660, 600, RawInputModifiers.Control);
        Assert.Equal("my_grass", d.Session.Paint.Surface);
        Assert.Equal("Grass", d.Panel.Surfaces[d.Panel.SurfaceIndex]);
        d.Stroke(600, 600, 600, 600, RawInputModifiers.Control);
        Assert.Equal("my_dirt", d.Session.Paint.Surface);

        // The hierarchy tells what was painted, the panel what lies under the mouse.
        HeadlessUi.Pump(10);
        var hand = d.Hierarchy.Rows.Single(r => r.Name == "Painted by hand");
        Assert.EndsWith("m²", hand.CountText);
        Assert.True(d.Hierarchy.Rows.Single(r => r.Name == "Imported mask").IsLocked);
        Assert.Equal("Dirt, was grass", d.Panel.CursorSurface);
        Assert.Equal(["Grass", "Dirt"], d.Panel.CursorShares.Select(s => s.Name));

        d.Session.Undo();
        Assert.Equal("my_grass", d.At(580, 600));
        Assert.False(d.Session.CanUndo);
        d.Session.Redo();
        Assert.Equal("my_dirt", d.At(580, 600));

        // Escape: as if the stroke had not begun.
        d.Stroke(560, 640, 640, 640, release: false);
        Assert.True(d.Session.IsPainting && d.At(600, 640) == "my_dirt");
        d.Tap(PhysicalKey.Escape);
        Assert.False(d.Session.IsPainting);
        Assert.Equal("my_grass", d.At(600, 640));
        Assert.True(d.Session.IsGround);

        // Ctrl+Z with the button still down ends the stroke first.
        d.Stroke(560, 640, 640, 640, release: false);
        d.Session.Undo();
        Assert.Equal(("my_grass", "my_dirt"), (d.At(600, 640), d.At(580, 600)));
        d.Window.Close();
    });

    [Fact]
    public Task Fill_and_rules_paint_without_a_drag() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, lies: (x, y) => (byte)(x is > 580 and < 620 && y is > 660 and < 700 ? 2 : 0));
        await d.Ready();
        d.Session.SetActiveSurface(d.Surface("my_sand"));
        Assert.Equal("my_rock", d.At(600, 600));
        d.Tap(PhysicalKey.Digit3);
        d.Stroke(600, 600, 600, 600);
        Assert.Equal("my_sand", d.At(585, 615));
        d.Stroke(660, 600, 660, 600);
        Assert.Contains("larger than 10 ha", d.Session.GroundText);
        d.Session.Undo();

        d.Tap(PhysicalKey.Digit5);
        var p = d.Panel;
        p.BySlope = false;
        p.Cover = "100";
        p.Over.Single(o => o.Name == "Rock").IsOn = true;
        Assert.True(p.BySurface);
        Assert.Equal("Rock", p.OverText);
        d.View.Focus();
        d.Tap(PhysicalKey.Enter);
        await d.Ready();
        Assert.Equal(("my_sand", "my_grass"), (d.At(600, 600), d.At(700, 600)));
        Assert.StartsWith("Whole terrain: ", d.Session.GroundText);
        d.Session.Undo();
        Assert.Equal("my_rock", d.At(600, 600));

        // Nowhere steep enough.
        p.BySlope = true;
        await p.ApplyCommand.ExecuteAsync(null);
        Assert.Contains("Nothing to paint", d.Session.GroundText);
        Assert.False(d.Session.CanUndo);
        d.Window.Close();
    });

    [Fact]
    public Task Tiles_with_too_many_surfaces_are_listed_and_fixed() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        // Eight surfaces in the first tile, six in the last.
        var d = new Desk(t, lies: (x, y) => (byte)(y is > 100 and < 120 && x is > 100 and < 260 ? (x - 100) / 20 : y is > 1100 and < 1120 && x is > 1100 and < 1220 ? (x - 1100) / 20 : 0));
        await d.Ready();
        var s = d.Surfaces;
        Assert.Equal(["8", "1", "1"], s.Lists.Select(l => l.CountText));
        await HeadlessUi.Until(() => s.Items[0].Share.Length > 0);
        Assert.Equal("99.7 %", s.Items[0].Share);
        Assert.Equal("< 0.1 %", s.Items[1].Share);

        s.ListIndex = 1;
        HeadlessUi.Pump(10);
        var row = Assert.Single(s.Tiles);
        Assert.Equal(("0, 0", 8, "241, 1040"), (row.Tile, row.Surfaces, row.Position));
        EditorWindowTests.Shot(d.Window, "ground-tiles.png");
        s.SelectedTile = row;
        Assert.True(s.CanFixTile);
        s.FixTileCommand.Execute(null);
        HeadlessUi.Pump(10);
        Assert.Equal(6, d.Mask.SurfacesIn(0, 0));
        Assert.Equal("Tile 0, 0 has 6 surfaces now", d.Session.GroundText);
        Assert.Empty(s.Tiles);
        Assert.False(s.CanFixAll);
        Assert.Equal("No tile holds more than 6 surfaces.", s.NothingText);
        d.Session.Undo();
        HeadlessUi.Pump(10);
        Assert.True(s.CanFixAll);
        s.FixAllCommand.Execute(null);
        HeadlessUi.Pump(10);
        Assert.StartsWith("Fitted 1 tile to 6 surfaces", d.Session.GroundText);
        s.ListIndex = 2;
        HeadlessUi.Pump(10);
        Assert.Equal(2, s.Tiles.Count);
        Assert.False(s.CanFixTile);

        // In a full tile the brush says why it stops.
        d.Session.SetActiveSurface(6);
        d.Panel.Room = "10";
        d.View.Camera.LookAt(new Vector3(1150, 5, 200), 0, -0.9f, 200);
        d.Stroke(1150, 200, 1160, 200);
        Assert.Equal("Not painted: tile 2, 2 is full. The rarest surface there, dirt, covers 380 m²; Make room allows 10 m²", d.Session.GroundText);
        d.Window.Close();
    });

    [Fact]
    public Task A_surface_is_added_painted_exported_and_kept_in_the_project() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        SurfaceFormViewModel? seen = null;
        d.Dialogs.OnSurface = f =>
        {
            seen = f;
            Assert.True(f.HasProblem && f.CanName);
            f.Name = "my_grass";
            f.Texture = @"a3\map_data\gdt_beach_co.paa";
            Assert.Contains("this name", f.Problem);
            f.Name = "my beach";
            Assert.True(f.HasProblem);
            f.Name = "my_beach";
            f.Red = "0"; f.Green = "255"; f.Blue = "0";
            Assert.Contains("my_grass", f.Problem);
            f.Red = "10";
            Assert.Null(f.Problem);
            f.ApplyCommand.Execute(null);
        };
        await d.Surfaces.AddCommand.ExecuteAsync(null);
        HeadlessUi.Pump(10);
        Assert.NotNull(seen?.Result);
        Assert.Equal("my_beach", d.Session.Paint.Surface);
        Assert.Equal("Beach", d.Surfaces.Selected?.Name);
        d.Panel.Edge = "0";
        d.Stroke(580, 600, 620, 600);
        Assert.Equal("my_beach", d.At(600, 600));

        // Its picture and colour can be changed, its name stays.
        d.Dialogs.OnSurface = f => { Assert.False(f.CanName); f.Blue = "99"; f.ApplyCommand.Execute(null); };
        await d.Surfaces.EditCommand.ExecuteAsync(null);
        Assert.Equal((10, 255, 99), (d.Mask.Surfaces[8].Red, d.Mask.Surfaces[8].Green, d.Mask.Surfaces[8].Blue));

        var picture = t.File("mask.png");
        File.WriteAllText(t.File("my_dirt.rvmat"), "mine");
        d.Dialogs.Answers.Enqueue(picture);
        await d.Panel.ExportCommand.ExecuteAsync(null);
        var (w, h, rgba) = PngReader.ReadRgba(File.OpenRead(picture), picture);
        var (x, y) = d.Mask.PixelAt(600, 600);
        Assert.Equal((1280, 1280), (w, h));
        Assert.Equal([10, 255, 99], rgba.AsSpan((x + y * w) * 4, 3).ToArray());
        var cfg = File.ReadAllText(t.File("mask_layers.cfg"));
        Assert.Contains("class my_beach", cfg);
        Assert.Contains("my_beach[] = {{10, 255, 99}};", cfg);
        Assert.Equal([.. Kinds.Select(k => k.Name), "my_beach"], SurfaceMaskReader.ReadLayersCfg(t.File("mask_layers.cfg")).Select(s => s.Name));
        Assert.Contains("gdt_beach_co.paa", File.ReadAllText(t.File("my_beach.rvmat")));
        Assert.Equal("mine", File.ReadAllText(t.File("my_dirt.rvmat"))); // a file that was there stays

        // Saved, opened again and read as the editor reads it.
        var project = t.File("yard.dtsproj");
        Assert.True(await d.Session.SaveAsync(project));
        Assert.False(d.Session.IsDirty);
        var (world, _) = ProjectFile.Load(project);
        var back = SurfaceMaskFiles.Open(world, null, null, [])!.Mask;
        Assert.Equal(d.Mask.Pixels, back.Pixels);
        Assert.Equal(d.Mask.Surfaces, back.Surfaces);
        Assert.Equal(d.Mask.Painted(), back.Painted());
        Assert.Equal(0, back.Imported(x, y)); // the grass below is known still

        d.Session.Undo(); d.Session.Undo(); d.Session.Undo();
        Assert.Equal(8, d.Mask.Surfaces.Count);
        d.Window.Close();
    });

    [Fact]
    public Task Another_mask_goes_below_what_was_painted() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Session.SetActiveSurface(d.Surface("my_dirt"));
        d.Panel.Edge = "0";
        d.Stroke(580, 600, 620, 600);

        // Half the size, rock in the west, forest in the east, with a little that is almost sand.
        var picture = t.File("other.png");
        PngWriter.WriteRgb(picture, 640, 640, (y, rgb) =>
        {
            for (int x = 0; x < 640; x++)
            {
                var (r, g, b) = y < 10 ? ((byte)250, (byte)228, (byte)121) : x < 400 ? Rgb(2) : Rgb(4);
                (rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]) = (r, g, b);
            }
            static (byte, byte, byte) Rgb(int k) => (Kinds[k].R, Kinds[k].G, Kinds[k].B);
        });
        d.Dialogs.Answers.Enqueue(picture);
        await d.Panel.ImportCommand.ExecuteAsync(null);
        HeadlessUi.Pump(10);
        Assert.Equal(["my_dirt", "my_rock", "my_forest", "my_sand"], new[] { d.At(600, 600), d.At(600, 640), d.At(1000, 600), d.At(600, 1275) });
        Assert.Equal("other.png", d.Panel.SourceText);
        var (x, y) = d.Mask.PixelAt(600, 600);
        Assert.Equal(2, d.Mask.Imported(x, y));

        // A picture that is no mask changes nothing.
        var photo = t.File("photo.png");
        PngWriter.WriteRgb(photo, 64, 64, (row, rgb) => { for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)(37 + i * 7 + row); });
        d.Dialogs.Answers.Enqueue(photo);
        await d.Panel.ImportCommand.ExecuteAsync(null);
        Assert.Equal("other.png", d.Panel.SourceText);

        d.Session.Undo();
        Assert.Equal(("my_dirt", "my_grass"), (d.At(600, 600), d.At(600, 640)));
        Assert.NotEqual("other.png", d.Panel.SourceText);
        d.Window.Close();
    });

    [Fact]
    public Task The_ground_is_painted_on_the_map_too() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Session.SetActiveSurface(d.Surface("my_rock"));
        d.Panel.Edge = "0";
        d.Tap(PhysicalKey.M);
        Assert.True(d.View.IsMap && d.Session.IsGround);
        d.View.ShowOnMap(new Vector3(600, 0, 600), 200);
        d.Stroke(580, 600, 620, 600);
        Assert.Equal("my_rock", d.At(600, 600));
        d.Panel.GroundTextures = true;
        Assert.Equal(GroundColour.Textures, d.Session.Paint.Ground);
        d.Window.Close();
    });

    [Fact]
    public Task The_window_for_a_surface_shows_the_form() => HeadlessUi.Run(() =>
    {
        var form = new SurfaceFormViewModel([new GroundSurface("my_grass", null, null, 0, 255, 0)], -1, null);
        var window = new SurfaceWindow { DataContext = form };
        window.Show();
        HeadlessUi.Pump(10);
        EditorWindowTests.Shot(window, "surface-window.png");
        var ok = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Ok");
        Assert.False(ok.IsEffectivelyEnabled);
        (form.Name, form.Texture) = ("my_dirt", "x_co.paa");
        HeadlessUi.Pump(5);
        Assert.True(ok.IsEffectivelyEnabled);

        // The mask colour comes from the picker, and typed numbers move its mark.
        var patch = window.GetVisualDescendants().OfType<ColourButton>().Single();
        Assert.Equal(form.Colour, patch.Colour);
        var q = patch.TranslatePoint(new Point(10, 10), window)!.Value;
        window.MouseDown(q, MouseButton.Left);
        window.MouseUp(q, MouseButton.Left);
        HeadlessUi.Pump(10);
        var picker = patch.Picker;
        Assert.True(picker.IsEffectivelyVisible);
        var top = TopLevel.GetTopLevel(picker)!;
        void Pick(double x, double y)
        {
            var at = picker.TranslatePoint(new Point(x, y), top)!.Value;
            top.MouseDown(at, MouseButton.Left);
            top.MouseUp(at, MouseButton.Left);
            HeadlessUi.Pump(3);
        }
        Pick(picker.Bounds.Width - 4, picker.Bounds.Height * 2 / 3); // blue
        Pick(picker.Bounds.Width - 26, 1);
        Assert.InRange(int.Parse(form.Blue), 245, 255);
        Assert.InRange(int.Parse(form.Red) + int.Parse(form.Green), 0, 25);
        EditorWindowTests.Shot(window, "surface-picker.png");
        Pick(2, picker.Bounds.Height - 1); // black, and back up: still blue
        Pick(picker.Bounds.Width - 26, 1);
        Assert.InRange(int.Parse(form.Blue), 245, 255);
        (form.Red, form.Green, form.Blue) = ("0", "255", "0");
        Assert.Equal(Avalonia.Media.Colors.Lime, picker.Colour);
        Assert.Contains("my_grass", form.Problem);
        form.Red = "200";
        ok.Command!.Execute(null);
        HeadlessUi.Pump(5);
        Assert.False(window.IsVisible);
        Assert.Equal("my_dirt", form.Result?.Name);
    });

    /// <summary>The owner's terrain in the Ground mode, to look at: the picture beneath is a real one. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_in_the_ground_mode() => HeadlessUi.Run(async () =>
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
        HeadlessUi.Pump(40);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        // Dirt on a piece of land whose tile has room for it.
        var mask = s.Mask!;
        var heights = s.Terrain!.World.Heights;
        var (px, pz) = (from r in Enumerable.Range(4, 14) from c in Enumerable.Range(4, 14)
                        where mask.SurfacesIn(c, r) is > 3 and < 6
                        let at = mask.WorldAt(c * mask.Tiles.StepPx + 240, r * mask.Tiles.StepPx + 240)
                        where heights.Sample(at.Item1, at.Item2) > 8 select at).First();
        view.Camera.LookAt(new Vector3(px, heights.Sample(px, pz), pz), 0.4f, -0.75f, 160);
        s.SetActiveSurface(s.Mask!.Surfaces.FindIndex(x => x.Name.Contains("dirt")));
        HeadlessUi.Pump(5);
        void Stroke(double x0, double y0, double x1, double y1)
        {
            var a = view.TranslatePoint(new Point(view.Bounds.Width * x0, view.Bounds.Height * y0), window)!.Value;
            var b = view.TranslatePoint(new Point(view.Bounds.Width * x1, view.Bounds.Height * y1), window)!.Value;
            window.MouseMove(a);
            window.MouseDown(a, MouseButton.Left);
            for (int i = 1; i <= 40; i++) window.MouseMove(a + (b - a) * (i / 40.0) + new Point(0, 18 * Math.Sin(i / 5.0)), RawInputModifiers.LeftMouseButton);
            window.MouseUp(b, MouseButton.Left);
            HeadlessUi.Pump(5);
        }
        Stroke(0.25, 0.65, 0.75, 0.45);
        await HeadlessUi.Until(() => window.GetVisualDescendants().OfType<SurfacesView>().First().DataContext is SurfacesViewModel { Items: [{ Share.Length: > 0 }, ..] });
        Shot("ground-surfaces.png");
        s.Paint.Ground = GroundColour.Satellite;
        s.PaintEdited();
        Shot("ground-satellite.png");
        byte[] Seen(bool coloured)
        {
            s.Paint.ColourSatellite = coloured;
            s.PaintEdited();
            view.PrepareScene();
            using var target = RenderTarget.Create(s.Shared.Gpu!, 800, 400);
            s.Shared.Renderer!.Render(target, view.Camera, s.Shared.Scene, s.View);
            return target.ReadPixels(s.Shared.Gpu!);
        }
        var (plain, coloured) = (Seen(false), Seen(true));
        Assert.True(plain.Zip(coloured).Count(c => Math.Abs(c.First - c.Second) > 3) > 1000, "the satellite picture does not show the painting");
        s.Paint.Ground = GroundColour.Textures;
        s.PaintEdited();
        Shot("ground-textures.png");
        window.Close();

        // The window that adds one, with the game's surfaces to choose from.
        var form = new SurfaceFormViewModel(mask.Surfaces, -1, s.Terrain.Drive);
        await form.Pictures;
        form.Choice = form.Choices[Math.Min(12, form.Choices.Count - 1)];
        var add = new SurfaceWindow { DataContext = form };
        add.Show();
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(add, "surface-window-meravos.png");
        add.Close();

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
}
