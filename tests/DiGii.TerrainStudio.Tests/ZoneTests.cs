using System.Diagnostics;
using System.Numerics;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Zones: outlines filled with layers of objects, filled again after a change, undone, and saved.</summary>
public class ZoneTests
{
    internal const string Pine = @"a3\plants_f\tree\t_pine.p3d", Ficus = @"a3\plants_f\bush\b_ficus.p3d", House = @"a3\structures_f\house.p3d";

    /// <summary>An L of 400 × 400 m with 200 × 200 m missing: 12 ha with an inner corner at (500, 500).</summary>
    private static readonly Vector2[] Ell = [new(300, 300), new(700, 300), new(700, 500), new(500, 500), new(500, 700), new(300, 700)];

    internal static BrushItem Item(string path, float share = 50) => new() { Name = System.IO.Path.GetFileNameWithoutExtension(path), Path = path, Share = share };

    internal static ZoneLayer Layer(string name, int id, float density, params BrushItem[] items) =>
        new() { Name = name, Id = id, Fill = new BrushSettings { Density = density, Items = items.ToList() } };

    internal static Zone Zone(int id, Vector2[] points, params ZoneLayer[] layers) =>
        new() { Id = id, Name = "Forest", Points = points, Seed = 7, Recipe = new ZoneRecipe { Layers = layers.ToList() } };

    internal sealed class Bench
    {
        public Bench(TerrainWorld? world = null)
        {
            World = world ?? ObjectBrushTests.World();
            Index = new ObjectIndex(World);
            History = new EditHistory(World);
            History.Changed += c => Index.Update(c.Objects);
            Filler = new ZoneFiller(World, Index, i => World.Models.TryGetIndex(i.Path, out int m) ? World.Models[m] : null);
        }

        public TerrainWorld World { get; }
        public ObjectIndex Index { get; }
        public EditHistory History { get; }
        public ZoneFiller Filler { get; }

        public ZoneFill Fill(Zone zone)
        {
            History.Do(ChangeZones.Set("Zone", World, zone));
            Assert.Null(Filler.Problem(zone));
            var fill = Filler.Fill(zone);
            History.Record(fill.Edit, fill.Change);
            return fill;
        }

        public List<WorldObject> Live => World.Objects.Where(o => !o.Deleted).ToList();
        public List<WorldObject> Of(int zone) => World.Objects.Where(o => !o.Deleted && o.Zone == zone).ToList();
        public Vector2 Foot(WorldObject o)
        {
            var z = Placement.ZeroPoint(o.Transform, World.Models[o.ModelIndex].Center ?? Vector3.Zero);
            return new Vector2(z.X, z.Z);
        }
    }

    [Fact]
    public void An_outline_knows_its_inside_and_the_distance_to_its_edge()
    {
        var o = new Outline(Ell);
        Assert.True(o.Contains(new Vector2(400, 600)) && o.Contains(new Vector2(600, 400)) && !o.Contains(new Vector2(600, 600)) && !o.Contains(new Vector2(299, 400)));
        Assert.Equal(100, o.Distance(new Vector2(400, 600)), 3);
        Assert.Equal(MathF.Sqrt(200), o.Distance(new Vector2(490, 490)), 3); // the inner corner is the nearest
        Assert.Equal(20, o.Distance(new Vector2(280, 400)), 3);              // from outside too
        Assert.Equal(120_000, new Zone { Id = 1, Points = Ell }.Area, 3);
        Assert.Equal(120_000, new Zone { Id = 1, Points = Ell.Reverse().ToArray() }.Area, 3);
        Assert.False(new Outline([]).Contains(Vector2.Zero));
    }

