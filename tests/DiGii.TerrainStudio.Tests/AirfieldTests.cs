using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Airfields: their shape, what is checked, levelling, the config, and the tool.</summary>
public class AirfieldTests
{
    private const string House = SnappingTests.House, Tree = SnappingTests.Tree;

    private static void Near(Vector2 expected, Vector2 actual, float tolerance = 0.05f) => Assert.True(Vector2.Distance(expected, actual) <= tolerance, $"{expected} but {actual}");

    /// <summary>800 m from west to east in the middle of the yard.</summary>
    private static Airfield Strip(int id = 1) => new Airfield { Id = id, Name = "Strip", Width = 30, Touch = 90 }.Between(new(240, 640), new(1040, 640));

    // ---- Its shape ----

    [Fact]
    public void Its_ends_directions_and_numbers()
    {
        var f = Strip();
        Assert.Equal((90f, 800f), (f.Heading, f.Length));
        Near(new(1040, 640), f.End);
        Near(new(330, 640), f.Touchdown);
        Assert.Equal(("09", "27"), (f.StartNumber, f.EndNumber));
        Near(new(1, 0), f.Landing, 1e-5f);
        var back = f with { LandsBack = true, LeavesBack = true };
        Near(new(950, 640), back.Touchdown);
        Near(new(-1, 0), back.Leaving, 1e-5f);
        Near(new(100, 10), f.Local(new(340, 650)));
        Assert.Equal(("36", "18"), (Airfield.NumberOf(2), Airfield.NumberOf(182)));
    }

    [Theory]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public void The_suggested_taxiways_fit_every_direction(bool lands, bool leaves)
    {
        foreach (float length in new[] { 150f, 800, 2500 })
        {
            var f = (Strip() with { Length = length, LandsBack = lands, LeavesBack = leaves }).WithSuggestedTaxiways();
            Assert.True(f.TaxiwaysFit, $"{length}");
            Near(f.TaxiOff[^1], f.TaxiIn[0]);
            Assert.False((f with { LandsBack = !lands }).TaxiwaysFit);
            // They lie the same way to the runway after it was turned.
            var turned = (f with { Heading = 30 }).WithTaxiwaysOf(f);
            Assert.True(turned.TaxiwaysFit);
            Near(f.Local(f.TaxiOff[3]), turned.Local(turned.TaxiOff[3]));
        }
    }

    [Fact]
    public void A_corner_becomes_a_turn()
    {
        var way = Airfield.Rounded([new(0, 0), new(100, 0), new(100, 100)], 15);
        Assert.Equal(5, way.Count);
        Near(new(85, 0), way[1]);
        Near(new(100 - 15 + 15 * MathF.Sqrt(0.5f), 15 - 15 * MathF.Sqrt(0.5f)), way[2]);
        Near(new(100, 15), way[3]);
        Assert.Equal(3, Airfield.Rounded([new(0, 0), new(50, 1), new(100, 0)], 15).Count); // hardly a turn
    }

    // ---- What is good and what is not ----

