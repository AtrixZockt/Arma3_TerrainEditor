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

public class GeneratorWindowTests
{
    private static T Named<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [Fact]
    public Task The_window_shows_six_terrains_and_the_chosen_one_in_large() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = new EditorSession(HeadlessUi.Settings(t));
        using var form = new GeneratorViewModel(session, Mapframe.Suggest(10240), fixedSize: false);
        var w = new GeneratorWindow { DataContext = form };
        bool closed = false;
        w.Closed += (_, _) => closed = true;
        w.Show();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await HeadlessUi.Until(() => form.Picture is not null);
        double first = clock.Elapsed.TotalSeconds;
        await HeadlessUi.Until(() => !form.IsWorking);
        TestContext.Current.TestOutputHelper?.WriteLine($"first picture after {first:0.0} s, all after {clock.Elapsed.TotalSeconds:0.0} s");
        HeadlessUi.Pump(5);
        Assert.Equal("", form.Problem);
        Assert.All(form.Suggestions, s => { Assert.NotNull(s.Picture); Assert.False(s.IsStale); });
        Assert.InRange(form.Facts!.Land, 0.35, 0.45);
        Assert.Equal("260 m", form.HighestText);
        EditorWindowTests.Shot(w, "generator-map.png");

        // Another of the six: the others need not be drawn again.
        var other = form.Suggestions[3];
        form.ChooseCommand.Execute(other);
        Assert.Equal(other.Seed, form.Settings.Seed);
        Assert.All(form.Suggestions, s => Assert.False(s.IsStale));
        Assert.Single(form.Suggestions, s => s.IsSelected);