    [Fact]
    public void Each_layer_keeps_to_its_strip_with_its_mix_and_density()
    {
        var b = new Bench();
        var edge = Layer("Edge", 1, 300, Item(Ficus));
        edge.EdgeTo = 15;
        var inside = Layer("Trees", 2, 100, Item(Pine, 75), Item(Ficus, 25));
        inside.EdgeFrom = 15;
        var zone = Zone(1, Ell, edge, inside);
        var fill = b.Fill(zone);

        var o = new Outline(Ell);
        var all = b.Of(1);
        Assert.Equal(fill.Placed, all.Count);
        Assert.All(all, x => Assert.True(o.Contains(b.Foot(x))));
        // Layers of the terrain are made for them, under the names of the zone's layers.
        Assert.Equal(new[] { "default", "Edge", "Trees" }, b.World.Layers.Select(l => l.Name));
        Assert.All(all, x => Assert.Equal(x.Layer == 1, o.Distance(b.Foot(x)) < 15.01f));

        double stripArea = 12 - InnerArea(o, 15), innerArea = InnerArea(o, 15);
        Assert.InRange(fill.PlacedByLayer[0] / stripArea, 300 * 0.94, 300 * 1.04);
        Assert.InRange(fill.PlacedByLayer[1] / innerArea, 100 * 0.93, 100 * 1.07);
        double pines = all.Count(x => x.Layer == 2 && x.ModelIndex == 0) / (double)fill.PlacedByLayer[1];
        Assert.InRange(pines, 0.70, 0.80);

        static double InnerArea(Outline o, float from)
        {
            int n = 0;
            for (float x = 300.5f; x < 700; x++) for (float z = 300.5f; z < 700; z++) if (o.Contains(new Vector2(x, z)) && o.Distance(new Vector2(x, z)) >= from) n++;
            return n / 10_000.0;
        }
    }

    [Fact]
    public void Filling_again_replaces_its_own_objects_and_keeps_what_was_moved_by_hand()
    {
        var b = new Bench();
        b.World.Objects.Add(new WorldObject(1, 2, Matrix4x4.CreateTranslation(400, 12.5f, 400))); // a house in the forest
        b.Index.Update([]);
        var zone = Zone(1, Ell, Layer("Trees", 1, 100, Item(Pine)));
        b.Fill(zone);
        var first = b.Of(1).Select(o => o.Transform).ToList();
        Assert.All(b.Of(1), o => Assert.False(Math.Abs(b.Foot(o).X - 400) < 7 && Math.Abs(b.Foot(o).Y - 400) < 5));

        // The same again gives the same objects; undo and redo go back and forth exactly.
        var again = b.Fill(zone);
        Assert.Equal(first.Count, again.Removed);
        Assert.Equal(first, b.Of(1).Select(o => o.Transform));
        b.History.Undo();
        Assert.Equal(first, b.Of(1).Select(o => o.Transform));
        b.History.Redo();
        Assert.Equal(first.Count, b.Of(1).Count);

        // A corner pulled out: what was there stays the same trees, and the new ground gets some.
        var wider = zone.Copy();
        wider.Points[0] = new Vector2(200, 200);
        b.Fill(wider);
        Assert.Equal(Ell[0], zone.Points[0]); // the zone in the undo list did not change with it
        var now = b.Of(1).Select(o => o.Transform).ToHashSet();
        Assert.InRange(first.Count(now.Contains) / (double)first.Count, 0.97, 1);
        Assert.True(now.Count > first.Count + 100, $"{now.Count} of {first.Count}");

        // A tree moved by hand is the user's: filling again leaves it and gives it room.
        int k = b.World.Objects.FindIndex(o => !o.Deleted && o.Zone == 1 && b.Foot(o) is { X: > 320 and < 360, Y: > 560 and < 640 });
        var before = b.World.Objects[k].Transform;
        var after = before;
        after.M41 += 30;
        b.History.Do(new TransformObjects("Move", [k], [before], [after]));
        Assert.Equal(0, b.World.Objects[k].Zone);
        b.Fill(wider);
        Assert.False(b.World.Objects[k].Deleted);
        Assert.Equal(after, b.World.Objects[k].Transform);
        Assert.All(b.Of(1), o => Assert.True(Vector2.Distance(b.Foot(o), b.Foot(b.World.Objects[k])) > 1.7f));
        for (int i = 0; i < 3; i++) b.History.Undo(); // the fill, the zone set again, the move
        Assert.Equal(before, b.World.Objects[k].Transform);
        Assert.Equal(1, b.World.Objects[k].Zone);

        while (b.History.CanUndo) b.History.Undo();
        Assert.Single(b.Live);
        Assert.Empty(b.World.Zones);
        Assert.Single(b.World.Layers);
        while (b.History.CanRedo) b.History.Redo();
        Assert.Equal(200, b.World.Zones.Single().Points[0].X);
        Assert.Equal(b.Of(1).Count + 2, b.Live.Count); // the house and the moved tree
    }

