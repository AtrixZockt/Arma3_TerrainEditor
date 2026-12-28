using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The Plants panel, the window with the mixes, and the plants in the scene.</summary>
public class PlantsPanelTests
{
    /// <summary>The editor window on a flat terrain with grass of its own in the west and the game's in the east.</summary>
    internal sealed class Desk
    {
        public static async Task<Desk> Open(TempFolder t, ProjectDrive? drive = null, string? config = null, string game = PlantTests.GameGrass)
        {
            var w = LayerWriterTests.World(t, (x, _) => (byte)(x < 600 ? 0 : x < 900 ? 1 : 2));
            w.AddonPath = @"z\arm\addons\Skaros";
            w.SavedMask = new SurfaceMask(1280, 1, w.Mask!.Tiles, [new("my_grass", null, PlantTests.OwnGrass, 90, 120, 40), new("gdt_drygrass", null, game, 160, 150, 60), new("gdt_beach", null, PlantTests.GameBeach, 220, 200, 120)], w.Mask.Pixels).Saved();
            w.Mask = null;
            drive ??= PlantTests.Drive(t);
            if (config is not null)
            {
                Directory.CreateDirectory(drive.Resolve(w.AddonPath));
                File.WriteAllText(Path.Combine(drive.Resolve(w.AddonPath), GameFiles.Config), config);
            }
            var d = new Desk(new EditorSession(HeadlessUi.Settings(t)) { Terrain = new(w, null, drive, []) });
            Assert.True(await d.Session.EnsureMaskAsync());
            await HeadlessUi.Until(() => !d.Session.Plants.IsEmpty);
            d.Session.Tool = EditTool.Ground;
            HeadlessUi.Pump(10);
            d.View.Camera.LookAt(new Vector3(598, 5, 600), 0.3f, -0.25f, 9);
            return d;
        }

