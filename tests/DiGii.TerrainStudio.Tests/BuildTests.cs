using System.Diagnostics;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Programs that stand in for pboProject, HEMTT, DSSignFile and the game: command files that do what those do to files.</summary>
internal sealed class FakeTools
{
    public const string Addon = @"z\t\addons\yard";

    public FakeTools(TempFolder t)
    {
        Drive = t.File("drive") + "\\";
        Mod = t.File("@yard");
        Work = t.File("work");
        Directory.CreateDirectory(Path.Combine(Drive, "temp"));
        Directory.CreateDirectory(Source);
        Tools = new BuildTools
        {
            Drive = Drive,
            // A command file splits at "=" too: %7 is the mod, %8 the terrain folder.
            PboProject = new(Script("pboProject", $"""
                echo %* > "{Path.Combine(Work, "asked.txt")}"
                ren "%~8\config.cpp" config.cpp.ignore
                echo ^<scanning files to pack^> > "{Drive}temp\yard.packing.log"
                call "{Path.Combine(Work, "then.cmd")}" "%~7" "%~8"
                set code=%errorlevel%
                ren "%~8\config.cpp.ignore" config.cpp
                exit /b %code%
                """), "4.31", "10.13", DePboState.Works),
            Hemtt = new(Script("hemtt", $"""
                echo  INFO Config loaded for yard 1.0.0
                echo  WARN Addon name Yard is not lowercase, it is highly recommended to use lowercase names
                mkdir .hemttout\build\addons
                dir /b addons\yard > "{Path.Combine(Work, "seen.txt")}"
                echo hemtt > .hemttout\build\addons\t_yard.pbo
                """), "1.24.0"),
            Signer = Script("DSSignFile", """
                echo signed > "%~2.%~n1.bisign"
                """),
            Game = Script("arma3_x64", $"""
                echo %* > "{Path.Combine(Work, "played.txt")}"
                ping -n 6 127.0.0.1 > nul
                """),
            IsGameRunning = () => false,
        };
        Pack("""
            echo packed %time% > "%~1\addons\yard.pbo"
            echo File written to yard.pbo>> "%~2\..\..\..\..\temp\yard.packing.log"
            """);
        Directory.CreateDirectory(Work);
    }

    public string Drive { get; }
    public string Mod { get; }
    public string Work { get; }
    public BuildTools Tools { get; }
    public string Source => Path.Combine(Drive, Addon);
    public PackJob Job => new(Addon, Mod, Work);
    public string Pbo => Path.Combine(Mod, "addons", "yard.pbo");

    /// <summary>What pboProject does between putting config.cpp aside and giving it back.</summary>
    public void Pack(string script) => Script("then", script);

    private string Script(string name, string text)
    {
        Directory.CreateDirectory(Work);
        var file = Path.Combine(Work, name + ".cmd");
        File.WriteAllText(file, "@echo off\r\n" + text.ReplaceLineEndings("\r\n") + "\r\n");
        return file;
    }
}

public class PackerTests
{
    private static async Task<(PackResult Result, List<string> Log)> Pack(FakeTools f, bool hemtt = false, PackJob? job = null, CancellationToken? stop = null)
    {
        var log = new List<string>();
        var r = await Packer.PackAsync(f.Tools, hemtt, job ?? f.Job, l => { lock (log) log.Add(l); }, stop ?? TestContext.Current.CancellationToken);
        return (r, log);
    }

