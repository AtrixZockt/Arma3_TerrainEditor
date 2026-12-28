using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Grass and other plants on the ground: what the game has, what grows where, and what is written for the game.</summary>
public class PlantTests
{
    internal const string OwnGrass = @"z\arm\addons\Skaros\data\gdt\my_grass_co.paa", GameGrass = @"a3\map_data\gdt_drygrass_co.paa", GameBeach = @"a3\map_data\gdt_beach_co.paa", GameJungle = @"a3\map_data_exp\gdt_jungle_co.paa";

    /// <summary>A project drive with maps as the game has them, but small.</summary>
    internal static ProjectDrive Drive(TempFolder t)
    {
        var root = t.File("P");
        void Put(string folder, string config)
        {
            Directory.CreateDirectory(Path.Combine(root, "a3", folder));
            File.WriteAllText(Path.Combine(root, "a3", folder, "config.cpp"), config);
        }
        Put("map_data", """
            enum { destructengine = 2, destructdefault = 6 };
            class CfgWorlds
            {
                class CAWorld
                {
                    clutterGrid = 1.5; clutterDist = 80;
                    class Clutter { class Common { model = "\a3\plants_f\clutter\common.p3d"; scaleMin = 0.5; scaleMax = 1; affectedByWind = 0.2; swLighting = 1; }; };
                };
            };
            class CfgSurfaces
            {
                class Default {};
                class GdtBeach: Default { files = "gdt_beach_*"; character = "Empty"; soundEnviron = "sand"; dust = 0.5; maxSpeedCoef = 0.8; };
                class GdtDryGrass: Default { files = "gdt_drygrass_*"; character = "GrassDryClutter"; soundEnviron = "drygrass"; dust = 0.1; maxSpeedCoef = 0.9; };
            };
            class CfgSurfaceCharacters
            {
                class GrassDryClutter { probability[] = { 0.5, 0.25 }; names[] = { "StrGrassDry", "StrThistle" }; };
                class ThornClutter { probability[] = { 0.6 }; names[] = { "StrThistle" }; };
            };
            """);
        const string Plants = """
            class Clutter
            {
                class DefaultClutter { model = ""; scaleMin = 0.4; scaleMax = 1.2; affectedByWind = 0.3; swLighting = 1; };
                class StrGrassDry: DefaultClutter { model = "a3\plants_f\clutter\grass_dry.p3d"; };
                class StrThistle: DefaultClutter { model = "a3\plants_f\clutter\thistle.p3d"; affectedByWind = 0; swLighting = 0; };
            };
            """;
        Put("map_altis", $"class CfgWorlds {{ class CAWorld; class Altis: CAWorld {{ clutterGrid = 1.2; clutterDist = 90; {Plants} }}; }};");
        Put("map_stratis", $"class CfgWorlds {{ class CAWorld; class Stratis: CAWorld {{ clutterGrid = 1.5; clutterDist = 125; {Plants} }}; }};");
        Put("map_malden", "class CfgWorlds { class CAWorld; class Malden: CAWorld { description = \"Malden\"; }; };");
        Put("map_tanoabuka", """
            class CfgWorlds { class CAWorld; class Tanoa: CAWorld { clutterGrid = 0.8; clutterDist = 100; class Clutter { class c_Fern_big { model = "a3\vegetation_f_exp\clutter\fern.p3d"; scaleMin = 0.6; scaleMax = 0.9; affectedByWind = 0.1; swLighting = 1; }; }; }; };
            class CfgSurfaces { class Default {}; class GdtJungle: Default { files = "gdt_jungle_*"; character = "RainForestGroup"; soundEnviron = "forest_exp"; dust = 0.05; maxSpeedCoef = 0.8; }; };
            class CfgSurfaceCharacters { class RainForestGroup { probability[] = { 0.9 }; names[] = { "c_Fern_big" }; }; };
            """);
        return new ProjectDrive(root);
    }

    internal static PlantCatalogue Catalogue(TempFolder t) => PlantReader.Read(Drive(t), []);

    private static TerrainWorld World(TempFolder t, string texture, PlantSettings? plants = null)
    {
        var w = LayerWriterTests.World(t);
        w.AddonPath = @"z\arm\addons\Skaros";
        w.Mask!.Surfaces[0] = new GroundSurface("ground", null, texture);
        w.Plants = plants;
        return w;
    }

