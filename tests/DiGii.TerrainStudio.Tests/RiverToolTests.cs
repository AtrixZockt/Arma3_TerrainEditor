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
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The tool for rivers in the editor window: drawing, points, widths, the end of the water, its panel and the hierarchy.</summary>
public class RiverToolTests
{
    /// <summary>The editor window on land that rises from the sea in the west (the shore at 560 m) to the east, with two trees by the shore.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t)
        {
            var yard = new SnappingTests.Yard(t, height: (x, _) => (x - 560) * 0.05f);
            foreach (var (path, _, _, _) in RiverWork.ModelsOf(RiverStones.Round))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(yard.Drive.Resolve(path))!);
                File.WriteAllBytes(yard.Drive.Resolve(path), TestAddons.Box(1, 0.5f, 1));
            }
            yard.World.SavedMask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), new[] { "my_grass", "my_gravel", "my_dirt" }.Select(n => new GroundSurface(n)), new byte[1280 * 1280]).Saved();
            Tree = yard.Add(SnappingTests.Tree, 660, 600);
            Beside = yard.Add(SnappingTests.Tree, 660, 660);
            World = yard.World;
            Session = yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(630, 3, 600), 0, -0.9f, 260);
            View.Focus();
            Tap(PhysicalKey.T);
            Tap(PhysicalKey.Digit0);
            Before = World.Heights.Heights.ToArray();
        }

        public int Tree { get; }
        public int Beside { get; }
        public float[] Before { get; }
        public World.TerrainWorld World { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public RiverOverlay Overlay => Window.GetVisualDescendants().OfType<RiverOverlay>().Single(v => v.IsEffectivelyVisible);
        public RiverViewModel Panel => (RiverViewModel)Window.GetVisualDescendants().OfType<RiverView>().Single(v => v.IsEffectivelyVisible).DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Window.GetVisualDescendants().OfType<HierarchyView>().First(v => v.IsEffectivelyVisible).DataContext!;
        public River River => Session.SelectedRiver!;
        public string SurfaceAt(float x, float z) { var m = Session.Mask!; var (px, py) = m.PixelAt(x, z); return m.Surfaces[m[px, py]].Name; }
        public bool AsBefore => World.Heights.Heights.SequenceEqual(Before);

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
            var q = View.Camera.WorldToScreen(new Vector3(x, World.Heights.SurfaceHeight(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void ClickAt(float x, float z, int clicks = 1)
        {
            var p = On(x, z);
            Window.MouseMove(p);
            for (int i = 0; i < clicks; i++)
            {
                Window.MouseDown(p, MouseButton.Left);
                Window.MouseUp(p, MouseButton.Left);
            }
            HeadlessUi.Pump(8);
        }

        public void Drag(Vector2 from, Vector2 to, RawInputModifiers with = RawInputModifiers.None, bool release = true)
        {
            var (a, b) = (On(from.X, from.Y), On(to.X, to.Y));
            Window.MouseMove(a, with);
            Window.MouseDown(a, MouseButton.Left, with);
            for (int i = 1; i <= 5; i++) Window.MouseMove(a + (b - a) * (i / 5.0), RawInputModifiers.LeftMouseButton | with);
            if (release) Window.MouseUp(b, MouseButton.Left, with);
            HeadlessUi.Pump(8);
        }

        public Control Named(string name) => Window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name && c.IsEffectivelyVisible);

        /// <summary>From the land down to the sea.</summary>
        public void Draw()
        {
            ClickAt(720, 600);
            ClickAt(640, 600);
            ClickAt(530, 600, 2);
        }

        public void Fits()
        {
            var bar = Window.GetVisualDescendants().OfType<ToolOptionsView>().First(v => v.IsEffectivelyVisible);
            double right = bar.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c is TextBlock or Avalonia.Controls.Primitives.ToggleButton).Max(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), bar)!.Value.X);
            Assert.True(right <= bar.Bounds.Width, $"needs {right}, has {bar.Bounds.Width}");
        }
    }

    [Fact]
    public Task A_river_is_drawn_dug_shown_and_undone() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        Assert.True(d.Session is { IsRiver: true, DrawsRiver: true });
        Assert.Contains(d.Model.Hints, h => h is { Key: "Click", What: "first point" });
        Assert.Equal("Water", d.Window.GetVisualDescendants().OfType<SculptView>().Select(v => ((SculptViewModel)v.DataContext!).Title).First());
        await d.Ready();
        Assert.Equal("click the first point", d.Panel.LengthText);
        Assert.Equal(1, d.Panel.BedIndex); // "stony" is not among them: gravel comes nearest
        Assert.Equal(2, d.Panel.BankIndex);

        d.Draw();
        Assert.False(d.Session.DrawsRiver);
        var r = Assert.Single(d.World.Rivers);
        Assert.Equal(("River 1", "my_gravel", "my_dirt", 3), (r.Name, r.Bed, r.Bank, r.Points.Length));
        Assert.InRange(r.Reach, 60, 100); // to where the land is 2.5 m high
        Assert.True(d.World.Heights.SurfaceHeight(580, 600) < -0.3f); // 1 m high before
        Assert.InRange(d.World.Heights.SurfaceHeight(700, 600), 4.5f, 6.5f); // 7 m before, a dry bed now
        Assert.Equal(7, d.World.Heights.SurfaceHeight(700, 660), 2);
        Assert.Equal("my_gravel", d.SurfaceAt(640, 600));
        Assert.True(d.World.Objects[d.Tree].Deleted);
        Assert.False(d.World.Objects[d.Beside].Deleted);
        Assert.True(d.Session.StonesOf(r) > 5);

        Assert.Equal("1 taken away", d.Panel.ClearText);
        Assert.Contains("falls from", d.Panel.LengthText);
        Assert.Contains("are a dry bed", d.Panel.DryText);
        Assert.Equal("All good", d.Panel.CheckNote);
        Assert.Contains(d.Panel.Checks, c => c is { IsGood: true, Title: "The water reaches the sea" });
        Assert.StartsWith("Made a river: 190 m, ", d.Session.StatusText);
        Assert.Contains(d.Model.Hints, h => h is { Key: "Shift+drag", What: "width here" });
        Assert.Equal("190 m", Assert.Single(d.Hierarchy.Rows, row => row.Kind == HierarchyKind.River).CountText);
        Assert.Equal(HierarchyKind.River, d.Hierarchy.SelectedRow?.Kind);
        Assert.Equal((1, 3, true), d.Overlay.Drawn);
        d.Fits();
        EditorWindowTests.Shot(d.Window, "river-drawn.png");

        d.Tap(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(d.World.Rivers);
        Assert.True(d.AsBefore);
        Assert.False(d.World.Objects[d.Tree].Deleted);
        Assert.Equal("my_grass", d.SurfaceAt(640, 600));
        Assert.True(d.Session is { SelectedRiver: null, DrawsRiver: true });
        d.Tap(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Single(d.World.Rivers);
        Assert.False(d.AsBefore);
        d.Window.Close();
    });

    [Fact]
    public Task Points_widths_and_the_end_of_the_water_are_dragged() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Draw();

        // A point goes along with the mouse; the bed follows when it is let go, and the tree is back.
        d.Drag(new(640, 600), new(640, 570));
        Assert.Equal(1, d.Session.RiverPoint);
        Assert.InRange(d.River.Points[1].Y, 568, 572);
        Assert.Equal(d.River, Assert.Single(d.World.Rivers));
        Assert.False(d.World.Objects[d.Tree].Deleted);
        Assert.Equal("Point 2", d.Panel.WidthLabel);

        // Shift: how wide it is there.
        var at = d.River.Points[1];
        d.Drag(at, at + new Vector2(0, 12), RawInputModifiers.Shift);
        Assert.InRange(d.River.Widths[1], 22, 26);
        Assert.Equal(12, d.River.Widths[0]);
        Assert.Equal(at, d.River.Points[1]);
        d.Panel.SameForAllCommand.Execute(null);
        HeadlessUi.Pump(5);
        d.Session.CommitRiver();
        Assert.All(d.World.Rivers[0].Widths, w => Assert.Equal(d.River.Widths[1], w));

        // The blue handle: the sea comes up farther.
        float reach = d.River.Reach;
        var end = d.Session.SelectedBed!.WaterEnd;
        var on = d.River.At(d.River.Length - reach - 30);
        d.Drag(end, on);
        Assert.InRange(d.River.Reach, reach + 25, reach + 35);
        Assert.Equal(d.River.Reach, d.World.Rivers[0].Reach);

        // A click on the line adds a point, Delete takes it away.
        var between = d.River.At(30);
        d.ClickAt(between.X, between.Y);
        Assert.Equal((4, 1), (d.World.Rivers[0].Points.Length, d.Session.RiverPoint));
        d.Tap(PhysicalKey.Delete);
        Assert.Equal(3, d.World.Rivers[0].Points.Length);

        // Escape while dragging: nothing moved.
        var was = d.River;
        d.Drag(was.Points[1], was.Points[1] + new Vector2(0, 25), release: false);
        d.Tap(PhysicalKey.Escape);
        Assert.Equal(was.Points[1], d.River.Points[1]);
        Assert.Same(d.World.Rivers[0], d.River);

        // Every step is undone alone.
        for (int i = 0; i < 20 && d.World.Rivers.Count > 0; i++) d.Session.Undo();
        Assert.True(d.AsBefore);
        d.Window.Close();
    });

    [Fact]
    public Task Settings_wait_for_Enter_when_it_is_not_dug_again_by_itself() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Draw();
        float bed = d.World.Heights.SurfaceHeight(700, 600);

        d.Panel.Depth = "3";
        d.Session.CommitRiver();
        Assert.True(d.World.Heights.SurfaceHeight(700, 600) < bed - 1);

        d.Session.RedigRivers = false;
        HeadlessUi.Pump(5);
        float now = d.World.Heights.SurfaceHeight(700, 600);
        d.Panel.Depth = "1.5";
        HeadlessUi.Pump(5);
        Assert.Equal(now, d.World.Heights.SurfaceHeight(700, 600));
        Assert.Equal("Dig it again", d.Panel.TurnText);
        Assert.Contains(d.Model.Hints, h => h is { Key: "Enter", What: "dig it" });
        d.View.Focus();
        d.Tap(PhysicalKey.Enter);
        Assert.Equal(bed, d.World.Heights.SurfaceHeight(700, 600), 3);

        // Taken back: only the line is left. Then dug again, released, and the ground stays.
        Assert.Equal("Take back", d.Panel.TurnText);
        d.Panel.TurnCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.True(d.AsBefore);
        Assert.Equal("not dug", Assert.Single(d.Hierarchy.Rows, row => row.River is not null).CountText);
        Assert.Equal("Dig it", d.Panel.TurnText);
        d.Panel.TurnCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.Equal(bed, d.World.Heights.SurfaceHeight(700, 600), 3);
        d.Panel.ReleaseCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.Empty(d.World.Rivers);
        Assert.Equal(bed, d.World.Heights.SurfaceHeight(700, 600), 3);
        Assert.Contains(d.Session.HeightLayers, l => l.Name.Contains("River 1"));
        d.Window.Close();
    });

    [Fact]
    public Task The_next_river_starts_with_the_last_settings() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Panel.Width = "20";
        d.Panel.HasBank = false;
        d.Panel.HasStones = false;
        d.Draw();
        Assert.Equal((20f, null, RiverStones.None), (d.River.Widths[0], d.River.Bank, d.River.Stones));
        Assert.Equal(0, d.Session.StonesOf(d.River));

        d.Session.DrawsRiver = true;
        HeadlessUi.Pump(5);
        Assert.Null(d.Session.SelectedRiver);
        d.ClickAt(720, 680);
        d.ClickAt(700, 540);
        d.Tap(PhysicalKey.Enter);
        Assert.Equal(2, d.World.Rivers.Count);
        Assert.Equal(("River 2", 20f, false), (d.River.Name, d.River.Widths[0], d.River.FromSea)); // up on the land: dry
        Assert.Contains("dry bed", d.Panel.DryText);

        // Clicking another one picks it, beside them none.
        d.ClickAt(560, 604);
        Assert.Equal("River 1", d.Session.SelectedRiver?.Name);
        d.ClickAt(600, 680);
        Assert.Null(d.Session.SelectedRiver);

        // From the list: renamed, deleted.
        var row = d.Hierarchy.Rows.Single(r => r.River?.Name == "River 2");
        d.Hierarchy.SelectedRow = row;
        HeadlessUi.Pump(5);
        Assert.Equal("River 2", d.Session.SelectedRiver?.Name);
        d.Panel.Name = "Mill stream";
        HeadlessUi.Pump(5);
        Assert.Contains(d.Hierarchy.Rows, r => r.Name == "Mill stream");
        foreach (var r in d.World.Rivers.ToArray()) d.Session.DeleteRiver(r.Id);
        Assert.True(d.AsBefore);
        Assert.True(d.Session.DrawsRiver);
        d.Window.Close();
    });

    [Fact]
    public Task A_road_across_the_water_is_a_warning() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        var road = new Road { Id = 1, Name = "Coast road", Points = [new(590, 500), new(590, 700)] };
        d.Session.History!.Do(new ChangeRoads("Road", [road]));
        d.Draw();
        var c = Assert.Single(d.Panel.Checks, c => c.IsWarning);
        Assert.Equal("Coast road crosses it", c.Title);
        Assert.Equal("60 m from the mouth. It needs a bridge there", c.Text);
        Assert.Equal("1 warning", d.Panel.CheckNote);
        c.Fix!.Execute(null);
        EditorWindowTests.Shot(d.Window, "river-road.png");
        d.Window.Close();
    });

    [Fact]
    public Task Other_heights_below_a_river_and_a_saved_project_keep_it() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await d.Ready();
        d.Draw();

        // Another ground, 2 m higher everywhere: the bed is dug into that one.
        var file = t.File("other.asc");
        Formats.Heightmaps.HeightmapWriter.Write(file, new HeightField(129, 129, 10, [.. Enumerable.Range(0, 129 * 129).Select(i => (i % 129 * 10 - 560) * 0.05f + 2)]), d.World.Mapframe);
        float dry = d.World.Heights.SurfaceHeight(710, 600);
        Assert.True(await d.Session.ImportHeightsAsync(file));
        Assert.Equal(dry + 2, d.World.Heights.SurfaceHeight(710, 600), 1);
        Assert.Equal(9, d.World.Heights.SurfaceHeight(700, 680), 1);
        Assert.True(d.World.Heights.SurfaceHeight(560, 600) < -0.3f); // still water there
        d.Session.Undo();
        Assert.Equal(dry, d.World.Heights.SurfaceHeight(710, 600), 3);
        Assert.Equal(d.World.Rivers[0], d.Session.SelectedRiver);

        // Changed just before saving: the change is in the file.
        d.Panel.Depth = "2.5";
        var project = t.File("yard.dtsproj");
        Assert.True(await d.Session.SaveAsync(project));
        var (back, _) = Formats.Project.ProjectFile.Load(project);
        Assert.Equal(2.5f, Assert.Single(back.Rivers).Depth);
        Assert.Equal(d.World.Heights.SurfaceHeight(700, 600), back.Heights.SurfaceHeight(700, 600), 3);
        d.Window.Close();
    });

    /// <summary>The stream of the approved pictures on the owner's island. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_river() => HeadlessUi.Run(async () =>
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
        float rad = MathF.PI / 180;
        view.Camera.LookAt(new(6262, 2, 6160), 262 * rad, -31 * rad, 350);
        s.SetHeightTool(HeightTool.River);
        await HeadlessUi.Until(() => s.Mask is not null && !s.IsGroundBusy);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var p in (Vector2[])[new(6428, 6222), new(6385, 6205), new(6330, 6188), new(6285, 6146), new(6232, 6140), new(6180, 6162), new(6120, 6138), new(6062, 6092), new(6010, 6040), new(5952, 5988)]) s.AddRiverPoint(p);
        Assert.True(s.FinishRiver());
        long made = clock.ElapsedMilliseconds;
        s.SelectRiverPoint(4);
        Shoot("river-meravos.png");
        clock.Restart();
        s.MoveRiverPoint(new(6240, 6120));
        s.EndRiverLine("Move point");
        long moved = clock.ElapsedMilliseconds;
        clock.Restart();
        var checks = new RiverViewModel(s).Checks;
        File.WriteAllLines(Path.Combine(folder!, "river-meravos.txt"), [$"made {made} ms, moved {moved} ms, checks {clock.ElapsedMilliseconds} ms", s.StatusText, .. checks.Select(c => $"{c.Level} {c.Title}: {c.Text}")]);
        view.Camera.LookAt(new(6290, 3, 6160), 262 * rad, -24 * rad, 110);
        Shoot("river-meravos-near.png");
        window.Close();
    });
}