    [Fact]
    public async Task PboProject_packs_into_the_mod_and_its_log_is_followed()
    {
        using var t = new TempFolder();
        var f = new FakeTools(t);
        File.WriteAllText(Path.Combine(f.Source, "config.cpp"), "mine");
        var (r, log) = await Pack(f);
        Assert.True(r is { Success: true, Unchanged: false, ExitCode: 0 }, r + string.Join("\n", log));
        Assert.StartsWith("packed", File.ReadAllText(f.Pbo));
        Assert.Contains(log, l => l.Contains("scanning files"));
        Assert.Contains(log, l => l.StartsWith("File written to"));
        Assert.Contains($"-M=\"{f.Mod}\" \"{f.Source}\"", File.ReadAllText(Path.Combine(f.Work, "asked.txt")));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(f.Source, "config.cpp")));
        Assert.False(File.Exists(Path.Combine(f.Work, "last", "yard.pbo")));
    }

    [Fact]
    public async Task The_last_file_stays_when_a_build_fails_or_is_stopped()
    {
        using var t = new TempFolder();
        var f = new FakeTools(t);
        File.WriteAllText(Path.Combine(f.Source, "config.cpp"), "mine");
        Directory.CreateDirectory(Path.GetDirectoryName(f.Pbo)!);
        File.WriteAllText(f.Pbo, "the good one");
        f.Pack("del \"%~1\\addons\\yard.pbo\"\nexit /b 3");
        var (r, _) = await Pack(f);
        Assert.True(r is { Success: false, ExitCode: 3 });
        Assert.Equal("the good one", File.ReadAllText(f.Pbo));

        // Stopped in the middle: config.cpp has its name again too.
        var begun = Path.Combine(f.Work, "begun.txt");
        f.Pack($"echo half > \"%~1\\addons\\yard.pbo\"\necho yes > \"{begun}\"\nping -n 30 127.0.0.1 > nul");
        using var stop = new CancellationTokenSource();
        var running = Pack(f, stop: stop.Token);
        // The mod file itself must not be opened to look: the packer would find it in use and not begin.
        for (int i = 0; i < 600 && !File.Exists(begun) && !running.IsCompleted; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.True(File.Exists(begun), running.IsCompleted ? (await running).Result.ToString() : "The packer did not begin.");
        Assert.False(File.Exists(Path.Combine(f.Source, "config.cpp")));
        var clock = Stopwatch.StartNew();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 10);
        Assert.Equal("the good one", File.ReadAllText(f.Pbo));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(f.Source, "config.cpp")));
    }

    [Fact]
    public async Task A_file_the_game_holds_is_said_before_anything_is_packed()
    {
        using var t = new TempFolder();
        var f = new FakeTools(t);
        Directory.CreateDirectory(Path.GetDirectoryName(f.Pbo)!);
        File.WriteAllText(f.Pbo, "loaded");
        using (File.Open(f.Pbo, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var (r, _) = await Pack(f);
            Assert.Equal(PackProblem.FileInUse, r.Problem);
        }
        Assert.False(File.Exists(Path.Combine(f.Work, "asked.txt")));
        var (gone, _) = await Pack(f, job: f.Job with { Addon = @"z\t\addons\other" });
        Assert.Equal(PackProblem.NoFolder, gone.Problem);
    }

    [Fact]
    public async Task Hemtt_packs_a_link_to_the_folder_and_the_file_gets_the_usual_name()
    {
        using var t = new TempFolder();
        var f = new FakeTools(t);
        File.WriteAllText(Path.Combine(f.Source, "config.cpp"), "mine");
        File.WriteAllText(Path.Combine(f.Source, "$PBOPREFIX$"), FakeTools.Addon);
        for (int i = 0; i < 2; i++)
        {
            var (r, log) = await Pack(f, hemtt: true);
            Assert.True(r.Success, string.Join("\n", log));
        }
        Assert.StartsWith("hemtt", File.ReadAllText(f.Pbo));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(Packer.HemttProject(f.Job), "addons"))); // the link is gone, the folder is not
        Assert.Contains("config.cpp", File.ReadAllText(Path.Combine(f.Work, "seen.txt")));
        Assert.Equal(["$PBOPREFIX$", "config.cpp"], Directory.GetFileSystemEntries(f.Source).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal)); // nothing added

        File.WriteAllText(Path.Combine(f.Source, "$PBOPREFIX$"), @"z\other\addons\yard");
        Assert.Equal((PackProblem.OtherPrefix, @"z\other\addons\yard"), (await Pack(f, hemtt: true)).Result is var o ? (o.Problem, o.Detail) : default);
    }

    [Fact]
    public async Task A_signed_file_has_one_signature_and_the_key_beside_it()
    {
        using var t = new TempFolder();
        var f = new FakeTools(t);
        File.WriteAllText(Path.Combine(f.Source, "config.cpp"), "mine");
        var key = t.File("me.biprivatekey");
        File.WriteAllText(key, "secret");
        File.WriteAllText(t.File("me.bikey"), "public");
        Directory.CreateDirectory(Path.GetDirectoryName(f.Pbo)!);
        File.WriteAllText(f.Pbo + ".old.bisign", "of the last file");
        File.SetLastWriteTimeUtc(f.Pbo + ".old.bisign", DateTime.UtcNow.AddDays(-1));
        var (r, log) = await Pack(f, job: f.Job with { Key = key });
        Assert.True(r.Success, r + "\n" + string.Join("\n", log));
        Assert.Equal(["yard.pbo", "yard.pbo.me.bisign"], Directory.GetFiles(Path.GetDirectoryName(f.Pbo)!).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal));
        Assert.Equal("public", File.ReadAllText(Path.Combine(f.Mod, "keys", "me.bikey")));
        Assert.Empty(Directory.EnumerateFiles(f.Mod, "*.biprivatekey", SearchOption.AllDirectories));

        Assert.Equal(PackProblem.NotSigned, (await Pack(f, job: f.Job with { Key = t.File("gone.biprivatekey") })).Result.Problem);
        Assert.True(File.Exists(f.Pbo)); // the file itself is fine
    }
}