    [Fact]
    public void Clearings_stay_free_and_have_an_edge_of_their_own()
    {
        var b = new Bench();
        Vector2[] glade = [new(350, 350), new(420, 350), new(420, 420), new(350, 420)];
        b.History.Do(ChangeZones.Set("Clearing", b.World, new Zone { Id = 2, Name = "Glade", Points = glade, KeepClear = true }));
        Assert.Contains("kept clear", b.Filler.Problem(b.World.Zones[0]));
        var edge = Layer("Edge", 1, 300, Item(Ficus));
        edge.EdgeTo = 10;
        b.Fill(Zone(1, Ell, edge));
        var clear = new Outline(glade);
        var all = b.Of(1);
        Assert.All(all, o => Assert.False(clear.Contains(b.Foot(o))));
        Assert.True(all.Count(o => clear.Distance(b.Foot(o)) < 10) > 50); // bushes around the glade
    }

    [Fact]
    public void Groups_undergrowth_distances_sizes_and_sinking_work()
    {
        var b = new Bench();
        // Groups: 3 to 5 of one kind within 4 m, at the density asked for in all.
        var groups = Layer("Groups", 1, 60, Item(Ficus), Item(Pine));
        (groups.GroupMin, groups.GroupMax, groups.GroupRadius, groups.GroupOneKind) = (3, 5, 6, true);
        Vector2[] square = [new(300, 300), new(900, 300), new(900, 900), new(300, 900)];
        b.Fill(Zone(1, square, groups));
        var all = b.Of(1);
        Assert.InRange(all.Count / 36.0, 60 * 0.8, 60 * 1.05); // some find no room beside the others of their group
        var ficus = all.Where(o => o.ModelIndex == 1).Select(b.Foot).ToList();
        Assert.InRange(ficus.Count(p => ficus.Any(q => q != p && Vector2.Distance(p, q) < 6)) / (double)ficus.Count, 0.9, 1);
        b.History.Undo();

        // Trees 9 m apart at least, bushes 3 m and more from their trunks, stones 0.2 to 0.4 m in the ground.
        var trees = Layer("Trees", 1, 80, Item(Pine) with { Distance = 9 });
        var under = Layer("Under", 2, 400, Item(Ficus));
        under.FromTrees = 3;
        var stones = Layer("Stones", 3, 20, Item(House) with { Scale = 0.1f, HeightMin = -0.4f, HeightMax = -0.2f });
        trees.EdgeSize = 0.5f;
        trees.EdgeWidth = 40;
        (trees.Fill.RandomTurn, trees.Fill.ScaleMin, trees.Fill.ScaleMax, trees.Fill.Lean) = (false, 1, 1, 0);
        var fill = b.Fill(Zone(1, square, trees, under, stones));
        Assert.All(fill.PlacedByLayer, n => Assert.True(n > 100));
        int l0 = b.World.Layers.FindIndex(l => l.Name == "Trees");
        var trunks = b.Of(1).Where(o => o.Layer == l0).ToList();
        var feet = trunks.Select(b.Foot).ToList();
        for (int i = 0; i < feet.Count; i++) for (int j = 0; j < i; j++) Assert.True(Vector2.Distance(feet[i], feet[j]) >= 8.99f);
        Assert.All(b.Of(1).Where(o => o.Layer == l0 + 1), o => Assert.True(feet.Min(f => Vector2.Distance(f, b.Foot(o))) >= 2.99f));
        Assert.All(b.Of(1).Where(o => o.Layer == l0 + 2), o => Assert.InRange(Placement.ZeroPoint(o.Transform, new Vector3(0, 2.5f, 0)).Y, 9.59f, 9.81f));
        var outline = new Outline(square);
        Assert.All(trunks, o => Assert.Equal(0.5f + 0.5f * Math.Clamp(outline.Distance(b.Foot(o)) / 40, 0, 1), new Vector3(o.Transform.M11, o.Transform.M12, o.Transform.M13).Length(), 0.01f));
    }

