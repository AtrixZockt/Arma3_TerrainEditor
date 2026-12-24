using System.Text;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The names on the map: their file, what changed on both sides, the summits.</summary>
public class PlaceNameTests
{
    private const string Item0 = "class Item0\r\n{\r\n    name = \"Oros Aetos\";\r\n\tposition[]={3320.00,6565.00};\r\n\ttype=\"NameLocal\";\r\n\tradiusA=350;\r\n\tradiusB=350;\r\n\tangle=0;\r\n};\r\n";
    private static readonly string Item1 = Item0.Replace("Item0", "Item1").Replace("Oros Aetos", "Chora").Replace("3320.00,6565.00", "6600.00,5500.00").Replace("NameLocal", "NameCityCapital");

    private static void In(Action<string, string, string> test)
    {
        var folder = Directory.CreateTempSubdirectory("dts-names").FullName;
        try
        {
            var (config, names) = (Path.Combine(folder, "config.cpp"), Path.Combine(folder, "names.hpp"));
            File.WriteAllText(config, "class CfgWorlds\r\n{\r\n    class Own\r\n    {\r\n        class Names\r\n        {\r\n            #include \"names.hpp\"\r\n        };\r\n    };\r\n};\r\n");
            test(folder, config, names);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Only_what_changed_is_changed_in_the_file()
    {
        In((folder, config, names) =>
        {
            var comment = "// mine: \"do not touch\" { }\r\n";
            File.WriteAllText(names, comment + Item0 + Item1);
            var all = PlaceNames.Read(config);
            Assert.Equal((350, 350, 0f), (all[0].RadiusA, all[0].RadiusB, all[0].Angle));
            Assert.Empty(PlaceNames.Plan(config, all).Files);

            var other = new[] { all[0] with { Name = "Oros \"Aetos\"", X = 3321.5f }, all[1], new PlaceName("Órmos", "NameMarine", 100, 200) { Id = 9, Class = PlaceName.ClassFor("Órmos", all.Select(p => p.Class)), RadiusA = 500, RadiusB = 200, Angle = 12.5f } };
            var plan = PlaceNames.Plan(config, other);
            Assert.Equal((1, 1, 0), (plan.Added, plan.Changed, plan.Removed));
            var kept = plan.Write(Path.Combine(folder, "backups"), "Own")!;
            Assert.Equal(comment + Item0 + Item1, File.ReadAllText(Path.Combine(kept, "names.hpp")));
            Assert.Equal(comment + Item0.Replace("\"Oros Aetos\"", "\"Oros \"\"Aetos\"\"\"").Replace("3320.00", "3321.50") + Item1
                + "class Item2\r\n{\r\n    name = \"Órmos\";\r\n\tposition[]={100.00,200.00};\r\n\ttype=\"NameMarine\";\r\n\tradiusA=500;\r\n\tradiusB=200;\r\n\tangle=12.5;\r\n};\r\n", File.ReadAllText(names));

            PlaceNames.Plan(config, [all[1]]).Write(Path.Combine(folder, "backups"), "Own");
            Assert.Equal(comment + Item1, File.ReadAllText(names));
        });
    }

    [Theory]
    [InlineData("class Names {};")]
    [InlineData("class Names\n{\n};")]
    [InlineData("class Names\n{\n    // none yet\n};")]
    [InlineData("class Names { class Old { name = \"$STR_old\"; position[] = { 1, 2, 3 }; type = \"Hill\"; }; }; // one line")]
    [InlineData("class Names\n{\n    class Old { name = \"Old\"; position[] = {1,2}; type = \"Hill\"; speech[] = {\"x\"}; }; // the old one\n    class Never;\n    class Deep : Old\n    {\n        position[] = {5, 6};\n        class Inner { name = \"not me\"; };\n    };\n};")]
    public void Names_go_into_a_config_however_it_is_written(string written)
    {
        In((folder, config, _) =>
        {
            File.WriteAllText(config, "class CfgWorlds { class Own {\n" + written + "\n}; };");
            var before = PlaceNames.Read(config);
            var after = PlaceName.Numbered([.. before.Select(p => p with { X = p.X + 10, RadiusB = 44, Angle = 90 }), new("New", "NameVillage", 7, 8), new("Newer", "Hill", 9, 10)]);
            PlaceNames.Plan(config, after).Write(folder, "Own");
            var text = File.ReadAllText(config);
            Assert.Equal((0, 0, 0), PlaceMerge.Differences(PlaceNames.Read(config), after));
            Assert.Equal(after.Count, PlaceNames.Read(config).Count);
            foreach (var kept in new[] { "// none yet", "// one line", "speech[] = {\"x\"}", "}; // the old one\n", "class Never;", "\"$STR_old\"", ", 3 }", "not me" })
                Assert.Equal(written.Contains(kept), text.Contains(kept));
            Assert.Equal(written.Contains("{ 1, 2, 3 }"), text.Contains("{ 11.00, 2.00, 3 }"));

            PlaceNames.Plan(config, []).Write(folder, "Own");
            Assert.Empty(PlaceNames.Read(config));
        });
    }

    [Fact]
    public void The_encoding_of_the_file_stays_until_it_would_lose_letters()
    {
        In((folder, config, names) =>
        {
            File.WriteAllBytes(names, Encoding.Latin1.GetBytes("// Größe\r\n" + Item0));
            var all = PlaceNames.Read(config);
            PlaceNames.Plan(config, [all[0] with { X = 1 }]).Write(folder, "Own");
            Assert.Contains("// Größe", Encoding.Latin1.GetString(File.ReadAllBytes(names)));
            PlaceNames.Plan(config, [all[0] with { Name = "Όρος" }]).Write(folder, "Own");
            Assert.Contains("// Größe", File.ReadAllText(names));
            Assert.Equal("Όρος", PlaceNames.Read(config)[0].Name);

            File.WriteAllText(names, Item0, new UTF8Encoding(true));
            PlaceNames.Plan(config, [all[0] with { X = 2 }]).Write(folder, "Own");
            Assert.True(File.ReadAllBytes(names).AsSpan().StartsWith("\uFEFF"u8));

            File.WriteAllText(config, "class CfgWorlds { class Own { }; };");
            Assert.Throws<FormatException>(() => PlaceNames.Plan(config, all));
        });
    }

    [Fact]
    public void Changes_here_and_in_the_file_come_together()
    {
        PlaceName P(string c, string name, float x = 1) => new(name, "NameLocal", x, 1) { Class = c };
        var known = PlaceName.Numbered([P("a", "A"), P("b", "B"), P("c", "C"), P("d", "D"), P("e", "E"), P("f", "F")]);
        // Here: b moved, c deleted, d renamed, a new one. There: a moved, b renamed, e deleted, d deleted, another new one of the same class.
        var mine = PlaceName.Numbered([known[0], known[1] with { X = 5 }, known[3] with { Name = "D2" }, known[4], known[5], P("g", "Mine")]);
        IReadOnlyList<PlaceName> theirs = PlaceName.Numbered([P("a", "A", 9), P("b", "B9"), P("c", "C"), P("f", "F"), P("g", "Theirs"), P("h", "H")]);
        var made = PlaceMerge.Merge(known, mine, theirs, out var both);
        Assert.Equal(["A 9", "B 5", "D2 1", "F 1", "Theirs 1", "H 1", "Mine 1"], made.Select(p => $"{p.Name} {p.X}"));
        Assert.Equal(["B"], both);
        Assert.Equal(made.Count, made.Select(p => p.Id).Distinct().Count());
        Assert.Equal(made.Count, made.Select(p => p.Class).Distinct().Count());
        Assert.Equal(mine[0].Id, made[0].Id);
        Assert.Equal((2, 1, 2), PlaceMerge.Differences(theirs, [.. made.Where(p => p.Name != "H")]));
    }

    [Fact]
    public void Classes_of_new_names_follow_the_others()
    {
        Assert.Equal("Item20", PlaceName.ClassFor("Chora", Enumerable.Range(0, 20).Select(i => "Item" + i)));
        Assert.Equal("Agios_Nikolaos", PlaceName.ClassFor("Agios Nikolaos", []));
        Assert.Equal("Chora_2", PlaceName.ClassFor("Chora", ["chora", "Port"]));
        Assert.Equal("Place_1st_hill", PlaceName.ClassFor("1st hill", []));
        Assert.Equal("Place", PlaceName.ClassFor("Χώρα", []));
    }

    [Fact]
    public void A_project_keeps_the_names_and_what_the_file_said()
    {
        In((folder, _, _) =>
        {
            var world = new TerrainWorld("Own", new HeightField(16, 16, 10, new float[256])) { Places = [new("Chora", "NameCity", 10, 20) { RadiusA = 300, Angle = 45 }], FilePlaces = [] };
            var history = new EditHistory(world);
            history.Do(ChangePlaces.Set("Name", world, world.Places[0] with { Name = "Chóra" }));
            Assert.Equal("Chóra", Assert.Single(world.Places).Name);
            var file = Path.Combine(folder, "own" + ProjectFile.Extension);
            ProjectFile.Save(file, world, null);
            var (again, _) = ProjectFile.Load(file);
            Assert.Equal(world.Places, again.Places);
            Assert.Empty(again.FilePlaces!);
            history.Undo();
            Assert.Equal("Chora", world.Places[0].Name);
        });
    }

    [Fact]
    public void Summits_stand_out_from_what_is_around_them()
    {
        const int n = 200;
        var h = new float[n * n];
        (int X, int Z, float Top)[] hills = [(50, 50, 100), (90, 50, 70), (150, 150, 60), (100, 150, 20)];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                h[j * n + i] = hills.Max(t => t.Top - 2 * MathF.Sqrt((i - t.X) * (i - t.X) + (j - t.Z) * (j - t.Z)));
        var field = new HeightField(n, n, 10, h);
        var found = Summits.Find(field, 15);
        Assert.Equal([(500f, 500f, 100f), (900, 500, 70), (1500, 1500, 60), (1000, 1500, 20)], found.Select(s => (s.X, s.Z, s.Height)));
        Assert.Equal(100, found[0].Prominence);
        Assert.Equal(25, found[1].Prominence, 2f); // the saddle between the two is at 45 m
        Assert.Equal(3, Summits.Find(field, 21).Count);
        Assert.Equal([1500f, 1000f], Summits.Unnamed(found, [new("Hill", "Hill", 700, 500)]).Select(s => s.X));
    }

    [Fact]
    public void Meravos_names_and_summits()
    {
        var folder = "E:/PDrive/z/arm/addons/Meravos";
        if (!File.Exists(folder + "/config.cpp") || !File.Exists(folder + "/Meravos.wrp")) Assert.Skip("Meravos is not on this computer.");
        var config = folder + "/config.cpp";
        var all = PlaceNames.Read(config, new ProjectDrive("E:/PDrive"));
        Assert.True(all.Count >= 20);
        var before = File.ReadAllText(folder + "/names.hpp");
        var plan = PlaceNames.Plan(config, [.. all.Select(p => p.Class == "Item3" ? p with { X = p.X + 100 } : p)], new ProjectDrive("E:/PDrive"));
        var (path, bytes) = Assert.Single(plan.Files); // only planned, not written
        Assert.EndsWith("names.hpp", path);
        var (was, now) = (before.Split('\n'), Encoding.UTF8.GetString(bytes).Split('\n'));
        Assert.Equal(1, was.Zip(now).Count(l => l.First != l.Second));

        var world = WrpImporter.Load(folder + "/Meravos.wrp");
        var free = Summits.Unnamed(Summits.Find(world.Heights, Summits.ProminenceFor(world.Heights)), all);
        Assert.InRange(free.Count, 6, 10);
        Assert.InRange(free[0].Height, 380, 395);
    }
}
