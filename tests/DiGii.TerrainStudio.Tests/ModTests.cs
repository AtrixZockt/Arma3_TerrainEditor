using System.Text;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The addons of the game and of mods: where a file comes from, putting mods on the project drive, and what a terrain uses of them.</summary>
public class ModTests
{
    internal const string House = @"my\houses\house.p3d", Shed = @"a3\structures\shed.p3d", Bunker = @"gm\structures\bunker.p3d", Tree = @"hand\plants\tree.p3d";

    /// <summary>
    /// The game with a shed, an encrypted DLC, a mod in the game's folder, and one from the Workshop: a house with a door as a part,
    /// a texture, a material in another addon and that one's texture, and beside them things nobody asked for.
    /// </summary>
    internal static GameClasses Install(TempFolder t, string? cache = null)
    {
        string game = t.File("game"), mod = t.File("workshop/77");
        Pbo(Path.Combine(game, "Addons", "structures.pbo"), @"a3\structures", [("shed.p3d", Box(4, 3, 4)), ("config.bin", Config("A3_Structures", Class("House"), Class("Land_Shed", "House", "\\" + Shed)))]);
        Ebo(Path.Combine(game, "GM", "addons", "gm_structures.ebo"), @"gm\structures");
        Ebo(Path.Combine(game, "Other", "addons", "other.ebo"), "other");
        Directory.CreateDirectory(Path.Combine(game, "Dta", "addons")); // no DLC: nothing in it is encrypted
        Pbo(Path.Combine(game, "@Hand", "addons", "plants.pbo"), @"hand\plants", [("tree.p3d", [1])]);
        Pbo(Path.Combine(game, "@Twice", "addons", "houses.pbo"), @"twice", [("house.p3d", [1])]);
        File.WriteAllText(Path.Combine(game, "@Twice", "meta.cpp"), "publishedid = 77;\n");
        Pbo(Path.Combine(mod, "addons", "houses.pbo"), @"my\houses",
        [
            ("house.p3d", Box(8, 4, 6, @"my\houses\data\wall_co.paa", @"\my\mats\wall.rvmat", @"proxy:\my\houses\door.001", @"a3\data\glass_ca.paa")),
            ("door.p3d", [1, 2]), ("unused.p3d", new byte[9000]), (@"data\wall_co.paa", [3]), (@"data\wall_nohq.paa", [4]), (@"data\other_co.paa", new byte[50]),
            ("config.bin", Config("My_Houses", Class("Land_My_House", "House", "\\" + House))), (@"sheds\config.bin", Config("My_Sheds")), (@"sheds\shed.p3d", [5]),
        ]);
        Pbo(Path.Combine(mod, "addons", "mats.pbo"), @"my\mats", [("wall.rvmat", Text("class Stage1\r\n{\r\n\ttexture=\"my\\houses\\data\\wall_nohq.paa\";\r\n};")), ("config.bin", Config("My_Mats"))]);
        File.WriteAllText(Path.Combine(mod, "mod.cpp"), "name = \"My mod\";\n");
        return GameClasses.Load(game, [(77ul, mod)], cache, stop: TestContext.Current.CancellationToken);
    }

    [Fact]
    public void Every_file_of_the_game_tells_the_addon_it_comes_from()
    {
        using var t = new TempFolder();
        for (int round = 0; round < 2; round++) // read, then from the cache
        {
            var g = Install(t, t.File("cache.bin"));
            Assert.Empty(g.Problems);
            var house = g.Locate("\\MY\\Houses\\house.p3d")!.Value;
            Assert.Equal(("My mod", 77ul, "house.p3d"), (house.Addon.Mod.Name, house.Addon.Mod.WorkshopId, house.Inside));
            Assert.Equal(["My_Houses"], house.Addon.PatchesOf(house.Inside));
            Assert.Equal(["My_Sheds"], house.Addon.PatchesOf(@"sheds\shed.p3d")); // the config nearest above it
            Assert.NotNull(house.Entry);
            Assert.Equal(("Arma 3", true), (g.Locate(Shed)!.Value.Addon.Mod.Name, g.Locate(Shed)!.Value.Addon.Mod.IsGame));
            Assert.Null(g.Locate(@"my\houses\nothing.p3d"));
            Assert.Null(g.Locate(@"nowhere\x.p3d"));

            // An encrypted DLC says only which folder is its own.
            var bunker = g.Locate(Bunker)!.Value;
            Assert.Equal(("Global Mobilization", true, true, null), (bunker.Addon.Mod.Name, bunker.Addon.Mod.IsCreatorDlc, bunker.Addon.Encrypted, bunker.Entry));
            Assert.True(g.Locate(@"other\x.p3d")!.Value.Addon.Mod.IsCreatorDlc);

            // Mods in the game's folder count, but not a second time.
            Assert.Equal(("Hand", 0ul), (g.Locate(Tree)!.Value.Addon.Mod.Name, g.Locate(Tree)!.Value.Addon.Mod.WorkshopId));
            Assert.Null(g.Locate(@"twice\house.p3d"));
            Assert.Equal(["houses.pbo", "mats.pbo"], g.AddonsOf(house.Addon.Mod).Select(a => Path.GetFileName(a.File)));
            Assert.Equal(["Global Mobilization", "Hand", "My mod", "Other"], g.Mods.Where(m => !m.IsGame).Select(m => m.Name).Order());
        }
    }