    private static SurfacePlants Mix(params PlantShare[] plants) => new() { Plants = plants, Footsteps = "grass", Dust = 0.2f, Speed = 0.85f };

    [Fact]
    public void The_games_plants_are_read_from_its_maps()
    {
        using var t = new TempFolder();
        var problems = new List<string>();
        var c = PlantReader.Read(Drive(t), [], null, problems);
        Assert.Empty(problems);
        Assert.Equal(["Altis", "Stratis", "Malden", "Tanoa"], c.Maps.Select(m => m.Name));
        Assert.Equal((1.2f, 90f), (c.Map("altis")!.Spacing, c.Map("Altis")!.Distance));
        Assert.Equal(new GroundPlant("StrGrassDry", @"a3\plants_f\clutter\grass_dry.p3d", 0.4f, 1.2f, 0.3f, true), c.Plant("StrGrassDry", "Altis"));
        Assert.Equal((0f, false), (c.Plant("StrThistle")!.Wind, c.Plant("StrThistle")!.Soft));
        // A map with a list of its own has only that; one without has what all maps share.
        Assert.False(c.Map("Altis")!.Plants.ContainsKey("Common"));
        Assert.Equal(["Common"], c.Map("Malden")!.Plants.Keys);
        Assert.Equal((1.5f, 80f), (c.Map("Malden")!.Spacing, c.Map("Malden")!.Distance));
        Assert.Equal("GrassDryClutter", c.RuleOf(GameGrass)!.Mix);
        Assert.Equal(0.75f, c.Mix("GrassDryClutter")!.Covered, 3);
        Assert.Null(c.RuleOf(OwnGrass));
        Assert.True(PlantReader.Read(new ProjectDrive(t.File("none")), []).IsEmpty);
    }

    [Fact]
    public void A_config_that_cannot_be_read_is_told_and_the_rest_counts()
    {
        using var t = new TempFolder();
        var drive = Drive(t);
        File.WriteAllText(Path.Combine(drive.Root, "a3", "map_stratis", "config.cpp"), "class CfgWorlds { class Stratis { ");
        var problems = new List<string>();
        var c = PlantReader.Read(drive, [], null, problems);
        Assert.NotNull(c.Map("Altis"));
        Assert.True(c.Map("Stratis") is null ? problems.Count == 1 : problems.Count == 0);
    }

    [Fact]
    public void What_grows_is_the_games_ones_own_or_nothing()
    {
        using var t = new TempFolder();
        var c = Catalogue(t);
        var game = GrownSurface.Of(new("g", null, GameGrass), null, c, "Altis");
        Assert.Equal((PlantSource.Game, 2, 0.75f), (game.Source, game.Plants.Count, game.Covered));
        // A plant the map does not know does not grow in the game either; for a surface of the game it is written into the terrain.
        Assert.Single(GrownSurface.Of(new("j", null, GameJungle), null, c, "Altis").Plants);
        Assert.Empty(GrownSurface.Of(new("o", null, OwnGrass), null, c, "Altis").Plants);
        var settings = new PlantSettings().With(OwnGrass, Mix(new PlantShare("StrThistle", 0.3f, 1, 2, 0.5f)));
        var own = GrownSurface.Of(new("o", null, @"\Z\arm\addons\skaros\data\gdt\MY_grass_co.paa"), settings, c, "Altis");
        Assert.Equal(PlantSource.Own, own.Source);
        Assert.Equal((1f, 2f, 0.5f), (own.Plants[0].Plant.ScaleMin, own.Plants[0].Plant.ScaleMax, own.Plants[0].Plant.Wind));
        Assert.Equal(PlantSource.Nothing, GrownSurface.Of(new("o", null, OwnGrass), settings.With(OwnGrass, new()), c, "Altis").Source);
        Assert.Empty(settings.With(OwnGrass, null).Surfaces);
        Assert.False(GameFiles.CanOwn(GameGrass, @"z\arm\addons\Skaros", c));
        Assert.True(GameFiles.CanOwn(OwnGrass, @"z\arm\addons\Skaros", c));
    }