        // Everything in view, and the picture from the side turned with the mouse.
        form.Airfield = form.Cliffs = form.Islets = true;
        form.Advanced = true;
        await HeadlessUi.Until(() => !form.IsWorking);
        Assert.False(form.IsRunwayMissing, form.RunwayText);
        EditorWindowTests.Shot(w, "generator-advanced.png");
        form.ShowCommand.Execute(GeneratorView.Slope);
        EditorWindowTests.Shot(w, "generator-slope.png");
        form.ShowCommand.Execute(GeneratorView.Side);
        await HeadlessUi.Until(() => form.Picture is { PixelSize.Width: < 900 });
        EditorWindowTests.Shot(w, "generator-side.png");
        var before = form.Picture;
        var at = Named<Border>(w, "PictureArea").TranslatePoint(new(200, 200), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseMove(at + new Avalonia.Point(80, 10));
        w.MouseUp(at + new Avalonia.Point(80, 10), MouseButton.Left);
        await HeadlessUi.Until(() => form.Picture != before);

        // Without sea, what belongs to it is gone.
        form.ShapeCommand.Execute(LandKind.Inland);
        HeadlessUi.Pump(3);
        Assert.False(Named<CheckBox>(w, "BeachesBox").IsVisible);
        await HeadlessUi.Until(() => !form.IsWorking);
        Assert.InRange(form.Facts!.Land, 0.999, 1);
        EditorWindowTests.Shot(w, "generator-inland.png");

        form.UseCommand.Execute(null);
        HeadlessUi.Pump(3);
        Assert.True(closed);
        Assert.NotNull(form.Result!.Preview);
        var kept = AppSettings.Load(t.File("settings.json")).Generator;
        Assert.Equal((LandKind.Inland, true, true), (kept.Kind, kept.Advanced, kept.Airfield));
    });

    [Fact]
    public Task Any_size_can_be_set_and_the_hills_grow_with_it() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = new EditorSession(HeadlessUi.Settings(t));
        using var form = new GeneratorViewModel(session, Mapframe.Suggest(10240), fixedSize: false);
        form.SizeText = "5000";
        Assert.Equal("4992", form.SizeText); // 1024 × 4.875 m
        Assert.Contains("5,000", form.SizeNote);
        Assert.True(form.Settings.Highest < 260);
        Assert.False(form.Highest.IsChanged);
        form.SizeText = "25000";
        Assert.True(form.Settings.Highest > 260);
        var was = form.SizeText;
        form.SizeText = "nothing";
        Assert.Equal(was, form.SizeText);
        form.SizeText = "7000"; // no grid × cell
        Assert.Equal("7040", form.SizeText);
        Assert.Contains("7,000", form.SizeNote);

        // Chosen by hand it stays, whatever the size; the arrow brings the usual one back.
        form.Highest.Text = "400";
        form.ApplyPresetCommand.Execute(form.Presets.First(p => p.Meters == 30720));
        Assert.Equal(400, form.Settings.Highest);
        Assert.True(form.Highest.IsChanged);
        form.Highest.ResetCommand.Execute(null);
        Assert.Equal(form.Settings.With(Landscape.Hills, 30720).Highest, form.Settings.Highest);

        // Finer heights over the same ground.
        form.Grid = form.Grids.First(g => g.Grid == 8192);
        Assert.Equal("30720", form.SizeText);
        form.Highest.Text = "9999";
        Assert.Equal(3000, form.Settings.Highest);
        form.Land.Slider = 100;
        Assert.Equal(0.9f, form.Settings.Land, 0.001f);
        form.UseCommand.Execute(null);
        Assert.Equal((8192, 3.75), (form.Result!.Frame.GridSize, form.Result.Frame.CellSize));
        await Task.CompletedTask;
    });

    [Fact]
    public Task A_new_terrain_is_made_as_the_preview_showed_it() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var session = new EditorSession(HeadlessUi.Settings(t));
        var dialogs = new FakeDialogs();
        session.Dialogs = dialogs;
        var form = new NewTerrainViewModel(session, dialogs);
        var w = new NewTerrainWindow { DataContext = form };
        w.Show();

        // Cancelled: the form says what is missing.
        form.SourceIndex = 3;
        Assert.False(form.CanCreate);
        Assert.Contains(form.Problems, p => p.IsError && p.Message.Contains("Generate"));

        dialogs.OnGenerate = async g =>
        {
            g.SizeText = "5120";
            g.Airfield = true;
            await HeadlessUi.Until(() => !g.IsWorking);
            g.UseCommand.Execute(null);
        };
        await form.GenerateCommand.ExecuteAsync(null);
        Assert.Equal(5120, form.TerrainSize);
        await HeadlessUi.Until(() => form.Preview is not null);
        HeadlessUi.Pump(5);
        EditorWindowTests.Shot(w, "new-terrain-generated.png");

        // Opened again it goes on from there.
        GeneratorSettings? again = null;
        dialogs.OnGenerate = g => { again = g.Settings; g.CancelCommand.Execute(null); return Task.CompletedTask; };
        await form.GenerateCommand.ExecuteAsync(null);

        form.Name = "Made";
        form.ProjectFile = t.File(@"Made\Made.dtsproj");
        Assert.True(form.CanCreate, string.Join(" | ", form.Problems.Select(p => p.Message)));
        await form.CreateCommand.ExecuteAsync(null);
        var world = session.Terrain!.World;
        Assert.Equal(again!.Highest, world.Heights.MaxHeight, 1f);
        Assert.StartsWith("generated (Island", world.HeightSource);
        var same = TerrainGenerator.Make(again, world.Heights.SamplesX, world.Heights.CellSize, cancel: TestContext.Current.CancellationToken).Heights;
        Assert.Equal(same.Sample(2500, 2500), world.Heights.Sample(2500, 2500), 0.01f);
        w.Close();

        // And an open terrain gets other heights, as one step.
        float before = world.Heights.Sample(2500, 2500);
        dialogs.OnGenerate = g =>
        {
            Assert.True(g.IsFixed);
            g.ShapeCommand.Execute(LandKind.Inland);
            g.UseCommand.Execute(null);
            return Task.CompletedTask;
        };
        session.IsLoading = false; // the 3D view would say so once it has the terrain
        await session.AskGenerateHeightsAsync();
        Assert.True(world.Heights.MinHeight > 30);
        session.Undo();
        Assert.Equal(before, world.Heights.Sample(2500, 2500), 0.001f);
    });

    /// <summary>The ends of the sliders, on small and large terrains, give a terrain and not an error.</summary>
    [Fact]
    public void The_ends_of_the_settings_work()
    {
        var stop = TestContext.Current.CancellationToken;
        var few = new GeneratorSettings { Land = 0.05f, Highest = 20, Mountains = 0, Flat = 0, Valleys = 0, Steepest = 10, Bumps = 0, Coast = 0, Beach = 10, SeaDepth = 5, Lowest = 2, Airfield = true, Cliffs = true, Islets = true };
        var much = new GeneratorSettings { Land = 0.9f, Highest = 3000, Mountains = 1, Flat = 0.9f, Valleys = 1, Steepest = 60, Bumps = 1, Coast = 1, Beach = 300, SeaDepth = 200, Lowest = 2000, Airfield = true, Cliffs = true, Islets = true };
        Parallel.ForEach(from s in new[] { few, much } from kind in Enum.GetValues<LandKind>() from size in new[] { 1280f, 40960f } select (s, kind, size), new ParallelOptions { MaxDegreeOfParallelism = 4 }, j =>
        {
            var h = TerrainGenerator.Make(j.s with { Kind = j.kind }, 512, j.size / 512, GeneratorDetail.Preview, cancel: stop).Heights;
            for (int i = 0; i < 512 * 512; i++) Assert.True(float.IsFinite(h[i % 512, i / 512]), $"{j.kind} {j.size}");
            Assert.Equal(j.s.Highest, h.MaxHeight, j.s.Highest * 0.02f + 1);
            var f = GeneratedPicture.Facts(h);
            if (j.kind != LandKind.Inland) Assert.True(Math.Abs(f.Land - j.s.Land) < 0.1, $"{j.kind} {j.size}: {f.Land:0.00} land instead of {j.s.Land}");
        });
    }
}
