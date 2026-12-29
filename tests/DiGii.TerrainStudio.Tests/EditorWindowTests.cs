using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Project;
using Xunit;

[assembly: AssemblyFixture(typeof(DiGii.TerrainStudio.Tests.AppBeforeTests))]

namespace DiGii.TerrainStudio.Tests;

/// <summary>
/// Starts the app before the first test. Avalonia belongs to the thread that touches it first, and tests run side by side: one without
/// windows could otherwise make its own thread the one of the app, or of the icons, and those with windows would fail.
/// </summary>
public sealed class AppBeforeTests : IAsyncLifetime
{
    public async ValueTask InitializeAsync() => await HeadlessUi.Run(() =>
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (var type in typeof(App.App).Assembly.GetTypes())
            if (!type.ContainsGenericParameters && type.GetFields(all).Any(f => typeof(AvaloniaObject).IsAssignableFrom(f.FieldType)))
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
    });

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>The editor app without a screen: Skia drawing, input simulated. One per test run.</summary>
public static class HeadlessUi
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessUi), AvaloniaTestIsolationLevel.PerAssembly));

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action action) => Session.Value.Dispatch(action, CancellationToken.None);

    public static Task Run(Func<Task> action) => Session.Value.Dispatch(async () => { await action(); return true; }, CancellationToken.None);

    public static void Pump(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(10);
        }
        CutTexts.Look();
    }

    /// <summary>Waits on the UI thread, still running its jobs, until a condition holds.</summary>
    public static async Task Until(Func<bool> condition, int seconds = 60)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > end) throw new TimeoutException("Waited too long.");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Settings of a test: never the owner's real ones.</summary>
    public static AppSettings Settings(TempFolder t) => new()
    {
        FilePath = t.File("settings.json"),
        RecipesGiven = 1,
        ProjectDrive = Directory.Exists(@"E:\PDrive\a3") ? @"E:\PDrive" : null,
        AddonPrefix = @"z\test\addons",
    };
}