    [Fact]
    public void Plants_stand_by_their_shares_and_stay_where_they_are()
    {
        using var t = new TempFolder();
        var c = Catalogue(t);
        var w = World(t, GameGrass);
        List<StandingPlant> All(TerrainWorld world)
        {
            var g = new PlantGrowth(world, world.Mask!, c, "Altis");
            var list = new List<StandingPlant>();
            for (int z = 5; z < 25; z++) for (int x = 5; x < 25; x++) g.Grow(x, z, list);
            return list;
        }
        var first = All(w);
        int spots = 20 * 20 * PlantGrowth.Patch * PlantGrowth.Patch;
        Assert.InRange(first.Count(p => p.Kind == 0) / (double)spots, 0.49, 0.51);
        Assert.InRange(first.Count(p => p.Kind == 1) / (double)spots, 0.24, 0.26);
        Assert.All(first, p => Assert.InRange(p.Scale, 0.4f, 1.2f));
        Assert.All(first, p => Assert.Equal(5, p.At.Y, 3));
        Assert.Equal(first, All(w));

        // Another surface on one half leaves the other as it was.
        w.Mask!.Surfaces[1] = new GroundSurface("beach", null, GameBeach);
        for (int y = 0; y < 1280; y++) for (int x = 0; x < 200; x++) w.Mask.Pixels[x + y * 1280] = 1;
        var half = All(w);
        Assert.Equal(first.Where(p => p.At.X >= 200), half);

        w.Plants = new PlantSettings { Spacing = 3 };
        Assert.Equal((3f, 36f), (new PlantGrowth(w, w.Mask, c, "Altis").Spacing, new PlantGrowth(w, w.Mask, c, "Altis").PatchSize));
    }

    private static GameFiles Files(TempFolder t, TerrainWorld w, PlantCatalogue c, string baseMap = "Altis") =>
        new(w, t.File("Skaros"), new GameSettings { Title = "Skaros", Base = baseMap }, new WrittenFiles(null), new GamePictures(() => new byte[2048 * 2048 * 4], "a", () => (90, 80, 60), null), [], w.Mask!.Surfaces, c);

    [Fact]
    public void A_mix_of_ones_own_is_written_for_the_game()
    {
        using var t = new TempFolder();
        var c = Catalogue(t);
        var w = World(t, OwnGrass, new PlantSettings { Spacing = 0.9f, Distance = 110 }.With(OwnGrass, Mix(new("StrGrassDry", 0.6f), new("StrThistle", 0.2f, 1, 2), new("c_Fern_big", 0.1f))));
        w.Mask!.Surfaces[1] = new GroundSurface("jungle", null, GameJungle);
        var plan = Files(t, w, c);
        string Text(string name) => plan.Files.Single(f => f.Name == name).Text;

        var surfaces = ConfigParser.Parse(Text(GameFiles.Surfaces));
        var rule = Assert.Single(surfaces.Class("CfgSurfaces")!.Classes, x => x.Name != "Default");
        Assert.Equal(("my_grass_*", "grass"), (rule.GetString("files"), rule.GetString("soundEnviron")));
        var mix = Assert.Single(surfaces.Class("CfgSurfaceCharacters")!.Classes);
        Assert.Equal(mix.Name, rule.GetString("character"));
        // The jungle of the game is left alone; the plant it needs comes along.
        Assert.DoesNotContain("jungle", Text(GameFiles.Surfaces));
        var plants = ConfigParser.Parse(Text(GameFiles.Plants));
        Assert.Equal(2, plants.Class("Clutter")!.Classes.Count());
        Assert.Contains("c_Fern_big: DefaultClutter", Text(GameFiles.Plants));
        Assert.Contains("clutterGrid = 0.9;", Text(GameFiles.Plants));
        Assert.Contains("clutterDist = 110;", Text(GameFiles.Plants));
        Assert.Contains("\"StrGrassDry\"", Text(GameFiles.Surfaces));
        Assert.DoesNotContain("class StrGrassDry", Text(GameFiles.Plants));
        Assert.Contains("_StrThistle\"", Text(GameFiles.Surfaces)); // with another size it is another plant

        var config = Text(GameFiles.Config);
        Assert.Contains("#include \"plants.hpp\"", config);
        Assert.Contains("class Clutter;", config);
        ConfigParser.Parse(config);
    }