    [Fact]
    public void What_stands_on_it_and_in_the_way_is_found()
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t);
        var f = Strip().WithSuggestedTaxiways();
        AirfieldReport Look(Airfield a) => AirfieldCheck.Look(y.World, new ObjectIndex(y.World), a);
        var free = Look(f);
        Assert.Equal(0, free.Warnings);
        Assert.Equal((0f, 5f), (free.Bumps, free.Lowest));

        int on = y.Add(Tree, 600, 645), beside = y.Add(Tree, f.TaxiOff[^1].X, f.TaxiOff[^1].Y), far = y.Add(Tree, 600, 1000), house = y.Add(House, 700, 640);
        var r = Look(f);
        Assert.Equal((1, 1), (r.OnRunway, r.OnTaxiways));
        Assert.Equal([on, beside], r.ToClear.Order());
        Assert.DoesNotContain(far, r.ToClear);
        Assert.Equal([house], r.Built);
        Assert.False(r.WayInIsTight);

        // A tree close before the end planes come in over; from the other side it does not matter.
        y.Add(Tree, 110, 640);
        Assert.True(Look(f with { Touch = 0 }).WayInIsTight);
        Assert.False(Look(f with { Touch = 0, LandsBack = true }).WayInIsTight);
    }

    [Fact]
    public void A_hill_decides_how_planes_land_and_leave()
    {
        using var t = new TempFolder();
        // A steep hill west of the strip.
        var y = new SnappingTests.Yard(t, height: (x, z) => 5 + Math.Max(0, 200 - x) * 0.5f);
        var f = AirfieldCheck.Suggest(y.World, new ObjectIndex(y.World), Strip());
        Assert.True(f.LandsBack); // in from the east …
        Assert.False(f.LeavesBack); // … and out to the east again
        Assert.True(f.TaxiwaysFit);
        var other = AirfieldCheck.Look(y.World, new ObjectIndex(y.World), f with { LandsBack = false, LeavesBack = true });
        Assert.True(other.WayInIsTight);
        Assert.True(other.WayOutIsSteep);

        var p = AirfieldCheck.Profile(y.World, new ObjectIndex(y.World), f, 200, 100);
        Assert.Equal(65, p.GroundAt(-160), 1f);
        Assert.Equal(5, p.GroundAt(400), 0.1f);
    }

    [Fact]
    public void Levelling_takes_the_bumps_away_and_can_be_done_again()
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t, height: (x, z) => 20 + x * 0.01f + 3 * MathF.Sin(x / 25) * MathF.Cos((z - 640) / 60));
        var w = y.World;
        var before = w.Heights.Heights.ToArray();
        AirfieldReport Look(Airfield a) => AirfieldCheck.Look(w, new ObjectIndex(w), a);
        var f = Strip().WithSuggestedTaxiways();
        Assert.True(Look(f).IsBumpy);
        var history = new EditHistory(w);
        var (edit, made, moved) = AirfieldGround.Level(w, f, "Ground of Strip");
        history.Do(edit);
        Assert.Equal(made.GroundLayer, Assert.Single(w.HeightLayers).Id);
        Assert.InRange(moved.Cut, 1, 4f);
        Assert.InRange(moved.Fill, 1, 4f);
        var r = Look(made);
        Assert.False(r.IsBumpy);
        Assert.Equal(0.01f, r.Slope, 0.004f);
        Assert.Equal(before[0], w.Heights.Heights[0]); // far away nothing moved
        Assert.NotNull(AirfieldGround.Moved(w, made));

        // On one height, after it was moved: from the ground as it was.
        var (again, flat, _) = AirfieldGround.Level(w, made.MovedBy(new(0, 200)) with { EvenSlope = false }, "Ground of Strip");
        history.Do(again);
        Assert.Single(w.HeightLayers);
        Assert.Equal(0, Look(flat).Slope, 0.0005f);
        int old = 60 + 64 * 129; // on the strip as it lay first
        Assert.Equal(before[old], w.Heights.Heights[old], 0.01f);
        history.Undo();
        history.Undo();
        Assert.Empty(w.HeightLayers);
        Assert.Equal(before, w.Heights.Heights.ToArray());
    }

    // ---- The config ----

    private static string Config(TempFolder t, string lines)
    {
        File.WriteAllText(t.File("config.cpp"), $$"""
        enum { destructno = 0, destructbuilding };
        class CfgWorlds
        {
            class Stratis;
            class Skaros: Stratis
            {
                worldName = "x.wrp";
                {{lines}}
            };
        };
        class CfgWorldList { class Skaros {}; };
        """);
        return t.File("config.cpp");
    }

    [Fact]
    public void What_is_written_into_a_config_is_read_the_same()
    {
        using var t = new TempFolder();
        var main = (Strip() with { Heading = 37.5f, LandsBack = true }).WithSuggestedTaxiways();
        var other = (Strip(2) with { Name = "Old strip", X = 500, Z = 900, Glide = 0.08f, TaxiRight = true }).WithSuggestedTaxiways();
        IReadOnlyList<Airfield> all = [main, other];
        var text = AirfieldConfig.Text(all, "        ");
        Assert.Contains("takeOffReversed = 1;", text);
        Assert.Contains("class Old_strip", text);
        var read = AirfieldConfig.Read(Config(t, text))!;
        Assert.True(AirfieldConfig.SayTheSame(all, read));
        Assert.Equal((true, false, "Old strip"), (read[0].LandsBack != read[0].LeavesBack, read[1].LandsBack != read[1].LeavesBack, read[1].Name));
        Assert.True(read.All(f => f.TaxiwaysFit));

        // None at all, as a terrain without an airfield has it.
        Assert.Empty(AirfieldConfig.Read(Config(t, AirfieldConfig.Text([], "        ")))!);
    }

    [Fact]
    public void Changes_here_stay_and_those_in_the_config_are_taken_over()
    {
        using var t = new TempFolder();
        const string addon = @"z\arm\addons\Skaros";
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Resolve(addon));
        var w = new TerrainWorld("Skaros", new HeightField(129, 129, 10, new float[129 * 129])) { AddonPath = addon };
        void Write(params Airfield[] f) => File.Copy(Config(t, AirfieldConfig.Text(f, "")), Path.Combine(drive.Resolve(addon), "config.cpp"), true);
        AirfieldConfig.Refresh(w, drive, out bool both);
        Assert.False(both);
        Assert.Empty(w.Airfields);

        var f = Strip().WithSuggestedTaxiways();
        Write(f);
        AirfieldConfig.Refresh(w, drive, out both);
        Assert.False(both);
        var own = Assert.Single(w.Airfields) with { Name = "Mine", Border = 55 };
        w.Airfields = [own];

        // Somebody moved it a little in the config: the name and the rest stay.
        Write(f.MovedBy(new(20, 0)));
        AirfieldConfig.Refresh(w, drive, out both);
        Assert.False(both);
        Assert.Equal(("Mine", 55f), (w.Airfields[0].Name, w.Airfields[0].Border));
        Near(f.Touchdown + new Vector2(20, 0), w.Airfields[0].Touchdown);

        // Changed on both sides: ours stays.
        w.Airfields = [w.Airfields[0].MovedBy(new(0, 50))];
        Write(f.MovedBy(new(-40, 0)));
        AirfieldConfig.Refresh(w, drive, out both);
        Assert.True(both);
        Near(f.Touchdown + new Vector2(20, 50), w.Airfields[0].Touchdown);
    }

    [Fact]
    public void The_project_and_the_games_files_have_them()
    {
        using var t = new TempFolder();
        var w = new TerrainWorld("Skaros", new HeightField(256, 256, 8, new float[256 * 256])) { AddonPath = @"z\arm\addons\Skaros" };
        w.Airfields = [(Strip() with { GroundLayer = 3, EvenSlope = false }).WithSuggestedTaxiways(), Strip(2)];
        w.FileAirfields = [Strip()];
        ProjectFile.Save(t.File("a.dtsproj"), w, null);
        var read = ProjectFile.Load(t.File("a.dtsproj")).World;
        Assert.True(AirfieldConfig.SayTheSame(w.Airfields, read.Airfields));
        Assert.Equal((3, false, 2, 1), (read.Airfields[0].GroundLayer, read.Airfields[0].EvenSlope, read.Airfields.Count, read.FileAirfields!.Count));

        var settings = new GameSettings { Title = "Skaros", Author = "Somebody", Base = "Stratis", Latitude = 36, Longitude = 25 };
        new GameFiles(w, t.File("Skaros"), settings, new WrittenFiles(t.File("written.json")), new(() => new byte[2048 * 2048 * 4], "a", () => (90, 80, 60), null), [], []).Write();
        Assert.True(AirfieldConfig.SayTheSame(w.Airfields, AirfieldConfig.Read(Path.Combine(t.File("Skaros"), GameFiles.Config))!));
    }

    [Theory]
    [InlineData("Stratis", @"E:\PDrive\a3\map_stratis\config.cpp", 1), InlineData("Altis", @"E:\PDrive\a3\map_altis\config.cpp", 6)]
    [InlineData("Malden", @"E:\PDrive\a3\map_malden\config.cpp", 2), InlineData("Meravos", @"E:\PDrive\z\arm\addons\Meravos\config.cpp", 1)]
    public void The_airports_of_real_terrains_are_read(string name, string config, int count)
    {
        Assert.SkipUnless(File.Exists(config), "Needs the files of the game.");
        var read = AirfieldConfig.Read(config, new ProjectDrive(@"E:\PDrive"));
        Assert.Equal(count, read!.Count);
        Assert.All(read, f => Assert.True(f.Length is >= 250 and < 4000 && f.TaxiOff.Count > 1 && f.TaxiIn.Count > 1, $"{name}: {f.Name}"));
        using var t = new TempFolder();
        Assert.True(AirfieldConfig.SayTheSame(read, AirfieldConfig.Read(Config(t, AirfieldConfig.Text(read, "")))!));
    }

    // ---- The session ----

    [Fact]
    public Task Drawing_changing_and_undoing() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t, height: (x, z) => 20 + MathF.Sin(x / 40));
        int tree = y.Add(Tree, 600, 640);
        var s = y.Open();
        s.Tool = EditTool.Airfields;
        Assert.Equal(AirfieldMode.Draw, s.AirfieldMode); // there is none yet
        s.DrawRunwayTo(new(1040, 640), new(240, 640));
        Assert.Contains("800 m", s.StatusText);
        s.EndRunway(cancel: false);
        var f = Assert.Single(y.World.Airfields);
        Assert.Equal((AirfieldMode.Edit, f.Id, 90f, 800f), (s.AirfieldMode, s.SelectedAirfield!.Id, f.Heading, f.Length)); // the western end comes first
        Assert.True(f.TaxiwaysFit);

        // An end is dragged: the taxiways are suggested anew, all as one step.
        s.BeginAirfieldDrag();
        s.DragAirfield(new(AirfieldPart.End), new(1100, 640), default);
        s.DragAirfield(new(AirfieldPart.End), new(1140, 640), default);
        s.EndAirfieldDrag(cancel: false);
        Assert.Equal(900, y.World.Airfields[0].Length, 0.1f);
        Assert.False(y.World.Airfields[0].OwnTaxiways);
        // Given up, nothing changes.
        s.BeginAirfieldDrag();
        s.DragAirfield(new(AirfieldPart.Runway), default, new(50, 50));
        s.EndAirfieldDrag(cancel: true);
        Near(new(240, 640), s.SelectedAirfield!.Start);
        s.Undo();
        Assert.Equal(800, s.SelectedAirfield!.Length, 0.1f);

        // A point of a taxiway: from now on they are the user's own, and keep their place when the runway changes.
        int points = s.SelectedAirfield.TaxiOff.Count;
        s.InsertTaxiPoint(new(AirfieldPart.TaxiOff, 0, IsLine: true), s.SelectedAirfield.TaxiOff[0] + new Vector2(20, 5));
        s.CommitAirfield();
        Assert.True(s.AirfieldPoint.IsTaxiway);
        Assert.Equal((points + 1, true), (y.World.Airfields[0].TaxiOff.Count, y.World.Airfields[0].OwnTaxiways));
        s.AirfieldDelete(); // the point picked, not the airfield
        Assert.Equal(points, Assert.Single(y.World.Airfields).TaxiOff.Count);

        // Drawn anew: its corners become turns, and it goes on from where planes park.
        s.AirfieldMode = AirfieldMode.TaxiIn;
        var park = s.SelectedAirfield.TaxiOff[^1];
        foreach (var p in new Vector2[] { park + new Vector2(4, 3), new(300, park.Y), new(300, 643), new(380, 642) }) s.AddTaxiPoint(p);
        s.FinishTaxiway();
        var way = y.World.Airfields[0].TaxiIn;
        Near(park, way[0], 0.01f);
        Near(new(380, 640), way[^1]); // on the middle line
        Assert.Equal(AirfieldMode.Edit, s.AirfieldMode);

        // The ground and what stands on it.
        Assert.True(s.AirfieldReport!.HasPlants);
        s.LevelAirfield();
        Assert.NotNull(s.AirfieldEarth);
        Assert.Equal("Ground of Airfield", Assert.Single(y.World.HeightLayers).Name);
        s.ClearAirfield();
        Assert.True(y.World.Objects[tree].Deleted);
        Assert.False(s.AirfieldReport!.HasPlants);
        s.Undo();
        Assert.False(y.World.Objects[tree].Deleted);
        await HeadlessUi.Until(() => s.AirfieldReport!.HasPlants); // shortly after
        s.Undo();
        Assert.Empty(y.World.HeightLayers);
        Assert.Null(s.AirfieldEarth);

        // Another one, and which is the main one.
        s.AddAirfield(new(200, 1000), new(200, 700));
        Assert.Equal(["Airfield", "Airfield 2"], y.World.Airfields.Select(a => a.Name));
        s.MakeMainAirfield(s.SelectedAirfield!.Id);
        Assert.Equal(["Airfield 2", "Airfield"], y.World.Airfields.Select(a => a.Name));
        Assert.Contains("class Airfield", s.AirfieldLines());
        s.AirfieldDelete();
        Assert.Equal("Airfield", Assert.Single(y.World.Airfields).Name);
        s.Tool = EditTool.Select;
        Assert.Null(s.SelectedAirfield);
    });

    [Fact]
    public Task A_config_of_the_users_own_gets_the_copied_lines() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t);
        y.World.AddonPath = @"z\arm\addons\Skaros";
        var folder = y.Drive.Resolve(y.World.AddonPath);
        Directory.CreateDirectory(folder);
        var config = Path.Combine(folder, "config.cpp");
        File.Copy(Config(t, "ilsTaxiIn[] = {};"), config);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        s.Dialogs = dialogs;
        s.AddAirfield(new(240, 640), new(1040, 640));
        s.Tool = EditTool.Airfields;
        await HeadlessUi.Until(() => s.AirfieldsAreInOwnConfig);
        Assert.True(s.AirfieldsDifferFromConfig);
        await s.CopyAirfieldLinesAsync();
        Assert.StartsWith("// Into the class", dialogs.Copied);

        // Pasted into the file, they are the same on both sides, and nothing changes here.
        File.Copy(Config(t, dialogs.Copied!), config, true);
        var before = y.World.Airfields;
        await s.SyncAirfieldsAsync();
        Assert.False(s.AirfieldsDifferFromConfig);
        Assert.Same(before, y.World.Airfields);

        s.SelectAirfield(before[0].Id);
        // Somebody moves it in the file: taken over, as a step that can be undone.
        File.Copy(Config(t, AirfieldConfig.Text([before[0].MovedBy(new(0, 30))], "")), config, true);
        await s.SyncAirfieldsAsync();
        Assert.Equal(670, s.SelectedAirfield!.Z, 0.1f);
        s.Undo();
        Assert.Equal(640, s.SelectedAirfield!.Z, 0.1f);
        Assert.True(s.AirfieldsDifferFromConfig);
    });

    [Fact]
    public void A_generated_island_has_its_airfield()
    {
        var f = EditorSession.RunwayOn(CropTests.World(layers: false, picture: false), new AirfieldSite(1280, 1280, 292.5f, 1024, 130));
        Assert.Equal((1020f, 40f), (MathF.Round(f.Length, 2), f.Width));
        Near(new(1280, 1280), f.Middle, 0.5f);
        Assert.True(f.TaxiwaysFit);
        Assert.InRange(f.Heading, 0, 180);
    }

    [Fact]
    public Task Plants_in_locked_layers_stay_and_a_short_drag_makes_no_runway() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t);
        int tree = y.Add(Tree, 600, 640);
        var s = y.Open();
        s.Tool = EditTool.Airfields;
        s.DrawRunwayTo(new(240, 640), new(300, 640));
        s.EndRunway(cancel: false);
        Assert.Empty(y.World.Airfields);
        Assert.Contains("100 m", string.Join(" ", s.Log.Select(l => l.ToString())));
        s.AddAirfield(new(240, 640), new(1040, 640));
        y.World.Layers[y.World.Objects[tree].Layer].Locked = true;
        s.ClearAirfield();
        Assert.False(y.World.Objects[tree].Deleted);
    });

    // ---- The window ----

    [Fact]
    public Task It_works_with_the_mouse_and_keys_and_shows_its_panels() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new SnappingTests.Yard(t, height: (x, z) => 8 + MathF.Sin(x / 60));
        int crate = y.Add(SnappingTests.Crate, 203, 201);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        var drawn = window.GetVisualDescendants().OfType<AirfieldOverlay>().Single();
        view.Camera.LookAt(new(640, 8, 640), 0, -1.1f, 1300);
        Point On(Vector2 p) { var q = view.Camera.WorldToScreen(new(p.X, y.World.Heights.SurfaceHeight(p.X, p.Y), p.Y), (float)view.Bounds.Width, (float)view.Bounds.Height)!.Value; return view.TranslatePoint(new(q.X, q.Y), window)!.Value; }
        void Drag(Vector2 a, Vector2 b, RawInputModifiers m = RawInputModifiers.None)
        {
            window.MouseMove(On(a));
            window.MouseDown(On(a), MouseButton.Left);
            window.MouseMove(On((a + b) / 2), RawInputModifiers.LeftMouseButton | m);
            window.MouseMove(On(b), RawInputModifiers.LeftMouseButton | m);
            window.MouseUp(On(b), MouseButton.Left);
            HeadlessUi.Pump(3);
        }
        void Tap(PhysicalKey k, RawInputModifiers m = RawInputModifiers.None) { window.KeyPressQwerty(k, m); window.KeyReleaseQwerty(k, m); HeadlessUi.Pump(3); }
        T? Panel<T>() where T : Control => window.GetVisualDescendants().OfType<T>().FirstOrDefault(p => p.IsEffectivelyVisible);
        bool Has(string words) => window.GetVisualDescendants().OfType<TextBlock>().Any(b => b.IsEffectivelyVisible && b.Text == words);

        s.Select([crate]);
        view.Focus();
        Tap(PhysicalKey.Digit0);
        Assert.Equal((EditTool.Airfields, AirfieldMode.Draw), (s.Tool, s.AirfieldMode));
        Assert.NotNull(Panel<AirfieldView>());
        Assert.NotNull(Panel<FlightPathsView>());

        // With Shift the direction goes in steps of ten degrees.
        Drag(new(300, 640), new(1000, 655), RawInputModifiers.Shift);
        var f = Assert.Single(y.World.Airfields);
        Assert.Equal(90, f.Heading, 0.01f);
        Assert.True(Has("In the game".ToUpperInvariant()) || Has("In the game"));
        EditorWindowTests.Shot(window, "airfield-tool.png");
        Assert.NotEmpty(drawn.Labels);

        Drag(f.End, f.End + new Vector2(60, 40));
        Assert.True(y.World.Airfields[0].Length > f.Length + 40);
        Tap(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(f.Length, s.SelectedAirfield!.Length, 0.01f);

        // Numbers in the panel.
        var panel = Panel<AirfieldView>()!;
        var model = (AirfieldViewModel)panel.DataContext!;
        var middle = f.Middle;
        model.Heading = "80";
        model.Length = "600";
        s.CommitAirfield();
        Assert.Equal((80f, 600f), (y.World.Airfields[0].Heading, y.World.Airfields[0].Length));
        Near(middle, y.World.Airfields[0].Middle, 0.1f);
        model.LandsFromEnd = true;
        model.Glide = "4";
        s.CommitAirfield();
        Assert.True(y.World.Airfields[0].LandsBack);
        Assert.Equal(4, y.World.Airfields[0].GlideDegrees, 0.01f);
        Assert.Contains(model.Checks, c => c.Title == "A short runway");

        // The tool opens with the list of all, and none picked.
        Tap(PhysicalKey.Escape);
        Tap(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, s.Tool);
        s.AddAirfield(new(300, 1000), new(900, 1000));
        Tap(PhysicalKey.Digit0);
        Assert.Equal((EditTool.Airfields, AirfieldMode.Edit, null), (s.Tool, s.AirfieldMode, s.SelectedAirfield));
        panel = Panel<AirfieldView>()!;
        void Press(Control c) { var at = c.TranslatePoint(new(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value; window.MouseMove(at); window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); HeadlessUi.Pump(3); }
        Button[] Lines() => [.. panel.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("line"))];
        EditorWindowTests.Shot(window, "airfield-list.png");
        Assert.Equal(2, Lines().Length);
        Press(Lines()[1]);
        Assert.Equal(y.World.Airfields[1].Id, s.SelectedAirfield!.Id);
        EditorWindowTests.Shot(window, "airfield-picked.png");
        Press(panel.FindControl<Button>("AllFields")!);
        Assert.Null(s.SelectedAirfield);
        // A new one from the list, and with another one picked.
        var fresh = panel.FindControl<ToggleButton>("NewField")!;
        Press(fresh);
        Assert.Equal((AirfieldMode.Draw, true), (s.AirfieldMode, fresh.IsChecked));
        Press(fresh);
        Assert.Equal((AirfieldMode.Edit, false), (s.AirfieldMode, fresh.IsChecked));
        Press(Lines()[1]);
        Press(panel.FindControl<ToggleButton>("NewBeside")!);
        Assert.Equal((AirfieldMode.Draw, null), (s.AirfieldMode, s.SelectedAirfield));
        Drag(new(300, 300), new(900, 300));
        Assert.Equal((3, y.World.Airfields[^1].Id), (y.World.Airfields.Count, s.SelectedAirfield!.Id));
        foreach (int id in y.World.Airfields.Skip(1).Select(a => a.Id).ToArray()) s.DeleteAirfield(id);
        s.SelectAirfield(y.World.Airfields[0].Id);
        view.Focus();

        // Without a click nothing is picked; Delete takes the airfield, not the object selected before.
        Tap(PhysicalKey.Escape);
        Assert.Null(s.SelectedAirfield);
        window.MouseMove(On(middle));
        window.MouseDown(On(middle), MouseButton.Left);
        window.MouseUp(On(middle), MouseButton.Left);
        HeadlessUi.Pump(3);
        Assert.NotNull(s.SelectedAirfield);
        view.Focus();
        Tap(PhysicalKey.Delete);
        Assert.Empty(y.World.Airfields);
        Assert.False(y.World.Objects[crate].Deleted);
        Tap(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, s.Tool);
        Assert.Null(Panel<AirfieldView>());
        window.Close();
    });

    /// <summary>The airport of the owner's island and a new strip, to compare with the approved pictures. Runs only when DTS_TEST_SHOTS names a folder. Its files are only read.</summary>
    [Fact]
    public Task Meravos_airfields() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 1000, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        var world = s.Terrain!.World;
        var view = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        using var gpu = Rendering.GpuDevice.Create();
        using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new ModelAssetReader(s.Terrain.Drive!));
        using var renderer = new Rendering.SceneRenderer(gpu);
        void Shoot(string name)
        {
            HeadlessUi.Pump(5);
            int w = (int)view.Bounds.Width, h = (int)view.Bounds.Height;
            using var target = Rendering.RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, view.Camera, scene, view.IsMap ? s.Shared.MapView : s.View);
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            var file = t.File(name);
            Formats.Images.PngWriter.WriteBgra(file, target.ReadPixels(gpu), w, h);
            ((Grid)view.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(file));
            EditorWindowTests.Shot(window, name);
        }
        var f = Assert.Single(world.Airfields);
        s.Tool = EditTool.Airfields;
        Assert.Null(s.SelectedAirfield);
        view.Camera.LookAt(new(f.Middle.X, 5, f.Middle.Y), 0.5f, -0.5f, 1300);
        Shoot("airfield-meravos-list.png");
        s.SelectAirfield(f.Id);
        Assert.Equal(0, s.AirfieldReport!.Warnings);
        view.Camera.LookAt(new(f.Middle.X, 5, f.Middle.Y), 0.5f, -0.5f, 1300);
        HeadlessUi.Pump(20);
        Shoot("airfield-meravos.png");

        s.AirfieldMode = AirfieldMode.Draw;
        s.DrawRunwayTo(new(5013, 8556), new(5312.7f, 7814.3f));
        view.Camera.LookAt(new(5160, 30, 8180), 0.4f, -0.6f, 1000);
        Shoot("airfield-meravos-drawing.png");
        s.EndRunway(cancel: false);
        HeadlessUi.Pump(20);
        Shoot("airfield-meravos-new.png");
        s.AirfieldMode = AirfieldMode.TaxiIn;
        s.AddTaxiPoint(s.SelectedAirfield!.TaxiOff[^1]);
        s.AddTaxiPoint(s.SelectedAirfield.TaxiOff[^1] + new Vector2(60, 120));
        Shoot("airfield-meravos-taxiway.png");
        s.AirfieldMode = AirfieldMode.Edit;
        s.LevelAirfield();
        s.ClearAirfield();
        HeadlessUi.Pump(20);
        Shoot("airfield-meravos-levelled.png");
        Assert.False(s.AirfieldReport!.IsBumpy || s.AirfieldReport.HasPlants);

        ((MainWindowViewModel)window.DataContext!).SwitchViewCommand.Execute(null);
        HeadlessUi.Pump(30);
        view = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        s.FocusAirfield();
        HeadlessUi.Pump(60);
        Shoot("airfield-meravos-map.png");
        window.Close();
    });
}