    [Fact]
    public void Creator_DLCs_are_known_by_folder_path_and_class()
    {
        Assert.Equal("Global Mobilization", CreatorDlcs.OfFolder("gm"));
        Assert.Equal("Spearhead 1944", CreatorDlcs.OfPath(@"WW2\SPE_Structures\x.p3d"));
        Assert.Equal("Western Sahara", CreatorDlcs.OfPath(@"lxws\x.p3d"));
        Assert.Null(CreatorDlcs.OfPath(@"gmx\x.p3d"));
        Assert.Null(CreatorDlcs.OfPath(@"a3\gm\x.p3d"));
        Assert.Equal("S.O.G. Prairie Fire", CreatorDlcs.OfClass("Land_vn_hut_01"));
        Assert.Null(CreatorDlcs.OfClass("Land_Shed"));
    }

    [Fact]
    public void Only_what_a_model_needs_is_put_on_the_drive_and_nothing_there_is_touched()
    {
        using var t = new TempFolder();
        var g = Install(t);
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Root);
        var plan = Assert.Single(ModUnpacker.Plan(g, [House, Shed, Bunker, @"nowhere\x.p3d", "\\" + House], drive, stop: TestContext.Current.CancellationToken));
        Assert.Equal(("My mod", 5), (plan.Mod.Name, plan.NeededFiles)); // the house, its door, its texture, the material and that one's texture
        Assert.Equal(11, plan.All.Sum(a => a.Files));
        Assert.True(plan.AllBytes > plan.NeededBytes + 150);

