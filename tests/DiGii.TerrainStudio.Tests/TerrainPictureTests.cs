using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The terrain drawn as a map.</summary>
public class TerrainPictureTests
{
    private static readonly TerrainPictureSettings Bare = new() { Shade = 0, Contours = false, Legend = false };

    /// <summary>1280 m: rises from -50 m in the west to 206 m in the east, 0.2 m a metre.</summary>
    private static TerrainWorld Slope()
    {
        const int n = 128;
        var w = new TerrainWorld("ramp", new HeightField(n, n, 10, [.. Enumerable.Range(0, n * n).Select(i => -50 + i % n * 2f)])) { Mapframe = new Mapframe { GridSize = n, CellSize = 10, Easting = 200_000 } };
        w.Places = [new("Town", "NameCity", 700, 640), new("Under it", "NameLocal", 705, 640), new("Edge", "NameVillage", 1275, 1270)];
        w.SetRoads([new Road { Id = 1, Type = 3, Points = [new(400, 300), new(1200, 300)] }]);
        return w;
    }

    private static DrawnPicture Draw(TerrainWorld w, TerrainPictureSettings s, PicturePart part, int size) => TerrainPicture.Draw(w, null, s, part, size, TestContext.Current.CancellationToken);
    private static PicturePart Whole(TerrainWorld w) => new(0, 0, w.SizeMeters, w.SizeMeters);
    private static (int R, int G, int B) At(DrawnPicture p, int x, int y) { int i = (y * p.Width + x) * 4; return (p.Pixels[i + 2], p.Pixels[i + 1], p.Pixels[i]); }

    [Fact]
    public void Grounds_have_their_colours_and_lines_lie_at_their_heights()
    {
        var w = Slope();
        var p = Draw(w, Bare, Whole(w), 1280);
        Assert.Equal((1280, 1280), (p.Width, p.Height));
        Assert.True(At(p, 20, 600).B > At(p, 20, 600).R); // sea
        Assert.True(At(p, 600, 600).G > At(p, 600, 600).B); // land
        Assert.Equal(At(p, 600, 10), At(p, 600, 1200));
        var plain = Draw(w, Bare with { PlainSea = true, Ground = PictureGround.Shade }, Whole(w), 1280);
        Assert.Equal(((168, 201, 219), (255, 255, 255)), (At(plain, 100, 600), At(plain, 600, 600)));
        var grey = Draw(w, Bare with { Ground = PictureGround.Grey, Names = true, Legend = true }, Whole(w), 1280);
        Assert.Equal((0, 0, 0), At(grey, 0, 5));
        Assert.Equal((255, 255, 255), At(grey, 1279, 1200)); // heights only, nothing on top

        // On white ground the dark columns are the contour lines: 20 m apart are 100 m on the map, each fifth is stronger.
        foreach (int size in new[] { 1280, 2560 })
        {
            var lines = Draw(w, Bare with { Ground = PictureGround.Shade, Contours = true }, Whole(w), size);
            var dark = Enumerable.Range(0, size).Where(x => At(lines, x, 5).R < 225).Select(x => (x + 0.5) * 1280 / size).Where(x => x > 260).ToList(); // the sea ends at 250
            var found = dark.Where((x, i) => i == 0 || x - dark[i - 1] > 5).ToList();
            Assert.Equal(10, found.Count);
            for (int k = 0; k < 10; k++) Assert.InRange(found[k], 350 + k * 100 - 2.5, 350 + k * 100 + 2.5);
            int Darkest(int metres) => Enumerable.Range((metres - 5) * size / 1280, 10 * size / 1280).Min(x => At(lines, x, 5).R);
            Assert.True(Darkest(750) < Darkest(650) - 40);
        }
    }