public class BuildMessageTests
{
    private static readonly BuildTools Tools = new() { PboProject = new("p.exe", "4.31", "10.21", DePboState.OpensNoWrp), Hemtt = new("h.exe", "1.24.0"), ToolsFolder = @"E:\Steam\Arma 3 Tools" };

    [Fact]
    public void What_a_good_build_says_is_no_error()
    {
        // Lines of a real build, cut-off ones too: several programs write into that log at once.
        string[] log =
        [
            @"Processing \z\arm\addons\Meravos...", "File written to C:\\Mods\\@Meravos\\addons\\Meravos.pbo", "success",
            "18:41:10: Cannot run binMake.exe. Error 2: The system cannot find the file specified.", "18:41:11: Cannot run binMake.exe. Error 2: The system cannot find the file specified.",
            "inMake.exe. Error 2: The system cannot find the file specified.", "18:41:12: Cannot evaluate '' - no file", "18:41:12: No simulation: config.cpp/CfgVehicles/x",
            "18:38:27: d:\\Bis\\Source\\Caustics.cpp(130)(func: CausticsManager::Load)  [AssertRLS]  MainThread=33144 Failed to load caustics texture \"\"",
            @"18:42:00: Warning: 'a3\structures_f\ind\fuelstation_small\fs_price_f.p3d': LODs not ordered by face count 2 (3): 100 > 90",
            @"18:42:00: Warning: 'a3\structures_f\ind\fuelstation_small\fs_sign_f.p3d': LODs not ordered by face count 2 (3): 100 > 90",
        ];
        var said = BuildMessages.Explain(log, hemtt: false, success: true, Tools);
        Assert.All(said, m => Assert.Equal(BuildLevel.Info, m.Level));
        Assert.Equal(["Binarize could not start BinMake.exe, 2 times", "2 models have their detail levels in the wrong order"], said.Select(m => m.Head));
        Assert.EndsWith("yours are on E:.", said[0].Text);
        Assert.Equal("fs_price_f, fs_sign_f. They are Bohemia’s own. Nothing to do.", said[1].Text);
    }

