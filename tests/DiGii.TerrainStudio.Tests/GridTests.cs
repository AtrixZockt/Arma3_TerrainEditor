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
using DiGii.TerrainStudio.Objects;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The grid that moved and placed objects are set on.</summary>
public class GridTests
{
    private const string House = SnappingTests.House, Crate = SnappingTests.Crate;

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 0.002f) => SessionEditingTests.Near(expected, actual, tolerance);
    private static float Heading(EditorSession s, int k) => (float)ObjectRotation.Angles(s.Terrain!.World.Objects[k].Transform).Heading;

    [Theory]
    [InlineData(0, 0, 5, 0)]
    [InlineData(103.5f, 77.25f, 2, 30)]
    [InlineData(5000, 7000, 10, 89.5f)]
    [InlineData(-3, 12, 1, 45)]
    public void The_nearest_crossing_is_never_further_than_half_a_square(float x, float z, float every, float turned)
    {
        var g = new MoveGrid(new(x, z), every, turned);
        var random = new Random(3);
        for (int i = 0; i < 500; i++)
        {
            var p = new Vector2(random.NextSingle(), random.NextSingle()) * 8000;
            var on = g.Nearest(p);
            var lines = g.InLines(on);
            Assert.True(Math.Abs(lines.X - MathF.Round(lines.X)) < 0.01f && Math.Abs(lines.Y - MathF.Round(lines.Y)) < 0.01f, $"{lines} is no crossing");
            Assert.True(Vector2.Distance(p, on) <= every * 0.7072f + 0.01f);

            // Along an arrow it stays on the arrow's line and meets a line of the grid.
            var along = g.NearestAlong(p, Vector2.UnitX);
            Assert.Equal(p.Y, along.Y);
            lines = g.InLines(along);
            Assert.True(MathF.Min(Math.Abs(lines.X - MathF.Round(lines.X)), Math.Abs(lines.Y - MathF.Round(lines.Y))) < 0.01f);
            Assert.True(Math.Abs(along.X - p.X) <= every * 0.7072f + 0.01f);
        }
        // An object of the grid's heading has its right side along the lines.
        var right = Vector3.TransformNormal(Vector3.UnitX, ObjectRotation.Compose(Vector3.Zero, turned, 0, 0, 1));
        Near(new(g.Right.X, 0, g.Right.Y), right, 1e-4f);
    }

    [Fact]
    public Task Dragged_objects_land_where_lines_cross_and_ctrl_leaves_the_grid() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t, slope: 0.1f);
        int first = y.Add(Crate, 203.2f, 201.7f, 1.5f), second = y.Add(Crate, 206, 204);
        var s = y.Open();
        s.SnapMove = true;
        s.MoveStep = 0.25f;
        s.GridOn = true;
        Assert.Equal(5, s.GridEvery);
        s.Select([second, first]);
        var apart = y.At(second) - y.At(first);
        var drag = s.BeginDrag()!;

        // The one picked last lands on it, the other keeps its distance; both follow the ground.
        s.DragMove(drag, new(9.4f, 0, -0.3f), vertical: false);
        Near(new(215, 5 + 21.5f + 1.5f, 200), y.At(first));
        Assert.Equal((215 + apart.X, 200 + apart.Z), (y.At(second).X, y.At(second).Z));
        s.DragMove(drag, new(9.4f, 0, -0.3f), vertical: false, invertSnap: true);
        Assert.Equal(212.6f, y.At(first).X, 3); // neither the grid nor steps

        // An arrow moves only its own way, and up and down goes in steps as ever.
        s.DragMove(drag, new(9.4f, 0, 0), vertical: false, along: Vector2.UnitX);
        Assert.Equal((215, 201.7f), (y.At(first).X, y.At(first).Z));
        s.DragMove(drag, new(0, 0.6f, 0), vertical: true);
        Assert.Equal((203.2f, 201.7f), (y.At(first).X, y.At(first).Z));
        s.CancelDrag(drag);

        // Counted from where one stands, and turned with it.
        s.Select([first]);
        s.SetTransforms("Turn", [first], [Placement.WithRotation(y.World.Objects[first].Transform, s.CenterOf(first), 120, 0, 0, 1)]);
        s.GridEvery = 2;
        s.CountGridFromObject();
        s.TurnGridAsObject();
        Assert.Equal(30, s.GridTurned);
        drag = s.BeginDrag()!;
        s.DragMove(drag, new(3.9f, 0, -2.1f), vertical: false);
        var (sin, cos) = MathF.SinCos(MathF.PI / 6);
        Near(new(203.2f + 4 * cos, y.At(first).Y, 201.7f - 4 * sin), y.At(first));
        s.EndDrag(drag);
        Assert.Equal("Move object", s.History!.UndoName);
        s.Undo();
        Near(new(203.2f, y.At(first).Y, 201.7f), y.At(first));

        // Another terrain starts again at its corner.
        s.Terrain = null;
        Assert.Equal((false, 0f, true, 2f), (s.GridFromObject, s.GridTurned, s.GridOn, s.GridEvery));
        var again = AppSettings.Load(s.Settings.FilePath);
        Assert.Equal((true, 2f), (again.GridOn, again.GridEvery));
    });

    [Fact]
    public Task Placed_pasted_and_put_there_things_are_on_it_too() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t);
        y.Add(House, 200, 212);
        int crate = y.Add(Crate, 201.3f, 210.8f, 3), low = y.Add(Crate, 223.4f, 191);
        var s = y.Open();
        s.GridOn = true;

        // On the roof it stays on the roof.
        s.Select([crate, low]);
        s.PutOnGrid();
        Near(new(200, 8, 210), y.At(crate));
        Near(new(225, 5, 190), y.At(low));
        Assert.Equal("Put 2 objects on the grid", s.History!.UndoName);
        s.PutOnGrid(); // they are there: no step
        s.Undo();
        Near(new(201.3f, 8, 210.8f), y.At(crate));
        Assert.False(s.CanUndo);

        s.DraggedAsset = (Crate, null);
        for (int n = 0; n < 4; n++) { s.PlaceAt(new(197.8f, 8, 213.9f), 8); if (!s.SettleSurfaces()) break; }
        Near(new(200, 8, 215), y.World.Objects[^1].Position);
        for (int n = 0; n < 4; n++) { s.PlaceAt(new(202.2f, 8, 211), 8); if (!s.SettleSurfaces()) break; }
        Near(new(200, 8, 210), y.World.Objects[^1].Position);
        s.EndPlacing();

        s.Select([low, crate]);
        s.CopySelection();
        s.SnapToSurfaces = false;
        s.CursorGround = new(302, 5, 301);
        s.Paste();
        var last = y.World.Objects[^1].Position;
        Assert.Equal((0f, 0f), (last.X % 5, last.Z % 5));
        Near(new(223.4f - 201.3f, 0, 191 - 210.8f), (y.World.Objects[^2].Position - last) with { Y = 0 });
    });

    [Fact]
    public Task Its_switch_and_panel_work_in_the_window() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t);
        int crate = y.Add(Crate, 203, 201);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        var vm = (MainWindowViewModel)window.DataContext;
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        var lines = window.GetVisualDescendants().OfType<GridOverlay>().Single();
        view.Camera.LookAt(new(203, 5, 201), 0.5f, -0.7f, 40);
        Point On(Vector3 p) { var q = view.Camera.WorldToScreen(p, (float)view.Bounds.Width, (float)view.Bounds.Height)!.Value; return view.TranslatePoint(new Point(q.X, q.Y), window)!.Value; }
        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Concat(window.GetVisualDescendants().OfType<Button>().Select(b => b.Flyout).OfType<Flyout>().Select(f => f.Content).OfType<Control>().SelectMany(c => c.GetVisualDescendants()).OfType<T>()).First(c => c.Name == name);
        void Click(Control c) { var p = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value; window.MouseDown(p, MouseButton.Left); window.MouseUp(p, MouseButton.Left); HeadlessUi.Pump(4); }

        s.Select([crate]);
        window.CaptureRenderedFrame();
        Assert.Equal(0, lines.Drawn);
        Click(Named<Avalonia.Controls.Primitives.ToggleButton>("GridToggle"));
        Assert.True(s.GridOn);
        window.CaptureRenderedFrame();
        Assert.Equal(5, lines.Drawn);
        Assert.Contains(vm.Hints, h => h.Key == "Ctrl" && h.What == "without the grid");

        Click(Named<Button>("GridSetup"));
        EditorWindowTests.Shot(window, "grid-panel.png");
        var grid = ((SceneDocumentViewModel)view.FindAncestorOfType<SceneDocumentView>()!.DataContext!).Grid;
        s.GridOn = false;
        grid.TakeCommand.Execute(grid.Steps[1]);
        Assert.Equal((true, 2f), (s.GridOn, s.GridEvery));
        Assert.True(grid.Steps[1].IsOn);
        grid.Turned = "100°";
        Assert.Equal("10", grid.Turned);
        grid.Turned = "nonsense";
        Assert.Equal("10", grid.Turned);
        grid.Turned = "0";
        Assert.True(grid.HasObject && grid.FromCorner);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        HeadlessUi.Pump(5);
        s.Select([crate]);

        // Dragged with the mouse, with Ctrl off the grid at once.
        view.Focus();
        window.MouseDown(On(new(203, 5.25f, 201)), MouseButton.Left);
        window.MouseMove(On(new(204, 5.25f, 201)));
        window.MouseMove(On(new(207.3f, 5, 203.6f)));
        Assert.Equal((208f, 204f), (y.At(crate).X, y.At(crate).Z));
        window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        Assert.NotEqual(208f, y.At(crate).X);
        window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
        window.CaptureRenderedFrame();
        Assert.Equal(2, lines.Drawn);
        window.MouseUp(On(new(207.3f, 5, 203.6f)), MouseButton.Left);
        Assert.Equal((208f, 204f), (y.At(crate).X, y.At(crate).Z));

        s.Tool = EditTool.Rotate;
        window.CaptureRenderedFrame();
        Assert.Equal(0, lines.Drawn);
        s.Tool = EditTool.Move;
        view.Camera.LookAt(new(203, 5, 201), 0.5f, -0.7f, 900); // far away only every so many lines
        view.RequestFrame();
        window.CaptureRenderedFrame();
        Assert.True(lines.Drawn is 0 or >= 10, $"{lines.Drawn} m");
        window.Close();
    });

    /// <summary>The owner's camp with the grid over it, to look at. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_camp_on_the_grid() => HeadlessUi.Run(async () =>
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
        s.ObjectsChanged += c => scene.Objects.Update(c.Objects);
        int[] lit = [];
        void Shoot(string name)
        {
            HeadlessUi.Pump(5);
            scene.Objects.SetHighlights(lit, lit = [.. s.Selection]);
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
        int house = Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && world.Models[world.Objects[k].ModelIndex].Name.Equals("cargo_house_v1_f", StringComparison.OrdinalIgnoreCase))
            .MinBy(k => Vector2.Distance(new(world.Objects[k].Position.X, world.Objects[k].Position.Z), new(5490, 7740)));
        s.Select([house]);
        s.GridOn = true;
        s.PutOnGrid();
        view.Camera.LookAt(world.Objects[house].Position, 0.5f, -0.6f, 45);
        Shoot("grid-corner.png");
        s.GridEvery = 2;
        s.CountGridFromObject();
        s.TurnGridAsObject();
        Shoot("grid-object.png");
        window.Close();
    });
}
