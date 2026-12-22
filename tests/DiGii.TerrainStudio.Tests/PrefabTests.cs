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
using DiGii.TerrainStudio.Formats.Prefabs;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Prefabs: keeping a group of objects, its file, and placing it again.</summary>
public class PrefabTests
{
    private const string House = @"a3\structures_f\house.p3d", Wall = @"a3\structures_f\wall.p3d";
    private static readonly Vector3 HouseCenter = new(0.5f, 2, -0.25f), WallCenter = new(0, 1, 0);

    /// <summary>A slope: the ground rises 1 m every 10 m to the east, and curves a little to the north.</summary>
    private static TerrainWorld Slope()
    {
        var h = new float[128 * 128];
        for (int z = 0; z < 128; z++)
            for (int x = 0; x < 128; x++)
                h[z * 128 + x] = 10 + x + 3 * MathF.Sin(z / 9f);
        var world = new TerrainWorld("Slope", new HeightField(128, 128, 10, h));
        world.Layers.Add(new ObjectLayer("camp"));
        foreach (var (path, c, half) in new[] { (House, HouseCenter, new Vector3(4, 2, 3)), (Wall, WallCenter, new Vector3(3, 1, 0.2f)) })
        {
            var m = world.Models[world.Models.GetOrAdd(path)];
            m.Center = c;
            m.BoundsMin = -half;
            m.BoundsMax = half;
        }
        return world;
    }

    private static void Add(TerrainWorld w, int model, float x, float z, float height, double heading, double pitch = 0, double roll = 0, double scale = 1)
    {
        var center = w.Models[model].Center!.Value;
        var zero = new Vector3(x, w.Heights.SurfaceHeight(x, z) + height, z);
        w.Objects.Add(new WorldObject(w.Objects.Count + 1, model, Placement.WithZeroPoint(ObjectRotation.Compose(Vector3.Zero, heading, pitch, roll, scale), center, zero), 1));
    }

    private static TerrainWorld Camp()
    {
        var w = Slope();
        Add(w, 0, 400, 400, 0, 30);
        Add(w, 1, 412, 395, 0.2f, 120, 4, -6, 1.3);
        Add(w, 1, 395, 420, -0.1f, 275);
        return w;
    }

