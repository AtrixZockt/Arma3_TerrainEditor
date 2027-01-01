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
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The place names tool in the editor window: adding, typing, moving and removing names, summits, the file somebody wrote by hand.</summary>
public class NamesModeTests
{
    private const string File0 = "class Item0\r\n{\r\n    name = \"Chora\";\r\n\tposition[]={600.00,600.00};\r\n\ttype=\"NameCity\";\r\n\tradiusA=80;\r\n\tradiusB=50;\r\n\tangle=0;\r\n};\r\n";

    private sealed class Desk
    {
        public Desk(TempFolder t, bool file = false)
        {
            // Flat ground with one hill of 95 m.
            Yard = new SnappingTests.Yard(t, height: (x, z) => 5 + Math.Max(0, 95 - 0.6f * Vector2.Distance(new(x, z), new(1000, 1050))));
            Yard.World.Places = [new PlaceName("Chora", "NameCity", 600, 600) { RadiusA = 80, RadiusB = 50, Class = "Item0" }, new PlaceName("Bay", "NameMarine", 760, 560) { Class = "Item1" }];
            Yard.World.AddonPath = @"z\test\addons\yard";
            Addon = Yard.Drive.Resolve(Yard.World.AddonPath);
            if (file)
            {
                Directory.CreateDirectory(Addon);
                File.WriteAllText(Path.Combine(Addon, "config.cpp"), "class CfgWorlds { class Yard { class Names {\r\n#include \"names.hpp\"\r\n}; }; };");
                File.WriteAllText(Path.Combine(Addon, "names.hpp"), File0);
                Yard.World.Places = [Yard.World.Places[0]];
                Yard.World.FilePlaces = Yard.World.Places;
            }
            Session = Yard.Open();
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(640, 5, 640), 0, -1.2f, 500);
            View.Focus();
            Tap(PhysicalKey.Digit8);
        }

        public string Addon { get; }
        public SnappingTests.Yard Yard { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public T Named<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name && c.IsEffectivelyVisible);
        public PlaceViewModel Panel => (PlaceViewModel)Find<PlaceView>().DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Find<HierarchyView>().DataContext!;
        public string Rows => string.Join(" | ", Hierarchy.Rows.TakeWhile(r => r.Key is not ("layers" or "zones" or "lines")).Select(r => $"{r.Name} {r.CountText}".Trim()));
        public IReadOnlyList<PlaceName> Places => Session.Terrain!.World.Places;