        private Desk(EditorSession session)
        {
            Session = session;
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(session, Dialogs) };
            Window.Show();
            HeadlessUi.Pump(20);
        }

        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public bool Shows<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible);
        public PlantsViewModel Panel => (PlantsViewModel)Find<PlantsView>().DataContext!;
        public SurfacesViewModel Surfaces => (SurfacesViewModel)Find<SurfacesView>().DataContext!;

        public void ShowPlants()
        {
            ((MainWindowViewModel)Window.DataContext!).Factory.ShowPanel("Plants");
            HeadlessUi.Pump(10);
        }

        public void Pick(int surface)
        {
            Session.SetActiveSurface(surface);
            HeadlessUi.Pump(5);
        }
    }

    [Fact]
    public Task The_panel_follows_the_surface_and_changes_what_grows() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        Assert.True(d.Shows<GroundView>() && !d.Shows<PlantsView>()); // it is a tab behind the brush's
        Assert.DoesNotContain(d.Surfaces.Items, i => i.Grows.Length > 0);
        d.ShowPlants();
        Assert.Equal(["nothing", "as in game", "nothing"], d.Surfaces.Items.OrderBy(i => i.Surface.Name == "my_grass" ? 0 : i.Surface.Name == "gdt_drygrass" ? 1 : 2).Select(i => i.Line));

        // A surface of the game is shown, not changed.
        d.Pick(1);
        Assert.True(d.Panel.IsGame && !d.Panel.CanChange && d.Panel.HasNote);
        Assert.Equal(["Grass dry", "Thistle"], d.Panel.Rows.Select(r => r.Name));
        Assert.Equal(["50", "25"], d.Panel.Rows.Select(r => r.Percent));
        Assert.Equal("75 % covered", d.Panel.CoveredText);
        d.Panel.Rows[0].Percent = "10";
        await d.Panel.ShowCommand.ExecuteAsync(PlantSource.Nothing);
        Assert.False(d.Session.CanUndo);
        Assert.Equal("50", d.Panel.Rows[0].Percent);
        Assert.Equal(("1.2", "90"), (d.Panel.Spacing, d.Panel.Distance));

        // One's own has nothing yet: the switch asks for a mix.
        d.Pick(0);
        Assert.True(d.Panel.CanChange && !d.Panel.HasNote && d.Panel.Rows.Count == 0);
        PlantsWindowViewModel? form = null;
        d.Dialogs.OnPlants = f => { form = f; Assert.True(f.IsMixes); f.Mix = f.Mixes.First(m => m.Name == "Dry grass"); f.TakeCommand.Execute(null); };
        await d.Panel.ShowCommand.ExecuteAsync(PlantSource.Own);
        HeadlessUi.Pump(5);
        Assert.NotNull(form?.Result);
        Assert.True(d.Panel.IsOwn && d.Panel.Rows.Count == 2 && d.Session.CanUndo);

        // Shares, up to what the others leave; dragging is one step.
        foreach (var v in new[] { 55d, 60, 95 }) d.Panel.Rows[0].Share = v;
        Assert.Equal("75", d.Panel.Rows[0].Percent);
        Assert.Equal("0 %", d.Panel.BareText);
        d.Session.Undo();
        Assert.Equal("50", d.Panel.Rows[0].Percent);
        d.Session.Redo();
        Assert.Equal("75", d.Panel.Rows[0].Percent);

        // The plant picked: size and wind, and back to the game's.
        d.Panel.Rows[1].PickCommand.Execute(null);
        Assert.Equal("Thistle", d.Panel.PickedName);
        d.Panel.SizeFrom = "1.5";
        Assert.Equal(("1.5", "1.5", true), (d.Panel.SizeFrom, d.Panel.SizeTo, d.Panel.SizeChanged));
        d.Panel.Wind = "40";
        Assert.True(d.Panel.WindChanged);
        d.Panel.ResetCommand.Execute("size");
        d.Panel.ResetCommand.Execute("wind");
        Assert.Equal(("0.4", "1.2", "0"), (d.Panel.SizeFrom, d.Panel.SizeTo, d.Panel.Wind));
        d.Panel.FootstepsIndex = 0;
        d.Panel.Dust = "33";
        d.Panel.Speed = "70";
        d.Panel.Spacing = "0.1";
        Assert.Equal("0.5", d.Panel.Spacing);
        var own = d.Session.PlantSettings.Of(PlantTests.OwnGrass)!;
        Assert.Equal(("grass", 0.33f, 0.7f), (own.Footsteps, own.Dust, own.Speed));
        d.Panel.ResetCommand.Execute("spacing");
        Assert.Equal("1.2", d.Panel.Spacing);

        // Nothing, and the mix comes back.
        await d.Panel.ShowCommand.ExecuteAsync(PlantSource.Nothing);
        Assert.True(d.Panel.IsNothing && d.Panel.Rows.Count == 0);
        await d.Panel.ShowCommand.ExecuteAsync(PlantSource.Own);
        Assert.Equal("75", d.Panel.Rows[0].Percent);
        Assert.Equal("own mix", d.Surfaces.Items.Single(i => i.Surface.Name == "my_grass").Line);
        d.Panel.Rows[0].RemoveCommand.Execute(null);
        Assert.Equal("Thistle", Assert.Single(d.Panel.Rows).Name);
        d.Session.Tool = EditTool.Select;
        HeadlessUi.Pump(10);
        Assert.False(d.Shows<PlantsView>());
        Assert.False(d.Session.ShowsPlantPanel);
        d.Window.Close();
    });

    [Fact]
    public Task A_surface_of_the_game_gets_a_picture_of_ones_own() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.ShowPlants();
        d.Pick(1);
        Assert.False(d.Panel.CanChange);
        var photo = t.File("Lawn photo.png");
        var bgra = new byte[300 * 280 * 4];
        for (int i = 0; i < bgra.Length; i++) bgra[i] = (byte)(i % 4 == 3 ? 255 : 60 + i / 4 % 300 / 4);
        PngWriter.WriteBgra(photo, bgra, 300, 280);

        d.Dialogs.Answers.Enqueue(photo);
        await d.Panel.OwnPictureCommand.ExecuteAsync(null);
        HeadlessUi.Pump(10);
        var s = d.Session.Mask!.Surfaces[1];
        Assert.Equal(@"z\arm\addons\Skaros\data\gdt\yard_drygrass_co.paa", s.Texture);
        Assert.True(File.Exists(d.Session.Terrain!.Drive!.Resolve(s.Texture!)));
        // What grew there stays, and is one's own from now on.
        Assert.True(d.Panel.CanChange && d.Panel.IsOwn);
        Assert.Equal(["50", "25"], d.Panel.Rows.Select(r => r.Percent));
        Assert.Equal("drygrass", d.Session.PlantSettings.Of(s.Texture)!.Footsteps);
        d.Panel.Rows[0].Percent = "10";
        Assert.Equal("10", d.Panel.Rows[0].Percent);

        // Something that is no picture is told, and changes nothing.
        d.Pick(2);
        File.WriteAllText(t.File("no.png"), "no");
        d.Dialogs.Answers.Enqueue(t.File("no.png"));
        await d.Session.GiveOwnPictureAsync();
        Assert.Equal(PlantTests.GameBeach, d.Session.Mask.Surfaces[2].Texture);

        // The same in the window for a new surface; one that is not taken leaves no file.
        var folder = d.Session.Terrain.Drive.Resolve(@"z\arm\addons\Skaros\data\gdt");
        Task? asked = null;
        d.Dialogs.OnSurface = f => { d.Dialogs.Answers.Enqueue(photo); asked = f.OwnPictureCommand.ExecuteAsync(null); while (!asked.IsCompleted) HeadlessUi.Pump(1); Assert.EndsWith("yard_lawnphoto_co.paa", f.Texture); Assert.Equal("lawn_photo", f.Name); };
        await d.Session.AskSurfaceAsync(edit: false);
        Assert.Single(Directory.GetFiles(folder));
        var take = d.Dialogs.OnSurface;
        d.Dialogs.OnSurface = f => { take(f); Assert.False(f.HasProblem, f.Problem); f.ApplyCommand.Execute(null); };
        await d.Session.AskSurfaceAsync(edit: false);
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        d.Pick(3);
        Assert.True(d.Panel.CanChange && d.Panel.Rows.Count == 0);
        d.Window.Close();
    });

    [Fact]
    public Task Plants_are_added_out_of_all_maps() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        d.ShowPlants();
        d.Pick(0);
        d.Session.SetPlantsOn(d.Session.Mask!.Surfaces[0], new SurfacePlants { Plants = [new("StrGrassDry", 1)] }, "x");
        d.Dialogs.OnPlants = f =>
        {
            var w = new PlantsWindow { DataContext = f };
            w.Show();
            HeadlessUi.Pump(5);
            Assert.True(f.IsSingle && !f.CanTake);
            Assert.Equal(["All", "Altis, Stratis, Malden", "Tanoa"], f.From.Select(o => o.Name));
            var list = w.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PlantList");
            f.Origin = f.From[2];
            list.SelectedItems!.Add(f.Plants.Single(p => p.Name == "Fern big"));
            Assert.Contains("Altis does not know them", f.AboutText);
            f.Origin = f.From[1]; // what was picked stays so
            Assert.Single(f.Chosen);
            list.SelectedItems.Add(f.Plants.Single(p => p.Name == "Thistle"));
            Assert.Contains("2 plants chosen", f.AboutText);
            Assert.Contains("does not know 1 of them", f.AboutText);

            // Looking for one keeps what is chosen, and shows it as chosen when it is in the list again.
            f.Origin = f.From[0];
            f.Search = "dry grass";
            Assert.Equal(["Grass dry"], f.Plants.Select(p => p.Name));
            Assert.Equal([1, 1, 0], f.From.Select(o => o.Count));
            Assert.Equal(2, f.Chosen.Count);
            f.Search = "nothing like it";
            Assert.True(f.NothingFound);
            f.Search = "";
            HeadlessUi.Pump(3);
            Assert.Equal(2, list.SelectedItems.Count);
            list.SelectedItems.Remove(f.Plants.Single(p => p.Name == "Thistle"));
            Assert.Equal("Fern big", Assert.Single(f.Chosen).Name);
            list.SelectedItems.Add(f.Plants.Single(p => p.Name == "Thistle"));
            f.ShowMixesCommand.Execute(null);
            f.Search = "thistle"; // a mix is found by what is in it
            Assert.Equal(["Dry grass", "Thorns"], f.Mixes.Select(m => m.Name).Order());
            f.Mix = f.Mixes[0];
            f.Search = "thist";
            Assert.NotNull(f.Mix);
            f.Search = "";
            f.ShowSingleCommand.Execute(null);
            Assert.Equal(2, f.Chosen.Count);
            f.TakeCommand.Execute(null);
            HeadlessUi.Pump(5);
            Assert.False(w.IsVisible);
        };
        await d.Panel.AddCommand.ExecuteAsync(null);
        HeadlessUi.Pump(5);
        Assert.Equal(["90", "5", "5"], d.Panel.Rows.Select(r => r.Percent)); // the others made room
        Assert.Contains("1 not known on Altis", d.Panel.PlantsText);
        d.Window.Close();
    });

    [Fact]
    public Task With_a_config_of_ones_own_the_lines_are_there_to_copy() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t, config: """
            class CfgWorlds { class CAWorld; class Stratis: CAWorld { class Clutter; }; class Skaros: Stratis { worldName = "\z\arm\addons\Skaros\Skaros.wrp"; clutterGrid = 0.7; }; };
            class CfgSurfaces { class Default {}; class Mine: Default { files = "my_grass_*"; character = "MineClutter"; soundEnviron = "grass"; }; };
            class CfgSurfaceCharacters { class MineClutter { probability[] = { 0.4 }; names[] = { "StrThistle" }; }; };
            """);
        d.ShowPlants();
        d.Pick(0);
        Assert.True(d.Session.PlantsAreInOwnConfig);
        Assert.Equal(["40"], d.Panel.Rows.Select(r => r.Percent)); // as it is written there
        Assert.Equal(("0.7", "125"), (d.Panel.Spacing, d.Panel.Distance));
        d.Panel.Rows[0].Percent = "60";
        Assert.True(d.Panel.CanCopyLines);
        await d.Panel.CopyLinesCommand.ExecuteAsync(null);
        Assert.Contains("my_grass_*", d.Session.PlantLines().Surfaces);
        d.Window.Close();
    });

    [Fact]
    public Task The_real_plants_look_right() => HeadlessUi.Run(async () =>
    {
        var drive = new ProjectDrive(@"E:\PDrive");
        Assert.SkipUnless(Directory.Exists(drive.Resolve(@"a3\map_altis")) && Directory.Exists(drive.Resolve(@"a3\plants_f")), "needs the game's files on the project drive");
        using var t = new TempFolder();
        var d = await Desk.Open(t, drive, game: @"a3\map_data\gdt_strdrygrass_co.paa");
        d.ShowPlants();
        d.Pick(1);
        d.Session.Thumbnails.Paused = false;
        try { await HeadlessUi.Until(() => d.Panel.Rows.Count > 0 && d.Panel.Rows.All(r => r.Thumbnail is not null), 15); }
        catch (TimeoutException) { Assert.Fail($"{d.Panel.Rows.Count} rows, without a picture: {string.Join(", ", d.Panel.Rows.Where(r => r.Thumbnail is null).Select(r => $"{r.Plant} {r.Model} asked and made: {d.Session.Thumbnails.TryGet(r.Model, out _)} there: {File.Exists(drive.Resolve(r.Model))}"))}; paused {d.Session.Thumbnails.Paused}"); }
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(d.Window, "plants-game.png");
        d.Pick(0);
        async Task Look(bool mixes, string picture, Action<PlantsWindowViewModel> take)
        {
            var f = new PlantsWindowViewModel(d.Session, d.Session.Mask!.Surfaces[0], mixes);
            var w = new PlantsWindow { DataContext = f };
            w.Show();
            HeadlessUi.Pump(5);
            d.Session.Thumbnails.Paused = false;
            await HeadlessUi.Until(() => mixes ? f.Mixes.SelectMany(m => m.Pictures).All(p => p.Picture is not null) : f.Plants.All(p => p.Picture is not null), 50);
            take(f);
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(w, picture);
            w.Close();
        }
        await Look(true, "plants-mixes.png", f => f.Mix = f.Mixes.First(m => m.Mix.Name == "ThornClutter"));
        await Look(false, "plants-single.png", f => f.Origin = f.From.First(o => o.Name == "Tanoa"));
        await Look(false, "plants-search.png", f => f.Search = "thistle");
        d.Session.SetPlantsOn(d.Session.Mask!.Surfaces[0], new SurfacePlants { Plants = [.. d.Session.Plants.Mix("GrassGreenClutter")!.Plants, new("c_Grass_Tropic", 0.03f)], Footsteps = "grass" }, "x");
        HeadlessUi.Pump(20);
        d.Session.Thumbnails.Paused = false;
        await Task.Delay(1500);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(d.Window, "plants-own.png");
        d.Window.Close();
    });

    [Fact]
    public Task The_distance_is_in_the_settings_and_the_switch_in_the_view_bar() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = await Desk.Open(t);
        var button = d.Window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Single(b => b.Name == "PlantsButton" && b.IsEffectivelyVisible);
        Assert.True(button.IsChecked);
        Assert.Contains("65 m", d.Session.PlantsTip);
        button.IsChecked = false;
        Assert.False(d.Session.View.ShowPlants);
        var form = new SettingsViewModel(d.Session);
        form.PlantsUpTo = "120";
        Assert.True(form.PlantsUpToChanged);
        Assert.Contains("120 m", d.Session.PlantsTip);
        form.PlantsUpTo = "0";
        Assert.Contains("off", d.Session.PlantsTip);
        form.ResetCommand.Execute("plants");
        Assert.Equal("65", form.PlantsUpTo);
        d.Window.Close();
    });
}
