using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Cutting a terrain out of another one, and laying new ground around it.</summary>
public class CropTests
{
    private const string Old = @"z\t\addons\big", New = @"z\t\addons\small";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static float Height(double x, double z) => (float)(20 + 12 * Math.Sin(x / 90) + 9 * Math.Cos(z / 130) + (x - 1280) / 60);

    /// <summary>2,560 m with a point every 5 m, hills, two height layers, three surfaces in stripes and a picture whose colours say where they are.</summary>
    internal static TerrainWorld World(bool layers = true, bool picture = true)
    {
        const int n = 512;
        var heights = new float[n * n];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) heights[i + j * n] = Height(i * 5, j * 5);
        var w = new TerrainWorld("big", new HeightField(n, n, 5, heights)) { AddonPath = Old, Mapframe = new Mapframe { GridSize = n, CellSize = 5, LandRange = 64 } };
        if (layers)
        {
            w.BaseHeights = (float[])heights.Clone();
            var (raised, level) = (new HeightTile(), new HeightTile());
            for (int k = 0; k < 64 * 64; k++) { raised.Add[k] = k % 7; if (k % 64 is > 10 and < 50) (level.Keep[k], level.Add[k]) = (0, 33); }
            w.HeightLayers.Add(new HeightLayer { Id = 1, Name = "Raised", Strength = 0.5f, Tiles = new Dictionary<int, HeightTile> { [2 + 2 * 8] = raised, [3 + 2 * 8] = raised } });
            w.HeightLayers.Add(new HeightLayer { Id = 2, Name = "Level", Tiles = new Dictionary<int, HeightTile> { [3 + 2 * 8] = level } });
            HeightLayers.Compose(w, GridArea.Whole(w.Heights));
            w.Heights.RecomputeRange();
        }
        var pixels = new byte[2560 * 2560];
        for (int y = 0; y < 2560; y++) for (int x = 0; x < 2560; x++) pixels[x + y * 2560] = (byte)((x / 100 + y / 170) % 3);
        w.Mask = new SurfaceMask(2560, 1, w.Mapframe.Tiles, [new("grass", $@"{Old}\data\gdt\grass.rvmat", $@"{Old}\data\gdt\grass_co.paa", 0, 255, 0), new("dirt", null, @"a3\map_data\gdt_dirt_co.paa", 150, 90, 30), new("rock", null, @"a3\map_data\gdt_rock_co.paa", 120, 120, 120)], pixels);
        if (picture)
        {
            var sheet = new PixelSheet(2560, 2560);
            for (int b = 0; b < 100; b++)
            {
                var rgb = new byte[256 * 256 * 3];
                for (int k = 0; k < 256 * 256; k++) (rgb[k * 3], rgb[k * 3 + 1], rgb[k * 3 + 2]) = Colour(b % 10 * 256 + k % 256, b / 10 * 256 + k / 256);
                sheet.Put(b, rgb);
            }
            w.NewSatellite = new NewSatellite(sheet, w.Mapframe.Tiles, 1, null);
        }
        return w;
    }

    private static (byte, byte, byte) Colour(int x, int y) => ((byte)(x / 11), (byte)(y / 11), (byte)(x % 7 * 9 + y % 5));

    private static (int R, int G, int B) Pixel(PixelSheet s, int x, int y)
    {
        var b = s.Get(x / 256 + y / 256 * s.Columns)!;
        int k = (x % 256 + y % 256 * 256) * 3;
        return (b[k], b[k + 1], b[k + 2]);
    }

    private static CropSettings Square(TerrainWorld w, double west, double south, double size, int finer = 0) => new("small", New, TerrainCrop.FrameFor(w, size, finer), west, south);

    private static TerrainWorld Make(TerrainWorld w, CropSettings s, ProjectDrive? drive = null, List<string>? notes = null) =>
        TerrainCropper.Make(w.Snapshot(), w.Mask!.Copy(), w.NewSatellite is not null, drive, [new(0.1f), new(0.2f), new(0.3f)], false, s, notes ?? [], cancel: Stop);

    [Fact]
    public void A_river_inside_stays_one_and_a_cut_one_becomes_ordinary_ground()
    {
        var w = World(picture: false);
        var flat = w.Heights.Heights.ToArray();
        void Dig(TerrainWorld on, params Rivers.River[] after) => new RiverWork(on, new ObjectIndex(on), _ => null, e => e.Apply(on), (_, _) => { }).Change(after);
        var inside = new Rivers.River { Id = w.NewZoneId(), Name = "Inside", Points = [new(900, 900), new(1100, 1000)], Widths = [10, 14], FromSea = false, Stones = Rivers.RiverStones.None };
        var across = inside with { Id = inside.Id + 1, Name = "Across", Points = [new(300, 1300), new(1300, 1350)] };
        Dig(w, inside, across);
        var dug = w.Heights.Heights.ToArray();

        var notes = new List<string>();
        var made = Make(w, Square(w, 640, 640, 1280), notes: notes);
        var kept = Assert.Single(made.Rivers);
        Assert.Equal(("Inside", new Vector2(260, 260)), (kept.Name, kept.Points[0]));
        Assert.Contains(notes, n => n.StartsWith("A river is ordinary ground in the part"));
        Assert.Equal(2, w.Rivers.Count); // the old terrain is as it was
        Assert.True(w.Heights.Heights.SequenceEqual(dug));
        for (int z = 0; z < 250; z += 3) for (int x = 0; x < 250; x += 3) Assert.Equal(dug[x + 128 + (z + 128) * 512], made.Heights.Heights[x + z * 256], 3);

        // Taken back in the part: only the one inside goes.
        Dig(made);
        Assert.Equal(flat[(1000 / 5) + (950 / 5) * 512], made.Heights.Heights[(1000 - 640) / 5 + (950 - 640) / 5 * 256], 3);
        Assert.Equal(dug[(800 / 5) + (1325 / 5) * 512], made.Heights.Heights[(800 - 640) / 5 + (1325 - 640) / 5 * 256], 3);
        Assert.NotEqual(flat[(800 / 5) + (1325 / 5) * 512], dug[(800 / 5) + (1325 / 5) * 512], 1);
    }

    [Fact]
    public void With_the_same_cell_everything_is_taken_over_as_it_is()
    {
        var w = World();
        var s = Square(w, 640, 320, 1280);
        Assert.Equal((256, 5.0), (s.Frame.GridSize, s.Frame.CellSize));
        Assert.True(TerrainCrop.KeepsPoints(w, s));
        var made = Make(w, s);

        for (int j = 0; j < 256; j++) for (int i = 0; i < 256; i++) Assert.Equal(w.Heights[128 + i, 64 + j], made.Heights[i, j]);
        Assert.Equal(["Raised", "Level"], made.HeightLayers.Select(l => l.Name));
        Assert.Equal(0.5f, made.HeightLayers[0].Strength);
        Assert.Equal(Height(700, 640), made.BaseHeights![12 + 64 * 256]); // what was imported is still below them

        // Rows count from the north: the new top edge is 960 m below the old one.
        Assert.Equal((1280, 1f), (made.Mask!.Size, made.Mask.Resolution));
        for (int k = 0; k < 1280; k += 13)
        {
            Assert.Equal(w.Mask![640 + k, 960 + (k * 7) % 1280], made.Mask[k, (k * 7) % 1280]);
            Assert.Equal(((int, int, int))Colour(640 + k, 960 + (k * 7) % 1280), Pixel(made.NewSatellite!.Sheet!, k, (k * 7) % 1280));
        }
        Assert.True(made.NewSatellite!.Sheet!.IsWhole);
        Assert.Equal(New, made.AddonPath);
    }

    [Theory]
    [InlineData(1000, 0)]
    [InlineData(1280, 1)]
    [InlineData(1700, 0)]
    public void Another_grid_shows_the_ground_one_saw(double size, int finer)
    {
        var w = World();
        var s = Square(w, 660, 610, size, finer);
        Assert.False(TerrainCrop.KeepsPoints(w, s));
        var made = Make(w, s);
        double cell = s.Frame.CellSize;
        for (int j = 0; j < s.Frame.GridSize; j++)
            for (int i = 0; i < s.Frame.GridSize; i++)
                Assert.Equal(w.Heights.SurfaceHeight(660 + i * cell, 610 + j * cell), made.Heights[i, j], 0.002);
        Assert.Equal(2, made.HeightLayers.Count);
        // Without its layers it is the imported ground again.
        Assert.Equal(-1 + Height(700, 700), HeightLayers.HeightAt(made, -1, 40, 90) - 1, 0.1);
    }

    [Theory]
    [InlineData(NewGround.Sea)]
    [InlineData(NewGround.LikeEdge)]
    public void New_ground_lies_around_a_terrain_without_a_step(NewGround ground)
    {
        var w = World();
        var s = Square(w, -1280, -1280, 5120) with { Ground = ground, Depth = 45, Blend = 300 };
        Assert.Equal((1024, 5.0), (s.Frame.GridSize, s.Frame.CellSize));
        var made = Make(w, s);
        for (int j = 0; j < 512; j += 3) for (int i = 0; i < 512; i += 3) Assert.Equal(w.Heights[i, j], made.Heights[256 + i, 256 + j]);

        // Nowhere steeper than the old terrain is, but for what the new sea needs to get down.
        float Steepest(HeightField h, int from, int to)
        {
            float most = 0;
            for (int j = from; j < to; j++) for (int i = from; i < to; i++) most = Math.Max(most, Math.Max(MathF.Abs(h[i + 1, j] - h[i, j]), MathF.Abs(h[i, j + 1] - h[i, j])));
            return most;
        }
        float allowed = Steepest(World(layers: false).Heights, 0, 511) + (ground == NewGround.Sea ? 1.5f * 105 * 5 / 300 : 0.3f);
        Assert.InRange(Steepest(made.Heights, 0, 255), 0, allowed);
        for (int i = 256; i < 768; i++) Assert.InRange(MathF.Abs(made.Heights[i, 255] - made.Heights[i, 256]), 0, allowed);
        if (ground == NewGround.Sea) Assert.Equal(-45, made.Heights[10, 10], 0.001);
        else Assert.InRange(made.Heights[10, 10], w.Heights.MinHeight, w.Heights.MaxHeight);
        Assert.All(made.Mask!.Pixels.Take(5120 * 100), p => Assert.InRange(p, 0, 2));
        Assert.Equal(w.Mask![1000, 1000], made.Mask[2280, 2280]);
        Assert.True(made.NewSatellite!.Sheet!.IsWhole);
        // The colours go on at the edge: the pixels on both sides of it are alike.
        var (inside, outside) = (Pixel(made.NewSatellite.Sheet, 1280, 2000), Pixel(made.NewSatellite.Sheet, 1278, 2000));
        Assert.InRange(Math.Abs(inside.G - outside.G), 0, 3);
    }

    [Fact]
    public void Objects_roads_names_zones_and_lines_come_along()
    {
        var w = World();
        w.Layers.Add(new ObjectLayer("Trees") { Folder = "Nature" });
        w.Folders = ["Nature", "Empty"];
        int tree = w.Models.GetOrAdd(@"a3\plants_f\tree\t_a.p3d"), unused = w.Models.GetOrAdd(@"a3\x\far.p3d"), wall = w.Models.GetOrAdd(@"a3\x\wall.p3d");
        void Put(int id, int model, float x, float z, int zone = 0) => w.Objects.Add(new(id, model, Matrix4x4.CreateTranslation(x, w.Heights.SurfaceHeight(x, z) + 1, z), 1) { Zone = zone });
        Put(10, tree, 700, 400, 1); Put(11, unused, 100, 100); Put(12, wall, 1900, 1500, 2); Put(13, wall, 1000, 1000, 3); Put(14, tree, 640, 320); Put(15, tree, 1920, 900);
        w.Objects.Add(new WorldObject(16, tree, Matrix4x4.CreateTranslation(800, 5, 800)) { Deleted = true });
        w.IgnoredFindings.Add(new(12, Checks.CheckKind.ObjectOnRoad));
        w.IgnoredFindings.Add(new(11, Checks.CheckKind.ObjectOnRoad));
        w.Zones.Add(new Zone { Id = 1, Name = "Wood", Points = [new(600, 300), new(800, 300), new(800, 500), new(600, 500)], Recipe = new() { Layers = [new ZoneLayer { Id = 1, Name = "Trees", Target = w.Layers[1] }] } });
        w.Zones.Add(new Zone { Id = 9, Name = "Far", Points = [new(0, 0), new(100, 0), new(100, 100)] });
        w.SetRoads([
            new Road { Id = 1, Name = "Through", Points = [new(0, 1000), new(2500, 1000)], Smooth = true },
            new Road { Id = 2, Name = "Inside", Points = [new(700, 700), new(900, 800), new(1100, 700)], Smooth = true, Fit = true },
            new Road { Id = 3, Name = "Twice", Points = [new(700, 600), new(700, 100), new(900, 100), new(900, 600)] },
            new Road { Id = 4, Name = "Beside", Points = [new(100, 100), new(100, 900)] }]);
        w.Lines.Add(new ObjectLine { Id = 2, Points = [new(1800, 1500), new(2000, 1500)], Target = w.Layers[1] });
        w.Lines.Add(new ObjectLine { Id = 3, Points = [new(950, 1000), new(1050, 1000)], Target = w.Layers[1], Follow = new LineFollow(1, 1) });
        w.Places = [new("Town", "NameCity", 700, 1550), new("Elsewhere", "NameCity", 100, 100)];

        var c = TerrainCrop.Count(w, 640, 320, 1280);
        Assert.Equal((4, 1, 2), (c.Objects, c.Places, c.CutRoads)); // on the western and southern edge counts as inside, on the eastern not
        Assert.Equal(["Town"], c.NearEdge);
        Assert.InRange(c.RoadMetres, 1280 + 447 + 280 * 2 - 5, 1280 + 447 + 280 * 2 + 40);

        var notes = new List<string>();
        var made = Make(w, Square(w, 640, 320, 1280), notes: notes);
        Assert.Equal([10, 12, 13, 14], made.Objects.Select(o => o.Id));
        Assert.Equal([1, 0, 3, 0], made.Objects.Select(o => o.Zone)); // the wall that crosses the edge is no line any more
        Assert.Contains(notes, n => n.StartsWith("A line crosses"));
        Assert.Equal(new Vector3(60, w.Objects[0].Position.Y, 80), made.Objects[0].Position);
        Assert.Equal([@"a3\plants_f\tree\t_a.p3d", @"a3\x\wall.p3d"], made.Models.Models.Select(m => m.Path));
        Assert.Equal([12], made.IgnoredFindings.Select(f => f.ObjectId));
        Assert.Equal(["default", "Trees"], made.Layers.Select(l => l.Name));
        Assert.Equal(["Nature", "Empty"], made.Folders);

        var zone = Assert.Single(made.Zones);
        Assert.Equal(160 * 180, zone.Area, 1);
        Assert.Equal(("Trees", (ObjectLayer?)null), (zone.Recipe.Layers[0].Into, zone.Recipe.Layers[0].Target));
        Assert.Null(Assert.Single(made.Lines).Follow); // its road was cut
        Assert.Equal(new Vector2(310, 680), made.Lines[0].Points[0]);

        Assert.True(made.RoadsAreOwn);
        Assert.Equal(["Through", "Inside", "Twice", "Twice"], made.RoadList.Select(r => r.Name));
        Assert.Equal(4, made.RoadList.Select(r => r.Id).Distinct().Count());
        Assert.Equal((true, true), (made.RoadList[1].Smooth, made.RoadList[1].Fit));
        Assert.Equal((0f, 1280f), (made.RoadList[0].Line[0].X, made.RoadList[0].Line[^1].X));
        Assert.Equal((new Vector2(60, 280), new Vector2(60, 0)), (made.RoadList[2].Points[0], made.RoadList[2].Points[^1]));
        Assert.Equal(new Vector2(260, 0), made.RoadList[3].Points[0]);
        Assert.Equal(("Town", 60f, 1230f), (made.Places.Single().Name, made.Places[0].X, made.Places[0].Z));

        var bare = Make(w, Square(w, 640, 320, 1280) with { Objects = false, Roads = false, Places = false });
        Assert.Equal((0, 0, 0, 0, 0, 2), (bare.Objects.Count, bare.RoadList.Count, bare.Places.Count, bare.Zones.Count, bare.Lines.Count, bare.Layers.Count));
    }

    [Fact]
    public void Objects_keep_their_height_over_the_ground_but_not_over_the_sea_floor()
    {
        var w = World(layers: false, picture: false);
        for (int j = 0; j < 512; j++) for (int i = 0; i < 100; i++) w.Heights[i, j] = -20 - i % 2 * 6;
        int m = w.Models.GetOrAdd(@"a3\x\pier.p3d");
        w.Objects.Add(new(1, m, Matrix4x4.CreateTranslation(1004, w.Heights.SurfaceHeight(1004, 1003) + 2, 1003)));
        w.Objects.Add(new(2, m, Matrix4x4.CreateTranslation(203, 1.5f, 1003)));
        var made = Make(w, Square(w, 0, 0, 2560, -1));
        Assert.Equal(10, made.Heights.CellSize);
        Assert.Equal(2, made.Objects[0].Position.Y - made.Heights.SurfaceHeight(1004, 1003), 0.01);
        Assert.Equal(1.5f, made.Objects[1].Position.Y);
    }

    [Fact]
    public void Files_from_the_old_folder_are_copied_and_the_project_opens_again()
    {
        using var t = new TempFolder();
        var drive = new ProjectDrive(t.File("P"));
        void Write(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(drive.Resolve(path))!); File.WriteAllText(drive.Resolve(path), text); }
        Write($@"{Old}\data\gdt\grass.rvmat", $"class Stage1 {{ texture=\"a3\\x_nopx.paa\"; }};\nclass Stage2 {{ texture = \"\\{Old}\\data\\gdt\\grass_co.paa\"; }};");
        Write($@"{Old}\data\gdt\grass_co.paa", "picture");
        Write($@"{Old}\data\gdt\grass_nopx.paa", "relief");
        Write($@"{New}\data\gdt\grass_nopx.paa", "mine");
        var w = World();
        w.SetRoads([new Road { Id = 1, Type = 40, Points = [new(700, 700), new(900, 700)] }], new Dictionary<int, RoadType> { [40] = new(40, 6) { Name = "Mine", Texture = $@"{Old}\data\roads\gone_ca.paa" } });

        var notes = new List<string>();
        var made = Make(w, Square(w, 640, 320, 1280), drive, notes);
        Assert.Equal(($@"{New}\data\gdt\grass.rvmat", $@"{New}\data\gdt\grass_co.paa"), (made.Mask!.Surfaces[0].Material, made.Mask.Surfaces[0].Texture));
        Assert.Contains($"\"{New}\\data\\gdt\\grass_co.paa\"", File.ReadAllText(drive.Resolve($@"{New}\data\gdt\grass.rvmat")));
        Assert.Equal("picture", File.ReadAllText(drive.Resolve($@"{New}\data\gdt\grass_co.paa")));
        Assert.Equal("mine", File.ReadAllText(drive.Resolve($@"{New}\data\gdt\grass_nopx.paa"))); // never replaced
        Assert.Contains(notes, n => n.Contains("gone_ca.paa"));
        Assert.Equal(@"a3\map_data\gdt_dirt_co.paa", made.Mask.Surfaces[1].Texture);

        var file = t.File("small.dtsproj");
        ProjectFile.Save(file, made, drive.Root);
        var again = TerrainLoader.OpenProject(file);
        Assert.Equal(made.Heights.Heights.ToArray(), again.World.Heights.Heights.ToArray());
        Assert.Equal(("small", New, 1280f), (again.World.Name, again.World.AddonPath, again.World.SizeMeters));
        Assert.NotNull(again.Satellite);
        Assert.Equal(6, again.World.WidthOf(40));
        Assert.Single(again.World.RoadList);

        // Packing it writes every tile, into its own folder and naming its own files.
        var ground = SurfaceMaskFiles.Open(again.World, again.Satellite, again.Drive, notes)!;
        var layers = drive.Resolve($@"{New}\data\layers");
        var plan = LayerWriter.Plan(again.World, ground.Mask, drive, layers, new LayerOptions { Colours = ground.Colours, BackupFolder = t.File("backups") }, cancel: Stop);
        int tiles = ground.Mask.Tiles.Count * ground.Mask.Tiles.Count;
        Assert.Null(again.World.LayersFolder); // never the old terrain's tiles
        Assert.Equal((tiles, tiles), (plan.MaskTiles, plan.SatelliteTiles));
        LayerWriter.Write(plan, cancel: Stop);
        Assert.Equal(tiles, Directory.GetFiles(layers, "s_*_lco.paa").Length);
        Assert.All(Directory.GetFiles(layers, "*.rvmat"), f => Assert.DoesNotContain(@"addons\big\", File.ReadAllText(f), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Every_size_gives_a_layout_the_game_takes()
    {
        var w = World(layers: false, picture: false);
        for (double size = 640; size < 40_000; size *= 1.07)
            for (int finer = -1; finer <= 1; finer++)
            {
                var f = TerrainCrop.FrameFor(w, size, finer);
                Assert.DoesNotContain(f.Check(), p => p.IsError);
                Assert.InRange(f.ImageSizePx, 1, 16_384);
            }
        // As Meravos: 10,240 m with a point every 5 m and 40 m cells.
        var big = new TerrainWorld("m", new HeightField(2048, 2048, 5, new float[2048 * 2048])) { Mapframe = new Mapframe() };
        var cut = TerrainCrop.FrameFor(big, 5120);
        Assert.Equal((1024, 5.0, 128, 1.0), (cut.GridSize, cut.CellSize, cut.LandRange, cut.SatelliteResolution));
        Assert.Equal((2048, 6.25, 1.0), (TerrainCrop.FrameFor(big, 12800) is var l ? l.GridSize : 0, l.CellSize, l.SatelliteResolution));
        Assert.Equal((4096, 5.0, 2.0), (TerrainCrop.FrameFor(big, 20480) is var x ? x.GridSize : 0, x.CellSize, x.SatelliteResolution));
        Assert.Null(TerrainCrop.AroundLand(big));
    }
}