    [Fact]
    public void A_wrp_the_library_cannot_open_offers_the_other_packer()
    {
        string[] log = [@"\z\arm\addons\Meravos\Meravos.wrp DeWrp:Generic Error", "failed to open2"];
        var m = Assert.Single(BuildMessages.Explain(log, false, false, Tools));
        Assert.Equal((BuildLevel.Bad, "pboProject cannot open the WRP", BuildAction.PackWithHemtt), (m.Level, m.Head, m.Action));
        Assert.Contains("10.21", m.Text);
    }

    [Fact]
    public void Missing_files_are_named_and_only_a_failure_when_nothing_was_packed()
    {
        string[] log = [@"z\t\addons\yard\data\gdt\a.rvmat: missing file a3\map_data\nothing_co.paa", " ERROR the rest"];
        Assert.Contains(BuildMessages.Explain(log, false, true, Tools), m => m is { Level: BuildLevel.Warning, Head: "A file is missing" });
        Assert.Contains(BuildMessages.Explain(log, false, false, Tools), m => m is { Level: BuildLevel.Bad, Head: "A file is missing" });

        // HEMTT: a remark on every good build, errors when it stops.
        var good = BuildMessages.Explain([" WARN Addon name Meravos is not lowercase"], true, true, Tools);
        Assert.Equal((BuildLevel.Info, "Addon name Meravos is not lowercase"), (good[0].Level, good[0].Text));
        var bad = BuildMessages.Explain([" WARN Addon name Meravos is not lowercase", "error[L-C01]: something", " ERROR Failed"], true, false, Tools);
        Assert.Equal(2, bad.Count(m => m.Level == BuildLevel.Bad));
        Assert.Single(BuildMessages.Explain([], true, false, Tools), m => m.Level == BuildLevel.Bad);
    }
}

public class GameFilesTests
{
    private static TerrainWorld World(OutsideMap outside = OutsideMap.Sea)
    {
        var w = new TerrainWorld("Skaros", new HeightField(256, 256, 8, new float[256 * 256])) { AddonPath = @"z\arm\addons\Skaros" };
        w.Places = [new PlaceName("Áno \"Skala\"", "NameVillage", 1000.5f, 700)];
        return w;
    }

    private static readonly GameSettings Settings = new() { Title = "Skaros \"the red\"", Author = "Somebody", Base = "Stratis", Latitude = 36.4, Longitude = 25.4, Loading = "One\nTwo" };

    private static GamePictures Pictures(byte[]? menu = null, string from = "a") => new(() => new byte[2048 * 2048 * 4], from, () => (90, 80, 60), menu);