/// <summary>Answers open and save dialogs with prepared paths.</summary>
public sealed class FakeDialogs : IFileDialogs
{
    public Queue<string?> Answers { get; } = new();
    public Task<string?> OpenFileAsync(string title, string filterName, IReadOnlyList<string> patterns) => Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);
    /// <summary>Files to open at once: those of one queued answer, separated by |.</summary>
    public Task<IReadOnlyList<string>> OpenFilesAsync(string title, string filterName, IReadOnlyList<string> patterns) =>
        Task.FromResult<IReadOnlyList<string>>(Answers.Count > 0 && Answers.Dequeue() is { } files ? files.Split('|') : []);
    public Task<string?> SaveFileAsync(string title, string suggestedPath, string filterName, string pattern) => Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);

    /// <summary>Answers to "save the changes?"; Cancel when none is queued. Each question asked is counted.</summary>
    public Queue<SaveChoice> SaveAnswers { get; } = new();
    public int SaveQuestions { get; private set; }
    public Task<SaveChoice> AskSaveChangesAsync(string terrainName)
    {
        SaveQuestions++;
        return Task.FromResult(SaveAnswers.Count > 0 ? SaveAnswers.Dequeue() : SaveChoice.Cancel);
    }

    public Queue<string?> TextAnswers { get; } = new();
    public Task<string?> AskTextAsync(string title, string label, string initial) => Task.FromResult(TextAnswers.Count > 0 ? TextAnswers.Dequeue() : null);

    public Queue<bool> ConfirmAnswers { get; } = new();
    /// <summary>The last question asked that way.</summary>
    public string Confirmed { get; private set; } = "";
    public Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        Confirmed = message;
        return Task.FromResult(ConfirmAnswers.Count > 0 && ConfirmAnswers.Dequeue());
    }

    /// <summary>Answers to questions with two ways to go on; cancelled when none is queued.</summary>
    public Queue<bool?> Choices { get; } = new();
    public int Chosen { get; private set; }
    public Task<bool?> ChooseAsync(string title, string message, string yes, string no)
    {
        Chosen++;
        Confirmed = message;
        return Task.FromResult(Choices.Count > 0 ? Choices.Dequeue() : null);
    }

    /// <summary>The form the "New terrain" window was asked to show.</summary>
    public NewTerrainViewModel? Described { get; private set; }
    public Task NewTerrainAsync(NewTerrainViewModel form) { Described = form; return Task.CompletedTask; }
    /// <summary>What a test does in the window that replaces objects.</summary>
    public Action<ReplaceViewModel>? OnReplace { get; set; }
    public Task ReplaceAsync(ReplaceViewModel form) { OnReplace?.Invoke(form); return Task.CompletedTask; }
    /// <summary>What a test does in the window that adds or changes a ground surface.</summary>
    public Action<SurfaceFormViewModel>? OnSurface { get; set; }
    public Task SurfaceAsync(SurfaceFormViewModel form) { OnSurface?.Invoke(form); return Task.CompletedTask; }
    /// <summary>What a test does in the window that makes a ground material.</summary>
    public Func<MaterialFormViewModel, Task>? OnMaterial { get; set; }
    public Task MaterialAsync(MaterialFormViewModel form) => OnMaterial?.Invoke(form) ?? Task.CompletedTask;
    /// <summary>What a test does in the window with the mixes and plants.</summary>
    public Action<PlantsWindowViewModel>? OnPlants { get; set; }
    public Task PlantsAsync(PlantsWindowViewModel form) { OnPlants?.Invoke(form); return Task.CompletedTask; }
    public Action<RoadTypeFormViewModel>? OnRoadType;
    public Task RoadTypeAsync(RoadTypeFormViewModel form) { OnRoadType?.Invoke(form); return Task.CompletedTask; }
    /// <summary>What a test does in the windows with the compositions, the mods to add and the mods in use.</summary>
    public Func<CompositionsViewModel, Task>? OnCompositions { get; set; }
    public Task CompositionsAsync(CompositionsViewModel form) => OnCompositions?.Invoke(form) ?? Task.CompletedTask;
    public Func<UnpackViewModel, Task>? OnUnpack { get; set; }
    public Task UnpackAsync(UnpackViewModel form) => OnUnpack?.Invoke(form) ?? Task.CompletedTask;
    public Func<UsedContentViewModel, Task>? OnUsedContent { get; set; }
    public Task UsedContentAsync(UsedContentViewModel form) => OnUsedContent?.Invoke(form) ?? Task.CompletedTask;
    public Func<TerrainSettingsViewModel, Task>? OnTerrainSettings { get; set; }
    public Task TerrainSettingsAsync(TerrainSettingsViewModel form) => OnTerrainSettings?.Invoke(form) ?? Task.CompletedTask;
    public Func<SatelliteViewModel, Task>? OnSatellite { get; set; }
    public Task SatelliteAsync(SatelliteViewModel form) => OnSatellite?.Invoke(form) ?? Task.CompletedTask;
    public Func<GeneratorViewModel, Task>? OnGenerate { get; set; }
    public Func<CropViewModel, Task>? OnCrop { get; set; }
    public Task CropAsync(CropViewModel form) => OnCrop?.Invoke(form) ?? Task.CompletedTask;
    public Func<TerrainPictureViewModel, Task>? OnTerrainPicture { get; set; }
    public Task TerrainPictureAsync(TerrainPictureViewModel form) => OnTerrainPicture?.Invoke(form) ?? Task.CompletedTask;
    public Avalonia.PixelSize? PictureCopied { get; private set; }
    public Task CopyPictureAsync(Avalonia.Media.Imaging.Bitmap picture) { PictureCopied = picture.PixelSize; return Task.CompletedTask; }
    public Func<ShapesViewModel, Task>? OnShapes { get; set; }
    public Task ShapesAsync(ShapesViewModel form) => OnShapes?.Invoke(form) ?? Task.CompletedTask;
    public Task GenerateAsync(GeneratorViewModel form) => OnGenerate?.Invoke(form) ?? Task.CompletedTask;
    public Task<string?> OpenFolderAsync(string title) => Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : null);
    /// <summary>The settings the window was asked to show.</summary>
    public SettingsViewModel? SettingsShown { get; private set; }
    public void ShowSettings(SettingsViewModel form) => SettingsShown = form;
    public Func<FirstStartViewModel, Task>? OnFirstStart { get; set; }
    public Task FirstStartAsync(FirstStartViewModel form) => OnFirstStart?.Invoke(form) ?? Task.CompletedTask;
    /// <summary>The manual as it was asked for last.</summary>
    public GuideViewModel? GuideShown { get; private set; }
    public void ShowGuide(GuideViewModel form) => GuideShown = form;
    public AboutViewModel? AboutShown { get; private set; }
    public Task AboutAsync(AboutViewModel form) { AboutShown = form; return Task.CompletedTask; }
    public string? Copied { get; private set; }
    public Task CopyTextAsync(string text) { Copied = text; return Task.CompletedTask; }
    public string? PageOpened { get; private set; }
    public void OpenPage(string address) => PageOpened = address;
    public string? FolderShown { get; private set; }
    public void ShowFolder(string file) => FolderShown = file;
}