    private static void SameTransform(Matrix4x4 a, Matrix4x4 b, float place = 2e-3f)
    {
        SessionEditingTests.Near(a.Translation, b.Translation, place);
        SessionEditingTests.Near(new(a.M11, a.M12, a.M13), new(b.M11, b.M12, b.M13), 1e-3f);
        SessionEditingTests.Near(new(a.M21, a.M22, a.M23), new(b.M21, b.M22, b.M23), 1e-3f);
        SessionEditingTests.Near(new(a.M31, a.M32, a.M33), new(b.M31, b.M32, b.M33), 1e-3f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Placed_where_it_was_taken_from_it_stands_as_before(bool onGround)
    {
        var w = Camp();
        var p = Prefab.From(w, [0, 1, 2], "Camp");
        Assert.Equal(new Vector2(17, 25), new Vector2(MathF.Round(p.Extent.X, 2), MathF.Round(p.Extent.Y, 2)));
        var centers = p.Items.Select(i => i.Model == House ? HouseCenter : WallCenter).ToList();
        var middle = new Vector2((395 + 412) / 2f, (395 + 420) / 2f);
        var placed = p.Place(w.Heights, centers, middle, onGround);
        for (int k = 0; k < 3; k++) SameTransform(w.Objects[k].Transform, placed[k]);
    }

    [Fact]
    public void On_other_ground_it_follows_the_slope_or_stays_one_piece()
    {
        var w = Camp();
        var p = Prefab.From(w, [0, 1, 2], "Camp");
        var centers = p.Items.Select(i => i.Model == House ? HouseCenter : WallCenter).ToList();
        var at = new Vector2(700, 650);

        var following = p.Place(w.Heights, centers, at, onGround: true);
        float[] heights = [0, 0.2f, -0.1f];
        for (int k = 0; k < 3; k++) Assert.Equal(heights[k], Placement.HeightAboveGround(following[k], centers[k], w.Heights), 2);

        var whole = p.Place(w.Heights, centers, at, onGround: false);
        var before = Placement.ZeroPoint(w.Objects[1].Transform, WallCenter) - Placement.ZeroPoint(w.Objects[0].Transform, HouseCenter);
        var after = Placement.ZeroPoint(whole[1], WallCenter) - Placement.ZeroPoint(whole[0], HouseCenter);
        SessionEditingTests.Near(before, after, 2e-3f);
    }

    [Fact]
    public void Its_file_comes_back_the_same_and_bad_files_say_why()
    {
        using var t = new TempFolder();
        var p = Prefab.From(Camp(), [0, 1, 2], "Camp “north”");
        var file = t.File(@"prefabs\camp.dtsprefab");
        PrefabFile.Write(file, p);
        var back = PrefabFile.Read(file);
        Assert.Equal(p.Name, back.Name);
        Assert.Equal(p.Items, back.Items);
        Assert.False(File.Exists(file + ".tmp"));

        string Bad(string text)
        {
            var f = t.File("bad.dtsprefab");
            File.WriteAllText(f, text);
            return Assert.Throws<InvalidDataException>(() => PrefabFile.Read(f)).Message;
        }
        Assert.StartsWith("not a prefab file", Bad("hello"));
        Assert.StartsWith("not a prefab file", Bad("null"));
        Assert.StartsWith("not a prefab file", Bad("{\"Format\":\"something\",\"Version\":1,\"Objects\":[]}"));
        Assert.Contains("newer version", Bad("{\"Format\":\"DiGii Terrain Studio prefab\",\"Version\":9,\"Name\":\"x\",\"Objects\":[]}"));
        Assert.Contains("no objects", Bad("{\"Format\":\"DiGii Terrain Studio prefab\",\"Version\":1,\"Name\":\"x\",\"Objects\":[{\"Model\":\"a3\\\\x.p3d\",\"Scale\":0}]}"));

        // Written by hand: slashes, and no name.
        var hand = t.File("Two walls.dtsprefab");
        File.WriteAllText(hand, "{\"Format\":\"DiGii Terrain Studio prefab\",\"Version\":1,\"Objects\":[{\"Model\":\"/A3/Structures_F/wall.p3d\",\"X\":2}]}");
        var read = PrefabFile.Read(hand);
        Assert.Equal("Two walls", read.Name);
        Assert.Equal(ModelLibrary.Normalize(Wall), read.Items[0].Model, ignoreCase: true);
        Assert.Equal(1, read.Items[0].Scale);
    }

    [Fact]
    public void The_store_keeps_renames_and_deletes_them()
    {
        using var t = new TempFolder();
        var deleted = new List<string>();
        var store = new PrefabStore(t.File("prefabs")) { Discard = f => { deleted.Add(f); File.Delete(f); } };
        store.Reload();
        Assert.Empty(store.All);
        int changes = 0;
        store.Changed += () => changes++;

        var w = Camp();
        var camp = store.Save(Prefab.From(w, [0, 1, 2], "Camp: A/B"));
        Assert.Equal("Camp_ A_B.dtsprefab", Path.GetFileName(camp.File));
        Assert.Equal("Camp: A/B", camp.Name);
        var twin = store.Save(Prefab.From(w, [0], "Camp? A_B")); // another name, the same file name
        Assert.NotEqual(camp.File, twin.File);
        Assert.Equal(2, store.All.Count);

        // The same name again replaces it, whatever its case.
        var again = store.Save(Prefab.From(w, [1], "camp: a/b"));
        Assert.Equal(camp.File, again.File);
        Assert.Equal(2, store.All.Count);
        Assert.Single(again.Prefab.Items);

        var renamed = store.Rename(again, "Wall");
        Assert.Equal(("Wall", "Wall.dtsprefab"), (renamed.Name, Path.GetFileName(renamed.File)));
        Assert.False(File.Exists(again.File));
        var upper = store.Rename(renamed, "WALL");
        Assert.Equal("WALL", upper.Name);
        Assert.True(File.Exists(upper.File));
        Assert.Equal(2, store.All.Count);

        store.Delete(upper);
        Assert.Equal(new[] { upper.File }, deleted);
        Assert.Equal("Camp? A_B", Assert.Single(store.All).Name);
        Assert.True(changes >= 6);

        // A broken file is named, the others still come.
        File.WriteAllText(t.File(@"prefabs\broken.dtsprefab"), "{");
        store.Reload();
        Assert.Single(store.All);
        Assert.StartsWith("broken.dtsprefab: not a prefab file", Assert.Single(store.Problems));
    }

    [Fact]
    public Task A_selection_is_saved_shown_in_the_assets_and_dragged_into_the_scene() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var world = Camp();
        world.Layers.Add(new ObjectLayer("copies"));
        var s = new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(world, null, null, []) };
        s.Prefabs.Discard = File.Delete;
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var assetsView = window.GetVisualDescendants().OfType<AssetsView>().First();
        var assets = (AssetsViewModel)assetsView.DataContext!;
        Assert.Equal(new[] { "In use", "Prefabs" }, assets.Sources.Take(2).Select(x => x.Name));

        // Nothing selected, then cancelled: no prefab.
        Assert.False(await s.SaveSelectionAsPrefabAsync());
        s.Select([0, 1, 2]);
        Assert.False(await s.SaveSelectionAsPrefabAsync());
        assets.SourceIndex = 1;
        Assert.True(assets.IsNothingFound);
        Assert.StartsWith("No prefabs yet", assets.NothingText);
        EditorWindowTests.Shot(window, "prefabs-none.png");
        assets.SourceIndex = 0;

        dialogs.TextAnswers.Enqueue(" Small camp ");
        var inspector = (InspectorViewModel)window.GetVisualDescendants().OfType<InspectorView>().First().DataContext!;
        await inspector.SavePrefabCommand.ExecuteAsync(null);
        Assert.Equal(1, assets.SourceIndex);
        var item = Assert.Single(assets.Items);
        Assert.Same(item, assets.Selected);
        Assert.Equal(("Small camp", "3 objects", "17 × 25 m"), (item.Name, item.Meta, item.Size));
        Assert.Equal("1", assets.Sources[1].CountText);
        Assert.False(s.IsDirty); // a prefab is not part of the terrain
        HeadlessUi.Pump(5);
        EditorWindowTests.Shot(window, "prefabs.png");

        // Saving under the same name asks first.
        s.Select([0]);
        dialogs.TextAnswers.Enqueue("small CAMP");
        dialogs.ConfirmAnswers.Enqueue(false);
        Assert.False(await s.SaveSelectionAsPrefabAsync());
        Assert.Equal(3, s.Prefabs.All[0].Prefab.Items.Count);

        // Dragged into the scene: under the mouse while dragging, gone when dragged out, placed as one step.
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Camera.LookAt(new Vector3(800, world.Heights.SurfaceHeight(800, 700), 700), 0, -0.6f, 90);
        var middle = new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2);
        s.ActiveLayer = 2;
        assets.Drag(item);
        Assert.Null(s.DraggedAsset);
        Assert.NotNull(s.DraggedPrefab);
        Assert.True(viewport.AssetOver(middle + new Point(80, 0)));
        Assert.Equal(6, world.LiveObjectCount);
        s.CancelPlacing();
        Assert.Equal(3, world.LiveObjectCount);
        Assert.Equal(new[] { 0 }, s.Selection);
        Assert.True(viewport.AssetOver(middle + new Point(80, 0)));
        viewport.AssetDropped(middle);
        Assert.Null(s.DraggedPrefab);
        Assert.Equal(6, world.LiveObjectCount);
        Assert.Equal(3, s.Selection.Count);
        Assert.Equal("Place Small camp", s.History!.UndoName);
        var fresh = s.Selection.Select(k => world.Objects[k]).ToList();
        Assert.All(fresh, o => Assert.Equal(2, o.Layer));
        Assert.Equal(6, world.Objects.Where(o => !o.Deleted).Select(o => o.Id).Distinct().Count());
        float[] heights = [0, 0.2f, -0.1f];
        for (int i = 0; i < 3; i++) Assert.Equal(heights[i], Placement.HeightAboveGround(fresh[i].Transform, world.Models[fresh[i].ModelIndex].Center!.Value, world.Heights), 2);
        s.Undo();
        Assert.Equal(3, world.LiveObjectCount);
        s.Redo();
        Assert.Equal(6, world.LiveObjectCount);