    [Fact]
    public void A_new_terrain_gets_all_its_files_and_a_change_only_what_it_concerns()
    {
        using var t = new TempFolder();
        var (world, folder, store) = (World(), t.File("Skaros"), t.File("written.json"));
        GameFiles Plan(GameSettings s, byte[]? menu = null, string from = "a") => new(world, folder, s, new WrittenFiles(store), Pictures(menu, from), ["CUP_Trees", "a3_map_stratis"], []);

        var first = Plan(Settings);
        Assert.False(first.ConfigIsYours);
        Assert.Equal([GameFiles.Config, GameFiles.MapInfos, GameFiles.Names, GameFiles.Prefix, GameFiles.RoadTypes, GameFiles.MapPictureFile], first.Write());
        Assert.Equal(GameFileState.NotNeeded, first.Files.Single(f => f.Name == GameFiles.Surfaces).State);
        Assert.Equal(@"z\arm\addons\Skaros", File.ReadAllText(Path.Combine(folder, GameFiles.Prefix)));
        Assert.Empty(Plan(Settings).ToWrite); // also with a list read anew

        // What a reader of configs finds in them.
        var own = OwnConfig.Read(Path.Combine(folder, GameFiles.Config), null)!;
        Assert.Equal(("Skaros", "Stratis", "Somebody", 36.4, 25.4, "6/7/2035", false, 2), (own.Class, own.Base, own.Author, own.Latitude, own.Longitude, "6/7/2035", own.LandOutside, own.LoadingTexts));
        Assert.Equal(@"z\arm\addons\Skaros\data\picturemap_ca.paa", own.MapPicture);
        var place = Assert.Single(PlaceNames.Read(Path.Combine(folder, GameFiles.Config)));
        Assert.Equal((1000.5f, 700f, "NameVillage"), (place.X, place.Z, place.Type));
        var text = File.ReadAllText(Path.Combine(folder, GameFiles.Config));
        Assert.Contains("""requiredAddons[] = { "A3_Map_Stratis", "CUP_Trees" };""", text);
        Assert.Contains("newRoadsShape = \"\";", text);
        Assert.Contains("\"Skaros \"\"the red\"\"\"", text);
        Assert.Contains("class arm_Skaros\r\n", text);
        Assert.NotEqual(0xEF, File.ReadAllBytes(Path.Combine(folder, GameFiles.Config))[0]); // no byte order mark

        // Land around it needs a picture of its own; the roads a line once there are some.
        Assert.Equal([GameFiles.MapInfos, GameFiles.OutsideFile], Plan(Settings with { Outside = OutsideMap.Land }).Write());
        File.WriteAllText(Path.Combine(folder, "data", "roads", "roads.shp"), "");
        Assert.Equal([GameFiles.Config, GameFiles.MapPictureFile, GameFiles.OutsideFile], Plan(Settings with { Outside = OutsideMap.Land }, from: "painted since").ToWrite.Select(f => f.Name));
        Assert.Equal([GameFiles.Config, @"data\ui_Skaros_ca.paa"], Plan(Settings with { Outside = OutsideMap.Land }, new byte[1024 * 512 * 4]).Write());
        var shot = PaaImage.Load(Path.Combine(folder, "data", "ui_Skaros_ca.paa"));
        Assert.Equal((1024, 512, PaaFormat.Dxt5, 8), (shot.Width, shot.Height, shot.Format, shot.Mips.Count));
        Assert.Contains(@"pictureShot = ""z\arm\addons\Skaros\data\ui_Skaros_ca.paa""", File.ReadAllText(Path.Combine(folder, GameFiles.Config)));
        Assert.Empty(Plan(Settings with { Outside = OutsideMap.Land }).ToWrite);
    }

    [Fact]
    public void All_water_can_look_like_the_river_of_Livonia()
    {
        using var t = new TempFolder();
        GameFiles Plan(GameSettings s) => new(World(), t.File("Skaros"), s, new WrittenFiles(t.File("written.json")), Pictures(), [], []);
        Plan(Settings).Write();
        var config = Path.Combine(t.File("Skaros"), GameFiles.Config);
        Assert.Null(OwnConfig.Read(config, null)!.Water);
        Assert.DoesNotContain("Enoch", File.ReadAllText(config));

        Assert.Equal([GameFiles.Config], Plan(Settings with { RiverWater = true }).Write());
        var text = File.ReadAllText(config);
        Assert.Equal("#waterriver", OwnConfig.Read(config, null)!.Water);
        Assert.Contains("""requiredAddons[] = { "A3_Map_Stratis", "A3_Map_Enoch" };""", text);
        var worlds = ConfigParser.Parse(PlaceNames.WithIncludes(PlaceNames.WithoutComments(text), t.File("Skaros"), null, 0)).Class("CfgWorlds")!;
        Assert.Equal(["Sea", "Underwater", "WaterExPars"], worlds.Class("Stratis")!.Classes.Select(c => c.Name)); // the game has to know what they are made from
        Assert.Equal(0.25, worlds.Class("Skaros")!.Class("WaterExPars")!.GetNumber("fogDensity"));

        Assert.False((Settings with { Base = "Enoch", RiverWater = true }).WritesRiverWater); // has it anyway
    }

