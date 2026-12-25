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
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The window that crops or enlarges the open terrain.</summary>
public class CropWindowTests
{
    private static T Named<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static async Task<EditorSession> Open(TempFolder t)
    {
        var w = CropTests.World();
        w.SavedMask = w.Mask!.Saved();
        w.Mask = null;
        w.SetRoads([new Road { Id = 1, Name = "Through", Points = [new(0, 1000), new(2500, 1000)] }]);
        w.Places = [new("Town", "NameCity", 700, 1550), new("Elsewhere", "NameCity", 100, 100)];
        int m = w.Models.GetOrAdd(@"a3\x\house.p3d");
        for (int i = 0; i < 10; i++) w.Objects.Add(new WorldObject(i + 1, m, Matrix4x4.CreateTranslation(130 + 250 * i, 30, 1300)));
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Root);
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = drive.Root;
        var s = new EditorSession(settings) { Terrain = new(w, null, drive, []) };
        await HeadlessUi.Until(() => s.Terrain is not null);
        return s;
    }

    [Fact]
    public Task The_frame_is_moved_and_pulled_on_the_map() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = await Open(t);
        using var form = new CropViewModel(session);
        var w = new CropWindow { DataContext = form };
        w.Show();
        await HeadlessUi.Until(() => form.Map is not null);
        HeadlessUi.Pump(5);
        Assert.Equal((1280.0, 640.0, 640.0), (form.Size, form.West, form.South));
        Assert.Equal(("5 of 10", "1.3 km, 1 cut at the edge", "1 of 2", "point for point"), (form.ObjectsText, form.RoadsText, form.PlacesText, form.HeightsText));
        Assert.Equal(("big_crop", @"z\t\addons\big_crop"), (form.Name, form.AddonPath));
        Assert.Equal("The edge is close to Town.", form.Message);
        Assert.False(form.IsBeyond);

        var map = Named<CropMap>(w, "Map");
        Point At(double x, double z) => map.TranslatePoint(map.ToScreen(x, z), w)!.Value;
        void Drag(Point from, Point to)
        {
            w.MouseMove(from);
            w.MouseDown(from, MouseButton.Left);
            w.MouseMove(from + (to - from) / 2);
            w.MouseMove(to);
            w.MouseUp(to, MouseButton.Left);
            HeadlessUi.Pump(3);
        }
        Drag(At(1280, 1280), At(1280 - 340, 1280 + 200));
        Assert.InRange(form.West, 290, 310);
        Assert.InRange(form.South, 830, 850);
        Assert.Equal(0, form.West % 5); // whole height cells, so nothing is blurred
        Assert.Equal("point for point", form.HeightsText);
        Assert.Equal("", form.Message);
        Assert.Equal(1280, form.Size);

        // The north-eastern corner: the opposite one stays.
        var (west, south) = (form.West, form.South);
        Drag(At(west + 1280, south + 1280), At(west + 1700, south + 1650));
        Assert.Equal((west, south), (form.West, form.South));
        Assert.InRange(form.Size, 1660, 1740);
        Assert.Equal("fitted to the new grid", form.HeightsText);

        // The south-western one, far out: the old terrain is larger than that no more.
        Drag(At(west, south), At(west - 500, south - 900));
        Assert.True(form.IsBeyond);
        Assert.True(Named<Section>(w, "BeyondSection").IsVisible);
        Assert.InRange(form.West + form.Size, west + 1660, west + 1745);
        EditorWindowTests.Shot(w, "crop-pulled.png");

        // Buttons and fields.
        form.TakeSizeCommand.Execute(form.Sizes.Single(s => s.Label == "5.12"));
        Assert.Equal((5120.0, -1280.0, -1280.0, "10 of 10", "big_large"), (form.Size, form.West, form.South, form.ObjectsText, form.Name));
        form.GroundIndex = 1;
        Assert.False(form.IsSea);
        HeadlessUi.Pump(3);
        EditorWindowTests.Shot(w, "crop-large.png");
        form.TakeSizeCommand.Execute(form.Sizes.Single(s => s.Label == "2.56"));
        Assert.Equal((2560.0, 0.0, 0.0, "big_new"), (form.Size, form.West, form.South, form.Name));
        Assert.Equal(["256 × 10 m", "512 × 5 m", "1024 × 2.5 m"], form.Grids.Select(g => g.Label));
        form.TakeGridCommand.Execute(form.Grids[2]);
        Assert.Equal((2.5, 0.0, "1024 × 2.5 m"), (form.Frame.CellSize, form.West, form.Grids.Single(g => g.IsOn).Label));
        Assert.False(form.AroundLandCommand.CanExecute(null)); // no sea here
        form.SizeText = "1000";
        form.WestText = "123";
        Assert.Equal((1024.0, 125.0), (form.Size, form.West)); // the nearest size this grid can be cut into tiles with
        form.WestText = "x";
        Assert.Equal("125", form.WestText);
        form.ShowCommand.Execute(CropPicture.Slope);
        await form.Drawing;
        Assert.True(form.ShowsSlope);
        w.Close();
    });

    [Fact]
    public Task What_cannot_be_made_is_refused_and_says_why() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = await Open(t);
        using var form = new CropViewModel(session);
        Assert.True(form.CanMake);
        form.Name = "9 lives";
        Assert.False(form.MakeCommand.CanExecute(null));
        Assert.StartsWith("The name must", form.Message);
        form.Name = "part";
        Assert.Equal(@"z\t\addons\part", form.AddonPath); // follows the name
        Assert.True(form.CanMake);
        form.AddonPath = @"Z\t\addons\BIG\";
        Assert.Contains("needs its own", form.Message);
        form.AddonPath = @"C:\somewhere";
        Assert.True(form.IsRefused);
        form.AddonPath = @"z\t\addons\there";
        Directory.CreateDirectory(t.File(@"P\z\t\addons\there"));
        form.Name = "other"; // a typed folder stays
        Assert.Equal((@"z\t\addons\there", true), (form.AddonPath, form.CanMake));
        Assert.StartsWith("The addon folder exists already.", form.Message);
    });

    [Fact]
    public Task The_new_terrain_is_saved_and_opened_and_the_old_one_stays() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = await Open(t);
        var old = session.Terrain!;
        var dialogs = new FakeDialogs();
        dialogs.OnCrop = async form =>
        {
            var w = new CropWindow { DataContext = form };
            w.Show();
            await HeadlessUi.Until(() => form.Map is not null);
            form.Places = false;
            HeadlessUi.Pump(3);
            var b = Named<Button>(w, "MakeButton");
            var at = b.TranslatePoint(new(10, 10), w)!.Value;
            w.MouseDown(at, MouseButton.Left);
            w.MouseUp(at, MouseButton.Left);
            HeadlessUi.Pump(3);
            Assert.False(w.IsVisible);
        };
        var model = new MainWindowViewModel(session, dialogs);
        Assert.True(model.CropCommand.CanExecute(null));
        await model.CropCommand.ExecuteAsync(null);

        var made = session.Terrain!;
        Assert.NotSame(old, made);
        Assert.Equal(("big_crop", 1280f, 5, 1, 0), (made.World.Name, made.World.SizeMeters, made.World.Objects.Count, made.World.RoadList.Count, made.World.Places.Count));
        Assert.Equal(session.DefaultProjectFile("big_crop"), session.ProjectPath);
        Assert.True(File.Exists(session.ProjectPath));
        Assert.True(await session.EnsureMaskAsync());
        Assert.Equal(1280, session.Mask!.Size);
        Assert.Equal((2560f, 10, 2), (old.World.SizeMeters, old.World.Objects.Count, old.World.Places.Count));
    });

    [Fact]
    public Task Meravos_in_the_window() => HeadlessUi.Run(async () =>
    {
        const string file = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is null || !File.Exists(file)) Assert.Skip("Pictures only on request.");
        using var t = new TempFolder();
        var loaded = await Task.Run(() => TerrainLoader.ImportTerrainBuilder(file, @"E:\PDrive"));
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = t.File("P"); // nothing goes to the real one
        var session = new EditorSession(settings) { Terrain = loaded };
        using var form = new CropViewModel(session);
        var w = new CropWindow { DataContext = form };
        w.Show();
        form.MoveTo(1024, 2560);
        await HeadlessUi.Until(() => form.Map is not null);
        HeadlessUi.Pump(5);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 50; i++) form.MoveTo(1000 + i * 10, 2560);
        TestContext.Current.TestOutputHelper?.WriteLine($"a move takes {clock.Elapsed.TotalMilliseconds / 50:0.0} ms");
        clock.Restart();
        for (int i = 0; i < 50; i++) form.PullCorner(true, true, 6000 + i * 30, 7000);
        TestContext.Current.TestOutputHelper?.WriteLine($"a pull takes {clock.Elapsed.TotalMilliseconds / 50:0.0} ms");
        form.TakeSizeCommand.Execute(form.Sizes[0]);
        form.MoveTo(1024, 2560);
        HeadlessUi.Pump(3);
        EditorWindowTests.Shot(w, "crop-meravos.png");
        form.AroundLandCommand.Execute(null);
        form.ShowCommand.Execute(CropPicture.Slope);
        await form.Drawing;
        HeadlessUi.Pump(3);
        EditorWindowTests.Shot(w, "crop-meravos-land.png");
        form.TakeSizeCommand.Execute(form.Sizes.Single(s => s.Label == "20.48"));
        form.ShowCommand.Execute(CropPicture.Satellite);
        await form.Drawing;
        HeadlessUi.Pump(3);
        EditorWindowTests.Shot(w, "crop-meravos-large.png");
        w.Close();
    });
}
