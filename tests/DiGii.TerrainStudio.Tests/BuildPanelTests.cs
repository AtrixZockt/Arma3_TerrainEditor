using System.Numerics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Packing and starting from the editor window, with command files in place of pboProject, HEMTT and the game.</summary>
public class BuildPanelTests
{
    private sealed class Desk
    {
        public Desk(TempFolder t, bool fresh = true)
        {
            F = new FakeTools(t);
            if (!fresh) File.WriteAllText(Config, Mine);
            Session = new EditorSession(HeadlessUi.Settings(t)) { PlayPatience = 1200, Packers = F.Tools };
            Session.Settings.Build.Mods[FakeTools.Addon] = F.Mod;
            Session.Settings.Author = "DiGii";
            Session.Terrain = new LoadedTerrain(LayerWriterTests.World(t), null, new ProjectDrive(F.Drive), []);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(15);
        }

        public const string Mine = """
            class CfgWorlds
            {
                class Stratis;
                class yard: Stratis
                {
                    description = "My yard";
                    author = "Somebody";
                    worldName = "z\t\addons\yard\yard.wrp";
                    latitude = -36.1;
                    longitude = 26.1;
                    pictureMap = "z\t\addons\yard\data\map_ca.paa";
                    loadingTexts[] = { "a", "b", "c" };
                };
            };
            class CfgWorldList { class yard {}; };
            """;

        public FakeTools F { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public string Config => Path.Combine(F.Source, "config.cpp");
        public string Wrp => Path.Combine(F.Source, "yard.wrp");
        public T Find<T>() where T : Avalonia.Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public bool Shows<T>() where T : Avalonia.Visual => Window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible);
        public BuildViewModel Panel => (BuildViewModel)Find<BuildView>().DataContext!;
        public BuildSetupViewModel Setup => (BuildSetupViewModel)Find<BuildSetupView>().DataContext!;
        public BuildRun Run => Session.CurrentBuild!;
        public string Heads => string.Join(" | ", Run.Messages.Select(m => $"{m.Level}: {m.Head} ({m.Text})")) + " || " + string.Join("\n", Run.Log.TakeLast(20));

        public void Key(PhysicalKey key)
        {
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }

        public async Task Done()
        {
            await HeadlessUi.Until(() => !Session.IsBuilding);
            HeadlessUi.Pump(5);
        }

        /// <summary>Ends a test: nothing asks any more.</summary>
        public void Close()
        {
            Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Window.Close();
        }
    }

    [Fact]
    public Task A_new_terrain_is_packed_with_all_it_needs_and_again_only_with_what_changed() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        // The first time its settings come up and nothing happens yet.
        Assert.False(d.Shows<BuildSetupView>());
        d.Key(PhysicalKey.F8);
        HeadlessUi.Pump(5);
        Assert.False(d.Session.IsBuilding);
        Assert.Empty(d.Session.Builds);
        Assert.True(d.Shows<BuildSetupView>() && d.Setup.IsFirstBuild);
        EditorWindowTests.Shot(d.Window, "build-first.png");
        d.Key(PhysicalKey.F8);
        Assert.True(d.Session.IsBuilding);
        HeadlessUi.Pump(3);
        Assert.False(d.Setup.IsFirstBuild);
        Assert.False(d.Model.PackCommand.CanExecute(null));
        HeadlessUi.Pump(3);
        Assert.True(d.Shows<BuildView>() && d.Shows<BuildSetupView>());
        Assert.False(d.Setup.IsIdle);
        await d.Done();

