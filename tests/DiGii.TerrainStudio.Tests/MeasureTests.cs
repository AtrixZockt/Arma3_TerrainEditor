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
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The measuring tool: ways and areas.</summary>
public class MeasureTests
{
    private const string House = SnappingTests.House, Crate = SnappingTests.Crate;

    private static HeightField Field(Func<float, float, float> height)
    {
        const int n = 65;
        var heights = new float[n * n];
        for (int z = 0; z < n; z++) for (int x = 0; x < n; x++) heights[z * n + x] = height(x * 10, z * 10);
        return new HeightField(n, n, 10, heights);
    }

    private static MeasuredPoint P(float x, float z, float? on = null) => new(new(x, z), on);

    [Fact]
    public void A_way_has_its_lengths_heights_and_slopes()
    {
        // A ridge along x = 200: 1 in 10 up to it and 1 in 5 down behind it.
        var field = Field((x, _) => x <= 200 ? x / 10 : 20 - (x - 200) / 5);
        var m = new Measurement([P(100, 100), P(200, 100), P(250, 100)], field, closed: false, onGround: true);
        Assert.Equal(150, m.Length, 2);
        Assert.Equal(100 * MathF.Sqrt(1.01f) + 50 * MathF.Sqrt(1.04f), m.Slanted, 0.05f);
        Assert.Equal((10f, 10f, 0f), (MathF.Round(m.Up, 2), MathF.Round(m.Down, 2), MathF.Round(m.Rise, 2)));
        Assert.Equal(20, m.Steepest, 0.1f);
        Assert.Equal(90, m.Heading, 3);
        Assert.Equal([0f, 100f, 150f], m.After);
        var p = m.Profile!;
        Assert.Equal((0f, 150f), (p.At[0], p.Length));
        Assert.Equal(20, p.Height.Max(), 0.05f);
        Assert.All(p.Ground, h => Assert.Equal(10, h, 0.01f)); // straight from start to end
        Assert.Equal(217, new Measurement([P(400, 400), P(400 - 100 * MathF.Sin(37 * MathF.PI / 180), 400 - 100 * MathF.Cos(37 * MathF.PI / 180))], field, false, true).Heading, 0.01f);

        // From roof to roof it goes through the air.
        m = new Measurement([P(100, 100, 13), P(130, 100, 53)], field, closed: false, onGround: false);
        Assert.Equal((30f, 50f, 40f, 0f), (m.Length, MathF.Round(m.Slanted, 2), MathF.Round(m.Up, 2), m.Down));
        Assert.Equal(50, m.Shown, 2);
        Assert.Equal((13f, 53f), (m.Profile!.Ground[0], m.Profile.Ground[^1]));
        m = new Measurement([P(100, 100, 13), P(100, 100, 18)], field, closed: false, onGround: false);
        Assert.Equal((0f, 5f, 5f), (m.Length, m.Shown, m.Up));
        Assert.DoesNotContain("NaN", string.Concat(EditorSession.MeasureRows(m)));
        // The same points held on the ground.
        Assert.Equal(13, new Measurement([P(100, 100, 13), P(130, 100, 53)], field, false, true).Heights[1], 2);
    }

    [Fact]
    public void An_area_has_its_size_and_a_place_to_write_it()
    {
        var field = Field((x, z) => x / 100);
        var m = new Measurement([P(100, 100), P(140, 100), P(140, 130), P(100, 130)], field, closed: true, onGround: true);
        Assert.Equal((1200d, 140f, false), (m.Area, m.Length, m.Crosses));
        Assert.Null(m.Profile);
        Assert.Equal([("Size", "1,200 m², 0.12 ha"), ("Around it", "140.0 m"), ("Corners", "1.0 to 1.4 m")], EditorSession.MeasureRows(m));
        Assert.Equal(new Vector2(120, 115), Measurement.MiddleOf(m.Points));
        Assert.True(new Measurement([P(100, 100), P(140, 130), P(140, 100), P(100, 130)], field, true, true).Crosses);
        Assert.False(new Measurement([P(0, 0), P(10, 0)], field, true, true).IsClosed);

        // A horseshoe: its centre of gravity lies outside.
        Vector2[] bent = [new(0, 0), new(100, 0), new(100, 100), new(90, 100), new(90, 10), new(10, 10), new(10, 100), new(0, 100)];
        Assert.True(new Zones.Outline(bent).Contains(Measurement.MiddleOf(bent)));
    }