    [Fact]
    public void Light_comes_from_where_it_is_said_to()
    {
        var w = Slope(); // it falls to the west
        int Lit(int light) => At(Draw(w, Bare with { Ground = PictureGround.Shade, Shade = 1, Light = light }, Whole(w), 256), 200, 100).R;
        Assert.True(Lit(315) > Lit(45) + 40);
        Assert.Equal(Lit(315), Lit(225));
        Assert.InRange(At(Draw(w, Bare with { Ground = PictureGround.Shade, Shade = 0.5f, Light = 45 }, Whole(w), 256), 200, 100).R, Lit(45) + 10, 254);
    }

    [Fact]
    public void Roads_names_and_legend_lie_on_top_in_their_place() // without the UI: the drawing runs on other threads
    {
        var w = Slope();
        var white = Bare with { Ground = PictureGround.Shade, PlainSea = true };
        List<(int X, int Y)> Marks(TerrainPictureSettings s, PicturePart part, int size)
        {
            var p = Draw(w, s, part, size);
            var plain = Draw(w, white, part, size);
            return [.. from y in Enumerable.Range(0, p.Height) from x in Enumerable.Range(0, p.Width) where At(p, x, y) != At(plain, x, y) select (x, y)];
        }
        var road = Marks(white with { Roads = true }, Whole(w), 1280);
        Assert.InRange(road.Min(m => m.Y), 970, 980);
        Assert.InRange(road.Max(m => m.Y), 980, 990); // 300 m from the south
        Assert.InRange(road.Min(m => m.X), 390, 400);
        Assert.InRange(road.Max(m => m.X), 1199, 1210);

        var names = Marks(white with { Names = true }, Whole(w), 1280);
        Assert.Contains(names, m => m.X is > 660 and < 740 && m.Y is > 620 and < 660);
        Assert.InRange(names.Where(m => m.Y < 100).Max(m => m.X), 1200, 1279); // moved in from the edge
        var twice = Marks(white with { Names = true }, Whole(w), 2560);
        Assert.InRange((double)twice.Count / names.Count, 3.6, 4.4); // it grows with the picture

        Assert.All(Marks(white with { Legend = true }, Whole(w), 1024), m => Assert.True(m.X < 420 && m.Y > 940)); // only a scale: white means nothing
        var bar = Draw(w, Bare with { Legend = true }, Whole(w), 1024);
        Assert.True(At(bar, 1000, 1000).R > 200);

        // A part of it, wider than high.
        var part = new PicturePart(400, 200, 800, 200);
        var piece = Draw(w, white with { Roads = true }, part, 800);
        Assert.Equal((800, 200), (piece.Width, piece.Height));
        Assert.NotEqual((255, 255, 255), At(piece, 400, 100));
    }

    [Fact]
    public void Files_are_read_back_as_they_were_drawn()
    {
        using var t = new TempFolder();
        var w = Slope();
        var s = Bare with { Pixels = 2048, Roads = true };
        var part = new PicturePart(100, 200, 640, 320);
        var drawn = Draw(w, s, part, 2048);
        foreach (var type in Enum.GetValues<PictureType>())
        {
            var file = t.File("p" + TerrainPicture.Extension(type));
            File.WriteAllText(file, "an old one");
            TerrainPicture.Save(file, w, null, s with { Type = type }, part);
            var read = PictureFile.Read(file, cancel: TestContext.Current.CancellationToken);
            Assert.Equal((2048, 1024), (read.Width, read.Height));
            Assert.Equal(type == PictureType.Tif ? new PicturePlace(200_100, 200, 640, 320) : null, read.Place);
            int i = (300 / read.Shrunk * read.SmallWidth + 900 / read.Shrunk) * 3;
            var want = At(drawn, 900, 300);
            Assert.InRange(Math.Abs(read.Small[i] - want.R) + Math.Abs(read.Small[i + 1] - want.G) + Math.Abs(read.Small[i + 2] - want.B), 0, type == PictureType.Jpg ? 12 : 3);
        }
        var grey = s with { Ground = PictureGround.Grey };
        TerrainPicture.Save(t.File("g.png"), w, null, grey, part);
        var (gw, gh, bits, values) = PngReader.ReadFirstChannel(t.File("g.png"));
        Assert.Equal((2048, 1024, 16), (gw, gh, bits));
        float low = w.Heights.MinHeight, high = w.Heights.MaxHeight, most = values.Max() > 1 ? ushort.MaxValue : 1;
        Assert.Equal(w.Heights.Sample(100 + 1000.5f * 0.3125f, 400), low + values[1000 + 10 * gw] / most * (high - low), 0.01);
        TerrainPicture.Save(t.File("g.tif"), w, null, grey with { Type = PictureType.Tif }, part);
        Assert.True(new FileInfo(t.File("g.tif")).Length > 1000);
        Assert.Throws<DirectoryNotFoundException>(() => TerrainPicture.Save(t.File("no/where.png"), w, null, s, part));
        Assert.Empty(Directory.GetFiles(t.Path, "*.saving"));
    }