        Assert.True(d.Run.Success, d.Heads);
        Assert.StartsWith("Packed yard.pbo, 0.0 MB", d.Panel.SayText);
        Assert.Equal([true, true, true, true, true, false], d.Run.Steps.Select(s => s.IsDone));
        Assert.Equal("Start Arma 3 (not asked for)", d.Run.Steps[5].Name);
        Assert.True(File.Exists(d.F.Pbo) && File.Exists(d.Wrp));
        Assert.Contains("author = \"DiGii\"", File.ReadAllText(d.Config));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(d.F.Source, "data", "layers"), "*.rvmat"));
        Assert.True(File.Exists(Path.Combine(d.F.Source, "data", "picturemap_ca.paa")));
        Assert.Contains(d.Run.Messages, m => m.Head.StartsWith("Ground written"));
        Assert.Contains(d.Run.Messages, m => m.Head.EndsWith("files for the game were written"));
        Assert.Contains(d.Run.Log, l => l.Contains("scanning files"));
        Assert.Equal("written by the editor", d.Setup.ConfigText);
        EditorWindowTests.Shot(d.Window, "build-done.png");

        // Again: nothing of it is written a second time.
        var (wrp, config) = (File.GetLastWriteTimeUtc(d.Wrp), File.GetLastWriteTimeUtc(d.Config));
        d.Key(PhysicalKey.F8);
        await d.Done();
        Assert.True(d.Run.Success, d.Heads);
        Assert.Equal((wrp, config), (File.GetLastWriteTimeUtc(d.Wrp), File.GetLastWriteTimeUtc(d.Config)));
        Assert.DoesNotContain(d.Run.Messages, m => m.Head.Contains("written"));
        Assert.Equal(0, d.Dialogs.Chosen);

        // The builds are kept for the terrain.
        d.Session.Terrain = new LoadedTerrain(LayerWriterTests.World(t), null, new ProjectDrive(d.F.Drive), []);
        Assert.Equal(2, d.Session.Builds.Count);
        Assert.True(d.Panel.Run is { IsGood: true });
        d.Panel.FullLogCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.Contains(d.Panel.Log!, l => l.Contains("scanning files"));
        EditorWindowTests.Shot(d.Window, "build-log.png");
        d.Close();
    });

    [Fact]
    public Task A_failure_says_why_and_a_running_build_can_be_stopped() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, fresh: false);
        Directory.CreateDirectory(Path.GetDirectoryName(d.F.Pbo)!);
        File.WriteAllText(d.F.Pbo, "the last one");
        d.F.Pack("""
            echo \z\t\addons\yard\yard.wrp DeWrp:Generic Error>> "%~2\..\..\..\..\temp\yard.packing.log"
            exit /b 1
            """);
        await d.Session.BuildAsync(BuildWish.Pack);
        HeadlessUi.Pump(5);
        Assert.False(d.Run.Success);
        Assert.Equal("Not packed", d.Panel.SayText);
        Assert.True(d.Panel.SayIsBad && d.Panel.CanTryAgain);
        Assert.Equal("pboProject cannot open the WRP", d.Run.Messages[0].Head);
        Assert.Contains(d.Run.Messages, m => m.Head == "The last packed file is still there");
        Assert.Equal("the last one", File.ReadAllText(d.F.Pbo));
        Assert.Equal(Desk.Mine, File.ReadAllText(d.Config));
        Assert.False(File.Exists(Path.Combine(d.F.Source, "names.hpp"))); // with a config.cpp of the owner's nothing is put beside it
        Assert.Equal("yours, stays as it is", d.Setup.ConfigText);
        EditorWindowTests.Shot(d.Window, "build-failed.png");

        // With HEMTT instead, by the button of the message.
        var offer = d.Run.Messages.FirstOrDefault(m => m.Action == BuildAction.PackWithHemtt);
        Assert.NotNull(offer);
        await d.Panel.ActCommand.ExecuteAsync(offer);
        Assert.True(d.Run.Success, d.Heads);
        Assert.Equal(1, d.Setup.Packer);
        Assert.Equal("hemtt", File.ReadAllText(d.F.Pbo).Trim());

        // Stopped while it packs, by closing the window; the packed file stays.
        d.Setup.Packer = 0;
        d.F.Pack("ping -n 30 127.0.0.1 > nul");
        var running = d.Session.BuildAsync(BuildWish.Pack);
        await HeadlessUi.Until(() => d.Run[BuildStepKind.Pack].IsRunning);
        HeadlessUi.Pump(5);
        Assert.Equal("Pack…", d.Panel.SayText);
        Assert.True(d.Panel.CanStop);
        EditorWindowTests.Shot(d.Window, "build-running.png");
        d.Dialogs.ConfirmAnswers.Enqueue(false);
        d.Window.Close();
        HeadlessUi.Pump(3);
        Assert.True(d.Window.IsVisible && d.Session.IsBuilding);
        d.Dialogs.ConfirmAnswers.Enqueue(true);
        d.Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        d.Window.Close();
        await running;
        Assert.Equal("Stopped", d.Run.Said);
        Assert.Equal("hemtt", File.ReadAllText(d.F.Pbo).Trim());
        await HeadlessUi.Until(() => !d.Window.IsVisible);
        Assert.Equal(Desk.Mine, File.ReadAllText(d.Config));
    });

    [Fact]
    public Task Roads_drawn_here_are_packed_and_those_of_another_program_asked_about() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var shape = Path.Combine(d.F.Source, "data", "roads", "roads.shp");
        d.Session.RoadTool = RoadTool.Draw;
        d.Session.AddRoad([new(200, 200), new(500, 260), new(700, 200)]);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.True(d.Run.Success, d.Heads);
        Assert.Contains(d.Run.Messages, m => m.Head == "Roads written: 1");
        Assert.True(File.Exists(shape));
        Assert.Contains("class Road0003", File.ReadAllText(Path.Combine(d.F.Source, "data", "roads", "roadslib.cfg")));
        Assert.Contains(@"newRoadsShape = ""z\t\addons\yard\data\roads\roads.shp""", File.ReadAllText(d.Config));
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.DoesNotContain(d.Run.Messages, m => m.Head.StartsWith("Roads written"));

        // Terrain Builder wrote it meanwhile: it stays when the answer is no, and is kept when it is yes.
        File.WriteAllBytes(shape, [1, 2, 3]);
        d.Dialogs.Choices.Enqueue(false);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.Equal(3, new FileInfo(shape).Length);
        Assert.Contains(d.Run.Messages, m => m.Head == "roads.shp was packed as it was");
        d.Dialogs.Choices.Enqueue(true);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.True(new FileInfo(shape).Length > 100);
        Assert.Contains(d.Run.Messages, m => m.Head == "Roads written: 1");
        Assert.Contains(Directory.GetFiles(d.Session.BackupFolder, "*", SearchOption.AllDirectories), f => f.EndsWith(".shp") && new FileInfo(f).Length == 3);
        d.Close();

        // A config.cpp written by hand that names no roads is not changed, but said.
        using var t2 = new TempFolder();
        var e = new Desk(t2, fresh: false);
        e.Session.RoadTool = RoadTool.Draw;
        e.Session.AddRoad([new(200, 200), new(500, 260)]);
        Assert.NotNull(e.Session.RoadTypesProblem());
        await e.Session.BuildAsync(BuildWish.Pack);
        Assert.Contains(e.Run.Messages, m => m.Head.StartsWith("config.cpp names no roads"));
        Assert.Equal(Desk.Mine, File.ReadAllText(e.Config));
        e.Close();
    });

    [Fact]
    public Task Playing_starts_the_game_at_the_camera() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, fresh: false);
        await d.Session.BuildAsync(BuildWish.OnlyPlay);
        Assert.Equal("The terrain is not packed yet", d.Run.Messages[0].Head);

        d.Session.Shared.SceneCamera.Position = new Vector3(400, 60, 700);
        d.Session.Shared.SceneCamera.Yaw = MathF.PI / 2; // east
        d.Key(PhysicalKey.F5);
        await d.Done();
        Assert.True(d.Run.Success, d.Heads);
        Assert.Equal("Arma 3 started at the camera", d.Run.Messages[0].Head);
        Assert.Contains("400, 700, looking east, at 09:00", d.Run.Messages[0].Text);
        Assert.EndsWith("Arma 3 is running", d.Run.Said);
        var played = File.ReadAllText(Path.Combine(d.F.Work, "played.txt"));
        Assert.Contains(d.F.Mod, played);
        Assert.Contains("yard", played);

        d.Setup.Start = 1;
        d.Setup.Time = "1830";
        Assert.Equal("18:30", d.Setup.Time);
        d.Setup.Time = "late";
        Assert.Equal("18:30", d.Setup.Time);
        await d.Session.BuildAsync(BuildWish.OnlyPlay);
        Assert.Equal("Arma 3 started in Eden", d.Run.Messages[0].Head);
        Assert.Contains("mission.sqm", File.ReadAllText(Path.Combine(d.F.Work, "played.txt")));
        d.Close();
    });

    [Fact]
    public Task A_world_file_of_another_program_is_asked_about() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, fresh: false);
        File.WriteAllText(d.Wrp, "from Terrain Builder");
        d.Dialogs.Choices.Enqueue(null);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.Equal("Stopped", d.Run.Said);
        d.Dialogs.Choices.Enqueue(false);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.True(d.Run.Success, d.Heads);
        Assert.Equal("from Terrain Builder", File.ReadAllText(d.Wrp));
        Assert.Contains(d.Run.Messages, m => m.Head == "yard.wrp was packed as it was");
        d.Dialogs.Choices.Enqueue(true);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.True(new FileInfo(d.Wrp).Length > 1000);
        Assert.Equal(3, d.Dialogs.Chosen);
        await d.Session.BuildAsync(BuildWish.Pack);
        Assert.Equal(3, d.Dialogs.Chosen); // it is the editor's own now
        d.Close();
    });

    [Fact]
    public Task The_settings_window_writes_the_files_of_a_new_terrain() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        Assert.True(d.Session.CanMoveTerrain);
        d.Dialogs.OnTerrainSettings = async form =>
        {
            var w = new TerrainSettingsWindow { DataContext = form };
            w.Show();
            await form.Ready;
            HeadlessUi.Pump(5);
            Assert.True(form.IsOurs && form.CanMove);
            Assert.Equal("Write files", form.OkText);
            Assert.Equal(("yard", "DiGii"), (form.TitleText, form.Author));
            form.ShortName = "my yard";
            Assert.True(form.HasProblem);
            Assert.False(form.OkCommand.CanExecute(null));
            form.ShortName = "Skaros";
            form.Folder = "z/t/addons/skaros";
            Assert.False(form.HasProblem);
            Assert.Equal("Skaros", form.TitleText);
            form.TitleText = "Skaros Island";
            form.BaseIndex = 3; // Tanoa: its place and time come along
            Assert.Equal("-17.698", form.Latitude);
            form.Latitude = "36,4";
            form.Longitude = "400";
            Assert.Equal(("36.4", "178.783"), (form.Latitude, form.Longitude));
            form.StartDate = "24.6.2034";
            Assert.Equal("24 June 2034", form.StartDate);
            form.Loading = "One\nTwo";
            Assert.Contains("class Skaros: Tanoa", form.Text);
            EditorWindowTests.Shot(w, "settings-new.png");
            form.Selected = form.Files.Single(f => f.Name.EndsWith("picturemap_ca.paa"));
            await HeadlessUi.Until(() => form.HasPicture);
            EditorWindowTests.Shot(w, "settings-picture.png");
            await form.OkCommand.ExecuteAsync(null);
            Assert.False(w.IsVisible);
        };
        await d.Session.AskTerrainSettingsAsync();
        var folder = Path.Combine(d.F.Drive, @"z\t\addons\skaros");
        var text = File.ReadAllText(Path.Combine(folder, "config.cpp"));
        Assert.Contains("description = \"Skaros Island\"", text);
        Assert.Contains("loadingTexts[] = { \"One\", \"Two\" }", text);
        Assert.Contains(@"worldName = ""z\t\addons\skaros\Skaros.wrp""", text);
        Assert.Equal(("Skaros", @"z\t\addons\skaros"), (d.Session.Terrain!.World.Name, d.Session.Terrain.World.AddonPath));
        Assert.False(d.Session.CanMoveTerrain);
        Assert.True(d.Session.IsDirty);
        Assert.Equal(d.F.Mod, d.Session.ModFolder);

        // The settings are part of the project.
        var file = t.File("s.dtsproj");
        ProjectFile.Save(file, d.Session.Terrain.World, d.F.Drive);
        Assert.Equal(d.Session.GameSettings, ProjectFile.Load(file).World.Game);
        Assert.Equal("Skaros Island", d.Session.GameSettings.Title);
        d.Close();
    });

    [Fact]
    public Task A_config_of_the_owners_is_only_shown() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t, fresh: false);
        d.Dialogs.OnTerrainSettings = async form =>
        {
            var w = new TerrainSettingsWindow { DataContext = form };
            w.Show();
            await form.Ready;
            Assert.True(form.IsYours);
            Assert.Equal(("My yard", "Somebody", "yard", "As on Stratis"), (form.OwnTitle, form.OwnAuthor, form.OwnName, form.OwnBase));
            Assert.Equal("36.1000° N, 26.1000° E", form.OwnPosition);
            Assert.Equal((@"data\map_ca.paa", "none", "3 texts"), (form.OwnMap, form.OwnMenu, form.OwnTexts));
            Assert.Equal("Close", form.OkText);
            Assert.Equal("yours, stays as it is", form.Files[0].StateText);
            Assert.Equal("as on Stratis", form.OwnOutside);
            EditorWindowTests.Shot(w, "settings-own.png");
            await form.OkCommand.ExecuteAsync(null);
        };
        await d.Session.AskTerrainSettingsAsync();
        Assert.Equal(Desk.Mine, File.ReadAllText(d.Config));
        Assert.Single(Directory.GetFiles(d.F.Source));
        Assert.False(d.Session.IsDirty);
        d.Close();
    });

    /// <summary>The owner's terrain with the Build panels and its settings, to look at. Nothing is built, its files are only read. Runs only when DTS_TEST_SHOTS names a folder.</summary>
    [Fact]
    public Task Meravos_ready_to_pack() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        var model = new MainWindowViewModel(s, dialogs);
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = model };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        s.Shared.Start(null);
        await HeadlessUi.Until(() => s.Shared.Scene is not null);
        model.Factory.ShowPanel("Build");
        HeadlessUi.Pump(5);
        await HeadlessUi.Until(() => s.Packers is not null);
        var setup = (BuildSetupViewModel)window.GetVisualDescendants().OfType<BuildSetupView>().First(v => v.IsEffectivelyVisible).DataContext!;
        await HeadlessUi.Until(() => setup.Mods.Count > 0);
        EditorWindowTests.Shot(window, "meravos-build.png");
        Assert.Equal("yours, stays as it is", setup.ConfigText);
        Assert.False(s.CanMoveTerrain);
        Assert.EndsWith("@Meravos", setup.ModText);

        for (int i = 0; i < 3; i++) { Assert.NotNull(s.Shared.Shoot(64, 32)); s.Shared.Scene!.Objects.Models.LoadWanted(); }
        PngWriter.WriteRgba(Path.Combine(folder!, "meravos-menu.png"), s.Shared.Shoot(GamePictures.MenuWidth, GamePictures.MenuHeight)!, GamePictures.MenuWidth, GamePictures.MenuHeight);
        dialogs.OnTerrainSettings = async form =>
        {
            var w = new TerrainSettingsWindow { DataContext = form };
            w.Show();
            await form.Ready;
            HeadlessUi.Pump(10);
            Assert.True(form.IsYours);
            EditorWindowTests.Shot(w, "meravos-settings.png");
            form.Selected = form.Files.First(f => f.Name.EndsWith("picturemap_ca.paa"));
            HeadlessUi.Pump(30);
            EditorWindowTests.Shot(w, "meravos-settings-map.png");
            w.Close();
        };
        await s.AskTerrainSettingsAsync();
        Assert.False(s.IsDirty);
        window.Close();
    });
}