/// <summary>
/// The whole editor window, drawn off-screen. Guards the first bug a user hit (the mouse went to the
/// panel behind the 3D view) and the new-terrain flow of the start page.
/// </summary>
public class EditorWindowTests
{
    [Fact]
    public Task MouseAndKeysReachTheSceneView() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(new EditorSession(HeadlessUi.Settings(t)), window);
        window.Show();
        // The editor part shows once a terrain is open; for input it is enough to show it now.
        ShowEditorWithoutTerrain(window);
        HeadlessUi.Pump(20);

        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        Assert.True(viewport.Bounds.Width > 400 && viewport.Bounds.Height > 300, $"scene view is {viewport.Bounds.Size}");

        // Away from the middle, where the "no terrain" box sits, and at the middle itself.
        foreach (var (fx, fy) in new[] { (0.25, 0.75), (0.5, 0.5) })
        {
            var at = viewport.TranslatePoint(new Point(viewport.Bounds.Width * fx, viewport.Bounds.Height * fy), window)!.Value;
            Assert.Same(viewport, window.InputHitTest(at));
        }

        var point = viewport.TranslatePoint(new Point(viewport.Bounds.Width * 0.25, viewport.Bounds.Height * 0.75), window)!.Value;
        float yaw = viewport.Camera.Yaw;
        window.MouseDown(point, MouseButton.Right);
        HeadlessUi.Pump(2);
        window.MouseMove(point + new Point(120, 0));
        HeadlessUi.Pump(2);
        Assert.NotEqual(yaw, viewport.Camera.Yaw);
        Assert.True(viewport.IsFocused, "the scene view takes the keyboard when clicked");

