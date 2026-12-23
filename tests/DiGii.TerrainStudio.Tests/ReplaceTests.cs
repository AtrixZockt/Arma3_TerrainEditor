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
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Replacing the model of objects that stand on the terrain already.</summary>
public class ReplaceTests
{
    private const string A = @"a3\test\house_a.p3d", B = @"a3\test\house_b.p3d", C = @"a3\test\house_c.p3d", Lost = @"a3\test\lost.p3d";
    private static readonly Vector3 CenterA = new(0.5f, 2, -0.25f), CenterB = new(-1, 3, 0.5f), CenterC = new(0, 1, 0);

    /// <summary>Flat at 5 m: twelve houses A in "houses", three in "old", one of a missing model; B and C are known but not placed.</summary>
    private static (EditorSession Session, TerrainWorld World) Open(TempFolder t)
    {
        var w = new TerrainWorld("Replace", new HeightField(256, 256, 10, Enumerable.Repeat(5f, 256 * 256).ToArray()));
        w.Layers.Add(new ObjectLayer("houses"));
        w.Layers.Add(new ObjectLayer("old"));
        foreach (var (path, c) in new (string, Vector3?)[] { (A, CenterA), (B, CenterB), (C, CenterC), (Lost, null) })
        {
            var m = w.Models[w.Models.GetOrAdd(path)];
            m.Center = c;
            if (c is null) { m.Problem = "is missing"; continue; }
            m.BoundsMin = new Vector3(-4, -2, -3);
            m.BoundsMax = new Vector3(4, 2, 3);
        }
        for (int k = 0; k < 16; k++)
        {
            int model = k == 15 ? 3 : 0;
            var center = w.Models[model].Center ?? Vector3.Zero;
            var turned = ObjectRotation.Compose(Vector3.Zero, 25 * k, k == 1 ? 6 : 0, k == 1 ? -4 : 0, k == 2 ? 1.5 : 1);
            w.Objects.Add(new WorldObject(k + 1, model, Placement.WithZeroPoint(turned, center, new Vector3(1000 + 20 * k, 5, 1000)), k is >= 12 and < 15 ? 2 : 1));
        }
        return (new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(w, null, null, []) }, w);
    }

    private static int Of(TerrainWorld w, string path) => w.Models.TryGetIndex(path, out int m) ? w.Objects.Count(o => !o.Deleted && o.ModelIndex == m) : 0;

    [Fact]
    public Task The_new_model_stands_on_the_old_ones_spot_with_its_turn_lean_and_size() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        var before = w.Objects.ToList();
        s.Select([1, 2]);
        Assert.True(s.Replace([0, 1, 2], [new Replacement(B)]));
        for (int k = 0; k < 3; k++)
        {
            Assert.Equal(B, w.Models[w.Objects[k].ModelIndex].Path);
            Assert.Equal((before[k].Id, before[k].Layer), (w.Objects[k].Id, w.Objects[k].Layer));
            SessionEditingTests.Near(new Vector3(1000 + 20 * k, 5, 1000), Placement.ZeroPoint(w.Objects[k].Transform, CenterB), 2e-3f);
            var (a, b) = (ObjectRotation.Angles(before[k].Transform), ObjectRotation.Angles(w.Objects[k].Transform));
            Assert.Equal(a.Heading, b.Heading, 2);
            Assert.Equal(a.Pitch, b.Pitch, 2);
            Assert.Equal(a.Roll, b.Roll, 2);
            Assert.Equal(a.Scale, b.Scale, 3);
        }
        Assert.Equal(new[] { 1, 2 }, s.Selection);
        Assert.Equal("Replace 3 house_a", s.History!.UndoName);
        s.Undo();
        for (int k = 0; k < before.Count; k++) Assert.Equal(before[k], w.Objects[k]);
        s.Redo();
        Assert.Equal(3, Of(w, B));

        // Turned on the spot, at the model's own size.
        s.Undo();
        Assert.True(s.Replace([2], [new Replacement(B)], keepSize: false, turn: 90));
        var angles = ObjectRotation.Angles(w.Objects[2].Transform);
        Assert.Equal(50 + 90, angles.Heading, 2);
        Assert.Equal(1, angles.Scale, 3);
        SessionEditingTests.Near(new Vector3(1040, 5, 1000), Placement.ZeroPoint(w.Objects[2].Transform, CenterB), 2e-3f);
    });

    [Fact]
    public Task Several_are_mixed_evenly_and_a_template_brings_its_size() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        var small = new ObjectTemplate { Name = "small", File = C, Scale = 0.5f };
        Assert.True(s.Replace(Enumerable.Range(0, 12).ToArray(), [new Replacement(B), new Replacement(C, small)], keepSize: false));
        Assert.Equal((6, 6), (Of(w, B), Of(w, C)));
        Assert.All(w.Objects.Take(12), o => Assert.Equal(w.Models[o.ModelIndex].Path == C ? 0.5 : 1, ObjectRotation.Angles(o.Transform).Scale, 3));
        Assert.NotEqual(Enumerable.Range(0, 12).Select(i => i % 2 == 0), w.Objects.Take(12).Select(o => w.Models[o.ModelIndex].Path == B)); // not in turns
        s.Undo();
        Assert.Equal(15, Of(w, A));
    });

    [Fact]
    public Task Locked_and_hidden_layers_stay_and_what_cannot_be_replaced_says_why() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        int a = 0;
        Assert.Equal((15, 0), (s.ObjectsOf(a).Objects.Length, s.ObjectsOf(a).Left));
        Assert.Equal((3, 0), (s.ObjectsOf(a, 2).Objects.Length, s.ObjectsOf(a, 2).Left));
        w.Layers[2].Locked = true;
        Assert.Equal((12, 3), (s.ObjectsOf(a).Objects.Length, s.ObjectsOf(a).Left));
        w.Layers[2].Locked = false;
        w.Layers[2].Visible = false;
        Assert.Equal((12, 3), (s.ObjectsOf(a).Objects.Length, s.ObjectsOf(a).Left));
        w.Layers[2].Visible = true;

        w.Layers[1].Locked = true;
        Assert.True(s.Replace([0, 12], [new Replacement(B)])); // only the one that is open
        Assert.Equal(1, Of(w, B));
        Assert.False(s.Replace([0, 1], [new Replacement(B)]));
        Assert.Contains("locked layer", s.StatusText);
        w.Layers[1].Locked = false;

        Assert.False(s.Replace([12], [new Replacement(B)]));
        Assert.Contains("already", s.StatusText);

        // A model that cannot be read replaces nothing and is not added to the terrain.
        int models = w.Models.Count;
        Assert.False(s.Replace([0, 1], [new Replacement(B), new Replacement(@"a3\test\not_there.p3d")]));
        Assert.StartsWith("Nothing was replaced", s.LastMessage);
        Assert.Equal((models, 1), (w.Models.Count, Of(w, B)));

        // A missing model's own height is unknown: the new one goes to the ground.
        var o = w.Objects[15];
        o.Transform.M42 += 3;
        w.Objects[15] = o;
        Assert.True(s.Replace([15], [new Replacement(B)]));
        Assert.Equal(0, Placement.HeightAboveGround(w.Objects[15].Transform, CenterB, w.Heights), 3);
        Assert.Contains("put on the ground", s.LastMessage);
    });

    [Fact]
    public Task What_a_zone_placed_stands_on_its_own_once_replaced() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        for (int k = 0; k < 4; k++) { var o = w.Objects[k]; o.Zone = 7; w.Objects[k] = o; }
        Assert.True(s.Replace([0, 1, 5], [new Replacement(B)]));
        Assert.Equal(new[] { 0, 0, 7, 7 }, w.Objects.Take(4).Select(o => o.Zone));
        s.Undo();
        Assert.All(w.Objects.Take(4), o => Assert.Equal(7, o.Zone));
    });

    [Fact]
    public Task A_right_click_in_the_assets_replaces_the_selection() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<AssetsView>().First();
        string[] MenuOf(string name)
        {
            var tile = view.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.IsEffectivelyVisible && (i.DataContext as AssetItem)?.Name == name);
            var at = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            HeadlessUi.Pump(3);
            return view.Menu!.Items.OfType<MenuItem>().Select(i => (string)i.Header!).ToArray();
        }
        Assert.Equal(new[] { "Add to the object brush", "Add to library" }, MenuOf("house_b"));
        view.Menu!.Hide();
        Assert.Equal(new[] { "Add to the object brush", "Add to library", "Replace all 15 placed…" }, MenuOf("house_a"));
        view.Menu!.Hide();

        s.Select([0, 1]);
        HeadlessUi.Pump(3);
        Assert.Equal(new[] { "Add to the object brush", "Add to library", "Replace the selected objects with it" }, MenuOf("house_b"));
        Assert.Equal(new[] { 0, 1 }, s.Selection); // looking at a model does not lose the selection
        var item = view.Menu!.Items.OfType<MenuItem>().Last();
        item.Command!.Execute(item.CommandParameter);
        Assert.Equal(2, Of(w, B));
        view.Menu!.Hide();
        window.Close();
        HeadlessUi.Pump(5);
    });

    /// <summary>The window on its own: what it says, picking one or several, and that it lets go of the session.</summary>
    [Fact]
    public Task The_window_picks_from_the_asset_lists_and_replaces() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, w) = Open(t);
        w.Libraries.Add(new TemplateLibrary { Name = "arma3", Templates = { new ObjectTemplate { Name = "house_b", File = B }, new ObjectTemplate { Name = "house_c", File = C, Scale = 0.5f } } });
        w.Layers[2].Locked = true;
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var main = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        int asked = 0;

        // From the assets panel: every house A that can be changed.
        dialogs.OnReplace = form =>
        {
            asked++;
            Assert.Equal("Replace 12 house_a", form.Title);
            Assert.Equal("3 more are in hidden or locked layers and stay.", form.LeftText);
            Assert.Equal("12 objects, 8.0 × 6.0 × 4.0 m", form.OldNote);
            Assert.False(form.ReplaceCommand.CanExecute(null));
            Assert.Equal("Pick a model", form.NewName);
            Assert.DoesNotContain(form.Assets.Sources, x => x.IsPrefabs);

            var view = new ReplaceWindow { DataContext = form };
            view.Show();
            HeadlessUi.Pump(10);
            form.Assets.SourceIndex = 1;
            HeadlessUi.Pump(5);
            var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Tiles");
            Point On(string name)
            {
                var tile = list.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.DataContext as AssetItem)?.Name == name);
                return tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), view)!.Value;
            }
            void Click(string name, RawInputModifiers keys = RawInputModifiers.None)
            {
                view.MouseDown(On(name), MouseButton.Left, keys);
                view.MouseUp(On(name), MouseButton.Left, keys);
                HeadlessUi.Pump(3);
            }
            Click("house_b");
            Assert.Equal("house_b", form.NewName);
            Click("house_c", RawInputModifiers.Control);
            Assert.Equal(new[] { "house_b", "house_c" }, form.Assets.Picked.Select(p => p.Name));
            Assert.Equal("2 models, mixed evenly", form.NewName);
            EditorWindowTests.Shot(view, "replace-window.png");
            Assert.Equal(-1, s.SelectedModel); // the scene's selection is left alone
            form.KeepSize = false;
            form.Turn = "-90";
            Assert.Equal("270", form.Turn);
            bool closed = false;
            view.Closed += (_, _) => closed = true;
            Assert.True(form.ReplaceCommand.CanExecute(null));
            form.ReplaceCommand.Execute(null);
            Assert.True(closed);
        };
        var item = main.Items.Single(i => i.Name == "house_a");
        await main.ReplaceAllCommand.ExecuteAsync(item);
        Assert.Equal((1, 3, 6, 6), (asked, Of(w, A), Of(w, B), Of(w, C)));
        Assert.Equal(270, ObjectRotation.Angles(w.Objects[0].Transform).Heading, 2);
        HeadlessUi.Pump(20);
        Assert.Equal("3", main.Items.Single(i => i.Name == "house_a").CountText); // the panel counts again

        // Ctrl+H with a selection; a double click replaces at once.
        dialogs.OnReplace = form =>
        {
            asked++;
            Assert.Equal("Replace 2 objects", form.Title);
            Assert.Equal(("2 models", "2 objects", false), (form.OldName, form.OldNote, form.HasLeft));
            var view = new ReplaceWindow { DataContext = form };
            view.Show();
            HeadlessUi.Pump(10);
            var list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "Tiles");
            var tile = list.GetVisualDescendants().OfType<ListBoxItem>().Single(i => (i.DataContext as AssetItem)?.Name == "house_a");
            var at = tile.TranslatePoint(new Point(tile.Bounds.Width / 2, tile.Bounds.Height / 2), view)!.Value;
            view.MouseDown(at, MouseButton.Left); view.MouseUp(at, MouseButton.Left); view.MouseDown(at, MouseButton.Left); // the second press closes it
            HeadlessUi.Pump(3);
            Assert.False(view.IsVisible);
        };
        int b = w.Objects.FindIndex(o => w.Models[o.ModelIndex].Path == B), c = w.Objects.FindIndex(o => w.Models[o.ModelIndex].Path == C);
        s.Select([b, c]);
        window.GetVisualDescendants().OfType<TerrainViewport>().Single().Focus();
        window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.H, RawInputModifiers.Control);
        HeadlessUi.Pump(5);
        Assert.Equal((2, 5), (asked, Of(w, A)));

        // From the hierarchy, in one layer; the locked one has nothing to replace.
        dialogs.OnReplace = form => { asked++; Assert.Equal("Replace 5 house_b", form.Title); };
        await s.AskReplaceAllAsync(1, 1);
        await s.AskReplaceAllAsync(0, 2);
        Assert.Equal(3, asked);
        Assert.Contains("hidden or locked", s.StatusText);

        // The inspector replaces the selection, the assets menu puts a model straight in.
        s.Select([b]);
        main.ReplaceSelectionCommand.Execute(main.Items.Single(i => i.Name == "house_c"));
        Assert.Equal(C, w.Models[w.Objects[b].ModelIndex].Path);
        Assert.Equal(2, s.SelectedModel);
        var inspector = (InspectorViewModel)window.GetVisualDescendants().OfType<InspectorView>().First().DataContext!;
        dialogs.OnReplace = form => { asked++; Assert.Equal(("Replace house_c", "1 object, 8.0 × 6.0 × 4.0 m"), (form.Title, form.OldNote)); };
        Assert.True(inspector.CanReplace);
        await inspector.ReplaceCommand.ExecuteAsync(null);
        Assert.Equal(4, asked);
        window.Close();
        HeadlessUi.Pump(5);
    });
}
