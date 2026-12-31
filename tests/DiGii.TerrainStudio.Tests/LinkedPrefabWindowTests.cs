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
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.World;
using Xunit;
using static DiGii.TerrainStudio.Tests.LinkedPrefabSessionTests;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Linked prefabs in the window: the switch, the outlines, a double click, the bar, the keys and the menus.</summary>
public class LinkedPrefabWindowTests
{
    [Fact]
    public Task Placed_opened_and_changed_with_the_mouse() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(NewWorld(), null, null, []) };
        var post = s.Prefabs.Save(Post());
        s.Prefabs.Save(new Prefab { Name = "Lamps", Items = [new() { Part = 1, Model = Lamp }, new() { Part = 2, Model = Lamp, X = 6 }] });
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var vm = new MainWindowViewModel(s, dialogs);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = vm };
        window.Show();
        HeadlessUi.Pump(20);
        var world = s.Terrain!.World;
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        var drawn = window.GetVisualDescendants().OfType<PrefabOverlay>().Single();
        T One<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        void Press(string button) { var c = One<Button>(button); var at = c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value; window.MouseMove(at); window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); HeadlessUi.Pump(5); }
        void Tap(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { window.KeyPressQwerty(k, m); window.KeyReleaseQwerty(k, m); HeadlessUi.Pump(3); }
        Point On(int k) { var q = view.Camera.WorldToScreen(world.Objects[k].Position, (float)view.Bounds.Width, (float)view.Bounds.Height)!.Value; return view.TranslatePoint(new(q.X, q.Y), window)!.Value; }
        void Click(Point at, int times = 1) { window.MouseMove(at); for (int i = 0; i < times; i++) { window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); } HeadlessUi.Pump(5); }
        int Part(PlacedPrefab p, int part) => s.ObjectsOfLinked(p).Single(k => world.Objects[k].Part == part);

        // The switch is there for prefabs only.
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        Assert.False(One<CheckBox>("PlaceLinked").IsEffectivelyVisible);
        s.ShowPrefabs();
        HeadlessUi.Pump(5);
        Assert.True(One<CheckBox>("PlaceLinked").IsEffectivelyVisible && One<CheckBox>("PlaceLinked").IsChecked == true);
        assets.Drag(assets.Items.Single(i => i.Name == "Guard post"));
        view.Camera.LookAt(new(330, 32, 330), 0.4f, -0.7f, 90);
        Assert.True(view.AssetOver(new(400, 260)));
        view.AssetDropped(new(400, 260));
        s.DraggedPrefab = null;
        var a = s.SelectedLinked!;
        s.PlaceLinkedAt("", a, at: new(320, 320));
        var b = Drop(s, post, 360, 345, 90);
        var older = Drop(s, post, 300, 365, 200);
        view.Camera.LookAt(new(330, 32, 335), 0.4f, -0.7f, 95);
        HeadlessUi.Pump(5);

        // Click: the whole group, with the others of it outlined.
        s.ClearSelection();
        HeadlessUi.Pump(5);
        Assert.Equal((0, 0), drawn.Drawn);
        Click(On(Part(a, 1)));
        Assert.Equal(a.Id, s.SelectedLinked?.Id);
        Assert.Equal((1, 2), drawn.Drawn);
        Assert.Contains(vm.Hints, h => h is { Key: "Double-click", What: "edit the prefab" });
        EditorWindowTests.Shot(window, "linked-selected.png");

        // The other prefabs to swap it with.
        Press("OtherButton");
        var rows = window.GetVisualDescendants().OfType<LinkedRows>().First(r => r.IsEffectivelyVisible);
        Assert.Equal("Lamps", ((TextBlock)((MenuItem)Assert.Single(rows.Menu!.Items)!).Header!).Text);
        rows.Menu.Hide();
        HeadlessUi.Pump(3);

        // Double click: open, with the object under the mouse picked. Another prefab cannot be picked now.
        Click(On(Part(a, 2)), 2);
        Assert.Equal(a.Id, s.EditedPrefab?.Id);
        Assert.Equal([Part(a, 2)], s.Selection);
        Assert.True(One<Border>("Editing").IsEffectivelyVisible);
        Assert.Equal((1, 0), drawn.Drawn);
        Assert.Contains(vm.Hints, h => h is { Key: "Enter", What: "apply to all" });
        Click(On(Part(b, 1)));
        Assert.DoesNotContain(Part(b, 1), s.Selection);
        s.Select([Part(a, 2)]);
        var drag = s.BeginDrag()!;
        s.DragMove(drag, new(3, 0, 0), false);
        s.EndDrag(drag);
        HeadlessUi.Pump(5);
        Assert.Equal("3, 1 changed", One<TextBlock>("ChangedText").Text);
        EditorWindowTests.Shot(window, "linked-editing.png");

        // Escape: the selection first, then it asks; Enter applies.
        view.Focus();
        Tap(PhysicalKey.Escape);
        Assert.True(s.IsEditingPrefab && s.Selection.Count == 0);
        EditorWindowTests.Shot(window, "linked-editing-nothing.png");
        Tap(PhysicalKey.Escape);
        Assert.True(s.IsEditingPrefab);
        Assert.Equal("Take back what you changed in Guard post?", dialogs.Confirmed);
        Tap(PhysicalKey.Enter);
        Assert.False(s.IsEditingPrefab);
        Assert.False(One<Border>("Editing").IsEffectivelyVisible);
        Assert.All(s.LinkedList, p => Assert.False(s.IsOlder(p)));

        // The buttons of the bar.
        s.EditPrefab(s.LinkedOf(b.Id)!);
        s.Select([Part(b, 3)]);
        s.DeleteSelection();
        HeadlessUi.Pump(3);
        Press("OneButton");
        Assert.False(s.IsEditingPrefab);
        Assert.Equal((3, 2), (s.ObjectsOfLinked(a).Count, s.ObjectsOfLinked(b).Count));
        EditorWindowTests.Shot(window, "linked-own.png");
        Press("ResetButton");
        Assert.Equal(3, s.ObjectsOfLinked(b).Count);
        Press("EditButton");
        s.Select([Part(b, 3)]);
        s.DeleteSelection();
        HeadlessUi.Pump(3);
        Press("AllButton");
        Assert.All(s.LinkedList, p => Assert.Equal(2, s.ObjectsOfLinked(p).Count));
        Press("EditButton");
        Press("CancelButton");
        Assert.False(s.IsEditingPrefab);

        // Changed elsewhere: the yellow bar.
        s.Prefabs.Change(Post());
        HeadlessUi.Pump(5);
        Assert.True(One<Border>("Asking").IsEffectivelyVisible);
        EditorWindowTests.Shot(window, "linked-older.png");
        Press("LeaveButton");
        Assert.False(One<Border>("Asking").IsEffectivelyVisible);
        s.Undo();
        HeadlessUi.Pump(5);
        s.SelectLinked(s.LinkedOf(older.Id)!);
        HeadlessUi.Pump(5);
        Press("UpdateThis");
        Assert.Equal((3, 2), (s.ObjectsOfLinked(older).Count, s.ObjectsOfLinked(a).Count));
        Press("UpdateButton");
        Assert.All(s.LinkedList, p => Assert.Equal(3, s.ObjectsOfLinked(p).Count));

        // The map: selected as a whole there too, opened from the inspector.
        vm.SwitchViewCommand.Execute(null);
        HeadlessUi.Pump(10);
        Assert.DoesNotContain(vm.Hints, h => h is { Key: "Double-click", What: "edit the prefab" });
        s.EditPrefab(s.LinkedOf(a.Id)!);
        s.FocusSelected();
        HeadlessUi.Pump(5);
        Assert.Single(window.GetVisualDescendants().OfType<Border>(), x => x.Name == "Editing" && x.IsEffectivelyVisible);
        EditorWindowTests.Shot(window, "linked-map.png");
        s.CancelPrefabEdit();
        Press("ReleaseButton");
        Assert.Equal(2, s.LinkedList.Count);
        window.Close();
        HeadlessUi.Pump(5);
    });

    /// <summary>The guard post of the approved pictures on the owner's island. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_linked_prefabs() => HeadlessUi.Run(async () =>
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
        if (s.Shared.Scene is null) s.Shared.Start(null);
        await HeadlessUi.Until(() => s.Shared.Scene is not null);
        void Shoot(string name)
        {
            ((Control)view.Parent!).GetVisualDescendants().OfType<PrefabOverlay>().First().InvalidateVisual(); // the camera is set without its event here
            HeadlessUi.Pump(5);
            int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
            using var target = Rendering.RenderTarget.Create(s.Shared.Gpu!, w, h);
            for (int i = 0; i < 4; i++)
            {
                s.Shared.Renderer!.Render(target, view.Camera, s.Shared.Scene!, s.View);
                if (i < 3) s.Shared.Scene!.Objects.Models.LoadWanted();
            }
            var file = t.File(name);
            Formats.Images.PngWriter.WriteBgra(file, target.ReadPixels(s.Shared.Gpu!), w, h);
            ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(file));
            EditorWindowTests.Shot(window, name);
        }
        const string mil = @"a3\structures_f\mil\", civ = @"a3\structures_f\civ\camping\";
        int part = 1;
        PrefabItem It(string p, float x, float y, float h) => new() { Part = part++, Model = ModelLibrary.Normalize(p), X = x, Y = y, Heading = h };
        var post = s.Prefabs.Save(new Prefab
        {
            Name = "Guard post", Items =
            [
                It(mil + @"bagbunker\bagbunker_small_f.p3d", -4.2f, 7.4f, 180), It(mil + @"fortification\hbarrier_5_f.p3d", 2.4f, 8.2f, 0), It(mil + @"fortification\hbarrier_5_f.p3d", 7.4f, 5.0f, 90),
                It(mil + @"fortification\hbarrier_5_f.p3d", 7.4f, -1.0f, 90), It(mil + @"fortification\hbarrier_5_f.p3d", -8.2f, 2.6f, 90), It(mil + @"fortification\hbarrier_3_f.p3d", -8.2f, -2.4f, 90),
                It(mil + @"shelters\camonet_open_f.p3d", -2.6f, 0.4f, 0), It(civ + "campingtable_f.p3d", -3.0f, 0.8f, 0), It(civ + "campingchair_v1_f.p3d", -3.4f, -.3f, 170), It(civ + "campingchair_v1_f.p3d", -2.4f, 1.9f, 10),
                It(civ + "tenta_f.p3d", -5.4f, -6.4f, 20), It(civ + "tenta_f.p3d", -1.6f, -7.0f, 352), It(mil + @"flags\flag_f.p3d", 4.9f, 5.8f, 0), It(civ + "campfire_f.p3d", 1.4f, -4.2f, 0),
            ],
        });
        (Vector2 At, float H)[] spots = [(new(3203, 4848), 75), (new(3275, 4844), 320), (new(3233, 4802), 15)];
        s.Select(Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && spots.Any(q => Vector2.Distance(q.At, new(world.Objects[k].Position.X, world.Objects[k].Position.Z)) < 12)));
        s.DeleteSelection();
        foreach (var (at, h) in spots) Drop(s, post, at.X, at.Y, h);
        s.ShowPrefabs();
        view.Camera.LookAt(new(3238, world.Heights.SurfaceHeight(3238, 4822), 4822), 0.1f, -0.5f, 95);
        HeadlessUi.Pump(30);
        Shoot("linked-meravos.png");

        // The tower is added, and is not black.
        var a = s.SelectedLinked!;
        Assert.True(s.EditPrefab(a));
        s.DraggedAsset = (mil + @"cargo\cargo_patrol_v1_f.p3d", null);
        var to = s.FrameOf(a)!.Value.ToMap(new(3.6f, 0.6f));
        s.PlaceAt(new(to.X, world.Heights.SurfaceHeight(to.X, to.Y), to.Y));
        s.EndPlacing();
        s.DraggedAsset = null;
        view.Camera.LookAt(new(3233, world.Heights.SurfaceHeight(3233, 4802), 4802), -0.17f, -0.55f, 38);
        HeadlessUi.Pump(20);
        Shoot("linked-meravos-editing.png");
        s.ApplyToAll();
        view.Camera.LookAt(new(3203, world.Heights.SurfaceHeight(3203, 4848), 4848), 0.1f, -0.4f, 130);
        Shoot("linked-meravos-far.png");
        HeadlessUi.Pump(5);
        s.Thumbnails.WaitIdle(TimeSpan.FromSeconds(20));
        HeadlessUi.Pump(5);
        view.Camera.LookAt(new(3238, world.Heights.SurfaceHeight(3238, 4822), 4822), 0.1f, -0.5f, 95);
        Shoot("linked-meravos-applied.png");
        s.Prefabs.Change(post.Prefab);
        Shoot("linked-meravos-older.png");
        window.Close();
    });
}