        drive.Write(@"my\houses\data\wall_co.paa", "mine");
        var said = new List<(long Bytes, string Addon)>();
        var r = ModUnpacker.Unpack(plan.Needed, drive, new Told(said), TestContext.Current.CancellationToken);
        Assert.Equal((4, 1, 0), (r.Files, r.Kept, r.Problems.Count));
        Assert.Equal(r.Bytes, said[^1].Bytes);
        Assert.Contains(said, s => s.Addon == "mats.pbo");
        Assert.Equal("mine", File.ReadAllText(drive.Resolve(@"my\houses\data\wall_co.paa")));
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(drive.Resolve(@"my\houses\door.p3d")));
        Assert.Equal([@"my\houses\data\wall_co.paa", @"my\houses\data\wall_nohq.paa", @"my\houses\door.p3d", House, @"my\mats\wall.rvmat"], drive.Files());

        // Now there is nothing left to do for the house. The whole mod: the rest, but no packed config beside its source.
        Assert.Empty(ModUnpacker.Plan(g, [House], drive, stop: TestContext.Current.CancellationToken));
        drive.Write(@"my\mats\config.cpp", "class CfgPatches {};");
        var whole = Assert.Single(ModUnpacker.Plan(g, [@"my\houses\unused.p3d"], drive, stop: TestContext.Current.CancellationToken));
        Assert.Equal((1, 6), (whole.NeededFiles, whole.All.Sum(a => a.Files)));
        r = ModUnpacker.Unpack(whole.All, drive, stop: TestContext.Current.CancellationToken);
        Assert.Equal((5, 0), (r.Files, r.Problems.Count));
        Assert.True(drive.Exists(@"my\houses\config.bin"));
        Assert.False(drive.Exists(@"my\mats\config.bin"));
    }

    private sealed class Told(List<(long, string)> to) : IProgress<(long, string)> { public void Report((long, string) value) => to.Add(value); }

    [Fact]
    public void Nothing_is_written_outside_the_drive()
    {
        Assert.Equal(@"my\a\b.p3d", ModUnpacker.SafePath("my", "a/b.p3d"));
        foreach (var (prefix, name) in new[] { ("my", @"..\..\evil.exe"), ("..", "x"), (@"C:\Windows", "x"), ("my", "a:b"), ("my", @"con.txt"), ("my", @"a\nul"), ("my", "dot."), ("my", "a\u0001b"), ("", ""), ("my", new string('x', 250)) })
            Assert.Null(ModUnpacker.SafePath(prefix, name));

        using var t = new TempFolder();
        Pbo(Path.Combine(t.File("mod"), "addons", "bad.pbo"), "bad", [(@"..\..\evil.p3d", [1]), ("good.p3d", [2])]);
        var g = GameClasses.Load(null, [(5ul, t.File("mod"))], null, stop: TestContext.Current.CancellationToken);
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Root);
        var r = ModUnpacker.Unpack(Assert.Single(ModUnpacker.Plan(g, [@"bad\good.p3d"], drive, stop: TestContext.Current.CancellationToken)).All, drive, stop: TestContext.Current.CancellationToken);
        Assert.Equal(1, r.Files);
        Assert.Contains("1 files with names", Assert.Single(r.Problems));
        Assert.Equal([@"bad\good.p3d"], drive.Files());
        Assert.Empty(Directory.GetFiles(t.Path, "evil*", SearchOption.AllDirectories));
    }

    [Fact]
    public void The_terrain_itself_is_never_unpacked_over_its_sources_and_stopping_stops()
    {
        using var t = new TempFolder();
        Pbo(Path.Combine(t.File("mod"), "addons", "island.pbo"), @"z\me\addons\island", [("island.wrp", [1]), (@"data\own.p3d", Text("", @"z\me\addons\island\data\x_co.paa", "")), (@"data\x_co.paa", [2])]);
        var g = GameClasses.Load(null, [(5ul, t.File("mod"))], null, stop: TestContext.Current.CancellationToken);
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Root);
        string own = @"z\me\addons\island\data\own.p3d";
        Assert.Empty(ModUnpacker.Plan(g, [own], drive, @"Z\me\addons\Island\", TestContext.Current.CancellationToken));
        var plan = Assert.Single(ModUnpacker.Plan(g, [own], drive, @"z\me\addons\isl", TestContext.Current.CancellationToken));
        Assert.Equal(2, plan.NeededFiles);

        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => ModUnpacker.Unpack(plan.All, drive, stop: stop.Token));
        Assert.Throws<OperationCanceledException>(() => ModUnpacker.Plan(g, [own], drive, stop: stop.Token));
        Assert.Empty(drive.Files());

        // Steam took the file away in between.
        File.Delete(Path.Combine(t.File("mod"), "addons", "island.pbo"));
        Assert.Contains("island.pbo", Assert.Single(ModUnpacker.Unpack(plan.All, drive, stop: TestContext.Current.CancellationToken).Problems));
    }

    [Fact]
    public void What_a_config_requires_is_read_from_its_text()
    {
        Assert.Equal(["A3_Map_Stratis", "My_Houses"], UsedContent.RequiredIn("""
            #include "x.hpp"
            class CfgPatches { class Island {
                // requiredAddons[] = { "Old" };
                units[] = { "Not_This" }; url = "http://x.y";
                requiredAddons [] =
                {
                    "A3_Map_Stratis", /* "Commented", */
                    "My_Houses" // the houses
                };
            }; };
            """));
        Assert.Empty(UsedContent.RequiredIn("class CfgPatches {};"));
        Assert.Empty(UsedContent.RequiredIn("requiredAddons[] = {};"));
    }

    internal static TerrainWorld Island(params (string Model, int Count)[] objects)
    {
        var w = new TerrainWorld("Island", new HeightField(128, 128, 10, new float[128 * 128])) { AddonPath = @"z\me\addons\island" };
        foreach (var (model, count) in objects)
        {
            int m = w.Models.GetOrAdd(model);
            for (int i = 0; i < count; i++) w.Objects.Add(new WorldObject(w.Objects.Count + 1, m, System.Numerics.Matrix4x4.CreateTranslation(100 + 10 * i, 0, 100 + 20 * m), 0));
        }
        return w;
    }

    /// <summary>A drive with the terrain's own folder, a rock somebody put there by hand, and the mod's texture its ground uses.</summary>
    internal static ProjectDrive Drive(TempFolder t, string config = "class CfgPatches { class Island { requiredAddons[] = { \"A3_Structures\", \"My_Mats\" }; }; };")
    {
        var drive = new ProjectDrive(t.File("P"));
        const string own = @"z\me\addons\island\";
        drive.Write(own + "config.cpp", config);
        drive.Write(own + @"data\gdt\layers.cfg", "class Layers { class grass { texture=\"\"; material=\"z\\me\\addons\\island\\data\\gdt\\grass.rvmat\"; }; class mud { material=\"my\\mats\\wall.rvmat\"; }; };");
        drive.Write(own + @"data\gdt\grass.rvmat", "class Stage1 { texture=\"my\\houses\\data\\wall_nohq.paa\"; };\r\nclass Stage2 { texture=\"z\\me\\addons\\island\\data\\gdt\\grass_co.paa\"; };");
        drive.Write(own + @"data\roads\roadslib.cfg", "class RoadTypesLibrary { class Road0001 { mainStrTex = \"a3\\roads\\asf_ca.paa\"; }; };");
        drive.Write(@"rocks\big\rock.p3d", "x");
        drive.Write(@"rocks\config.cpp", "class CfgPatches { class My_Rocks { units[] = {}; }; };");
        drive.Write(Shed, "x");
        return drive;
    }

    [Fact]
    public void A_terrain_tells_which_mods_and_DLCs_it_uses_and_what_its_config_lacks()
    {
        using var t = new TempFolder();
        var g = Install(t);
        var w = Island((Shed, 5), (House, 3), (@"my\houses\sheds\shed.p3d", 5), (Bunker, 2), (@"vn\hut.p3d", 1), (@"rocks\big\rock.p3d", 6), (@"z\me\addons\island\data\statue.p3d", 1), (@"lost\in\space\ship.p3d", 1), (Tree, 1));
        var o = w.Objects[^1];
        o.Deleted = true; // the tree: no longer used
        w.Objects[^1] = o;
        var u = new UsedContent(w, g, Drive(t), TestContext.Current.CancellationToken);

        Assert.Equal(["My mod", @"rocks\big", "Global Mobilization", @"lost\in\space", "S.O.G. Prairie Fire", "Arma 3"], u.Sources.Select(s => s.Name));
        var mod = u.Sources[0];
        Assert.Equal((8, 2, 4, 77ul), (mod.Objects, mod.Models, mod.NotOnDrive, mod.Mod!.WorkshopId)); // two models, the mud's material and the grass's texture
        Assert.Equal(["My_Sheds", "My_Houses", "My_Mats"], mod.Addons);
        Assert.Equal(["My_Rocks"], u.Sources[1].Addons); // from the config above it on the drive
        Assert.Equal((true, true), (u.Sources[2].IsCreatorDlc, u.Sources[2].Guessed));
        Assert.Equal(["gm_structures"], u.Sources[2].Addons);
        Assert.Equal((null, false), (u.Sources[3].Mod, u.Sources[3].IsCreatorDlc));
        Assert.True(u.Sources[4].IsCreatorDlc); // known by its path, though not installed
        Assert.Empty(u.Sources[4].Addons);
        Assert.Equal((5, 2), (u.Sources[5].Objects, u.Sources[5].Files.Count)); // the shed, and the road

        Assert.Equal(["A3_Structures", "My_Mats"], u.Required);
        Assert.Equal(["My_Sheds", "My_Houses", "My_Rocks", "gm_structures"], u.NotRequired);
        Assert.Equal("requiredAddons[] = { \"A3_Structures\", \"My_Mats\", \"My_Sheds\", \"My_Houses\", \"My_Rocks\", \"gm_structures\" };", u.RequiredAddonsLine());
        Assert.Contains("My mod: https://steamcommunity.com/sharedfiles/filedetails/?id=77", u.ModList());
        Assert.Contains("Global Mobilization (Creator DLC)", u.ModList());

        // A new terrain without a folder of its own yet.
        w.AddonPath = null;
        u = new UsedContent(w, g, new ProjectDrive(t.File("nowhere")), TestContext.Current.CancellationToken);
        Assert.Null(u.ConfigFile);
        Assert.Contains("My_Houses", u.NotRequired);
    }
}

internal static class DriveFiles
{
    public static void Write(this ProjectDrive drive, string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(drive.Resolve(path))!);
        File.WriteAllText(drive.Resolve(path), text, Encoding.Latin1);
    }

    public static IEnumerable<string> Files(this ProjectDrive drive) =>
        Directory.EnumerateFiles(drive.Root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(drive.Root, f)).Order(StringComparer.OrdinalIgnoreCase);
}