    [Fact]
    public Task Points_are_set_on_the_ground_or_on_roofs_and_become_roads_lines_and_zones() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t);
        y.Add(House, 200, 200);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        s.Dialogs = dialogs;
        s.Tool = EditTool.Measure;
        var (above, down) = (new Vector3(200, 100, 200), -Vector3.UnitY);
        Assert.Equal(P(200, 200), s.MeasureAt(above, down));
        s.MeasureOnGround = false;
        Assert.Equal(8, s.MeasureAt(above, down)!.Value.On!.Value, 0.01f); // ground 5, house 3
        Assert.False(AppSettings.Load(s.Settings.FilePath).MeasureOnGround);
        s.MeasureOnGround = true;

        s.AddMeasurePoint(P(100, 100));
        s.AddMeasurePoint(P(100, 100)); // the second click of two
        Assert.Equal("1 point", s.StatusText);
        s.AddMeasurePoint(P(200, 100));
        s.AddMeasurePoint(P(200, 160));
        Assert.Equal("Measured 160 m", s.StatusText);
        s.MeasuresArea = true;
        Assert.Equal("Measured 3,000 m²", s.StatusText);
        s.MeasuresArea = false;
        s.MeasureBackspace();
        s.EndMeasure();
        await s.CopyMeasureAsync();
        Assert.Contains("Length: 100.0 m", dialogs.Copied);
        Assert.Contains("Point 2: 200.0, 100.0, after 100 m, 5.0 m high", dialogs.Copied);
        Assert.False(s.CanUndo); // the terrain is as it was

        s.MeasureToRoad();
        Assert.Equal((EditTool.Roads, 1), (s.Tool, s.RoadList.Count));
        Assert.Equal(100, s.RoadList[0].Length, 0.1f);
        s.Undo();
        Assert.Empty(s.RoadList);
        s.Tool = EditTool.Measure;
        Assert.Equal(2, s.MeasurePoints.Count); // it is still there

        s.AddMeasurePoint(P(300, 300)); // ended: anew
        Assert.Single(s.MeasurePoints);
        s.AddMeasurePoint(P(340, 300));
        s.MeasureToZone();
        Assert.Equal(EditTool.Measure, s.Tool); // two points are no area
        s.AddMeasurePoint(P(340, 340));
        s.EndMeasure(closed: true);
        Assert.True(s.MeasuresArea);
        s.MeasureToZone();
        Assert.Equal((EditTool.Zone, 800d), (s.Tool, Assert.Single(y.World.Zones).Area));
        s.Undo();

        s.Tool = EditTool.Measure;
        s.MeasuresArea = false;
        s.MeasureToLine();
        Assert.Equal((EditTool.Line, 3), (s.Tool, Assert.Single(s.LineList).Points.Length));

        s.Terrain = null;
        Assert.Empty(s.MeasurePoints);
    });

    [Fact]
    public Task It_works_with_the_mouse_and_keys_and_shows_its_panels() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t, height: (x, z) => 5 + 2 * MathF.Sin(x / 30));
        int crate = y.Add(Crate, 203, 201);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        var vm = (MainWindowViewModel)window.DataContext;
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        var drawn = window.GetVisualDescendants().OfType<MeasureOverlay>().Single();
        view.Camera.LookAt(new(220, 5, 220), 0.3f, -0.9f, 130);
        Point On(float x, float z) { var q = view.Camera.WorldToScreen(new(x, y.World.Heights.SurfaceHeight(x, z), z), (float)view.Bounds.Width, (float)view.Bounds.Height)!.Value; return view.TranslatePoint(new Point(q.X, q.Y), window)!.Value; }
        void Click(float x, float z) { window.MouseMove(On(x, z)); window.MouseDown(On(x, z), MouseButton.Left); window.MouseUp(On(x, z), MouseButton.Left); HeadlessUi.Pump(3); }
        void Tap(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { window.KeyPressQwerty(k, m); window.KeyReleaseQwerty(k, m); HeadlessUi.Pump(3); }
        T? Panel<T>() where T : Control => window.GetVisualDescendants().OfType<T>().FirstOrDefault(p => p.IsEffectivelyVisible);
        bool Has(string words) => window.GetVisualDescendants().OfType<TextBlock>().Any(b => b.IsEffectivelyVisible && b.Text == words);

        s.Select([crate]);
        view.Focus();
        Tap(PhysicalKey.Digit9);
        Assert.Equal(EditTool.Measure, s.Tool);
        Assert.NotNull(Panel<MeasureView>());
        Assert.NotNull(Panel<MeasureProfileView>());
        Assert.True(Has("Click in the scene or on the map"));

        Click(200, 200);
        Click(260, 200);
        window.MouseMove(On(260, 240));
        window.CaptureRenderedFrame();
        Assert.Equal(2, drawn.Dots);
        Assert.Equal(["60.0 m", "40.0 m", "100 m"], drawn.Labels.Select(l => l.Replace("59.9", "60.0").Replace("60.1", "60.0").Replace("39.9", "40.0").Replace("40.1", "40.0")));
        Click(260, 240);
        Assert.Equal(3, s.MeasurePoints.Count);
        Assert.Contains(vm.Hints, h => h.Key == "Click the first" && h.What == "close it to an area");

        // A point is dragged; Escape puts it back.
        window.MouseDown(On(260, 240), MouseButton.Left);
        window.MouseMove(On(262, 245));
        window.MouseMove(On(270, 250));
        Assert.Equal(270, s.MeasurePoints[2].At.X, 0.3f);
        Tap(PhysicalKey.Escape);
        window.MouseUp(On(270, 250), MouseButton.Left);
        Assert.Equal((3, 260f), (s.MeasurePoints.Count, MathF.Round(s.MeasurePoints[2].At.X)));
        window.MouseMove(On(260, 240));
        window.MouseDown(On(260, 240), MouseButton.Left);
        window.MouseMove(On(262, 245));
        window.MouseMove(On(270, 250));
        window.MouseUp(On(270, 250), MouseButton.Left);
        Assert.Equal(250, s.MeasurePoints[2].At.Y, 0.3f);
        Tap(PhysicalKey.Backspace);
        Assert.Equal(2, s.MeasurePoints.Count);
        Click(260, 240);

        // The profile: the mouse over it marks the place in the scene.
        var chart = window.GetVisualDescendants().OfType<RoadProfileChart>().Single(c => c.IsEffectivelyVisible);
        Assert.Equal(3, chart.Marks!.Count);
        window.MouseMove(chart.TranslatePoint(chart.PlaceOf(chart.Profile!, 60), window)!.Value);
        Assert.True(Vector2.Distance(new(260, 200), s.ProfilePlace!.Value) < 1, $"{s.ProfilePlace}");
        EditorWindowTests.Shot(window, "measure-way.png");

        // The first point closes it.
        window.MouseMove(On(200, 200));
        Assert.True(view.ClosesMeasure);
        Click(200, 200);
        Assert.Equal((true, true), (s.MeasuresArea, s.MeasureEnded));
        Assert.Null(Panel<MeasureProfileView>());
        Assert.NotNull(Panel<AssetsView>());
        window.MouseMove(On(280, 280));
        window.CaptureRenderedFrame();
        Assert.Contains(drawn.Labels, l => l.EndsWith("m²"));
        Assert.Equal(4, drawn.Labels.Count);
        s.MeasureLengths = false;
        window.CaptureRenderedFrame();
        Assert.Single(drawn.Labels);
        EditorWindowTests.Shot(window, "measure-area.png");
        Tap(PhysicalKey.C, RawInputModifiers.Control);
        Assert.Contains("Size: ", dialogs.Copied);
        Assert.Equal("Copied the numbers", s.StatusText);

        // Clicked again it begins anew, two clicks at one place end it.
        s.MeasuresArea = false;
        Click(210, 210);
        Assert.Single(s.MeasurePoints);
        window.MouseMove(On(240, 210));
        for (int i = 0; i < 2; i++) { window.MouseDown(On(240, 210), MouseButton.Left); window.MouseUp(On(240, 210), MouseButton.Left); }
        Assert.Equal((2, true), (s.MeasurePoints.Count, s.MeasureEnded));

        // Delete takes the measurement, not the object selected before.
        Tap(PhysicalKey.Delete);
        Assert.Empty(s.MeasurePoints);
        Assert.False(y.World.Objects[crate].Deleted);
        Tap(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, s.Tool);
        Assert.Null(Panel<MeasureView>());
        Assert.Null(Panel<MeasureProfileView>());

        // In the other modes the key has no tool, and does nothing.
        s.Tool = EditTool.Sculpt;
        var brush = s.Sculpt.Tool;
        view.Focus();
        Tap(PhysicalKey.Digit9);
        Assert.Equal((EditTool.Sculpt, brush), (s.Tool, s.Sculpt.Tool));
        window.Close();
    });

    /// <summary>A way and an area on the owner's island, to look at. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_measured() => HeadlessUi.Run(async () =>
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
        var world = s.Terrain!.World;
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        using var gpu = Rendering.GpuDevice.Create();
        using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new ModelAssetReader(s.Terrain.Drive!));
        using var renderer = new Rendering.SceneRenderer(gpu);
        void Shoot(string name)
        {
            HeadlessUi.Pump(5);
            int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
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
        s.Tool = EditTool.Measure;
        view.Camera.LookAt(new(6740, 8, 5680), 3.6f, -0.45f, 520);
        foreach (var (x, z) in new[] { (6880f, 5868f), (6745, 5782), (6756, 5622), (6612, 5512) }) s.AddMeasurePoint(P(x, z));
        HeadlessUi.Pump(20);
        Shoot("measure-meravos-way.png");
        s.ClearMeasure();
        s.MeasuresArea = true;
        view.Camera.LookAt(new(5488, 17, 7770), 0.6f, -0.6f, 130);
        foreach (var (x, z) in new[] { (5478.3f, 7782.4f), (5519.1f, 7751.3f), (5496.9f, 7725.2f), (5458.2f, 7753.1f) }) s.AddMeasurePoint(P(x, z));
        s.EndMeasure();
        HeadlessUi.Pump(20);
        Shoot("measure-meravos-area.png");

        // How high a house is, from the ground to its roof.
        var house = world.Objects.Where(o => !o.Deleted && world.Models[o.ModelIndex].Name.Equals("cargo_house_v1_f", StringComparison.OrdinalIgnoreCase)).MinBy(o => Vector2.Distance(new(o.Position.X, o.Position.Z), new(5490, 7740)))!.Position;
        s.ClearMeasure();
        (s.MeasuresArea, s.MeasureOnGround) = (false, false);
        view.Camera.LookAt(house, 0.6f, -0.35f, 25);
        var ray = new Vector3(house.X, 200, house.Z);
        s.AddMeasurePoint(s.MeasureAt(ray, -Vector3.UnitY)!.Value);
        s.AddMeasurePoint(P(house.X - 6, house.Z - 6));
        s.AddMeasurePoint(P(house.X + 8, house.Z - 6));
        Assert.True(s.MeasurePoints[0].On > world.Heights.SurfaceHeight(house.X, house.Z) + 1.5f);
        HeadlessUi.Pump(20);
        Shoot("measure-meravos-roof.png");
        Assert.Contains("Measured", s.StatusText);
        window.Close();
    });
}
