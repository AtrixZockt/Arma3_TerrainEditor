using System.Numerics;
using System.Text;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Compositions;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Compositions of the game's editor: reading them, finding the model of each class, and turning them into prefabs.</summary>
public class CompositionTests
{
    [Fact]
    public void The_games_text_files_are_read()
    {
        var c = GameConfig.Read(Encoding.UTF8.GetBytes(""""
            // a comment
            #include "x.hpp"
            version=54;
            name = "He said ""no""; {}";
            init="first" \n "second ""x""" \n "";
            center[]={14005, -1.5e-3 , "a,b",{1,2}};
            class Vehicles : Base /* more */
            {
                class Item0 { type="Land_X"; };
                class Item1;
                delete Item2;
                more[] += {"y"};
            };
            """".Replace("\n", "\r\n")));
        Assert.Equal(("54", "He said \"no\"; {}", "first\nsecond \"x\"\n"), (c["version"], c["NAME"], c["init"]));
        Assert.Equal(["14005", "-1.5e-3", "a,b", "1", "2"], c.Array("center")!);
        var v = Assert.Single(c.Classes);
        Assert.Equal(("Vehicles", "Base", "Land_X"), (v.Name, v.Parent, Assert.Single(v.Classes)["type"]));
        Assert.Equal(["y"], v.Array("more")!);
        foreach (var bad in new[] { "class A {", "a=\"x", "class A { b[]={1,2; };", "}", "???" })
            Assert.Throws<InvalidDataException>(() => GameConfig.Read(Encoding.UTF8.GetBytes(bad)));
    }

    [Fact]
    public void A_class_has_the_model_its_addons_give_it()
    {
        using var t = new TempFolder();
        string game = t.File("game"), mods = t.File("mods"), cache = t.File("cache.bin");
        Pbo(Path.Combine(game, "Addons", "a.pbo"), ("readme.txt", [1, 2, 3]), ("config.bin", Config("A3_A", Class("All"), Class("AllVehicles", "All"), Class("Static", "All"), Class("House", "Static", "bmp"),
            Class("Land_Shed", "House", @"\A3\Structures\shed.p3d"), Class("Land_Shed_Old", "Land_Shed"), Class("Car", "AllVehicles", @"\A3\car.p3d"), Class("Logic", "All"), Class("Module", "Logic"), Class("Land_Helper", "House"))));
        Pbo(Path.Combine(game, "Expansion", "Addons", "b.pbo"), (@"sub\config.bin", Config("A3_B", Class("Land_Palm", "House", @"a3\palm"))));
        Pbo(Path.Combine(mods, "77", "addons", "m.pbo"), ("config.cpp", Encoding.UTF8.GetBytes("class CfgPatches { class My_Mod {}; }; class CfgVehicles { class House; class Land_Mine: House { model=\"\\my\\mine.p3d\"; }; class Land_Shed: House { model=\"\\my\\shed.p3d\"; }; };")));
        File.WriteAllText(Path.Combine(mods, "77", "mod.cpp"), "name = \"My mod\";\n");
        Pbo(Path.Combine(mods, "78", "addons", "broken.pbo"), ("config.bin", [0, 1, 2]));
        File.WriteAllText(Path.Combine(mods, "78", "addons", "none.pbo"), "this is no addon file");
        var items = new[] { (77ul, Path.Combine(mods, "77")), (78ul, Path.Combine(mods, "78")), (79ul, Path.Combine(mods, "79")) };

        for (int round = 0; round < 3; round++)
        {
            var g = GameClasses.Load(game, items, cache, stop: TestContext.Current.CancellationToken);
            Assert.Equal((5, round == 0 ? 5 : 2), (g.AddonFiles, g.ReadAnew)); // the two that are broken are tried each time
            Assert.Equal(2, g.Problems.Count);
            Assert.Equal((@"A3\Structures\shed.p3d", GameClassKind.Object, "Arma 3"), (g.Find("land_shed")!.Model, g.Find("land_shed")!.Kind, g.Find("land_shed")!.Source.Name)); // the game's word counts, not the mod's
            Assert.Equal(@"A3\Structures\shed.p3d", g.Find("Land_Shed_Old")!.Model);
            Assert.Equal((@"a3\palm.p3d", "Apex", true), (g.Find("Land_Palm")!.Model, g.Find("Land_Palm")!.Source.Name, g.Find("Land_Palm")!.Source.IsGame));
            Assert.Equal((@"my\mine.p3d", "My mod", 77ul), (g.Find("Land_Mine")!.Model, g.Find("Land_Mine")!.Source.Name, g.Find("Land_Mine")!.Source.WorkshopId));
            Assert.Equal((GameClassKind.Vehicle, GameClassKind.Logic), (g.Find("Car")!.Kind, g.Find("Module")!.Kind));
            Assert.Null(g.Find("Land_Helper")!.Model);
            Assert.Null(g.Find("Rifle"));
            Assert.Equal(("My mod", null), (g.OwnerOf("my_mod")?.Name, g.OwnerOf("other")?.Name));
        }
        File.WriteAllText(cache, "garbage");
        Assert.Equal(5, GameClasses.Load(game, items, cache, stop: TestContext.Current.CancellationToken).ReadAnew);
    }

    [Fact]
    public void Packed_files_of_an_addon_are_unpacked()
    {
        // abc as it is, then 7 bytes from 3 back (they repeat), then one more.
        byte[] packed = [0b0001_0111, (byte)'a', (byte)'b', (byte)'c', 3, 0x04, (byte)'!'];
        Assert.Equal("abcabcabca!", Encoding.ASCII.GetString(PboFile.Unpack(packed, 11)));
        Assert.Throws<InvalidDataException>(() => PboFile.Unpack(packed, 30));
    }

    [Fact]
    public void Profiles_and_workshop_items_are_found()
    {
        Assert.Equal("[OSG] J. Jäger", ArmaFolders.Decode("[OSG]%20J%2e%20J%c3%a4ger"));
        Assert.Equal("100% ä🙂", ArmaFolders.Decode("100% ä🙂"));
        using var t = new TempFolder();
        var others = Path.Combine(t.File("docs"), "Arma 3 - Other Profiles");
        Directory.CreateDirectory(Path.Combine(others, "backup"));
        Directory.CreateDirectory(Path.Combine(others, "Dev%202", "compositions"));
        Directory.CreateDirectory(Path.Combine(t.File("docs"), "Arma 3"));
        Assert.Equal(["Dev 2"], ArmaFolders.Profiles(t.File("docs")).Select(p => p.Name));
        File.WriteAllText(Path.Combine(t.File("docs"), "Arma 3", "Some%20One.Arma3Profile"), "");
        Assert.Equal(["Some One", "Dev 2"], ArmaFolders.Profiles(t.File("docs")).Select(p => p.Name));
        Assert.Empty(ArmaFolders.Profiles(t.File("nowhere")));

        var item = Path.Combine(t.File("steam"), "steamapps", "workshop", "content", "107410", "123");
        Write(item, "", null);
        Directory.CreateDirectory(Path.Combine(item, "..", "124"));
        var items = ArmaFolders.WorkshopItems([t.File("steam"), t.File("nowhere")]).ToList();
        Assert.Equal(2, items.Count);
        var problems = new List<string>();
        var found = Assert.Single(CompositionFinder.InWorkshop(items, problems));
        Assert.Equal((123ul, null, "123", 0), (found.WorkshopId, found.Profile, found.Composition.Name, problems.Count));
        File.WriteAllText(Path.Combine(item, "composition.sqe"), "class items {");
        Assert.Empty(CompositionFinder.InWorkshop(items, problems));
        Assert.Single(problems);
    }

    private static void Write(string folder, string items, string? header, string center = "100,5,200")
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "composition.sqe"), $"version=54;\ncenter[]={{{center}}};\nclass items\n{{\n{items}\n}};\n");
        if (header is not null) File.WriteAllText(Path.Combine(folder, "header.sqe"), header);
    }

    private static int number;
    private static string Thing(string type, float x, float y, float z, float over = 0, string angles = "", string more = "", string kind = "Object") => FormattableString.Invariant(
        $"class Item{number++} {{ dataType=\"{kind}\"; class PositionInfo {{ position[]={{{x},{y},{z}}}; {(angles.Length > 0 ? $"angles[]={{{angles}}};" : "")} }}; side=\"Empty\"; {(over != 0 ? FormattableString.Invariant($"atlOffset={over};") : "")} type=\"{type}\"; {more} }};\n");
    private static string Set(string property, string value) => $"class CustomAttributes {{ class Attribute0 {{ property=\"{property}\"; expression=\"x\"; class Value {{ class data {{ singleType=\"BOOL\"; value={value}; }}; }}; }}; nAttributes=1; }};";

    private static readonly string Shed = @"a3\shed.p3d", Sack = @"a3\sack.p3d";

    /// <summary>Two models: a shed whose zero point lies 2 m under the middle of its box, and a sack, 0.25 m. Trees, a mod and vehicles by their names.</summary>
    private static GameClasses Classes(TempFolder t)
    {
        Pbo(Path.Combine(t.File("game"), "Addons", "a.pbo"), ("config.bin", Config("A3_A", Class("AllVehicles"), Class("House"), Class("Land_Shed", "House", "\\" + Shed), Class("Land_Sack", "House", "\\" + Sack),
            Class("Car", "AllVehicles", @"\a3\car.p3d"), Class("Land_Nothing", "House"), Class("Weapon_Rifle", "House", @"\a3\weapons_f\DummyWeapon.p3d"), Class("Land_Empty", "House", @"\a3\weapons_f\empty.p3d"))));
        Pbo(Path.Combine(t.File("mod"), "addons", "m.pbo"), ("config.bin", Config("My_Mod", Class("Land_Mine", "House", @"\my\mine.p3d"))));
        return GameClasses.Load(t.File("game"), [(77ul, t.File("mod"))], null, stop: TestContext.Current.CancellationToken);
    }

    private static Vector3? Center(string model) => model == Shed ? new(0, 2, 0) : model == Sack ? new(0, 0.25f, 0) : null;

    [Fact]
    public void A_composition_tells_what_it_holds_and_needs()
    {
        using var t = new TempFolder();
        var folder = t.File("My%20camp");
        Write(folder, Thing("Land_Shed", 0, 2, 0)
            + $"class Item900 {{ dataType=\"Layer\"; name=\"x\"; class Entities {{ items=2; {Thing("land_sack", 3, 0.25f, 0, more: Set("ENH_objectScaling", "2"))} class Item901 {{ dataType=\"Layer\"; class Entities {{ {Thing("Land_Sack", 4, 0.25f, 0, more: Set("hideObject", "1"))} }}; }}; }}; }};"
            + $"class Item902 {{ dataType=\"Group\"; class Entities {{ {Thing("B_Soldier_F", 1, 0, 1)}{Thing("Car", 1, 0, 1)} }}; class CrewLinks {{}}; }};"
            + Thing("Car", 9, 1, 9) + Thing("Weapon_Rifle", 9, 1, 9) + Thing("Land_Empty", 9, 1, 9) + Thing("Land_Mine", 5, 1, 5) + Thing("land_gm_wall_01", 6, 1, 6) + Thing("Land_gm_wall_01", 7, 1, 6) + Thing("Land_Strange", 7, 1, 6) + Thing("Land_Nothing", 7, 1, 6)
            + Thing("ModuleX", 0, 0, 0, kind: "Logic") + Thing("", 0, 0, 0, kind: "Marker"),
            "version=54;\nname=\"The \"\"camp\"\"\";\nauthor=\"Someone\";\nrequiredAddons[]=\n{\n\t\"A3_A\",\n\t\"My_Mod\"\n};\n");
        var c = Composition.Read(folder);
        Assert.Equal(("The \"camp\"", "Someone", 11, 2, 2), (c.Name, c.Author, c.Objects.Count, c.Units, c.Extras));
        Assert.Equal(["A3_A", "My_Mod"], c.RequiredAddons);
        Assert.Equal((2f, true), (c.Objects[1].Scale, c.Objects[2].Hidden));

        var r = new CompositionReport(c, Classes(t), m => m == Shed || m == Sack);
        Assert.Equal(2, r.Usable); // the shed and the sack: not the hidden sack, the rifle on the ground or what has no model
        Assert.Equal((1, 3, 2, 3), (r.Count(LeftOut.NotOnDrive), r.Count(LeftOut.Unknown), r.Count(LeftOut.Vehicle), r.Count(LeftOut.Invisible)));
        Assert.Equal([("Arma 3", 7, 3, true), ("Global Mobilization", 2, 0, false), ("My mod?", 1, 0, true)], r.Needs.Select(n => (n.WorkshopId == 77 ? "My mod?" : n.Name, n.Objects, n.OnDrive, n.Installed)));
        Assert.Equal([("land_gm_wall_01", 2), ("Land_Strange", 1)], r.UnknownClasses);
        Assert.Equal([Shed, Sack], r.Models);
        Assert.Equal([1f, 2f], r.ToPrefab(Center).Items.Select(i => i.Scale));
        Assert.Empty(new CompositionReport(c, Classes(t), _ => false).ToPrefab(Center).Items);

        // Whose work it is stays with the prefab, also under another name.
        var store = new PrefabStore(t.File("prefabs"));
        store.Rename(store.Save(r.ToPrefab(Center, 77)), "Mine");
        var kept = Assert.Single(store.All).Prefab;
        Assert.Equal(("Mine", "Someone", 77ul), (kept.Name, kept.Author, kept.WorkshopId));
        Assert.Null(r.ToPrefab(Center).WorkshopId);

        File.Delete(Path.Combine(folder, "header.sqe"));
        Assert.Equal("My camp", Composition.Read(folder).Name);
    }

    [Fact]
    public void Heights_count_from_the_ground_even_on_top_of_other_things()
    {
        using var t = new TempFolder();
        // On flat ground at 5 m: sheds 4 m high, a sack beside them, and one on a roof, whose own number says 0 (it stands on the roof).
        Write(t.File("c"), Thing("Land_Shed", 0, 1, 0) + Thing("Land_Shed", 20, 1, 0, angles: "0,1.5707964,0") + Thing("Land_Sack", 5, -0.75f, 10) + Thing("Land_Sack", 0, 3.25f, 0)
            + Thing("Land_Sack", 8, 0.25f, 0, over: 1) + Thing("Land_Sack", 9, -1.75f, 0, over: -1), null, "100,6,200");
        var p = new CompositionReport(Composition.Read(t.File("c")), Classes(t), _ => true).ToPrefab(Center);
        Assert.Equal([0, 0, 0, 4, 1, -1], p.Items.Select(i => MathF.Round(i.Height, 3)));
        Assert.Equal(p.Items.Select(i => MathF.Round(i.Rise, 3)), p.Items.Select(i => MathF.Round(i.Height, 3)));
        Assert.Equal([(-10f, -5f), (10f, -5f), (-5f, 5f), (-10f, -5f), (-2f, -5f), (-1f, -5f)], p.Items.Select(i => (i.X, i.Y))); // about their middle
        Assert.Equal(90, p.Items[1].Heading, 3);
    }

    [Fact]
    public void What_was_left_behind_far_away_stays_out()
    {
        using var t = new TempFolder();
        var camp = string.Concat(Enumerable.Range(0, 12).Select(i => Thing("Land_Sack", i, 0.25f, 0)));
        Write(t.File("c"), camp + Thing("Land_Shed", 1200, 2, 0), null);
        var r = new CompositionReport(Composition.Read(t.File("c")), Classes(t), _ => true);
        Assert.Equal((12, 1), (r.Usable, r.Count(LeftOut.Stray)));
        Assert.Equal(5.5f, r.ToPrefab(Center).Items.Max(i => i.X)); // the middle is that of the camp
        // Two camps, or a thing at the end of the garden, are no strays.
        Write(t.File("d"), camp + string.Concat(Enumerable.Range(0, 5).Select(i => Thing("Land_Sack", 900 + i, 0.25f, 0))), null);
        Write(t.File("e"), camp + Thing("Land_Shed", 90, 2, 0), null);
        Assert.All(new[] { "d", "e" }, f => Assert.Equal(0, new CompositionReport(Composition.Read(t.File(f)), Classes(t), _ => true).Count(LeftOut.Stray)));
    }

    [Fact]
    public void On_a_slope_things_keep_their_own_height_over_the_ground()
    {
        using var t = new TempFolder();
        var things = new StringBuilder();
        var random = new Random(4);
        float Ground(float x, float z) => 50 + 0.2f * x - 0.1f * z;
        for (int i = 0; i < 40; i++)
        {
            float x = random.NextSingle() * 60, z = random.NextSingle() * 60, bump = (random.NextSingle() - 0.5f) * 0.2f; // no ground is a plane
            things.Append(Thing("Land_Sack", x, Ground(x, z) + bump + 0.25f, z));
        }
        things.Append(Thing("Land_Sack", 30, Ground(30, 30) + 0.25f + 3, 30, over: 3)).Append(Thing("Land_Sack", 31, Ground(31, 30) + 0.25f + 2.5f, 30)); // held up, and on top of something
        Write(t.File("c"), things.ToString(), null, "0,0,0");
        var p = new CompositionReport(Composition.Read(t.File("c")), Classes(t), _ => true).ToPrefab(Center);
        Assert.All(p.Items.Take(40), i => Assert.Equal(0, i.Height));
        Assert.Equal((3.0, 2.5), (Math.Round(p.Items[40].Height, 3), Math.Round(p.Items[41].Height, 1)));
        // As one piece it is as it was built: twelve metres further east lies 2.4 m higher.
        Assert.Equal(p.Items[40].Rise - p.Items[0].Rise, Ground(30, 30) + 3 - GroundOf(p.Items[0]), 0.11f);
        float GroundOf(Prefabs.PrefabItem i) => Ground(i.X - p.Items[40].X + 30, i.Y - p.Items[40].Y + 30);
    }
}

/// <summary>The compositions on this computer, where the game is installed: every one can be read, and they stand as they were built.</summary>
public class InstalledCompositionTests
{
    [Fact]
    public void Those_built_on_the_games_maps_stand_on_their_ground_and_slopes()
    {
        const string altis = @"E:\PDrive\a3\map_altis\Altis.wrp";
        var libraries = ArmaFolders.SteamLibraries();
        var items = ArmaFolders.WorkshopItems(libraries).ToList();
        Assert.SkipUnless(ArmaFolders.Game(libraries) is not null && File.Exists(altis) && items.Any(i => ArmaFolders.IsComposition(i.Folder)), "needs Arma 3 with compositions, and Altis on the project drive");
        using var t = new TempFolder();
        var problems = new List<string>();
        var found = CompositionFinder.InWorkshop(items, problems);
        Assert.Empty(problems);
        var classes = GameClasses.Load(ArmaFolders.Game(libraries), items, t.File("classes.bin"), stop: TestContext.Current.CancellationToken);
        Assert.True(classes.Count > 20_000, $"{classes.Count}");
        var drive = new ProjectDrive(@"E:\PDrive");
        var heights = WrpImporter.Load(altis).Heights;

        int onGround = 0, tilted = 0, along = 0;
        foreach (var f in found.Where(f => f.Composition.Center is { X: > 9000 or < 0 } or { Z: > 9000 }).Take(12))
        {
            var report = new CompositionReport(f.Composition, classes, drive.Exists);
            var models = new ModelLibrary();
            foreach (var m in report.Models) models.GetOrAdd(m);
            ModelBoundsReader.ReadAll(models, drive);
            var center = f.Composition.Center;
            var standing = f.Composition.Objects.Select(o => (Object: o, Info: classes.Find(o.Class))).Where(o => o.Info?.Model is { } m && models.TryGetIndex(m, out int i) && models[i].Center is not null)
                .Select(o =>
                {
                    models.TryGetIndex(o.Info!.Model!, out int i);
                    const double d = 180 / Math.PI;
                    var at = ObjectRotation.Compose(center + o.Object.Position, o.Object.Angles.Y * d, -o.Object.Angles.X * d, -o.Object.Angles.Z * d, 1);
                    var zero = Placement.ZeroPoint(at, models[i].Center!.Value);
                    bool inside = zero.X > 0 && zero.Z > 0 && zero.X < heights.SizeX && zero.Z < heights.SizeZ;
                    return (o.Object, Up: new Vector3(at.M21, at.M22, at.M23), Zero: zero, Off: inside ? zero.Y - o.Object.OverGround - heights.SurfaceHeight(zero.X, zero.Z) : 99);
                }).ToList();
            if (standing.Count < 10 || standing.Count(s => MathF.Abs(s.Off) < 0.02f) < standing.Count / 2) continue; // built on another map
            onGround += standing.Count(s => MathF.Abs(s.Off) < 0.02f);
            foreach (var s in standing.Where(s => MathF.Abs(s.Off) < 0.02f && s.Up.Y is < 0.9999f and > 0.9f))
            {
                tilted++;
                if (Vector3.Dot(s.Up, heights.Normal(s.Zero.X, s.Zero.Z)) > 0.9995f) along++;
            }
        }
        Assert.SkipUnless(onGround > 50, "no composition here was built on Altis");
        TestContext.Current.TestOutputHelper?.WriteLine($"{onGround} on the ground of Altis, {along} of {tilted} tilted ones lie along its slope");
        Assert.True(tilted == 0 || along > tilted * 0.6, $"{along} of {tilted}");
    }
}