        window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.Contains(PhysicalKey.W, viewport.HeldKeys);
        window.KeyReleaseQwerty(PhysicalKey.W, RawInputModifiers.None);
        window.MouseUp(point + new Point(120, 0), MouseButton.Right);
        HeadlessUi.Pump(2);
        Assert.Empty(viewport.HeldKeys);
        window.Close();
    });

    /// <summary>Hides the start page and shows the dock, as an open terrain would.</summary>
    private static void ShowEditorWithoutTerrain(MainWindow window)
    {
        var start = window.GetVisualDescendants().OfType<StartView>().Single();
        start.IsVisible = false;
        var dock = window.GetVisualDescendants().OfType<Dock.Avalonia.Controls.DockControl>().Single();
        dock.IsVisible = true;
    }

    [Fact]
    public Task NewTerrainFromTheStartPage() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var dialogs = new FakeDialogs();
        var session = new EditorSession(HeadlessUi.Settings(t));
        var window = new MainWindow { Width = 1600, Height = 940 };
        var model = new MainWindowViewModel(session, dialogs);
        window.DataContext = model;
        window.Show();
        HeadlessUi.Pump(10);

        Assert.True(model.ShowStart);
        var form = model.Start.NewTerrain;
        Assert.Equal(@"z\test\addons\newterrain", form.AddonPath);
        Assert.DoesNotContain(form.Problems, p => p.IsError);
        Assert.Equal("22 × 22 tiles, one marked", form.TilesText);
        Shot(window, "start-page.png");

        // A bad name is explained and blocks Create; the folder follows the name.
        form.Name = "3 islands";
        Assert.False(form.CanCreate);
        Assert.Contains(form.Problems, p => p.IsError && p.Message.Contains("name"));
        form.Name = "Testland";
        Assert.Equal(@"z\test\addons\testland", form.AddonPath);
        form.ProjectFile = t.File(@"Testland\Testland.dtsproj");

        // 5.12 km flat at 10 m.
        form.ApplyPresetCommand.Execute(form.Presets[0]);
        Assert.Equal((1024, 5.0, 128), (form.GridSize, form.CellSize, form.LandRange!.Cells));
        Assert.True(form.CanCreate, string.Join(" | ", form.Problems.Select(p => p.Message)));
        await form.CreateCommand.ExecuteAsync(null);
        await HeadlessUi.Until(() => session.Terrain is not null && !session.IsLoading);
        HeadlessUi.Pump(5);
        Assert.True(model.ShowEditor);
        Assert.True(File.Exists(form.ProjectFile));
        Assert.Equal(10, session.Terrain!.World.Heights.MaxHeight);
        Assert.Equal("Testland — DiGii Terrain Studio", session.Title);
        Assert.Single(session.Settings.Recent);
        Assert.NotNull(session.Settings.Recent[0].Thumbnail);

        // File > New terrain opens the window that describes it.
        model.NewTerrainCommand.Execute(null);
        Assert.Same(form, dialogs.Described);
        Assert.False(model.ShowStart);

        // The list of terrains over an open one, and a new terrain from there: a 16-bit PNG, black -20 m and white 300 m.
        model.ShowTerrainsCommand.Execute(null);
        Assert.True(model.ShowStart && model.CanGoBack);
        var png = t.File("hills.png");
        var values = new ushort[257 * 257];
        for (int k = 0; k < values.Length; k++) values[k] = (ushort)(k % 257 * 65535 / 256); // black to white, west to east
        PngWriter.WriteGray16(png, values, 257, 257);
        await form.LoadHeightFileAsync(png);
        Assert.True(form.NeedsRange);
        form.Lowest = -20;
        form.Highest = 300;
        form.Name = "Hills";
        form.ProjectFile = t.File(@"Hills\Hills.dtsproj");
        Assert.True(form.CanCreate, string.Join(" | ", form.Problems.Select(p => p.Message)));
        await form.CreateCommand.ExecuteAsync(null);
        await HeadlessUi.Until(() => session.Terrain?.World.Name == "Hills" && !session.IsLoading);
        Assert.Equal(-20, session.Terrain!.World.Heights.MinHeight, 2);
        Assert.Equal(300, session.Terrain.World.Heights.MaxHeight, 2);
        Assert.False(model.ShowStart);

        // Saved, closed and opened again from the recent list.
        model.CloseTerrainCommand.Execute(null);
        Assert.True(model.ShowStart);
        Assert.Equal(2, model.Start.Recent.Count);
        Shot(window, "start-page-recent.png");
        await model.Start.OpenRecentCommand.ExecuteAsync(model.Start.Recent[1]);
        await HeadlessUi.Until(() => session.Terrain is not null && !session.IsLoading);
        Assert.Equal("Testland", session.Terrain!.World.Name);
        Assert.Equal(form.ProjectFile.Replace("Hills", "Testland"), session.ProjectPath);

        // Save as asks for a path.
        dialogs.Answers.Enqueue(t.File("copy.dtsproj"));
        await model.SaveAsCommand.ExecuteAsync(null);
        Assert.True(File.Exists(t.File("copy.dtsproj")));
        Assert.Equal(t.File("copy.dtsproj"), session.ProjectPath);
        window.Close();
    });

    [Fact]
    public Task The_new_terrain_window_shows_what_fits_and_closes_when_the_terrain_is_made() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = new EditorSession(HeadlessUi.Settings(t));
        var form = new NewTerrainViewModel(session, null);
        var w = new NewTerrainWindow { DataContext = form };
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        w.Show();
        HeadlessUi.Pump(5);

        // Typed in the field: Enter applies it, and the field shows the size that is possible.
        var size = w.GetVisualDescendants().OfType<NumberField>().First(f => f.Text == "10240");
        var box = size.GetVisualDescendants().OfType<Avalonia.Controls.TextBox>().Single();
        box.Focus();
        box.SelectAll();
        w.KeyTextInput("7000");
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        Assert.Equal(7040, form.TerrainSize);
        Assert.Equal("7040", size.Text);
        Assert.Equal("7040", box.Text);

        // A letter in it changes nothing.
        box.SelectAll();
        w.KeyTextInput("x");
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        HeadlessUi.Pump(3);
        Assert.Equal(7040, form.TerrainSize);
        Assert.Equal("7040", box.Text);

        // The map follows a heightmap.
        await HeadlessUi.Until(() => form.Preview is not null);
        var png = t.File("hills.png");
        var values = new ushort[257 * 257];
        for (int k = 0; k < values.Length; k++) values[k] = (ushort)(k % 257 * 65535 / 256);
        PngWriter.WriteGray16(png, values, 257, 257);
        var before = form.Preview;
        await form.LoadHeightFileAsync(png);
        form.LowestInput = "-40";
        Assert.Equal(-40, form.Lowest);
        await HeadlessUi.Until(() => form.Preview is not null && form.Preview != before);
        HeadlessUi.Pump(5);
        Shot(w, "new-terrain.png");

        form.Name = "Ramp";
        form.ProjectFile = t.File(@"Ramp\Ramp.dtsproj");
        Assert.True(form.CanCreate, string.Join(" | ", form.Problems.Select(p => p.Message)));
        await form.CreateCommand.ExecuteAsync(null);
        await HeadlessUi.Until(() => closed);
        Assert.Equal("Ramp", session.Terrain!.World.Name);
    });

    [Fact]
    public Task The_start_list_finds_forgets_and_still_reads_old_entries() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var settings = HeadlessUi.Settings(t);
        string Make(string name) { var f = t.File(name); File.WriteAllText(f, ""); return f; }
        settings.Recent.Add(new RecentTerrain(Make("isle.dtsproj"), "Isle", "", DateTime.Now, null)
            { SizeMeters = 8192, Objects = 163953, HeightGrid = 2048, HeightCell = 4, Lowest = -12.5f, Highest = 220, Tiles = 18, Layers = 4, Libraries = 2 });
        settings.Recent.Add(new RecentTerrain(Make("Coast.wrp"), "Coast", "10.24 km · 204,311 objects · 22 Dec", DateTime.Today.AddDays(-1).AddHours(9), null));
        var dialogs = new FakeDialogs();
        var start = new StartViewModel(new EditorSession(settings), dialogs);
        Assert.Equal(new[] { "Isle", "Coast.wrp" }, start.Shown.Select(r => r.Name));
        Assert.Equal(new[] { "8.192 km", "10.24 km" }, start.Shown.Select(r => r.SizeText));
        Assert.Equal(new[] { "163,953", "204,311" }, start.Shown.Select(r => r.ObjectsText));
        Assert.Equal(new[] { "Terrain Studio project", "WRP" }, start.Shown.Select(r => r.Kind));
        Assert.Equal("Yesterday, 09:00", start.Shown[1].OpenedText);
        Assert.Equal("Isle", start.Selected!.Name);
        Assert.Contains(start.Selected.Facts, f => f is { Label: "Lowest, highest", Value: "−12.5 to 220.0 m" });

        start.Search = "coast";
        Assert.Equal("Coast.wrp", start.Selected!.Name);
        start.ShowFolderCommand.Execute(null);
        Assert.Equal(t.File("Coast.wrp"), dialogs.FolderShown);
        start.ForgetCommand.Execute(null);
        start.Search = "";
        Assert.Equal("Isle", Assert.Single(start.Shown).Name);
        Assert.True(File.Exists(t.File("Coast.wrp")));
        Assert.Single(AppSettings.Load(settings.FilePath).Recent);
    });

    [Fact]
    public Task Any_size_can_be_typed_and_the_grid_keeps_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var form = new NewTerrainViewModel(new EditorSession(HeadlessUi.Settings(t)), null);

        form.TerrainSize = 7000;
        Assert.Equal((1024, 6.875, 7040.0), (form.GridSize, form.CellSize, form.TerrainSize));
        Assert.Contains("7,040", form.SizeNote);

        form.GridSize = 2048; // finer heights over the same ground
        Assert.Equal((3.4375, 7040.0), (form.CellSize, form.TerrainSize));
        Assert.Equal("", form.SizeNote);
        // 256 cells would be 27.5 m, half a pixel off at 1 m per pixel: 128 cells of 55 m work.
        Assert.Equal(128, form.LandRange!.Cells);
        Assert.DoesNotContain(form.Problems, p => p.IsError);

        form.CellSize = 7.5;  // a cell typed by hand sets the size
        Assert.Equal(15360, form.TerrainSize);
        Assert.Equal(256, form.LandRange!.Cells); // GameRealisticMap's rule: 60 m

        // Arma's own map sizes take that map's layout, and every preset is a valid mapframe.
        var altis = form.Presets.Single(p => p.Meters == 30720);
        form.ApplyPresetCommand.Execute(altis);
        Assert.Equal((4096, 7.5, 1024), (form.GridSize, form.CellSize, form.LandRange!.Cells));
        Assert.True(altis.IsActive);
        foreach (var p in form.Presets)
            Assert.DoesNotContain(p.Frame.Check(), x => x.IsError);
    });

    [Fact]
    public Task A_Terrain_Builder_heightmap_sets_the_mapframe() => HeadlessUi.Run(async () =>
    {
        string asc = OwnTerrain.Export(@"elevation.asc");
        if (!File.Exists(asc)) Assert.Skip("The Meravos heightmap is not on this machine.");
        using var t = new TempFolder();
        var form = new NewTerrainViewModel(new EditorSession(HeadlessUi.Settings(t)), null);
        form.ApplyPresetCommand.Execute(form.Presets[0]);
        await form.LoadHeightFileAsync(asc);
        Assert.Equal((2048, 5.0, 256, 200000.0), (form.GridSize, form.CellSize, form.LandRange!.Cells, form.Easting));
        Assert.False(form.NeedsRange);
        Assert.Contains("taken from the file", form.HeightFileInfo);
        Assert.DoesNotContain(form.Problems, p => p.IsError);
    });

    /// <summary>Pictures of the window for a person to look at, when DTS_TEST_SHOTS names a folder.</summary>
    [Fact]
    public Task ImportTerrainBuilderProjectFromTheStartPage() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var tv4p = TerrainBuilderImportTests.MakeProject(t, out _);
        var dialogs = new FakeDialogs();
        var session = new EditorSession(HeadlessUi.Settings(t));
        var window = new MainWindow { Width = 1600, Height = 940 };
        var model = new MainWindowViewModel(session, dialogs);
        window.DataContext = model;
        window.Show();
        HeadlessUi.Pump(5);

        Assert.True(model.ImportTerrainBuilderCommand.CanExecute(null));
        dialogs.Answers.Enqueue(tv4p);
        await model.ImportTerrainBuilderCommand.ExecuteAsync(null);
        await HeadlessUi.Until(() => session.Terrain is not null && !session.IsLoading);
        HeadlessUi.Pump(5);
        Assert.True(model.ShowEditor);
        Assert.Null(session.ProjectPath); // imported, not saved yet
        Assert.Contains(session.Log, l => l.Text.Contains("only read"));

        // The hierarchy lists the layer, hidden as the project had it; ticking it shows it.
        var hierarchy = window.GetVisualDescendants().OfType<HierarchyView>().First().DataContext as HierarchyViewModel;
        Assert.NotNull(hierarchy);
        var layer = Assert.Single(hierarchy!.Nodes);
        Assert.True(layer.IsLayer);
        Assert.Equal(("houses", 1, false, true), (layer.Name, layer.Count, layer.Visible, layer.Locked));
        Assert.Single(layer.Children);
        layer.Visible = true;
        Assert.True(session.Terrain!.World.Layers[0].Visible);
        Shot(window, "imported-terrain-builder.png");

        // Saved as a project, it keeps the layer.
        dialogs.Answers.Enqueue(t.File("synth.dtsproj"));
        await model.SaveCommand.ExecuteAsync(null);
        var (saved, _) = ProjectFile.Load(t.File("synth.dtsproj"));
        Assert.Equal("houses", Assert.Single(saved.Layers).Name);
        Assert.True(saved.Layers[0].Visible);
        window.Close();
    });

    /// <summary>
    /// The window with the user's own terrain, for a person to compare with the approved mockup. Only when
    /// DTS_TEST_SHOTS names a folder; the model pictures are kept there for the next time.
    /// </summary>
    [Fact]
    public Task Meravos_as_the_user_sees_it() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var session = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var window = new MainWindow { Width = 1600, Height = 900 };
        var model = new MainWindowViewModel(session, new FakeDialogs());
        window.DataContext = model;
        window.Show();
        await session.OpenAsync(tv4p);
        await HeadlessUi.Until(() => session.Terrain is not null && !session.IsLoading);
        HeadlessUi.Pump(20);
        session.Thumbnails.Paused = false;
        var world = session.Terrain!.World;
        int house = world.Objects.FindIndex(o => !o.Deleted && world.Layers[o.Layer].Name.StartsWith("City_chora") && world.Models[o.ModelIndex].Name.Contains("house_big_01_v2", StringComparison.OrdinalIgnoreCase));
        session.Tool = EditTool.Move;
        session.Select([house]);
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        assets.SourceIndex = assets.Sources.ToList().FindIndex(l => l.Name == "chora");
        await HeadlessUi.Until(() => assets.Items.Take(24).All(i => i.HasThumbnail), 60);
        assets.Selected = assets.Items[1];
        session.Select([house]);
        var inspector = (InspectorViewModel)window.GetVisualDescendants().OfType<InspectorView>().First().DataContext!;
        await HeadlessUi.Until(() => inspector.HasPicture, 30);
        HeadlessUi.Pump(20);
        Shot(window, "meravos-inspector.png");

        session.ActiveLayer = world.Layers.FindIndex(l => l.Name.StartsWith("Vegetation_trees"));
        session.Tool = EditTool.Brush;
        assets.SourceIndex = assets.Sources.ToList().FindIndex(l => l.Name == "arma3");
        foreach (var i in Zones.ZoneRecipe.PineForest().Layers[0].Fill.Items) session.AddToBrush(i.Path, i.Name, null);
        await HeadlessUi.Until(() => assets.Items.Count(i => i.HasThumbnail) >= Math.Min(25, assets.Items.Count - 2), 40);
        HeadlessUi.Pump(20);
        Shot(window, "meravos-brush.png");

        model.ShowPanelCommand.Execute("Console");
        HeadlessUi.Pump(5);
        Shot(window, "meravos-console.png");
        model.ShowTerrainsCommand.Execute(null);
        HeadlessUi.Pump(5);
        Shot(window, "meravos-start.png");
        window.Close();
    });

    internal static void Shot(Avalonia.Controls.TopLevel window, string name)
    {
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder)) return;
        HeadlessUi.Pump(5);
        Directory.CreateDirectory(folder);
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
}