        // Renamed and deleted from its menu; what was placed stays.
        dialogs.TextAnswers.Enqueue("Camp");
        await assets.RenamePrefabCommand.ExecuteAsync(assets.Items[0]);
        Assert.Equal("Camp", Assert.Single(assets.Items).Name);
        assets.ShowPrefabFileCommand.Execute(assets.Items[0]);
        Assert.EndsWith("Camp.dtsprefab", dialogs.FolderShown);
        dialogs.ConfirmAnswers.Enqueue(true);
        await assets.DeletePrefabCommand.ExecuteAsync(assets.Items[0]);
        Assert.Empty(assets.Items);
        Assert.Equal(6, world.LiveObjectCount);
        window.Close();
        HeadlessUi.Pump(5);
    });

    /// <summary>
    /// A camp of the owner's terrain kept as a prefab and placed elsewhere, and the window that replaces trees, to look
    /// at. Runs only when DTS_TEST_SHOTS names a folder. The terrain's files are only read.
    /// </summary>
    [Fact]
    public Task Meravos_with_a_prefab() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        var world = s.Terrain!.World;
        var output = TestContext.Current.TestOutputHelper;

        // Everything the camp's layer has within 35 m of its densest spot, and one Port corner.
        int camp = world.Layers.FindIndex(l => l.Name.Contains("kanaris", StringComparison.OrdinalIgnoreCase));
        output?.WriteLine(string.Join(", ", world.Layers.Select(l => l.Name)));
        Assert.True(camp >= 0);
        var spots = Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && world.Objects[k].Layer == camp)
            .Select(k => (Index: k, At: new Vector2(world.Objects[k].Transform.M41, world.Objects[k].Transform.M43))).ToList();
        var heart = spots.MaxBy(a => spots.Count(b => Vector2.Distance(a.At, b.At) < 35)).At;
        var chosen = spots.Where(a => Vector2.Distance(a.At, heart) < 35).Select(a => a.Index).ToArray();
        s.Select(chosen);
        dialogs.TextAnswers.Enqueue("Camp corner");
        Assert.True(await s.SaveSelectionAsPrefabAsync());
        var small = spots.Where(a => Vector2.Distance(a.At, heart) < 9).Select(a => a.Index).ToArray();
        s.Select(small);
        dialogs.TextAnswers.Enqueue("Tents");
        Assert.True(await s.SaveSelectionAsPrefabAsync());
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        var item = assets.Items.Single(i => i.Name == "Camp corner");
        output?.WriteLine($"{chosen.Length} objects, {item.Size}; at {heart}");

        // Placed 300 m further on, seen from above.
        var at = new Vector2(3245, 4830);
        s.DraggedPrefab = item.Prefab!.Prefab;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(s.PlaceAt(new Vector3(at.X, 0, at.Y)));
        output?.WriteLine($"placed in {watch.ElapsedMilliseconds} ms");
        s.EndPlacing();
        s.DraggedPrefab = null;
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Camera.LookAt(new Vector3(at.X, world.Heights.SurfaceHeight(at.X, at.Y), at.Y), 0.5f, -0.6f, 95);
        int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
        using (var gpu = GpuDevice.Create())
        using (var scene = new TerrainScene(gpu, world, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!)))
        using (var renderer = new SceneRenderer(gpu))
        using (var target = RenderTarget.Create(gpu, w, h))
        {
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, viewport.Camera, scene, new ViewSettings());
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            Formats.Images.PngWriter.WriteBgra(t.File("scene.png"), target.ReadPixels(gpu), w, h);
        }
        ((Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(t.File("scene.png")));
        s.Thumbnails.Paused = false;
        await HeadlessUi.Until(() => assets.Items.All(i => i.HasThumbnail), 60);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, "meravos-prefab.png");

        // Replacing every pine.
        int pine = Enumerable.Range(0, world.Models.Count).Where(m => world.Models[m].Name.Contains("pinus", StringComparison.OrdinalIgnoreCase)).MaxBy(m => world.Objects.Count(o => o.ModelIndex == m));
        ReplaceWindow? view = null;
        dialogs.OnReplace = form =>
        {
            view = new ReplaceWindow { DataContext = form };
            view.Show();
            for (int i = 0; i < 400 && form.Assets.Items.Take(24).Any(x => !x.HasThumbnail); i++) HeadlessUi.Pump(5);
            var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Tiles");
            foreach (var x in form.Assets.Items.Where(x => x.Name != world.Models[pine].Name).Take(3)) list.SelectedItems!.Add(x);
            HeadlessUi.Pump(20);
            EditorWindowTests.Shot(view, "meravos-replace.png");
            watch.Restart();
            form.ReplaceCommand.Execute(null);
            long ms = watch.ElapsedMilliseconds;
            File.WriteAllText(Path.Combine(folder!, "meravos-replace.txt"), $"{form.Title}: {ms} ms");
            Assert.True(ms < 3000, $"{ms} ms for {form.Title}");
        };
        await s.AskReplaceAllAsync(pine);
        Assert.StartsWith("Replace ", s.History!.UndoName);
        s.Undo();
        window.Close();
    });

    [Fact]
    public void A_group_picture_shows_all_its_objects()
    {
        GpuDevice? gpu = null;
        try { gpu = GpuDevice.Create(); } catch (Exception) { }
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }
        using var _ = gpu;
        const int size = 96;
        const string cube = @"a3\test\cube.p3d";
        using var thumbs = new ThumbnailRenderer(gpu, new ModelRenderingTests.CubeAssets(), size);
        int Covered(byte[]? px, int from, int to)
        {
            int n = 0;
            for (int y = 0; y < size; y++) for (int x = from; x < to; x++) if (px![(y * size + x) * 4 + 3] > 128) n++;
            return n;
        }
        var one = thumbs.Render(cube);
        var two = thumbs.Render([(cube, Matrix4x4.CreateTranslation(-6, 0, 0)), (cube, Matrix4x4.CreateTranslation(6, 0, 0))]);
        Assert.NotNull(two);
        Assert.True(Covered(two, 0, size) < Covered(one, 0, size), "two apart are drawn smaller than one");
        int left = Covered(two, 0, size / 3), middle = Covered(two, size * 9 / 20, size * 11 / 20), right = Covered(two, size * 2 / 3, size);
        Assert.True(left > 20 && right > 20 && middle == 0, $"left {left}, middle {middle}, right {right}");
    }
}