    [Fact]
    public void An_uneven_edge_moves_inwards_by_no_more_than_asked()
    {
        var b = new Bench();
        Vector2[] square = [new(300, 300), new(900, 300), new(900, 900), new(300, 900)];
        var zone = Zone(1, square, Layer("Trees", 1, 300, Item(Ficus)));
        int even = b.Fill(zone).Placed;
        var rough = zone.Copy();
        rough.Recipe.UnevenEdge = 20;
        b.Fill(rough);
        var feet = b.Of(1).Select(b.Foot).ToList();
        // Nearest tree to the south edge in strips of 20 m: some close, some far, none beyond the 20 m and a gap.
        var near = Enumerable.Range(3, 20).Select(i => feet.Where(p => p.X >= 300 + i * 20 && p.X < 320 + i * 20).Min(p => p.Y - 300)).ToList();
        Assert.True(near.Min() < 8 && near.Max() is > 11 and < 28, $"{near.Min():0.0} to {near.Max():0.0}");
        Assert.InRange(feet.Count / (double)even, 0.90, 0.98); // about 10 m of 600 on four sides
    }

    [Fact]
    public void Trees_thin_out_towards_the_edge_and_the_others_stay_where_they_are()
    {
        var b = new Bench();
        Vector2[] square = [new(300, 300), new(900, 300), new(900, 900), new(300, 900)];
        var zone = Zone(1, square, Layer("Trees", 1, 400, Item(Ficus)));
        b.Fill(zone);
        var full = b.Of(1).Select(b.Foot).ToHashSet();
        var thin = zone.Copy();
        (thin.Recipe.Layers[0].EdgeDensity, thin.Recipe.Layers[0].EdgeWidth) = (0.4f, 30);
        b.Fill(thin);
        var left = b.Of(1).Select(b.Foot).ToList();
        var o = new Outline(square);
        double Part(float from, float to) => left.Count(p => o.Distance(p) >= from && o.Distance(p) < to) / (double)full.Count(p => o.Distance(p) >= from && o.Distance(p) < to);
        Assert.InRange(Part(0, 10), 0.40, 0.60); // 0.5 in the middle of these 10 m
        Assert.InRange(Part(20, 30), 0.80, 0.98);
        Assert.InRange(Part(35, 999), 0.99, 1.01);
        Assert.InRange(left.Count(full.Contains) / (double)left.Count, 0.97, 1); // but for places taken up by a neighbour's leaving
    }

    [Fact]
    public void A_locked_layer_or_nothing_to_place_is_said_before_anything_changes()
    {
        var b = new Bench();
        b.World.Layers.Add(new ObjectLayer("trees") { Locked = true });
        var zone = Zone(1, Ell, Layer("Trees", 1, 100, Item(Pine)));
        Assert.Contains("locked", b.Filler.Problem(zone));
        b.World.Layers[1].Locked = false;
        Assert.Null(b.Filler.Problem(zone));
        b.Fill(zone);
        Assert.Equal(2, b.World.Layers.Count); // "trees" serves for "Trees"
        b.World.Layers[1].Name = "Pines NE"; // renamed: the zone still means this one
        b.Fill(b.World.Zones[0].Copy());
        Assert.Equal(new[] { "default", "Pines NE" }, b.World.Layers.Select(l => l.Name));
        Assert.Contains("three corners", b.Filler.Problem(Zone(2, Ell[..2], Layer("A", 1, 100, Item(Pine)))));
        Assert.Contains("no layer", b.Filler.Problem(Zone(2, Ell)));
        Assert.Contains("None of the models", b.Filler.Problem(Zone(2, Ell, Layer("A", 1, 100, Item(@"a3\gone.p3d")))));
        // Objects of the zone in a layer that is locked now cannot be replaced either.
        b.World.Layers[1].Locked = true;
        var elsewhere = b.World.Zones[0].Copy();
        elsewhere.Recipe.Layers[0].Into = "default";
        Assert.Contains("Pines NE is locked", b.Filler.Problem(elsewhere));
    }