    [Fact]
    public void A_file_changed_by_hand_is_only_read_from_then_on()
    {
        using var t = new TempFolder();
        var (world, folder, written) = (World(), t.File("Skaros"), new WrittenFiles(null));
        GameFiles Plan(GameSettings s) => new(world, folder, s, written, Pictures(), [], []);
        Plan(Settings).Write();

        // One of the others: the rest is still the editor's.
        File.AppendAllText(Path.Combine(folder, GameFiles.Names), "class Mine { };");
        var after = Plan(Settings with { Title = "Other", Latitude = 10 });
        Assert.Equal(GameFileState.Yours, after.Files.Single(f => f.Name == GameFiles.Names).State);
        Assert.Contains("class Mine", after.Files.Single(f => f.Name == GameFiles.Names).Text);
        Assert.Equal([GameFiles.Config, GameFiles.MapInfos], after.Write());

        // config.cpp: nothing is written any more, but a missing prefix, which HEMTT needs.
        File.AppendAllText(Path.Combine(folder, GameFiles.Config), "// mine\r\n");
        File.Delete(Path.Combine(folder, GameFiles.Prefix));
        File.Delete(Path.Combine(folder, GameFiles.RoadTypes));
        var yours = Plan(Settings with { Title = "Third" });
        Assert.True(yours.ConfigIsYours);
        Assert.Equal([GameFiles.Prefix], yours.Write());
        Assert.EndsWith("// mine\r\n", File.ReadAllText(Path.Combine(folder, GameFiles.Config)));

        // Put aside by pboProject at this moment, it is still there.
        File.Move(Path.Combine(folder, GameFiles.Config), Path.Combine(folder, GameFiles.Config + ".ignore"));
        Assert.True(Plan(Settings).ConfigIsYours);
        Assert.Empty(Plan(Settings).ToWrite);
    }

    [Fact]
    public void Surfaces_of_ones_own_are_told_to_the_game()
    {
        using var t = new TempFolder();
        var plan = new GameFiles(World(), t.File("Skaros"), Settings, new WrittenFiles(null), Pictures(), [],
            [new GroundSurface("grass", null, @"a3\map_data\gdt_strgrass_co.paa"), new GroundSurface("lava", null, @"z\arm\addons\Skaros\data\gdt\lava_CO.paa")]);
        var file = plan.Files.Single(f => f.Name == GameFiles.Surfaces);
        Assert.Equal(GameFileState.ToWrite, file.State);
        var classes = ConfigParser.Parse(file.Text).Class("CfgSurfaces")!.Classes;
        Assert.Equal("lava_*", Assert.Single(classes, c => c.Name != "Default").GetString("files"));
        Assert.Contains("#include \"surfaces.hpp\"", plan.Files[0].Text);
        foreach (var f in plan.Files.Where(f => f.Name.EndsWith("pp") || f.Name.EndsWith("cfg"))) ConfigParser.Parse(f.Text);
        Assert.True(GameFiles.IsClassName("Skaros_2"));
        Assert.False(GameFiles.IsClassName("2nd"));
        Assert.False(GameFiles.IsClassName("Ágios"));
    }
}

