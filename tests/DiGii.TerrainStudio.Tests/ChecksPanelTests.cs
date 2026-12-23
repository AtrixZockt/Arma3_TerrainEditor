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
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The checks in the editor: the list that follows the edits, and the panel it stands in.</summary>
public class ChecksPanelTests
{
    private const string Crate = @"a3\misc\crate.p3d", Tree = @"a3\plants_f\tree\t_pine.p3d", Bush = @"a3\plants_f\bush\b_ficus.p3d", Lost = @"a3\misc\lost.p3d";
    private const int Floating = 0, Twin = 2, OnRoad = 3, Locked = 4, Table = 5, Pot = 6, Gone = 7;

    /// <summary>Flat at 5 m with a road along z = 800. Five findings: 0 floats, 2 is a second 1, 3 stands on the road, 4 floats in a locked layer, 7 has no model. 6 stands on 5.</summary>
    private static (EditorSession Session, TerrainWorld World) Open(TempFolder t)
    {
        var w = new TerrainWorld("Checks", new HeightField(256, 256, 10, Enumerable.Repeat(5f, 256 * 256).ToArray()))
        {
            Roads = new RoadNetwork([new RoadLine([new(400, 800), new(1000, 800)], 8, 1)]),
        };
        w.Layers.Add(new ObjectLayer("things"));
        w.Layers.Add(new ObjectLayer("kept") { Locked = true });
        foreach (var (path, lo, hi) in new[] { (Crate, new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 1, 0.5f)), (Tree, new(-3, 0, -3), new(3, 12, 3)), (Bush, new(-1, 0, -1), new(1, 2, 1)) })
        {
            var m = w.Models[w.Models.GetOrAdd(path)];
            (m.Center, m.BoundsMin, m.BoundsMax) = (Vector3.Zero, lo, hi);
        }
        w.Models[w.Models.GetOrAdd(Lost)].Problem = "not found";
        void Add(string model, float x, float z, float over = 0, int layer = 1) =>
            w.Objects.Add(new WorldObject(w.Objects.Count + 1, w.Models.GetOrAdd(model), ObjectRotation.Compose(new Vector3(x, 5 + over, z), 0, 0, 0, 1), layer));
        Add(Crate, 600, 600, 1); Add(Crate, 620, 600); Add(Crate, 620, 600); Add(Tree, 500, 802); Add(Crate, 640, 600, 2, layer: 2);
        Add(Crate, 700, 700); Add(Bush, 700, 700, 1); Add(Lost, 720, 700);
        return (new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(w, null, null, []) }, w);
    }

    private static (CheckKind, int)[] Found(EditorSession s) => s.Findings.Where(f => !s.IsIgnored(f)).Select(f => (f.Kind, f.Object)).Order().ToArray();

    [Fact]
    public Task The_list_follows_the_edits() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        s.Select([Floating]);
        s.DeleteSelection();
        s.LookAgain();
        Assert.Empty(s.Findings); // nobody asked for a check yet
        s.Undo();
        await s.CheckAsync();
        (CheckKind, int)[] all = [(CheckKind.MissingModel, Gone), (CheckKind.Duplicate, Twin), (CheckKind.PlantOnRoad, OnRoad), (CheckKind.InTheAir, Floating), (CheckKind.InTheAir, Locked)];
        Assert.Equal(all, Found(s));
        Assert.Contains("5 findings", s.StatusText);

        // By itself, a moment after: the pot floats when its table is gone, and stands again when that is undone.
        s.Select([Table]);
        s.DeleteSelection();
        await HeadlessUi.Until(() => s.Findings.Count == 6, 10);
        Assert.Contains((CheckKind.InTheAir, Pot), Found(s));
        s.Undo();
        await HeadlessUi.Until(() => s.Findings.Count == 5, 10);
        // The same when it is only moved away.
        s.SetTransforms("Move", [Table], [w.Objects[Table].Transform * Matrix4x4.CreateTranslation(30, 0, 0)]);
        s.LookAgain();
        Assert.Contains((CheckKind.InTheAir, Pot), Found(s));
        s.Undo();
        s.LookAgain();
        Assert.Equal(all, Found(s));

        // The first of two in one spot goes: the second is alone now.
        s.Select([1]);
        s.DeleteSelection();
        s.LookAgain();
        Assert.DoesNotContain(Found(s), f => f.Item1 == CheckKind.Duplicate);
        s.Undo();

        // Fixes: one step each, and nothing in a locked layer.
        await s.FixAsync(s.Findings.Where(f => f.Kind == CheckKind.InTheAir).ToList(), CheckFix.ToGround);
        Assert.Equal((5f, 7f), (w.Objects[Floating].Position.Y, w.Objects[Locked].Position.Y));
        Assert.Equal(4, s.Findings.Count);
        await s.FixAsync(s.Findings.Where(f => f.Object == Locked).ToList(), CheckFix.Delete);
        Assert.False(w.Objects[Locked].Deleted);
        Assert.Contains("locked layer kept", s.StatusText);
        await s.FixAsync(s.Findings.Where(f => f.Object == OnRoad).ToList(), CheckFix.MoveOffRoad);
        Assert.Equal(804.5f, w.Objects[OnRoad].Position.Z, 2);
        Assert.Equal([(CheckKind.MissingModel, Gone), (CheckKind.Duplicate, Twin), (CheckKind.InTheAir, Locked)], Found(s));
        s.Undo();
        s.Undo();
        s.LookAgain();
        Assert.Equal(all, Found(s));

        // Ignored: out of the list for good, by the object, until taken back.
        s.Ignore(s.Findings.Where(f => f.Object == OnRoad).ToList());
        Assert.Equal((5, 4), (s.Findings.Count, Found(s).Length));
        await s.CheckAsync();
        Assert.Equal(4, Found(s).Length);
        s.Undo();
        Assert.Equal(all, Found(s));

        // More than is looked at one by one: the whole terrain is, in the background.
        w.Models.TryGetIndex(Crate, out int crate);
        var many = Enumerable.Range(0, 5200).Select(i => new WorldObject(0, crate, ObjectRotation.Compose(new Vector3(1200 + i % 80 * 5, i == 0 ? 9 : 5, 1200 + i / 80 * 5), 0, 0, 0, 1), 1)).ToArray();
        s.History!.Do(new AddObjects("Add", many));
        s.LookAgain();
        Assert.True(s.IsChecking);
        await HeadlessUi.Until(() => !s.IsChecking, 20);
        Assert.Equal(6, s.Findings.Count);

        s.Terrain = null;
        Assert.Equal((0, false), (s.Findings.Count, s.IsChecked));
    });

    [Fact]
    public Task Findings_are_worked_through_in_the_panel() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Focus();
        window.KeyPressQwerty(PhysicalKey.F7, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F7, RawInputModifiers.None);
        await HeadlessUi.Until(() => s.IsChecked, 20);
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<ChecksView>().Single(v => v.IsEffectivelyVisible);
        var model = (ChecksViewModel)view.DataContext!;
        var table = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Table");
        var kinds = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Kinds");
        Assert.Equal(("Checks 5", "Check again"), (model.Title, model.CheckText));
        Assert.Equal([Gone, Twin, OnRoad, Locked, Floating], model.Rows.Select(r => r.Finding.Object));
        Assert.Equal("Model not found", model.Rows[0].Text);
        Assert.Equal(["5", "1", "0", "1", "0", "1", "0", "0", "2", "0", "0", "0", "0"], model.Groups.Select(g => g.CountText));

        void Click(ListBox list, Func<object?, bool> row, RawInputModifiers keys = RawInputModifiers.None)
        {
            var item = list.GetVisualDescendants().OfType<ListBoxItem>().Single(i => row(i.DataContext));
            var at = item.TranslatePoint(new Point(60, item.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left, keys);
            window.MouseUp(at, MouseButton.Left, keys);
            HeadlessUi.Pump(3);
        }
        void Row(int k, RawInputModifiers keys = RawInputModifiers.None) => Click(table, r => r is FindingRow f && f.Finding.Object == k, keys);
        void Press(string button)
        {
            var b = view.GetVisualDescendants().OfType<Button>().Single(x => x.IsEffectivelyVisible && x.DataContext is FixButton f && f.Name == button);
            var at = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            HeadlessUi.Pump(3);
        }
        string[] Buttons() => model.Fixes.Select(f => f.Name).ToArray();
        bool Sees(int k)
        {
            var p = viewport.Camera.WorldToScreen(w.Objects[k].Position, 1000, 600);
            return p is { } at && Vector2.Distance(at, new Vector2(500, 300)) < 30 && Vector3.Distance(viewport.Camera.Position, w.Objects[k].Position) < 60;
        }

        // A click shows it, from any tool.
        s.Tool = EditTool.Brush;
        Row(OnRoad);
        Assert.Equal([OnRoad], s.Selection);
        Assert.True(s.IsTransformTool);
        Assert.True(Sees(OnRoad));
        Assert.Equal(OnRoad, s.ShownFinding?.Object);
        Assert.Equal(["Delete", "Move off the road", "Ignore"], Buttons());
        EditorWindowTests.Shot(window, "checks-panel.png");

        // Fixed: the next one is up.
        Press("Move off the road");
        Assert.Equal(804.5f, w.Objects[OnRoad].Position.Z, 2);
        Assert.Equal("Checks 4", model.Title);
        Assert.Equal([Locked], model.Picked.Select(r => r.Finding.Object));
        Assert.Equal([Locked], s.Selection);
        Assert.True(Sees(Locked));
        Assert.Same(model.Picked[0], table.SelectedItem);
        Press("Put on the ground"); // locked: stays picked
        Assert.Equal([Locked], model.Picked.Select(r => r.Finding.Object));
        Assert.Contains("locked", s.StatusText);

        // Several at once share the fixes they have in common.
        Row(Twin);
        Assert.Equal(["Delete one", "Ignore"], Buttons());
        Row(Floating, RawInputModifiers.Control);
        Assert.Equal([Twin, Floating], s.Selection.Order().Reverse());
        Assert.Equal(["Delete", "Ignore"], Buttons());
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        Assert.True(w.Objects[Twin].Deleted && w.Objects[Floating].Deleted);
        Assert.Equal([Gone, Locked], model.Rows.Select(r => r.Finding.Object));

        // Ignored ones have their own list, and come back from it.
        Row(Gone);
        Assert.Equal(["Replace…", "Delete", "Ignore"], Buttons());
        Press("Ignore");
        Assert.Equal([Locked], model.Rows.Select(r => r.Finding.Object));
        Assert.Equal([Locked], model.Picked.Select(r => r.Finding.Object));
        Click(kinds, g => g is CheckGroup { IsIgnored: true });
        Assert.Equal([Gone], model.Rows.Select(r => r.Finding.Object));
        Row(Gone);
        Assert.Equal(["Report again"], Buttons());
        Press("Report again");
        Assert.Equal("Nothing is ignored.", model.NothingText);
        Click(kinds, g => g is CheckGroup { IsAll: true });
        Assert.Equal([Gone, Locked], model.Rows.Select(r => r.Finding.Object));

        // Undo brings findings back; what is selected in the scene is picked in the list, and the camera stays.
        s.Undo(); s.Undo(); s.Undo();
        await HeadlessUi.Until(() => model.Rows.Count == 4, 10);
        var camera = viewport.Camera.Position;
        s.Select([Floating]);
        HeadlessUi.Pump(3);
        Assert.Equal([Floating], model.Picked.Select(r => r.Finding.Object));
        Assert.Same(model.Picked[0], table.SelectedItem);
        Assert.Equal(camera, viewport.Camera.Position);
        s.Select([1]);
        Assert.Empty(model.Picked);
        Assert.Empty(model.Fixes);

        // The keyboard goes through the list as well.
        Row(Twin);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        Assert.Equal([Locked], s.Selection);
        Assert.True(Sees(Locked));

        model.Search = "pine";
        Assert.Equal("No finding matches.", model.NothingText);
        model.Search = "KEPT";
        Assert.Equal([Locked], model.Rows.Select(r => r.Finding.Object));
        window.Close();
        HeadlessUi.Pump(5);
    });

    [Fact]
    public void The_camera_goes_where_nothing_stands_in_the_way()
    {
        var w = new TerrainWorld("View", new HeightField(128, 128, 10, Enumerable.Repeat(5f, 128 * 128).ToArray()));
        foreach (var (path, lo, hi) in new[] { ("bush.p3d", new Vector3(-1, 0, -1), new Vector3(1, 2, 1)), ("wall.p3d", new(-30, 0, -0.5f), new(30, 40, 0.5f)) })
        {
            var m = w.Models[w.Models.GetOrAdd(path)];
            (m.Center, m.BoundsMin, m.BoundsMax) = (Vector3.Zero, lo, hi);
        }
        w.Objects.Add(new WorldObject(1, 0, Matrix4x4.CreateTranslation(600, 5, 600), 0));
        w.Objects.Add(new WorldObject(2, 1, Matrix4x4.CreateTranslation(600, 5, 595), 0)); // to the south of it
        var index = new ObjectIndex(w);
        var camera = new Rendering.Camera();
        foreach (var from in new[] { new Vector3(600, 40, 200), new Vector3(600, 40, 1000), new Vector3(900, 300, 600) })
        {
            camera.LookAt(w.Objects[0].Position, 0, -0.4f, 100);
            var d = Vector3.Normalize(w.Objects[0].Position - from);
            for (float yaw = -3.2f; yaw < 3.2f; yaw += 0.05f)
            {
                var c = new Rendering.Camera();
                c.LookAt(w.Objects[0].Position, yaw, -0.4f, 100);
                if (Vector3.Dot(c.Forward, d) > Vector3.Dot(camera.Forward, d)) camera.LookAt(w.Objects[0].Position, yaw, -0.4f, 100);
            }
            App.Services.ObjectView.LookAt(camera, w, index, 0);
            Assert.True(camera.Position.Z > 595, $"from {from}: {camera.Position}");
            Assert.True(camera.Position.Y > 6);
            Assert.Equal(0, Assert.NotNull(ObjectPicker.Pick(w, camera.Position, camera.Forward, 200)).Index);
        }

        // The wall itself from its end: the camera goes round to its face, and stays there when asked again.
        camera.LookAt(w.Objects[1].Position, MathF.PI / 2, -0.4f, 100);
        Assert.True(MathF.Abs(camera.Forward.X) > 0.9f);
        App.Services.ObjectView.LookAt(camera, w, index, 1);
        Assert.True(MathF.Abs(camera.Forward.Z) > 0.7f, $"{camera.Forward}");
        var stands = camera.Position;
        App.Services.ObjectView.LookAt(camera, w, index, 1);
        Assert.Equal(stands, camera.Position, (a, b) => Vector3.Distance(a, b) < 0.1f);
    }

    /// <summary>
    /// The checks on the owner's terrain, for a person to compare with the approved mockup: every finding is clicked, and the
    /// scene is drawn from where the camera went. Runs only when DTS_TEST_SHOTS names a folder. The terrain's files are only read.
    /// </summary>
    [Fact]
    public Task Meravos_with_its_findings() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900 };
        var main = new MainWindowViewModel(s, dialogs);
        window.DataContext = main;
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        await main.CheckCommand.ExecuteAsync(null);
        await HeadlessUi.Until(() => s.IsChecked && !s.IsChecking);
        HeadlessUi.Pump(20);
        var log = new List<string> { s.StatusText };
        var view = window.GetVisualDescendants().OfType<ChecksView>().Single(v => v.IsEffectivelyVisible);
        var model = (ChecksViewModel)view.DataContext!;
        var table = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Table");
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        var world = s.Terrain!.World;
        using var gpu = Rendering.GpuDevice.Create();
        using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!));
        using var renderer = new Rendering.SceneRenderer(gpu);
        int[] lit = [];
        void Shoot(string name)
        {
            HeadlessUi.Pump(5);
            scene.Objects.SetHighlights(lit, lit = [.. s.Selection]);
            int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
            using var target = Rendering.RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, viewport.Camera, scene, s.View);
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            var file = t.File(name);
            Formats.Images.PngWriter.WriteBgra(file, target.ReadPixels(gpu), w, h);
            ((Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(file));
            EditorWindowTests.Shot(window, name);
        }
        for (int i = 0; i < model.Rows.Count; i++)
        {
            table.SelectedIndex = i;
            HeadlessUi.Pump(2);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            model.ShowPicked();
            log.Add($"{i}: {model.Rows[i].Name}, {model.Rows[i].Text}, {model.Rows[i].Layer}, {model.Rows[i].Position}; shown in {watch.ElapsedMilliseconds} ms");
            Shoot($"meravos-check-{i}.png");
        }

        // An edit of one object, and of a whole layer: how long the list takes to follow.
        s.Select([model.Rows[0].Finding.Object]);
        s.DeleteSelection();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        s.LookAgain();
        log.Add($"looked again at one in {clock.ElapsedMilliseconds} ms, {s.Findings.Count} left");
        var some = Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && s.CanEdit(k)).Take(4900).ToArray();
        s.SetTransforms("Move", some, some.Select(k => world.Objects[k].Transform * Matrix4x4.CreateTranslation(0.01f, 0, 0)).ToArray());
        clock.Restart();
        s.LookAgain();
        log.Add($"looked again at {some.Length} in {clock.ElapsedMilliseconds} ms, {s.Findings.Count} left");
        s.Undo();
        s.Undo();

        // Every fix, in memory only: nothing is left and nothing new turns up.
        s.LookAgain();
        Assert.Equal(10, s.Findings.Count);
        foreach (var kind in s.Findings.Select(f => f.Kind).Distinct().ToList())
        {
            var of = s.Findings.Where(f => f.Kind == kind).ToList();
            var fix = CheckFixes.For(kind).Contains(CheckFix.MoveOffRoad) ? CheckFix.MoveOffRoad : CheckFixes.For(kind)[0];
            var from = of.Select(f => world.Objects[f.Object].Position).ToList();
            await s.FixAsync(of, fix);
            log.Add($"{kind}: {fix}, moved {string.Join(", ", of.Select((f, i) => Vector3.Distance(world.Objects[f.Object].Position, from[i]).ToString("0.00")))} m; {s.Findings.Count} left");
        }
        await s.CheckAsync();
        foreach (var f in s.Findings) log.Add($"still {f}: {world.Models[world.Objects[f.Object].ModelIndex].Name}");
        await File.WriteAllLinesAsync(Path.Combine(folder!, "meravos-check.txt"), log);
        window.Close();
    });
}