    [Fact]
    public void Everything_in_a_layer_but_its_radius_counts_as_a_change()
    {
        var a = Layer("Trees", 1, 100, Item(Pine), Item(Ficus)); // two: the share of a single model is always the whole
        foreach (var p in typeof(ZoneLayer).GetProperties().Where(p => p.CanWrite && p.Name != nameof(ZoneLayer.Target)))
        {
            var b = a.Copy();
            Assert.True(a.SameAs(b));
            object? v = p.GetValue(b);
            p.SetValue(b, v switch { float f => f + 0.5f, int i => i + 1, bool on => !on, string s => s + "x", null when p.PropertyType == typeof(ZoneEdge) => new ZoneEdge(), null => "other", BrushSettings => new BrushSettings(), _ => throw new InvalidOperationException(p.Name) });
            Assert.False(a.SameAs(b), p.Name);
        }
        var recipe = new ZoneRecipe { Name = "A", Layers = [a] };
        var copy = recipe.Copy();
        copy.Name = "B";
        Assert.True(recipe.SameAs(copy));
        copy.Layers[0].Fill.Items[0].Share = 3;
        Assert.Equal(50, a.Fill.Items[0].Share);
        Assert.False(recipe.SameAs(copy));
    }

    [Fact]
    public void Zones_are_saved_with_the_project_and_older_projects_open()
    {
        using var t = new TempFolder();
        var b = new Bench();
        var trees = Layer("Trees", 3, 100, Item(Pine, 70) with { Distance = 4, HeightMin = -0.1f }, Item(Ficus, 30));
        (trees.EdgeFrom, trees.GroupMax, trees.FromTrees) = (12, 4, 2);
        var zone = Zone(5, Ell, trees);
        zone.Recipe.UnevenEdge = 8;
        b.Fill(zone);
        b.History.Do(ChangeZones.Set("Clearing", b.World, new Zone { Id = 9, Name = "Glade", Points = [new(1, 2), new(3, 4), new(5, 0)], KeepClear = true }));
        var file = t.File("zones.dtsproj");
        ProjectFile.Save(file, b.World, null);
        var (world, _) = ProjectFile.Load(file);
        Assert.Equal(new[] { 5, 9 }, world.Zones.Select(z => z.Id));
        Assert.Equal(Ell, world.Zones[0].Points);
        Assert.Equal(7ul, world.Zones[0].Seed);
        Assert.True(world.Zones[0].Recipe.SameAs(zone.Recipe));
        Assert.True(world.Zones[1].KeepClear);
        Assert.Equal(b.Of(5).Count, world.Objects.Count(o => o.Zone == 5));
        Assert.Same(world.Layers[1], world.Zones[0].Recipe.Layers[0].Target);
        Assert.Equal(10, world.NewZoneId());

        // Filled again after a restart it gives the same forest.
        ObjectBrushTests.Model(world, Pine, new Vector3(8, 12, 8), new Vector3(0, 6, 0));
        ObjectBrushTests.Model(world, Ficus, new Vector3(3, 2, 3), new Vector3(0, 1, 0));
        var again = new Bench(world);
        var before = again.Of(5).Select(o => o.Transform).ToList();
        again.Fill(world.Zones[0]);
        Assert.Equal(before, again.Of(5).Select(o => o.Transform));

        // A project of format 2 has no zones.
        using (var db = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DROP TABLE zones; ALTER TABLE objects DROP COLUMN zone; PRAGMA user_version = 2;";
            cmd.ExecuteNonQuery();
        }
        var (old, _) = ProjectFile.Load(file);
        Assert.Empty(old.Zones);
        Assert.Equal(before.Count, old.Objects.Count);
        Assert.All(old.Objects, o => Assert.Equal(0, o.Zone));
    }
}