public class SatellitePictureTests
{
    [Fact]
    public void Tiles_come_together_without_their_overlap()
    {
        // 2 x 2 tiles of 64 m, 48 m apart; every tile has its own colour. The terrain is 80 m wide.
        var data = new byte[2, 2][][];
        byte[][] colours = [[250, 0, 0], [0, 250, 0], [0, 0, 250], [250, 250, 250]];
        for (int c = 0; c < 2; c++)
            for (int r = 0; r < 2; r++)
            {
                var p = new byte[64 * 64 * 4];
                for (int i = 0; i < p.Length; i += 4) { colours[c + 2 * r].CopyTo(p, i); p[i + 3] = 255; }
                data[c, r] = [BlockEncoder.Encode(p, 64, 64, BlockFormat.Bc1)];
            }
        var tiles = new SatelliteTileSet(2, 2, 64, 48, -8, 88, new string?[2, 2], new string?[2, 2]);
        var made = SatellitePicture.Render(new SatelliteTextures(tiles, BlockFormat.Bc1, 64, 64, 1, data), 80, 40);
        (int, int, int) At(int x, int y) => (made[(y * 40 + x) * 4] / 100, made[(y * 40 + x) * 4 + 1] / 100, made[(y * 40 + x) * 4 + 2] / 100);
        Assert.Equal((2, 0, 0), At(0, 0));
        Assert.Equal((2, 0, 0), At(23, 23)); // 48 m is where the next tile takes over
        Assert.Equal((0, 2, 0), At(24, 23));
        Assert.Equal((0, 0, 2), At(23, 24));
        Assert.Equal((2, 2, 2), At(39, 39));
        var edge = SatellitePicture.Edge(made, 40);
        Assert.InRange(edge.R, 100, 200);
    }
}

public class ArmaLauncherTests
{
    private static PlayJob Job(PlayStart start) => new("Meravos", start, 6593.25f, 5432.5f, 42.6f, 80, 90, -30, new DateOnly(2035, 6, 24), new TimeOnly(9, 0), PlayWeather.Rain, true, [@"C:\My Mods\@Meravos", @"C:\@CBA_A3"]);

    [Fact]
    public void On_foot_a_soldier_stands_below_the_camera()
    {
        var a = ArmaLauncher.Arguments(Job(PlayStart.OnFoot), "");
        Assert.Contains(@"-mod=C:\My Mods\@Meravos;C:\@CBA_A3", a);
        Assert.Contains("-window", a);
        Assert.StartsWith("-init=playScriptedMission ['Meravos',{private _u=", a[^1]);
        Assert.Contains("'B_Soldier_F',[6593.25,5432.5,0]", a[^1]);
        Assert.Contains("setDir 90;", a[^1]);
        Assert.Contains("setDate [2035,6,24,9,0]", a[^1]);
        Assert.DoesNotContain('"', a[^1]);
    }

    [Fact]
    public async Task Eden_opens_a_mission_on_the_terrain_and_a_game_that_ends_at_once_is_noticed()
    {
        using var t = new TempFolder();
        var f = new FakeTools(t);
        var log = new List<string>();
        Assert.Null(await ArmaLauncher.StartAsync(f.Tools, Job(PlayStart.Eden), f.Work, log.Add, TestContext.Current.CancellationToken, patience: 1500));
        var file = Path.Combine(f.Work, "play", "DTS_Test.Meravos", "mission.sqm");
        var m = ConfigParser.ParseFile(file);
        Assert.Equal([6593.25, 80, 5432.5], m.ClassAt("EditorData/Camera")!.GetNumbers("pos")!);
        var dir = m.ClassAt("EditorData/Camera")!.GetNumbers("dir")!;
        Assert.Equal(1, dir.Sum(d => d * d), 4);
        Assert.True(dir[0] > 0.8 && dir[1] < -0.4 && Math.Abs(dir[2]) < 1e-4); // east and down
        Assert.Equal(9, m.ClassAt("Mission/Intel")!.GetNumber("hour"));
        Assert.Contains("mission.sqm", File.ReadAllText(Path.Combine(f.Work, "played.txt")));

        var broken = f.Tools with { Game = Path.Combine(f.Work, "DSSignFile.cmd") };
        Assert.Contains("ended again", await ArmaLauncher.StartAsync(broken, Job(PlayStart.OnFoot), f.Work, log.Add, TestContext.Current.CancellationToken, patience: 1500));
        Assert.Contains("not found", await ArmaLauncher.StartAsync(new BuildTools(), Job(PlayStart.OnFoot), f.Work, log.Add, TestContext.Current.CancellationToken));
    }
}