    [Fact]
    public void Nothing_is_written_where_the_map_has_it_all()
    {
        using var t = new TempFolder();
        var plan = Files(t, World(t, GameGrass), Catalogue(t));
        Assert.All(plan.Files.Where(f => f.Name is GameFiles.Plants or GameFiles.Surfaces), f => Assert.Equal(GameFileState.NotNeeded, f.State));
        Assert.DoesNotContain("Clutter", plan.Files.Single(f => f.Name == GameFiles.Config).Text);
        // Malden does not have the plants of the dry grass.
        Assert.Contains(Files(t, World(t, GameGrass), Catalogue(t), "Malden").Files, f => f.Name == GameFiles.Plants && f.State == GameFileState.ToWrite && f.Text.Contains("StrThistle"));
    }

    [Fact]
    public void Plants_are_kept_in_the_project_and_undone()
    {
        using var t = new TempFolder();
        var settings = new PlantSettings { Distance = 60 }.With(OwnGrass, Mix(new PlantShare("StrThistle", 0.25f, 1, 2, 0.5f)));
        var w = World(t, OwnGrass, settings);
        ProjectFile.Save(t.File("a.dtsproj"), w, null);
        var back = ProjectFile.Load(t.File("a.dtsproj")).World.Plants!;
        Assert.Equal((null, 60f), (back.Spacing, back.Distance));
        Assert.Equal(settings.Of(OwnGrass)!.Plants, back.Of(OwnGrass)!.Plants);
        Assert.Equal(("grass", 0.2f, 0.85f), (back.Of(OwnGrass)!.Footsteps, back.Of(OwnGrass)!.Dust, back.Of(OwnGrass)!.Speed));
        w.Plants = null;
        ProjectFile.Save(t.File("b.dtsproj"), w, null);
        Assert.Null(ProjectFile.Load(t.File("b.dtsproj")).World.Plants);

        var history = new EditHistory(w);
        history.Do(new ChangePlants("x", null, settings));
        Assert.Same(settings, w.Plants);
        history.Undo();
        Assert.Null(w.Plants);
    }

    [Fact]
    public void An_ordinary_picture_becomes_one_the_game_can_repeat()
    {
        // Brighter from left to right: its ends do not meet.
        const int w = 900, h = 700;
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)(40 + i / 3 % w * 150 / w);
        var (made, size) = GroundPictures.Make(rgb, w, h);
        Assert.Equal((512, 512 * 512 * 4), (size, made.Length));
        for (int y = 0; y < size; y += 50) Assert.InRange(Math.Abs(made[y * size * 4] - made[(y * size + size - 1) * 4]), 0, 4);
        // One that can be repeated already stays as it is, only smaller or larger.
        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)(100 + 50 * Math.Sin(i / 3 % w * Math.Tau / 100));
        var (same, small) = GroundPictures.Make(rgb, w, h);
        Assert.Equal(512, small);
        Assert.InRange(same.Where((_, i) => i % 4 == 0).Average(v => v), 98, 102);
        Assert.Equal(256, GroundPictures.Make(new byte[60 * 40 * 3], 60, 40).Size);
    }

    [Fact]
    public void The_real_maps_have_plants_for_every_surface()
    {
        var drive = new ProjectDrive(@"E:\PDrive");
        Assert.SkipUnless(Directory.Exists(drive.Resolve(@"a3\map_data")) && Directory.Exists(drive.Resolve(@"a3\map_altis")), "needs the game's maps on the project drive");
        var problems = new List<string>();
        var c = PlantReader.Read(drive, [], null, problems);
        Assert.Empty(problems);
        Assert.All(c.Maps, m => Assert.True(m.Plants.Count > 5 && m.Spacing > 0.3f && m.Distance > 30, $"{m.Name}: {m.Plants.Count} plants"));
        var lost = c.Mixes.SelectMany(m => m.Plants.Select(p => p.Plant)).Distinct().Where(p => c.Plant(p) is null).ToList();
        Assert.True(lost.Count == 0, string.Join(", ", lost));
    }
}
