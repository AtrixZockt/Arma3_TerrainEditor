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
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Roads mode in the editor window: drawing, changing and cutting roads, the gentle way, the panels and the files.</summary>
public class RoadsModeTests
{
    private sealed class Desk
    {
        public Desk(TempFolder t, Func<float, float, float>? height = null, Action<SnappingTests.Yard>? with = null, bool mask = false)
        {
            Yard = new SnappingTests.Yard(t, height: height);
            var h = Yard.World.Heights;
            with?.Invoke(Yard);
            if (mask)
                Yard.World.SavedMask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0),
                    [new GroundSurface("my_grass", null, null, 0, 255, 0), new GroundSurface("my_dirt", null, null, 150, 90, 30)], new byte[1280 * 1280]).Saved();
            Session = Yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(640, h.SurfaceHeight(640, 640), 640), 0, -1.2f, 500);
            View.Focus();
            Tap(PhysicalKey.R);
        }

        public SnappingTests.Yard Yard { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public bool Shows<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible);
        public Control Named(string name) => Window.GetVisualDescendants().OfType<Control>().First(c => c.Name == name && c.IsEffectivelyVisible);
        public RoadViewModel Panel => (RoadViewModel)Find<RoadView>().DataContext!;
        public RoadProfileViewModel Profile => (RoadProfileViewModel)Find<RoadProfileView>().DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Find<HierarchyView>().DataContext!;
        public string Rows => string.Join(" | ", Hierarchy.Rows.TakeWhile(r => r.Key != "layers").Where(r => !r.IsEmpty).Select(r => $"{r.Name} {r.CountText}".Trim()));
        public Road Only => Assert.Single(Session.RoadList);

        public void Tap(PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, with);
            HeadlessUi.Pump(5);
            Window.KeyReleaseQwerty(key, with);
            HeadlessUi.Pump(5);
        }

        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new Vector3(x, Session.Terrain!.World.Heights.SurfaceHeight(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void Click(float x, float z) => Click(On(x, z));
        public void Click(Control c) => Click(c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), Window)!.Value);
        private void Click(Point p)
        {
            Window.MouseMove(p);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            HeadlessUi.Pump(8);
        }

        public void Drag(float x, float z, float toX, float toZ, bool release = true)
        {
            var (a, b) = (On(x, z), On(toX, toZ));
            Window.MouseMove(a);
            Window.MouseDown(a, MouseButton.Left);
            for (int i = 1; i <= 10; i++) Window.MouseMove(a + (b - a) * (i / 10.0), RawInputModifiers.LeftMouseButton);
            if (release) Window.MouseUp(b, MouseButton.Left);
            HeadlessUi.Pump(8);
        }

        /// <summary>Draws a road with the mouse, as key 2, clicks and Enter do.</summary>
        public Road Draw(params (float X, float Z)[] points)
        {
            Tap(PhysicalKey.Digit2);
            foreach (var (x, z) in points) Click(x, z);
            Tap(PhysicalKey.Enter);
            return Session.SelectedRoad!;
        }
    }

    private static float Hills(float x, float z) => 60 + 14 * MathF.Sin(x / 90) + 10 * MathF.Cos(z / 70);

    [Fact]
    public Task A_road_is_drawn_and_everything_follows_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var trees = new List<int>();
        var d = new Desk(t, Hills, y => { for (int x = 520; x <= 760; x += 20) trees.Add(y.Add(SnappingTests.Tree, x, 640)); trees.Add(y.Add(SnappingTests.Tree, 640, 700)); });
        var world = d.Session.Terrain!.World;
        var natural = world.Heights.Heights.ToArray();
        Assert.True(d.Session.IsRoads && d.Shows<RoadView>() && d.Shows<RoadProfileView>());
        Assert.True(d.Panel.HasNone);
        Assert.Equal("", d.Rows);
        Assert.Equal("No roads yet.", d.Profile.NothingText);
        Assert.Contains(d.Model.Hints, h => h.What == "draw one");
        EditorWindowTests.Shot(d.Window, "roads-empty.png");

        d.Tap(PhysicalKey.Digit2);
        Assert.Equal(RoadTool.Draw, d.Session.RoadTool);
        d.Click(500, 640);
        d.Click(640, 640);
        d.Click(700, 700);
        d.Tap(PhysicalKey.Backspace);
        Assert.Equal(2, d.Session.RoadDrawing.Count);
        d.Click(780, 640);
        EditorWindowTests.Shot(d.Window, "roads-drawing.png");
        Assert.Empty(d.Session.RoadList);
        d.Tap(PhysicalKey.Enter);

        var road = d.Only;
        Assert.Equal(("Asphalt road", 3, 3), (road.Name, road.Type, road.Handles.Length));
        Assert.Equal(road.Id, d.Session.SelectedRoad!.Id);
        Assert.Equal(RoadTool.Edit, d.Session.RoadTool);
        Assert.InRange(road.Length, 278, 284);
        Assert.Equal(13, road.Cleared.Count);
        Assert.All(trees.Take(13), k => Assert.True(world.Objects[k].Deleted));
        Assert.False(world.Objects[trees[13]].Deleted);
        Assert.NotEqual(natural, world.Heights.Heights.ToArray());
        Assert.Contains("ground fitted, 13 plants and rocks cleared", d.Session.StatusText);

        Assert.Matches("^280 m, (climbs|falls) from ", d.Panel.LengthText);
        Assert.Equal(("nearly straight", "in the open", "13 taken away"), (d.Panel.CurveText, d.Panel.StartText, d.Panel.ClearText));
        Assert.Matches("^\\d+ %, was \\d+ %$", d.Panel.SteepestText);
        Assert.StartsWith("cuts to ", d.Panel.MovesText);
        Assert.Equal("Roads 1 | Asphalt road 1 | Asphalt road 280 m", d.Rows);
        Assert.Equal(road.Id, d.Hierarchy.SelectedRow?.Road?.Id);
        Assert.Equal(3, d.Profile.Marks.Count);
        Assert.StartsWith("280 m, ", d.Profile.ReadText);
        Assert.Equal(3, d.Find<RoadOverlay>().Dots);
        EditorWindowTests.Shot(d.Window, "roads-drawn.png");

        d.Tap(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Empty(d.Session.RoadList);
        Assert.Null(d.Session.SelectedRoad);
        Assert.Equal(natural, world.Heights.Heights.ToArray());
        Assert.All(trees, k => Assert.False(world.Objects[k].Deleted));
        Assert.False(d.Profile.HasProfile);
        d.Tap(PhysicalKey.Y, RawInputModifiers.Control);
        Assert.Equal(13, d.Only.Cleared.Count);

        // Back to the objects: the panels that were there before come back.
        d.Tap(PhysicalKey.R);
        Assert.True(d.Session.IsObjects && d.Shows<InspectorView>() && d.Shows<AssetsView>());
        Assert.False(d.Shows<RoadView>());
        d.Tap(PhysicalKey.G);
        Assert.True(d.Shows<SurfacesView>());
        d.Tap(PhysicalKey.R);
        Assert.True(d.Shows<RoadProfileView>());
        d.Tap(PhysicalKey.T);
        Assert.True(d.Shows<AssetsView>());
        Assert.Contains("Fitted to roads", d.Rows);
        Assert.False(d.Hierarchy.Rows.Single(r => r.Key == HierarchyRow.RoadsKey).HasSwitches);
    });

    [Fact]
    public Task Points_are_moved_added_and_removed_and_roads_join_and_are_cut() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Draw((480, 600), (640, 620), (800, 600));
        // A side road that starts beside the first one: it ends on its middle line.
        var side = d.Draw((640, 623), (650, 700), (600, 780));
        Assert.Equal(2, d.Session.RoadList.Count);
        Assert.Equal("Asphalt road 2", side.Name);
        Assert.InRange(RoadLines.Nearest(d.Session.RoadList[0].Line, side.Line[0]).Distance, 0, 0.01f);
        Assert.Equal("on Asphalt road, at its height", d.Panel.StartText);
        Assert.Equal("in the open", d.Panel.EndText);

        // A point is dragged, as one step.
        d.Drag(650, 700, 690, 710);
        Assert.InRange(Vector2.Distance(d.Session.SelectedRoad!.Handles[1], new(690, 710)), 0, 1);
        Assert.Equal("Point 2 of 3", d.Panel.PointTitle);
        d.Tap(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.InRange(Vector2.Distance(d.Session.SelectedRoad!.Handles[1], new(650, 700)), 0, 1);

        // One dropped by Escape goes back.
        d.Drag(650, 700, 700, 700, release: false);
        d.Tap(PhysicalKey.Escape);
        d.Window.MouseUp(d.On(700, 700), MouseButton.Left);
        HeadlessUi.Pump(5);
        Assert.InRange(Vector2.Distance(d.Session.SelectedRoad!.Handles[1], new(650, 700)), 0, 1);

        // On the line a new one, which Del removes.
        var on = RoadLines.Nearest(d.Session.SelectedRoad.Line, new(630, 745)).At;
        d.Drag(on.X, on.Y, 680, 750);
        Assert.Equal(4, d.Session.SelectedRoad.Handles.Length);
        Assert.InRange(Vector2.Distance(d.Session.SelectedRoad.Handles[2], new(680, 750)), 0, 1);
        d.Tap(PhysicalKey.Delete);
        Assert.Equal(3, d.Session.SelectedRoad.Handles.Length);

        // By number, in the panel.
        d.Click(650, 700);
        Assert.True(d.Panel.HasPoint);
        d.Panel.PointX = "655.5";
        Assert.Equal(655.5f, d.Session.SelectedRoad.Handles[1].X, 0.01f);
        Assert.Equal("655.5", d.Panel.PointX);
        d.Panel.PointX = "nonsense";
        Assert.Equal("655.5", d.Panel.PointX);

        // Click the other road: that one is worked on. Then cut it.
        d.Click(540, RoadLines.Nearest(d.Session.RoadList[0].Line, new(540, 609)).At.Y);
        Assert.Equal(d.Session.RoadList[0].Id, d.Session.SelectedRoad!.Id);
        float length = d.Session.SelectedRoad.Length;
        d.Tap(PhysicalKey.Digit4);
        d.Click(560, RoadLines.Nearest(d.Session.RoadList[0].Line, new(560, 612)).At.Y);
        Assert.Equal(3, d.Session.RoadList.Count);
        Assert.True(MathF.Abs(length - d.Session.RoadList[0].Length - d.Session.RoadList[1].Length) < 0.5f, string.Join(" / ", d.Session.RoadList.Select(r => $"{r.Id} {r.Length}: {string.Join(" ", r.Points)}")));
        Assert.StartsWith("Roads 3 | Asphalt road 3 | ", d.Rows);
        EditorWindowTests.Shot(d.Window, "roads-cut.png");

        // Escape: the tool, then the road, then the mode.
        d.Tap(PhysicalKey.Escape);
        Assert.Equal(RoadTool.Edit, d.Session.RoadTool);
        d.Session.SelectRoad(side.Id, 1);
        HeadlessUi.Pump(5);
        Assert.True(d.Panel.CanSplit);
        d.Panel.SplitCommand.Execute(null);
        Assert.Equal(4, d.Session.RoadList.Count);
        d.Session.SelectRoad(side.Id);
        d.View.Focus();
        d.Tap(PhysicalKey.Delete);
        Assert.Equal(3, d.Session.RoadList.Count);
        d.Tap(PhysicalKey.Escape);
        Assert.True(d.Session.IsObjects);
    });

    [Fact]
    public Task A_gentle_way_is_found_and_taken_and_the_map_draws_too() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, (x, z) => 20 + 60 * Math.Clamp((x - 500) / 300, 0, 1)); // 20 % straight on
        d.Tap(PhysicalKey.Digit3);
        d.Click(490, 560);
        d.Click(810, 600);
        await d.Session.WaySearch;
        HeadlessUi.Pump(8);
        Assert.NotNull(d.Session.Way);
        Assert.StartsWith("Found a way of ", d.Session.StatusText);
        Assert.Contains(d.Model.Hints, h => h.What == "take it");
        EditorWindowTests.Shot(d.Window, "roads-way.png");
        d.Tap(PhysicalKey.Enter);
        Assert.True(d.Only.Length > 420);
        Assert.InRange(d.Session.RoadProfile()!.Steepest, 0, 14);

        d.Tap(PhysicalKey.M);
        Assert.True(d.View.IsMap);
        d.View.Camera.LookAt(new Vector3(640, 0, 640), 0, -MathF.PI / 2, 900);
        HeadlessUi.Pump(5);
        d.View.Focus();
        d.Draw((300, 300), (400, 320), (500, 300));
        Assert.Equal(2, d.Session.RoadList.Count);
        EditorWindowTests.Shot(d.Window, "roads-map.png");
    });

    [Fact]
    public Task The_panels_change_the_road() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, Hills, mask: true);
        d.Draw((480, 640), (560, 700), (640, 640), (800, 660));
        var undo = d.Session.History!;
        d.Panel.Name = "Hill road";
        d.Session.CommitRoad();
        Assert.Equal("Hill road", d.Only.Name);
        HeadlessUi.Pump(8);
        Assert.StartsWith("Roads 1 | Asphalt road 1 | Hill road ", d.Rows);

        // Another kind, from the panel below.
        d.Click(d.Named("TypeButton"));
        var types = (RoadTypesViewModel)d.Find<RoadTypesView>().DataContext!;
        Assert.Equal(9, types.Items.Count);
        Assert.Equal("Asphalt road", types.Selected?.Name);
        types.Selected = types.Items.Single(i => i.Name == "Dirt road");
        d.Session.CommitRoad();
        HeadlessUi.Pump(8);
        Assert.Equal((6, 6), (d.Only.Type, d.Only.Order));
        Assert.Equal(("Dirt road", "5 m wide", "roadslib.cfg, Road0006"), (d.Panel.TypeName, d.Panel.WidthText, types.About));
        EditorWindowTests.Shot(d.Window, "roads-types.png");
        d.Model.Factory.ShowPanel("RoadProfile");
        HeadlessUi.Pump(5);

        // The bed: a slider is one step, whatever it went through.
        var before = d.Session.RoadProfile()!;
        foreach (var v in new[] { 60, 40, 9.5 }) d.Panel.SteepestSlider = v;
        Assert.Equal("6", d.Panel.Steepest);
        Assert.True(d.Panel.SteepestChanged);
        Assert.Equal(12, d.Only.Bed.Steepest);
        await HeadlessUi.Until(() => d.Only.Bed.Steepest == 6);
        Assert.True(d.Session.RoadProfile()!.Steepest < before.Steepest + 0.1f);
        d.Session.Undo();
        Assert.Equal(12, d.Only.Bed.Steepest);
        Assert.Equal("12", d.Panel.Steepest);
        d.Panel.Banks = "500";
        Assert.Equal("100", d.Panel.Banks);
        d.Panel.ResetCommand.Execute("banks");
        Assert.False(d.Panel.BanksChanged);
        d.Session.CommitRoad();

        d.Panel.Fit = false;
        d.Session.CommitRoad();
        HeadlessUi.Pump(5);
        Assert.False(d.Only.Fit);
        Assert.False(d.Panel.Moves);
        Assert.DoesNotContain("was", d.Panel.SteepestText);
        d.Session.Undo();

        // A strip of dirt along it.
        d.Panel.Paints = true;
        await HeadlessUi.Until(() => d.Session.Mask is not null && d.Session.SelectedRoad?.Paint is not null);
        d.Session.CommitRoad();
        HeadlessUi.Pump(5);
        Assert.Equal("my_dirt", d.Only.Paint);
        Assert.Equal(["Grass", "Dirt"], d.Panel.Surfaces);
        Assert.Equal(1, d.Panel.SurfaceIndex);
        var mask = d.Session.Mask!;
        var middle = d.Only.Line[d.Only.Line.Length / 2];
        var (px, py) = mask.PixelAt(middle.X, middle.Y);
        Assert.Equal(1, mask[px, py]);
        d.Session.Undo();
        Assert.Equal(0, mask[px, py]);
        Assert.False(d.Panel.Paints);

        // The height profile: the mouse marks the place in the scene, a click picks a point.
        HeadlessUi.Pump(8);
        var chart = d.Find<RoadProfileChart>();
        var at = chart.PlaceOf(chart.Profile!, chart.Marks![1].At);
        d.Window.MouseMove(chart.TranslatePoint(new Point(at.X, at.Y + 25), d.Window)!.Value);
        HeadlessUi.Pump(3);
        Assert.NotNull(d.Session.ProfilePlace);
        Assert.InRange(Vector2.Distance(d.Session.ProfilePlace.Value, d.Only.Handles[1]), 0, 6);
        Assert.Matches("m: road .* m, ground .* m, ", d.Profile.ReadText);
        EditorWindowTests.Shot(d.Window, "roads-profile.png");
        var there = chart.TranslatePoint(at, d.Window)!.Value;
        d.Window.MouseMove(there);
        d.Window.MouseDown(there, MouseButton.Left);
        d.Window.MouseUp(there, MouseButton.Left);
        HeadlessUi.Pump(5);
        Assert.Equal(1, d.Session.SelectedRoadPoint);
        d.Window.MouseMove(new Point(5, 5));
        HeadlessUi.Pump(3);
        Assert.Null(d.Session.ProfilePlace);

        // What the next road gets, while none is picked.
        d.Session.SelectRoad(0);
        HeadlessUi.Pump(5);
        Assert.True(d.Panel.HasNone);
        d.Panel.Clear = false;
        d.Panel.TypeIndex = d.Panel.Types.IndexOf("Town lane, 5 m");
        Assert.Equal((false, 5), (d.Session.RoadDefaults.Clear, d.Session.RoadDefaults.Type));
        EditorWindowTests.Shot(d.Window, "roads-new.png");
        d.View.Focus();
        var next = d.Draw((400, 500), (500, 480));
        Assert.Equal((5, false, true), (next.Type, next.Clear, next.Fit));
        d.Panel.GroundSlope = true;
        Assert.Equal(GroundColour.Slope, d.Session.RoadDefaults.Ground);
        EditorWindowTests.Shot(d.Window, "roads-slope.png");
    });

    [Fact]
    public Task Kinds_of_road_are_added_and_changed() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Draw((500, 640), (700, 640));
        d.Model.Factory.ShowPanel("RoadTypes");
        HeadlessUi.Pump(5);
        var types = (RoadTypesViewModel)d.Find<RoadTypesView>().DataContext!;
        Assert.True(types.CanChange);
        d.Dialogs.OnRoadType = f =>
        {
            Assert.Equal("Add road type", f.Title);
            Assert.False(f.ApplyCommand.CanExecute(null));
            var window = new RoadTypeWindow { DataContext = f };
            window.Show();
            (f.Name, f.Width) = ("Forest track", "3.5");
            f.Choice = f.Choices.First(c => c.Name == "Dirt path");
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(window, "road-type-window.png");
            Assert.Null(f.Problem);
            f.Width = "0";
            Assert.NotNull(f.Problem);
            f.Width = "3.5";
            f.ApplyCommand.Execute(null);
            Assert.False(window.IsVisible);
        };
        types.AddCommand.Execute(null);
        d.Session.CommitRoad();
        HeadlessUi.Pump(5);
        Assert.Equal((10, 3.5f), (d.Only.Type, d.Session.RoadTypes[10].Width));
        Assert.Contains("surf_roaddirt_path", d.Session.RoadTypes[10].Material);
        d.Dialogs.OnRoadType = f => { f.Width = "4"; f.ApplyCommand.Execute(null); };
        types.EditCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.Equal(4, d.Session.RoadTypes[10].Width);
        Assert.Equal("4 m wide", d.Panel.WidthText);
        // The toolbar's list was made anew under its choice, which stays.
        Assert.Equal("Forest track, 4 m", ((ComboBox)d.Named("RoadType")).SelectedItem);
        d.Session.Undo();
        Assert.Equal(3.5f, d.Session.RoadTypes[10].Width);
    });

    [Fact]
    public Task Roads_go_out_and_come_in_and_new_heights_keep_them() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, Hills);
        d.Draw((480, 640), (640, 660), (800, 640));
        d.Tap(PhysicalKey.Digit2);
        var file = t.File(d.Session.ShapeFileName(ShapeOutput.Roads));
        Assert.True(await d.Session.ExportShapesAsync(Path.GetDirectoryName(file)!, [ShapeOutput.Roads], fromCorner: false));
        d.Session.DeleteRoad(d.Only.Id);
        HeadlessUi.Pump(5);
        Assert.Empty(d.Session.RoadList);
        var frame = d.Session.Terrain!.World.Mapframe;
        Assert.True(await d.Session.ImportShapesAsync([new(ShapeFile.Open(file), ShapeUse.Roads) { RoadType = new(0, 0) }], new(frame.Easting, frame.Northing)));
        HeadlessUi.Pump(5);
        var road = d.Only;
        Assert.False(road.Fit); // the ground stays as it is until it is fitted
        Assert.InRange(road.Length, 319, 326);
        Assert.DoesNotContain(d.Session.Terrain!.World.HeightLayers, l => l.OfRoads);

        // From the hierarchy, then fitted, then other heights below it.
        d.Hierarchy.SelectedRow = d.Hierarchy.Rows.Single(r => r.Road is not null);
        Assert.Equal(road.Id, d.Session.SelectedRoad?.Id);
        d.Panel.Fit = true;
        d.Session.CommitRoad();
        var heights = t.File("other.asc");
        var world = d.Session.Terrain.World;
        var other = new HeightField(129, 129, 10, [.. Enumerable.Range(0, 129 * 129).Select(i => 90 + 8 * MathF.Sin(i % 129 / 6f))]);
        Formats.Heightmaps.HeightmapWriter.Write(heights, other, world.Mapframe);
        Assert.True(await d.Session.ImportHeightsAsync(heights));
        Assert.True(d.Only.Fit);
        var p = d.Session.RoadProfile()!;
        Assert.InRange(p.Steepest, 0, 13);
        Assert.InRange(p.Height[^1], 80, 100);
        int k = p.Points.Length / 2;
        Assert.InRange(MathF.Abs(world.Heights.SurfaceHeight(p.Points[k].X, p.Points[k].Y) - p.Height[k]), 0, 0.6f);
        d.Session.Undo();
        Assert.InRange(d.Session.RoadProfile()!.Height[^1], 30, 85);
    });

    /// <summary>A road on the owner's terrain, for a person to compare with the approved mockup. Runs only when DTS_TEST_SHOTS names a folder. The terrain's files are only read.</summary>
    [Fact]
    public Task Meravos_with_a_new_road() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp", shp = @"E:\PDrive\z\arm\addons\Meravos\data\roads\roads.shp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var file = (File.GetLastWriteTimeUtc(shp), new FileInfo(shp).Length);
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var main = new MainWindowViewModel(s, dialogs);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = main };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        s.SwitchRoads();
        HeadlessUi.Pump(20);
        var log = new List<string> { $"{s.RoadList.Count} roads, types: {string.Join(", ", s.RoadTypes.Values.Select(r => r.Name))}; {s.RoadTypesProblem()}" };
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        var world = s.Terrain!.World;
        using var gpu = GpuDevice.Create();
        void Shoot(string name)
        {
            HeadlessUi.Pump(10);
            int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
            using var scene = new TerrainScene(gpu, world, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!));
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, viewport.Camera, scene, s.View);
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            var picture = t.File(name);
            Formats.Images.PngWriter.WriteBgra(picture, target.ReadPixels(gpu), w, h);
            ((Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(picture));
            EditorWindowTests.Shot(window, name);
        }
        viewport.Camera.LookAt(new Vector3(6990, world.Heights.SurfaceHeight(6990, 4290), 4290), 285 * MathF.PI / 180, -32 * MathF.PI / 180, 520);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        s.SetRoadTool(RoadTool.Way);
        s.SetWayPoint(new(7318, 4210), 25);
        s.SetWayPoint(new(6850, 4570), 25);
        await s.WaySearch;
        HeadlessUi.Pump(5);
        log.Add($"way after {clock.ElapsedMilliseconds} ms: {s.StatusText}");
        Assert.Equal("Road, 9 m", window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "RoadType" && c.IsEffectivelyVisible).SelectedItem);
        Shoot("meravos-road-way.png");
        clock.Restart();
        Assert.True(s.TakeWay());
        log.Add($"taken in {clock.ElapsedMilliseconds} ms: {s.StatusText}");
        var road = s.SelectedRoad!;
        Shoot("meravos-road.png");
        Assert.StartsWith("on Road ", ((RoadViewModel)window.GetVisualDescendants().OfType<RoadView>().First(v => v.IsEffectivelyVisible).DataContext!).StartText);
        viewport.Camera.LookAt(new Vector3(road.Points[3].X, world.Heights.SurfaceHeight(road.Points[3].X, road.Points[3].Y), road.Points[3].Y), viewport.Camera.Yaw, -0.35f, 90);
        Shoot("meravos-road-near.png");
        clock.Restart();
        s.ChangeRoad(r => r with { Bed = r.Bed with { Steepest = 8 } });
        log.Add($"another slope in {clock.ElapsedMilliseconds} ms: {s.StatusText}; {road.Cleared.Count} cleared");
        s.Undo();
        main.Factory.ShowPanel("RoadTypes");
        HeadlessUi.Pump(60);
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Shoot("meravos-road-types.png");
        await File.WriteAllLinesAsync(Path.Combine(folder!, "meravos-road.txt"), log, TestContext.Current.CancellationToken);
        Assert.Equal(file, (File.GetLastWriteTimeUtc(shp), new FileInfo(shp).Length));
        window.Close();
    });
}
