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
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Terrain mode in the editor window: the brushes, the panel, the height layers in the hierarchy and the menu.</summary>
public class TerrainModeTests
{
    private const string Crate = @"my\crate.p3d";

    /// <summary>The editor window on a flat terrain at 5 m with one crate, looking at it from the south.</summary>
    private sealed class Desk
    {
        public Desk(TempFolder t, bool terrain = true)
        {
            var yard = new SnappingTests.Yard(t);
            CrateIndex = yard.Add(Crate, 600, 600);
            Session = yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(600, 5, 600), 0, -0.9f, 500);
            View.Focus();
            if (terrain) Tap(PhysicalKey.T);
        }

        public int CrateIndex { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public SculptViewModel Panel => (SculptViewModel)Find<SculptView>().DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Find<HierarchyView>().DataContext!;
        public float At(float x, float z) => Session.Terrain!.World.Heights.Sample(x, z);
        public float Middle => At(600, 600);
        public float CrateHeight => Session.Terrain!.World.Objects[CrateIndex].Position.Y;

        public void Tap(PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, with);
            HeadlessUi.Pump(5);
            Window.KeyReleaseQwerty(key, with);
            HeadlessUi.Pump(5);
        }

        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new Vector3(x, At(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        /// <summary>A stroke of about half a second that goes round a place and ends on it.</summary>
        public void Stroke(float x = 600, float z = 600, RawInputModifiers with = RawInputModifiers.None, bool release = true)
        {
            var p = On(x, z);
            Window.MouseMove(p, with);
            Window.MouseDown(p, MouseButton.Left, with);
            for (int i = 0; i < 30; i++) Window.MouseMove(p + new Point(i % 2, 0), with | RawInputModifiers.LeftMouseButton);
            if (release) Window.MouseUp(p, MouseButton.Left, with);
            HeadlessUi.Pump(3);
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
    }

    [Fact]
    public Task T_and_the_buttons_switch_between_objects_and_terrain() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, terrain: false);
        d.Tap(PhysicalKey.Digit3);
        Assert.Equal(EditTool.Rotate, d.Session.Tool);
        Assert.DoesNotContain(d.Window.GetVisualDescendants().OfType<SculptView>(), v => v.IsEffectivelyVisible);

        d.Tap(PhysicalKey.T);
        Assert.True(d.Session.IsSculpt);
        Assert.True(d.Find<SculptView>().IsEffectivelyVisible);
        Assert.Contains(d.Model.Hints, h => h is { Key: "Drag", What: "raise" });
        d.Tap(PhysicalKey.Digit3); // now a brush
        Assert.Equal(HeightTool.Flatten, d.Session.Sculpt.Tool);
        Assert.Equal("Flatten", d.Panel.ToolName);
        Assert.Contains(d.Model.Hints, h => h.What == "pick the height");
        Assert.Equal("Flatten", d.Panel.Tools.Single(x => x.IsActive).Name);

        // Back to the tool for objects that was in use, and its panel.
        d.Tap(PhysicalKey.T);
        Assert.Equal(EditTool.Rotate, d.Session.Tool);
        Assert.DoesNotContain(d.Window.GetVisualDescendants().OfType<SculptView>(), v => v.IsEffectivelyVisible);
        d.Click(d.Named("TerrainMode"));
        Assert.True(d.Session.IsSculpt);
        d.Click(d.Named("TerrainMode")); // stays
        Assert.True(d.Session.IsSculpt);
        d.Click(d.Named("ObjectsMode"));
        Assert.Equal(EditTool.Rotate, d.Session.Tool);
        d.Window.Close();
    });

    [Fact]
    public Task Every_brush_shows_its_own_settings() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        string[] Labels() => [.. d.Find<SculptView>().GetVisualDescendants().OfType<PropertyRow>().Where(r => r.IsEffectivelyVisible && !string.IsNullOrEmpty(r.Label)).Select(r => r.Label!).TakeWhile(l => l != "Under buildings")];
        var expected = new Dictionary<PhysicalKey, string[]>
        {
            [PhysicalKey.Digit1] = ["Speed", "Soft edge", "At most"],
            [PhysicalKey.Digit2] = ["Strength", "Soft edge"],
            [PhysicalKey.Digit3] = ["To height", "Move ground", "Strength", "Soft edge"],
            [PhysicalKey.Digit4] = ["From, to", "Slope", "Soft edge"],
            [PhysicalKey.Digit5] = ["Speed", "Bumps every", "Soft edge", "Random seed"],
            [PhysicalKey.Digit6] = ["Strength", "Soft edge", "Random seed"],
            [PhysicalKey.Digit7] = ["Step height", "Strength", "Soft edge"],
            [PhysicalKey.Digit8] = ["Strength", "Soft edge"],
        };
        foreach (var (key, labels) in expected)
        {
            d.Tap(key);
            HeadlessUi.Pump(5);
            Assert.Equal(labels, Labels());
        }

        // A value changed is marked and goes back by the arrow; each brush keeps its own size.
        d.Tap(PhysicalKey.Digit2);
        var p = d.Panel;
        Assert.False(p.StrengthChanged);
        p.Strength = "35";
        Assert.True(p.StrengthChanged && p.StrengthSlider == 35);
        p.ResetCommand.Execute("strength");
        Assert.Equal("80", p.Strength);
        p.Strength = "nonsense";
        Assert.Equal("80", p.Strength);
        p.Radius = "100";
        d.Tap(PhysicalKey.Digit1);
        Assert.Equal("60", p.Radius);
        d.Tap(PhysicalKey.BracketRight);
        Assert.Equal(69, d.Session.Sculpt.Radius, 1);
        d.Tap(PhysicalKey.Digit2);
        Assert.Equal("100", p.Radius);
        d.Window.Close();
    });

    [Fact]
    public Task A_stroke_raises_the_ground_and_what_stands_on_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        float crate = d.CrateHeight;
        d.Session.Sculpt.Protection = new() { Buildings = false };
        d.Stroke();
        float up = d.Middle - 5;
        Assert.True(up > 1, $"raised by {up:0.00} m");
        Assert.Equal(crate + up, d.CrateHeight, 1);
        Assert.Equal(5, d.At(800, 600)); // outside the brush
        Assert.Equal("By hand", Assert.Single(d.Session.HeightLayers).Name);
        Assert.True(d.Session.IsDirty);
        Assert.EndsWith("1 object went along", d.Session.SculptText);

        // Ctrl lowers, Shift smooths.
        d.Stroke(with: RawInputModifiers.Control);
        Assert.Equal(5, d.Middle, 0);
        d.Session.Undo();
        Assert.Equal(5 + up, d.Middle, 3);
        d.Stroke(with: RawInputModifiers.Shift);
        Assert.InRange(d.Middle, 5, 5 + up - 0.01f);
        d.Session.Undo();

        // The first undo step also takes the layer away again.
        d.Session.Undo();
        Assert.Equal((5f, crate), (d.Middle, d.CrateHeight));
        Assert.Empty(d.Session.HeightLayers);
        Assert.False(d.Session.CanUndo);
        d.Session.Redo();
        Assert.Equal(5 + up, d.Middle, 3);
        Assert.Single(d.Session.HeightLayers);

        // Escape: as if the stroke had not begun.
        d.Stroke(release: false);
        Assert.True(d.Session.IsSculpting && d.Middle > 5 + up);
        d.Tap(PhysicalKey.Escape);
        Assert.False(d.Session.IsSculpting);
        Assert.Equal(5 + up, d.Middle, 3);
        Assert.True(d.Session.IsSculpt, "Escape left the Terrain mode");
        d.Window.Close();
    });

    [Fact]
    public Task The_lower_button_turns_ctrl_around() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Sculpt.Protection = new() { Buildings = false };
        d.Panel.Lowers = true;
        Assert.False(d.Panel.Raises);
        Assert.Contains(d.Model.Hints, h => h is { Key: "Drag", What: "lower" });
        d.Stroke();
        Assert.True(d.Middle < 4);
        d.Stroke(with: RawInputModifiers.Control);
        Assert.Equal(5, d.Middle, 0);
        d.Window.Close();
    });

    [Fact]
    public Task Flatten_takes_the_height_of_a_place() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Stroke(500, 600);
        float hill = d.At(500, 600);
        Assert.True(hill > 6);
        d.Tap(PhysicalKey.Digit3);
        var p = d.Panel;
        p.Picking = true;
        d.Stroke(500, 600);
        Assert.False(p.Picking);
        Assert.Equal(hill, d.At(500, 600), 3); // that click changed nothing
        Assert.Equal(1, p.HeightChoice);
        Assert.Equal(d.Session.Sculpt.Height, hill, 1);

        for (int i = 0; i < 6; i++) d.Stroke(750, 600);
        Assert.Equal(d.Session.Sculpt.Height, d.At(750, 600), 1);

        p.ResetCommand.Execute("height");
        Assert.Equal(("", 0), (p.Height, p.HeightChoice));
        d.Stroke(750, 640, RawInputModifiers.Control); // Ctrl and a click pick as well
        Assert.Equal(1, p.HeightChoice);
        d.Window.Close();
    });

    [Fact]
    public Task The_ends_of_the_last_ramp_can_be_typed() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Sculpt.Protection = new() { Buildings = false };
        d.Tap(PhysicalKey.Digit4);
        var p = d.Panel;
        Assert.False(p.HasRamp);
        var (from, to) = (d.On(500, 600), d.On(700, 600));
        d.Window.MouseMove(from);
        d.Window.MouseDown(from, MouseButton.Left);
        for (int i = 1; i <= 10; i++) d.Window.MouseMove(from + (to - from) * (i / 10.0), RawInputModifiers.LeftMouseButton);
        d.Window.MouseUp(to, MouseButton.Left);
        HeadlessUi.Pump(3);
        // Flat ground: the ramp changes nothing, so there is nothing to type yet.
        d.Tap(PhysicalKey.Digit1);
        d.Stroke(700, 600);
        d.Tap(PhysicalKey.Digit4);
        d.Window.MouseMove(from);
        d.Window.MouseDown(from, MouseButton.Left);
        for (int i = 1; i <= 10; i++) d.Window.MouseMove(from + (to - from) * (i / 10.0), RawInputModifiers.LeftMouseButton);
        d.Window.MouseUp(to, MouseButton.Left);
        HeadlessUi.Pump(3);
        Assert.True(p.HasRamp);
        Assert.Equal("5", p.RampFrom);
        Assert.Contains("m long", p.RampText);

        p.RampTo = "25";
        Assert.Equal("25", p.RampTo);
        Assert.Equal(15, d.Middle, 0);
        Assert.Equal(d.Middle, d.CrateHeight - 0.25f, 0);
        d.Session.Undo(); // the ramp as one step, not two
        Assert.False(p.HasRamp);
        Assert.Equal(5, d.Middle, 1);
        d.Window.Close();
    });

    [Fact]
    public Task Height_layers_stand_in_the_hierarchy() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Sculpt.Protection = new() { Buildings = false };
        var h = d.Hierarchy;
        string[] Names() => [.. h.Rows.Where(r => r.Kind == HierarchyKind.Heights).Select(r => r.Name)];
        HierarchyRow Row(string name) => h.Rows.Single(r => r.Kind == HierarchyKind.Heights && r.Name == name);
        Assert.Equal(["Imported heights"], Names());
        Assert.True(Row("Imported heights") is { HasSwitches: false, ShowsLock: true, IsLocked: true });

        d.Stroke();
        float one = d.Middle;
        Assert.Equal(["By hand", "Imported heights"], Names());
        Assert.EndsWith("ha", Row("By hand").CountText);
        Assert.Equal("By hand", h.SelectedRow?.Name);

        d.Dialogs.TextAnswers.Enqueue("Harbour");
        h.NewHeightLayerCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.Equal(["Harbour", "By hand", "Imported heights"], Names());
        Assert.Equal("Harbour", h.SelectedRow?.Name);
        Assert.Equal("Harbour", d.Panel.LayerName);
        Assert.Equal(0, d.Panel.LayerIndex);
        d.Stroke();
        float both = d.Middle;
        Assert.True(both > one + 1);

        // The eye takes a layer's work out of the ground.
        h.ToggleShownCommand.Execute(Row("Harbour"));
        Assert.Equal(one, d.Middle, 3);
        Assert.False(d.Session.BeginSculpt(new(600, 5, 600)));
        Assert.Contains("hidden", d.Session.SculptText);
        h.ToggleShownCommand.Execute(Row("Harbour"));
        h.ToggleRowLockCommand.Execute(Row("Harbour"));
        Assert.True(Row("Harbour").IsLocked);
        d.Stroke();
        Assert.Equal(both, d.Middle, 3);
        h.ToggleRowLockCommand.Execute(Row("Harbour"));

        // Selecting the other one, by row or in the strip above the scene.
        h.SelectedRow = Row("By hand");
        Assert.Equal("By hand", d.Session.ActiveHeightLayer?.Name);
        d.Panel.LayerIndex = 0;
        Assert.Equal("Harbour", h.SelectedRow?.Name);

        // Strength: at once in the ground, one step in the end.
        d.Panel.LayerStrength = "50";
        Assert.Equal((one + both) / 2, d.Middle, 1);
        Assert.True(d.Panel.LayerStrengthChanged);
        d.Session.Undo();
        Assert.Equal(both, d.Middle, 3);

        h.MergeHeightsCommand.Execute(Row("Harbour"));
        Assert.Equal(["By hand", "Imported heights"], Names());
        Assert.Equal(both, d.Middle, 2);
        d.Session.Undo();
        h.DeleteHeightsCommand.Execute(Row("By hand"));
        Assert.Equal(["Harbour", "Imported heights"], Names());
        Assert.Equal(5 + both - one, d.Middle, 1);

        // Only while the ground is shaped.
        d.Tap(PhysicalKey.T);
        Assert.Empty(Names());
        d.Window.Close();
    });

    [Fact]
    public Task Heights_go_out_come_in_and_are_saved() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Sculpt.Protection = new() { Buildings = false };
        d.Stroke();
        float hill = d.Middle;
        var file = t.File("out.asc");
        d.Dialogs.Answers.Enqueue(file);
        await d.Panel.ExportCommand.ExecuteAsync("asc");
        Assert.True(File.Exists(file));

        // Saved and opened again with its layer.
        var project = t.File("yard.dtsproj");
        Assert.True(await d.Session.SaveAsync(project));
        var (world, _) = ProjectFile.Load(project);
        Assert.Equal(hill, world.Heights.Sample(600, 600), 2);
        Assert.Equal("By hand", Assert.Single(world.HeightLayers).Name);

        // The hill as the new imported ground: the layer lies on top of it once more.
        d.Dialogs.Answers.Enqueue(file);
        await d.Panel.ImportCommand.ExecuteAsync(null);
        Assert.Equal(5 + 2 * (hill - 5), d.Middle, 1);
        Assert.StartsWith("out.asc, 129", d.Panel.SourceText);
        d.Session.Undo();
        Assert.Equal(hill, d.Middle, 2);
        Assert.DoesNotContain("out.asc", d.Panel.SourceText);
        d.Window.Close();
    });

    [Fact]
    public Task The_ground_is_shaped_on_the_map_too() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.Sculpt.Protection = new() { Buildings = false };
        d.Tap(PhysicalKey.M);
        Assert.True(d.View.IsMap && d.Session.IsSculpt);
        d.View.ShowOnMap(new Vector3(600, 0, 600), 600);
        d.Stroke();
        Assert.True(d.Middle > 6);
        var overlay = d.Find<SculptOverlay>();
        EditorWindowTests.Shot(d.Window, "terrain-map.png");
        Assert.True(overlay.Rings >= 1);

        // The panel says what lies under the mouse.
        d.Window.MouseMove(d.On(600, 600));
        HeadlessUi.Pump(5);
        Assert.Contains("by this layer", d.Panel.CursorHeight);
        d.Window.MouseMove(d.On(800, 600));
        HeadlessUi.Pump(5);
        Assert.Equal("5.0 m, as imported", d.Panel.CursorHeight);
        d.Window.Close();
    });

    /// <summary>The owner's terrain in the Terrain mode, to look at: the picture beneath is a real one. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_in_the_terrain_mode() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        for (int i = 0; i < 3; i++) dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        s.Shared.Start(null);
        await HeadlessUi.Until(() => s.Shared.Scene is not null);
        HeadlessUi.Pump(20);
        s.SetHeightTool(HeightTool.Raise);
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        view.Camera.LookAt(new Vector3(6120, 60, 6150), 0.4f, -0.55f, 420);
        Shot("terrain-before.png");
        // The graphics card has the terrain already: the brush uploads only what it changes.
        var q = view.TranslatePoint(new Point(view.Bounds.Width / 2, view.Bounds.Height / 2), window)!.Value;
        void Stroke(int steps)
        {
            window.MouseMove(q);
            window.MouseDown(q, MouseButton.Left);
            for (int i = 0; i < steps; i++) window.MouseMove(q + new Point(i % 2, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(q, MouseButton.Left);
        }
        Stroke(240);
        Shot("terrain-mode.png");
        s.Sculpt.Ground = GroundColour.Slope;
        s.SetHeightTool(HeightTool.Terrace);
        Stroke(200);
        Shot("terrain-slope.png");
        s.Sculpt.Ground = GroundColour.Height;
        s.SetHeightTool(HeightTool.Flatten);
        Stroke(200);
        Shot("terrain-flatten.png");
        window.Close();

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
                Formats.Images.PngWriter.WriteBgra(t.File(file), target.ReadPixels(s.Shared.Gpu!), w, h);
            }
            ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(t.File(file)));
            HeadlessUi.Pump(20);
            EditorWindowTests.Shot(window, file);
        }
    });
}