        public void Tap(PhysicalKey key)
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            HeadlessUi.Pump(5);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            HeadlessUi.Pump(5);
        }

        public void Type(string text)
        {
            foreach (char c in text) Window.KeyTextInput(c.ToString());
            HeadlessUi.Pump(5);
        }

        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new Vector3(x, Session.Terrain!.World.Heights.SurfaceHeight(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void Click(float x, float z)
        {
            var p = On(x, z);
            Window.MouseMove(p);
            Window.MouseDown(p, MouseButton.Left);
            Window.MouseUp(p, MouseButton.Left);
            HeadlessUi.Pump(8);
        }

        public void Drag(Point a, Point b, bool release = true)
        {
            Window.MouseMove(a);
            Window.MouseDown(a, MouseButton.Left);
            for (int i = 1; i <= 10; i++) Window.MouseMove(a + (b - a) * (i / 10.0), RawInputModifiers.LeftMouseButton);
            if (release) Window.MouseUp(b, MouseButton.Left);
            HeadlessUi.Pump(8);
        }
    }

    private static void At(float x, float z, PlaceName p, float within = 3) => Assert.True(Vector2.Distance(new(x, z), new(p.X, p.Z)) <= within, $"expected {x}, {z}, got {p.X}, {p.Z}");

    [Fact]
    public Task A_name_is_added_typed_moved_and_removed() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        Assert.True(d.Session.IsNames);
        Assert.Equal("Next name", d.Panel.About);
        Assert.Contains(d.Model.Hints, h => h.What == "move a name");
        Assert.StartsWith("Water 0 | Place names 2 | Bay | Chora", d.Rows);

        d.Session.NameMode = NameMode.Add;
        d.Panel.PickKindCommand.Execute("NameVillage");
        d.Click(700, 700);
        var added = Assert.Single(d.Places, p => p.Name == EditorSession.NewPlaceName);
        At(700, 700, added);
        Assert.Equal(("NameVillage", 200f, 150f, NameMode.Edit), (added.Type, added.RadiusA, added.RadiusB, d.Session.NameMode));
        var field = d.Named<TextBox>("NameField");
        Assert.True(field.IsFocused);

        // Typed over the marked name; a pause after a word keeps its space.
        d.Type("Agios ");
        HeadlessUi.Pump(60);
        Assert.Equal("Agios ", field.Text);
        d.Type("Mamas");
        EditorWindowTests.Shot(d.Window, "names-typing.png");
        d.Tap(PhysicalKey.Enter);
        Assert.True(d.View.IsFocused);
        Assert.Equal("Agios Mamas", d.Places.Single(p => p.Id == added.Id).Name);
        Assert.Equal("Agios Mamas", d.Hierarchy.SelectedRow!.Name);
        d.Session.Undo();
        HeadlessUi.Pump(5);
        Assert.Equal(EditorSession.NewPlaceName, d.Places.Single(p => p.Id == added.Id).Name);
        d.Session.Redo();
        HeadlessUi.Pump(5);

        d.Drag(d.On(added.X, added.Z), d.On(660, 720));
        At(660, 720, d.Places.Single(p => p.Id == added.Id));
        // Escape in the middle of a drag puts it back.
        d.Drag(d.On(660, 720), d.On(720, 640), release: false);
        d.Tap(PhysicalKey.Escape);
        d.Window.MouseUp(d.On(720, 640), MouseButton.Left);
        At(660, 720, d.Places.Single(p => p.Id == added.Id));

        d.Tap(PhysicalKey.Delete);
        Assert.Equal(2, d.Places.Count);
        d.Session.Undo();
        Assert.Equal(3, d.Places.Count);
        d.Window.Close();
    });

    [Fact]
    public Task The_panel_changes_kind_place_and_area() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Click(600, 600);
        HeadlessUi.Pump(10);
        Assert.Equal(("Chora", "City", "600", "80"), (d.Panel.Name, d.Panel.About, d.Panel.X, d.Panel.Along));
        d.Panel.X = "610,5";
        d.Panel.Along = "120";
        d.Panel.AcrossSlider = 10;
        d.Panel.PickKindCommand.Execute("NameCityCapital");
        var p = d.Places[0];
        Assert.Equal((610.5f, 120f, "NameCityCapital"), (p.X, p.RadiusA, p.Type));
        Assert.Equal(120, p.RadiusB, 5f);
        Assert.Equal(21, d.Panel.PreviewSize);
        d.Session.Undo();
        Assert.Equal("NameCity", d.Places[0].Type);
        d.Session.Undo();
        Assert.Equal(50, d.Places[0].RadiusB);
        d.Panel.X = "nonsense";
        Assert.Equal("610.5", d.Panel.X);
        d.Session.NameAreas = true;
        HeadlessUi.Pump(5);
        Assert.Equal(2, d.Find<NameOverlay>().Areas);
        EditorWindowTests.Shot(d.Window, "names-panel.png");

        // Escape: nothing picked, then the tool is put down; the panel goes with it.
        d.View.Focus();
        d.Tap(PhysicalKey.Escape);
        Assert.Null(d.Session.SelectedPlace);
        d.Tap(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, d.Session.Tool);
        HeadlessUi.Pump(10);
        Assert.DoesNotContain(d.Window.GetVisualDescendants().OfType<PlaceView>(), v => v.IsEffectivelyVisible);
        Assert.StartsWith("Water 0 | Place names 2 | ", d.Rows + " | ");
        Assert.DoesNotContain("Chora", d.Rows);
        d.Window.Close();
    });

    [Fact]
    public Task A_summit_gets_a_name() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        await HeadlessUi.Until(() => d.Session.FreeSummits.Count > 0, 10);
        HeadlessUi.Pump(5);
        var summit = Assert.Single(d.Session.FreeSummits);
        Assert.Contains("Summits without a name 1 | 100 m", d.Rows);
        d.View.Camera.LookAt(new Vector3(1000, 60, 1010), 0, -1.2f, 500);
        d.View.RequestFrame();
        HeadlessUi.Pump(5);
        d.Click(summit.X, summit.Z);
        Assert.Equal(summit, d.Session.SelectedSummit);
        Assert.Equal("Summit, 100 m", d.Panel.About);
        d.Tap(PhysicalKey.Enter);
        d.Type("Oros Aetos");
        d.Tap(PhysicalKey.Enter);
        HeadlessUi.Pump(5);
        var p = d.Places[^1];
        Assert.Equal(("Oros Aetos", "Hill"), (p.Name, p.Type));
        At(1000, 1050, p, 12);
        Assert.Empty(d.Session.FreeSummits);
        d.Session.Undo();
        Assert.Equal(2, d.Places.Count);
        Assert.Single(d.Session.FreeSummits);
        d.Window.Close();
    });

    [Fact]
    public Task Names_are_worked_on_the_map_too() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.M);
        HeadlessUi.Pump(10);
        Assert.True(d.View.IsMap);
        var over = d.Find<NameOverlay>();
        Assert.Equal(["Chora", "Bay"], over.Written.OrderByDescending(n => n));
        var mark = d.View.LayNames().First(m => m.Place.Name == "Chora");
        // Taken by its text it moves as far as the mouse does.
        var from = d.View.TranslatePoint(mark.Room!.Value.Center, d.Window)!.Value;
        d.Drag(from, from + new Point(60, 0));
        var moved = d.Places[0];
        Assert.Equal(600, moved.Z, 1.5f);
        var now = d.View.LayNames().First(m => m.Place.Name == "Chora").Dot;
        Assert.Equal(mark.Dot.X + 60, now.X, 2d);
        EditorWindowTests.Shot(d.Window, "names-map.png");
        d.Window.Close();
    });

    [Fact]
    public Task A_file_written_by_hand_is_changed_only_when_asked() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, file: true);
        var file = Path.Combine(d.Addon, "names.hpp");
        await HeadlessUi.Until(() => d.Session.NamesOwner == NamesOwner.User, 10);
        HeadlessUi.Pump(5);
        Assert.Equal(("names.hpp", "nothing to write", false), (d.Panel.FileTitle, d.Panel.FileText, d.Panel.CanWrite));

        d.Click(600, 600);
        d.Panel.X = "620";
        Assert.Equal("1 change not written yet", d.Panel.FileText);
        await d.Panel.CopyTextCommand.ExecuteAsync(null);
        Assert.Contains("620.00", d.Dialogs.Copied);
        await d.Panel.WriteCommand.ExecuteAsync(null); // not confirmed
        Assert.Equal(File0, File.ReadAllText(file));
        Assert.Contains("written by you", d.Dialogs.Confirmed);
        d.Dialogs.ConfirmAnswers.Enqueue(true);
        await d.Panel.WriteCommand.ExecuteAsync(null);
        Assert.Equal(File0.Replace("{600.00,", "{620.00,"), File.ReadAllText(file));
        Assert.Equal("nothing to write", d.Panel.FileText);

        // What somebody adds in the file meanwhile is taken over when the tool is used again.
        File.AppendAllText(file, File0.Replace("Item0", "Item1").Replace("Chora", "Skala").Replace("NameCity", "NameVillage"));
        d.Session.Tool = EditTool.Select;
        d.Session.Tool = EditTool.Names;
        await HeadlessUi.Until(() => d.Places.Count == 2, 10);
        Assert.Equal((620f, "Skala"), (d.Places[0].X, d.Places[1].Name));
        d.Window.Close();
    });

    [Fact]
    public Task A_right_click_beside_the_rows_offers_what_can_be_added() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var list = d.Named<ItemsControl>("Body");
        int layers = d.Session.Terrain!.World.Layers.Count;
        var spot = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height - 12), d.Window)!.Value;
        d.Window.MouseMove(spot);
        d.Window.MouseDown(spot, MouseButton.Right);
        d.Window.MouseUp(spot, MouseButton.Right);
        HeadlessUi.Pump(10);
        var menu = Assert.IsType<MenuFlyout>(d.Find<HierarchyView>().Menu);
        var item = menu.Items.OfType<MenuItem>().First();
        Assert.Equal("New layer…", item.Header);
        d.Dialogs.TextAnswers.Enqueue("Rocks");
        item.Command!.Execute(item.CommandParameter);
        HeadlessUi.Pump(10);
        Assert.Equal(layers + 1, d.Session.Terrain.World.Layers.Count);
        d.Window.Close();
    });

    /// <summary>The owner's names, for a person to compare with the approved mockup. Runs only when DTS_TEST_SHOTS names a folder. The terrain's files are only read.</summary>
    [Fact]
    public Task Meravos_with_its_names() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var main = new MainWindowViewModel(s, dialogs);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = main };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        s.Tool = EditTool.Names;
        await HeadlessUi.Until(() => s.FreeSummits.Count > 0 && s.NamesOwner == NamesOwner.User);
        var world = s.Terrain!.World;
        s.SelectPlace(s.PlaceList.First(p => p.Type == "NameCityCapital").Id);
        HeadlessUi.Pump(30);
        using var gpu = Rendering.GpuDevice.Create();
        void Shoot(string name)
        {
            var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
            foreach (var o in window.GetVisualDescendants().OfType<NameOverlay>()) o.InvalidateVisual(); // the camera was set past the viewport
            HeadlessUi.Pump(10);
            int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
            using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!));
            using var renderer = new Rendering.SceneRenderer(gpu);
            using var target = Rendering.RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 2; i++)
            {
                renderer.Render(target, viewport.Camera, scene, viewport.IsMap ? s.Shared.MapView : s.View);
                if (i < 1) scene.Objects.Models.LoadWanted();
            }
            var picture = t.File(name);
            Formats.Images.PngWriter.WriteBgra(picture, target.ReadPixels(gpu), w, h);
            ((Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(picture));
            EditorWindowTests.Shot(window, name);
        }
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        var at = s.SelectedPlace!;
        view.Camera.LookAt(new Vector3(at.X, world.Heights.SurfaceHeight(at.X, at.Z), at.Z), 0.5f, -0.5f, 2200);
        Shoot("meravos-names-scene.png");
        main.SwitchViewCommand.Execute(null);
        HeadlessUi.Pump(30);
        Shoot("meravos-names-map.png");
        Assert.Equal(0, s.UnwrittenPlaces);
        Assert.NotEmpty(s.PlaceList);
        window.Close();
    });
}