/// <summary>A big forest on the real terrain, when it is on this computer.</summary>
public class ZoneSurfaceTests
{
    [Fact]
    public void A_layer_keeps_to_its_surfaces_and_an_unread_mask_empties_nothing()
    {
        const string pine = @"a3\plants_f\tree\t_pine.p3d", ficus = @"a3\plants_f\bush\b_ficus.p3d";
        var world = ObjectBrushTests.World();
        var filler = new ZoneFiller(world, new ObjectIndex(world), i => world.Models.TryGetIndex(i.Path, out int m) ? world.Models[m] : null);
        static ZoneLayer Layer(int id, string path) => new() { Id = id, Name = path, Fill = new BrushSettings { Density = 100, Items = [new BrushItem { Name = path, Path = path, Share = 100 }] } };
        var (trees, bushes) = (Layer(1, pine), Layer(2, ficus));
        var zone = new Zone { Id = 1, Name = "Forest", Seed = 7, Points = [new(540, 540), new(740, 540), new(740, 740), new(540, 740)], Recipe = new ZoneRecipe { Layers = [trees, bushes] } };
        (trees.Fill.BySurface, trees.Fill.Surfaces) = (true, ["my_grass"]);
        Assert.NotNull(filler.Problem(zone));

        ObjectBrushTests.Halves(world);
        Assert.Null(filler.Problem(zone));
        filler.Fill(zone);
        var at = world.Objects.Where(o => !o.Deleted).ToLookup(o => world.Models[o.ModelIndex].Path, o => o.Transform.M41);
        Assert.InRange(at[pine].Count(), 120, 240); // 2 of 4 ha
        Assert.All(at[pine], x => Assert.True(x < 642)); // a leaning tree's middle may hang over
        Assert.Contains(at[ficus], x => x > 660);

        trees.Fill.Surfaces = ["of_another_terrain"];
        Assert.NotNull(filler.Problem(zone));
    }
}

public class MeravosZoneTests
{
    [Fact]
    public void A_forest_of_100_hectares_fills_quickly_and_keeps_off_roads_and_houses()
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        Assert.SkipUnless(File.Exists(wrp), "Meravos is not on this computer");
        var world = TerrainLoader.OpenWrp(wrp).World;
        var recipe = ZoneRecipe.PineForest();
        var drive = new ProjectDrive(@"E:\PDrive");
        var models = recipe.Layers.SelectMany(l => l.Fill.Items).ToDictionary(i => i.Path, i =>
        {
            var m = new ModelInfo(i.Path);
            DiGii.TerrainStudio.Formats.Models.ModelBoundsReader.Read(m, drive);
            return m.Problem is null ? m : null;
        });
        Assert.All(models, m => Assert.NotNull(m.Value)); // every model of the starter recipe is in the game
        var index = new ObjectIndex(world);
        var filler = new ZoneFiller(world, index, i => models[i.Path]);

        // A kilometre square around the island's town: roads, houses and plants are in the way everywhere.
        int c = world.Objects.Count;
        var town = new Vector2(world.Objects.Average(o => o.Transform.M41), world.Objects.Average(o => o.Transform.M43));
        if (world.Roads is { } r) town = r.Roads.SelectMany(l => l.Points).OrderBy(p => Vector2.DistanceSquared(p, town)).First();
        var outline = Enumerable.Range(0, 60).Select(i => town + new Vector2(MathF.Cos(i * MathF.Tau / 60), MathF.Sin(i * MathF.Tau / 60)) * (565 + 60 * MathF.Sin(i))).ToArray();
        var zone = new Zone { Id = 1, Name = "Forest", Points = outline, Recipe = recipe };
        Assert.InRange(zone.Area, 900_000, 1_100_000);
        var sw = Stopwatch.StartNew();
        var fill = filler.Fill(zone);
        long first = sw.ElapsedMilliseconds;
        index.Update(fill.Change.Objects);
        sw.Restart();
        var again = filler.Fill(zone);
        TestContext.Current.TestOutputHelper?.WriteLine($"{zone.Area / 1e4:0} ha: {string.Join(" + ", fill.PlacedByLayer)} objects in {first} ms, again {again.Placed} in {sw.ElapsedMilliseconds} ms");
        Assert.Equal(fill.Placed, again.Placed);
        Assert.True(fill.Placed > 5000 && first < 3000, $"{fill.Placed} objects in {first} ms");
        foreach (var o in world.Objects.Where(o => o.Zone == 1 && !o.Deleted))
        {
            var foot = Placement.ZeroPoint(o.Transform, world.Models[o.ModelIndex].Center ?? Vector3.Zero);
            Assert.False(world.Roads!.IsNear(foot.X, foot.Z, 2.98f));
            Assert.True(world.Heights.SurfaceHeight(foot.X, foot.Z) >= 0.99f);
        }
    }
}