    /// <summary>The picture is drawn on another thread. Used first from there, the map's own pens and shapes would belong to it, and the map would fail.</summary>
    [Fact]
    public void Drawing_uses_nothing_of_the_views()
    {
        var folder = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "src", "DiGii.TerrainStudio.App", "Services");
        if (!Directory.Exists(folder)) Assert.Skip("The source is not here.");
        foreach (var file in new[] { "TerrainPicture.cs", "MapMarks.cs" })
        {
            var code = File.ReadAllText(Path.Combine(folder, file));
            foreach (var view in new[] { "App.Controls", "Controls.", "using Avalonia", "MapOverlay" }) Assert.DoesNotContain(view, code);
        }
    }

    private static string Here([System.Runtime.CompilerServices.CallerFilePath] string file = "") => file;

    [Fact]
    public Task The_window_draws_saves_and_copies() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var world = Slope();
        world.Zones.Add(new Zone { Id = 1, Name = "Grove", Points = [new(400, 400), new(400, 500), new(600, 500), new(600, 400)] });
        var s = new EditorSession(HeadlessUi.Settings(t)) { Terrain = new(world, null, null, []) };
        s.SelectZone(1);
        var dialogs = new FakeDialogs();
        dialogs.OnTerrainPicture = async form =>
        {
            var w = new TerrainPictureWindow { DataContext = form };
            w.Show();
            await form.Drawing;
            await form.Looks;
            HeadlessUi.Pump(5);
            Assert.Equal(4, form.Grounds.Count); // it has no satellite picture
            Assert.All(form.Grounds, g => Assert.NotNull(g.Look));
            Assert.Equal(("4,096 × 4,096 px, PNG", "0.31 m a pixel"), (form.Summary, form.PixelText));
            EditorWindowTests.Shot(w, "picture-window.png");

            var before = form.Map;
            form.Names = true;
            for (int k = 0; k <= 100; k += 5) form.ShadeSlider = k; // dragged: only the last one counts
            await form.Drawing;
            Assert.NotSame(before, form.Map);
            Assert.Equal(1, form.Settings.Shade);

            form.SaveAsCommand.Execute(PictureType.Jpg);
            form.Grounds[1].TakeCommand.Execute(null);
            Assert.True(form.IsGrey && form.IsPng && !form.IsJpg);
            Assert.Equal(("−50.0 m", "204.0 m", "16 bit, steps of 3.9 mm"), (form.BlackText, form.WhiteText, form.DepthText));
            await form.Drawing;
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(w, "picture-window-grey.png");
            form.Grounds[3].TakeCommand.Execute(null);
            Assert.True(form.IsJpg);

            Assert.Equal(["The whole terrain", "Around the zone Grove"], form.Parts);
            form.PartIndex = 1;
            form.SizeCommand.Execute("2048");
            Assert.Equal("2,048 × 1,195 px, JPG", form.Summary);
            await form.Drawing;
            Assert.Equal(1024, form.Map!.PixelSize.Width);
            HeadlessUi.Pump(3);
            Assert.Equal(1, w.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "PartBox").SelectedIndex);

            dialogs.Answers.Enqueue(t.File("grove"));
            await form.SaveCommand.ExecuteAsync(null);
            Assert.StartsWith("Saved grove.jpg, ", form.Summary);
            Assert.True(File.Exists(t.File("grove.jpg")));
            await form.CopyCommand.ExecuteAsync(null);
            Assert.Equal(new PixelSize(2048, 1195), dialogs.PictureCopied);
            dialogs.Answers.Enqueue(t.File("no/where.jpg"));
            await form.SaveCommand.ExecuteAsync(null);
            Assert.True(form.Failed);
            form.CloseCommand.Execute(null);
            Assert.False(w.IsVisible);
        };
        await new MainWindowViewModel(s, dialogs).TerrainPictureCommand.ExecuteAsync(null);
        var kept = AppSettings.Load(s.Settings.FilePath).TerrainPicture;
        Assert.Equal((PictureGround.Slope, 2048, PictureType.Jpg, true), (kept.Ground, kept.Pixels, kept.Type, kept.Names));
        Assert.False(s.IsDirty); // a picture changes nothing
    });

    /// <summary>The owner's terrain, to compare with the approved mockup; its files are only read.</summary>
    [Fact]
    public Task Meravos_as_a_picture() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var shots = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(shots) || !File.Exists(wrp)) Assert.Skip("Pictures only on request.");
        using var t = new TempFolder();
        var loaded = await Task.Run(() => TerrainLoader.OpenWrp(wrp, @"E:\PDrive", null));
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = t.File("P"); // nothing goes to the real one
        var s = new EditorSession(settings) { Terrain = loaded };
        using var form = new TerrainPictureViewModel(s);
        var w = new TerrainPictureWindow { DataContext = form };
        w.Show();
        async Task Shot(string name)
        {
            await form.Drawing;
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(w, $"picture-meravos-{name}.png");
        }
        await form.Looks;
        await Shot("heights");
        form.Grounds[2].TakeCommand.Execute(null);
        form.SeaCommand.Execute("plain");
        form.Roads = form.Names = true;
        await Shot("relief");
        form.Grounds[3].TakeCommand.Execute(null);
        form.SeaCommand.Execute("deep");
        await Shot("slope");
        form.Grounds[4].TakeCommand.Execute(null);
        await Shot("satellite");
        form.Grounds[1].TakeCommand.Execute(null);
        await Shot("grey");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var all = new PicturePart(0, 0, loaded.World.SizeMeters, loaded.World.SizeMeters);
        TerrainPicture.Draw(loaded.World, loaded.Satellite, form.Settings with { Ground = PictureGround.Heights }, all, 1024, TestContext.Current.CancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine($"the small one takes {clock.ElapsedMilliseconds} ms");
        foreach (var (ground, type, size) in new[] { (PictureGround.Heights, PictureType.Png, 4096), (PictureGround.Satellite, PictureType.Jpg, 8192), (PictureGround.Shade, PictureType.Tif, 8192) })
        {
            clock.Restart();
            var file = t.File("m" + TerrainPicture.Extension(type));
            await Task.Run(() => TerrainPicture.Save(file, loaded.World, loaded.Satellite, form.Settings with { Ground = ground, Type = type, Pixels = size }, all));
            TestContext.Current.TestOutputHelper?.WriteLine($"{ground} {size} {type}: {clock.ElapsedMilliseconds} ms, {new FileInfo(file).Length / 1048576.0:0.0} MB, {GC.GetTotalMemory(false) / 1048576:0} MB in use");
            if (type == PictureType.Png) File.Copy(file, Path.Combine(shots, "meravos_heights_4096.png"), overwrite: true);
        }
        w.Close();
    });
}
