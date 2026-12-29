using System.Numerics;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Xunit;
using static DiGii.TerrainStudio.Tests.ZoneTests;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The edge of a forest: a strip along open ground, none beside another forest; and places kept free of what was taken out by hand.</summary>
public class ZoneEdgeTests
{
    private const string Ficus = @"a3\plants_f\bush\b_ficus.p3d", Oak = @"a3\plants_f\tree\t_oak.p3d";
    private static readonly Vector2[] West = [new(300, 300), new(500, 300), new(500, 500), new(300, 500)], East = [new(503, 300), new(700, 300), new(700, 500), new(503, 500)];

    private static ZoneLayer Edge(ZoneEdge? how = null)
    {
        var l = Layer("Edge", 9, 460, Item(Ficus));
        l.Edge = how ?? new ZoneEdge();
        return l;
    }

    private static Zone Forest(int id, Vector2[] points, string tree, ZoneEdge? edge = null) => Zone(id, points, Edge(edge), Layer("Trees", 1, 130, Item(tree)));

    private static Bench NewBench()
    {
        var b = new Bench();
        ObjectBrushTests.Model(b.World, Oak, new Vector3(8, 10, 8), new Vector3(0, 5, 0));
        return b;
    }

    private static List<Vector2> Feet(Bench b, int zone, string path) => [.. b.Of(zone).Where(o => b.World.Models[o.ModelIndex].Path.Equals(path, StringComparison.OrdinalIgnoreCase)).Select(b.Foot)];

    [Fact]
    public void The_edge_is_a_strip_along_open_ground_and_the_trees_begin_behind_it()
    {
        var b = NewBench();
        b.Fill(Forest(1, West, Pine));
        var ring = new Outline(West);
        var (bushes, trees) = (Feet(b, 1, Ficus), Feet(b, 1, Pine));
        Assert.All(bushes, p => Assert.True(ring.Contains(p) && ring.Distance(p) < 12));
        Assert.All(trees, p => Assert.True(ring.Distance(p) >= 9)); // 12 m less the 3 they reach in
        Assert.Contains(trees, p => ring.Distance(p) < 12);
        Assert.InRange(bushes.Count, 300, 420); // 0.9 ha of strip at 460
        foreach (var side in new[] { new Vector2(400, 300), new(500, 400), new(400, 500), new(300, 400) })
            Assert.Contains(bushes, p => Vector2.Distance(p, side) < 12);
        Assert.InRange(EditorSession.ZoneEstimate(b.World.Zones[0]), 900, 1000); // 520 trees and 442 bushes, not 1840 of them

        // Off, it is as if it was not there.
        var off = Forest(1, West, Pine);
        off.Recipe.Layers[0].Enabled = false;
        b.Fill(off);
        Assert.Empty(Feet(b, 1, Ficus));
        Assert.Contains(Feet(b, 1, Pine), p => ring.Distance(p) < 5);
    }

    [Fact]
    public void Beside_another_forest_no_edge_grows_whichever_is_filled_first()
    {
        var b = NewBench();
        var (west, east) = (Forest(1, West, Pine), Forest(2, East, Oak));
        b.History.Do(ChangeZones.Set("", b.World, east)); // drawn, but not filled yet
        b.Fill(west);
        b.Fill(east);
        // Away from the corners, where the edge of the other sides comes round.
        bool Border(Vector2 p) => p.X is > 488 and < 515 && p.Y is > 316 and < 484;
        Assert.DoesNotContain(Feet(b, 1, Ficus).Concat(Feet(b, 2, Ficus)), Border);
        Assert.Contains(Feet(b, 1, Pine), p => Border(p) && p.X > 494); // the trees go on up to the outline
        Assert.Contains(Feet(b, 2, Oak), p => Border(p) && p.X < 509);
        Assert.Contains(Feet(b, 1, Ficus), p => p.X < 312);
        Assert.DoesNotContain(Feet(b, 1, Oak), _ => true);

        // The edge there too, when that is wanted.
        b.Fill(Forest(1, West, Pine, new ZoneEdge { Beside = BesideForest.Edge }));
        Assert.InRange(Feet(b, 1, Ficus).Count(Border), 50, 110);
        Assert.DoesNotContain(Feet(b, 1, Pine), p => Border(p) && p.X > 491);

        // A field of stones or bushes beside it is open ground, and so is a forest farther away.
        b.Fill(Zone(2, East, Layer("Bushes", 1, 100, Item(Ficus))));
        b.Fill(west);
        Assert.Contains(Feet(b, 1, Ficus), Border);
        b.Fill(Forest(2, [.. East.Select(p => p + new Vector2(20, 0))], Oak));
        b.Fill(west);
        Assert.Contains(Feet(b, 1, Ficus), Border);
    }

    [Fact]
    public void Trees_that_stand_there_already_are_a_forest_too_but_a_few_are_not()
    {
        var b = NewBench();
        b.World.Models.TryGetIndex(Oak, out int oak);
        int id = 1;
        // An imported wood east of the northern half of the zone, 9 m from tree to tree; and three trees far apart in the south.
        for (float x = 504; x < 560; x += 9) for (float y = 404; y < 500; y += 9) b.World.Objects.Add(new WorldObject(id++, oak, Matrix4x4.CreateTranslation(x, 15, y)));
        foreach (float y in new[] { 320, 345, 370f }) b.World.Objects.Add(new WorldObject(id++, oak, Matrix4x4.CreateTranslation(506, 15, y)));
        b.Index.Update([]);
        b.Fill(Forest(1, West, Pine));
        Assert.DoesNotContain(Feet(b, 1, Ficus), p => p.X > 488 && p.Y is > 416 and < 484);
        Assert.InRange(Feet(b, 1, Ficus).Count(p => p.X > 488 && p.Y is > 312 and < 385), 20, 50);

        // Blending takes what stands there.
        b.Fill(Forest(1, West, Pine, new ZoneEdge { Beside = BesideForest.Blend }));
        var oaks = Feet(b, 1, Oak);
        Assert.InRange(oaks.Count, 3, 20);
        Assert.All(oaks, p => Assert.True(p.X > 475 && p.Y > 375));
    }

    [Fact]
    public void Blending_puts_trees_of_each_forest_into_the_other_and_moves_none()
    {
        var b = NewBench();
        var blend = new ZoneEdge { Beside = BesideForest.Blend };
        b.Fill(Forest(2, East, Oak));
        b.Fill(Forest(1, West, Pine));
        var before = Feet(b, 1, Pine);
        b.Fill(Forest(1, West, Pine, blend));
        var (pines, oaks) = (Feet(b, 1, Pine), Feet(b, 1, Oak));
        Assert.All(oaks, p => Assert.InRange(p.X, 474, 500));
        Assert.InRange(oaks.Count, 6, 30); // a quarter of the 65 trees on those 25 m
        Assert.True(oaks.Count(p => p.X > 487) > oaks.Count(p => p.X <= 487));
        var now = pines.Concat(oaks).ToList();
        Assert.InRange(now.Count(p => before.Any(q => Vector2.Distance(p, q) < 0.05f)) / (double)before.Count, 0.97, 1);

        b.Fill(Forest(2, East, Oak, blend));
        Assert.InRange(Feet(b, 2, Pine).Count, 6, 30);
        Assert.All(Feet(b, 2, Pine), p => Assert.InRange(p.X, 503, 529));
        // Models that are in the zone's own mix are counted with it.
        Assert.Equal(b.Of(1).Count, now.Count + Feet(b, 1, Ficus).Count);
    }

    [Fact]
    public void Clearings_and_roads_get_an_edge_when_wanted()
    {
        var b = NewBench();
        Vector2[] glade = [new(380, 380), new(420, 380), new(420, 420), new(380, 420)];
        b.History.Do(ChangeZones.Set("Clearing", b.World, new Zone { Id = 5, Name = "Glade", Points = glade, KeepClear = true }));
        b.World.SetRoads([new Road { Id = 1, Points = [new(200, 460), new(600, 460)], Type = 6 }]);
        float half = b.World.Roads!.Roads[0].Width / 2;
        var clear = new Outline(glade);
        bool ByRoad(Vector2 p) => p.X is > 320 and < 480 && MathF.Abs(p.Y - 460) < half + 14;

        b.Fill(Forest(1, West, Pine));
        Assert.True(Feet(b, 1, Ficus).Count(p => clear.Distance(p) < 12) > 60);
        Assert.DoesNotContain(Feet(b, 1, Pine), p => clear.Contains(p) || clear.Distance(p) < 9);
        Assert.DoesNotContain(Feet(b, 1, Ficus), ByRoad);

        b.Fill(Forest(1, West, Pine, new ZoneEdge { Clearings = false, Roads = true }));
        Assert.DoesNotContain(Feet(b, 1, Ficus), p => clear.Distance(p) < 12);
        Assert.Contains(Feet(b, 1, Pine), p => clear.Distance(p) < 5);
        Assert.DoesNotContain(Feet(b, 1, Pine), p => clear.Contains(p));
        Assert.True(Feet(b, 1, Ficus).Count(ByRoad) > 100);
        Assert.All(Feet(b, 1, Ficus).Where(ByRoad), p => Assert.InRange(MathF.Abs(p.Y - 460) - half, 3, 15.01f));

        // What is drawn of it: the outline all round, and both sides of the road.
        var zone = b.World.Zones.First(z => z.Id == 1);
        var lines = ZoneFiller.Strip(b.World, b.Index, zone, ZoneFiller.Clearings(b.World, zone))!.Lines(new Outline(West));
        Assert.Equal((3, 1), (lines.Count, lines.Count(l => l.Closed)));
    }

    [Fact]
    public void The_strip_drawn_leaves_out_what_lies_beside_a_forest()
    {
        var b = NewBench();
        b.Fill(Forest(2, East, Oak));
        b.Fill(Forest(1, West, Pine));
        ZoneEdgeStrip Of(ZoneEdge how) => ZoneFiller.Strip(b.World, b.Index, Forest(1, West, Pine, how), [])!;
        var (outer, inner, closed) = Assert.Single(Of(new ZoneEdge()).Lines(new Outline(West)));
        Assert.False(closed);
        Assert.All(outer, p => Assert.True(p.X < 499.9f || p.Y is < 300.1f or > 499.9f));
        Assert.All(inner, p => Assert.True(new Outline(West).Distance(p) > 11.5f || p.X > 487)); // up to the other forest
        Assert.True(Assert.Single(Of(new ZoneEdge { Beside = BesideForest.Edge }).Lines(new Outline(West))).Closed);
    }

    [Fact]
    public void What_was_taken_out_by_hand_does_not_grow_again_and_nothing_else_moves()
    {
        var b = NewBench();
        var zone = Forest(1, West, Pine);
        b.Fill(zone);
        var before = b.Of(1).Select(b.Foot).ToList();
        void Take(Func<int[], IEdit> how, int[] which)
        {
            var kept = KeptPlace.Of(b.World, which);
            b.History.Do(new CompositeEdit("By hand", kept!, how(which)));
        }
        int[] At(Vector2 middle, float radius) => [.. ObjectZones.Of(b.World, 1).Where(k => Vector2.Distance(b.Foot(b.World.Objects[k]), middle) < radius)];
        var gone = At(new(310, 400), 12);
        var places = gone.Select(k => b.Foot(b.World.Objects[k])).ToList();
        Assert.InRange(gone.Length, 6, 40);
        Take(w => new DeleteObjects(w), gone);
        Assert.Equal(gone.Length, b.World.Zones[0].Kept.Length);

        // One moved: its old place is kept as well.
        int one = At(new(400, 400), 12)[0];
        var (stood, now) = (b.World.Objects[one].Transform, b.World.Objects[one].Transform);
        places.Add(b.Foot(b.World.Objects[one]));
        now.M41 += 60;
        Take(w => new TransformObjects("Move", w, [stood], [now]), [one]);
        Assert.Equal(places.Count, b.World.Zones[0].Kept.Length);

        b.Fill(b.World.Zones[0].Copy());
        var after = b.Of(1).Select(b.Foot).ToList();
        Assert.All(after, p => Assert.DoesNotContain(places, q => Vector2.Distance(p, q) < 0.3f));
        // All others stand where they stood. The moved one may have pushed one away where it stands now.
        Assert.InRange(before.Count - places.Count - before.Count(p => after.Any(q => Vector2.Distance(p, q) < 0.05f)), 0, 2);
        Assert.InRange(after.Count, before.Count - places.Count - 2, before.Count - places.Count + 1);

        // Shuffled, the whole place stays free.
        var other = b.World.Zones[0].Copy();
        other.Seed = 99;
        b.Fill(other);
        Assert.All(b.Of(1).Select(b.Foot), p => Assert.DoesNotContain(places, q => Vector2.Distance(p, q) < KeptPlace.Widest));

        // Undo of the move and the deletion takes the places away again.
        for (int i = 0; i < 6; i++) b.History.Undo();
        Assert.Empty(b.World.Zones[0].Kept);
        Assert.Equal(before.Count, b.Of(1).Count);
        for (int i = 0; i < 2; i++) b.History.Redo();
        Assert.Equal(places.Count, b.World.Zones[0].Kept.Length);
    }

    [Fact]
    public void Taking_out_all_of_a_zone_keeps_nothing_free()
    {
        var b = NewBench();
        b.Fill(Forest(1, West, Pine));
        Assert.Null(KeptPlace.Of(b.World, ObjectZones.Of(b.World, 1)));
        b.World.Objects.Add(new WorldObject(b.World.NewObjectId(), 0, Matrix4x4.CreateTranslation(20, 16, 20)));
        Assert.Null(KeptPlace.Of(b.World, [b.World.Objects.Count - 1])); // no zone's
        // Deleted already, as after a stroke of the brush.
        var some = ObjectZones.Of(b.World, 1)[..5];
        b.History.Do(new DeleteObjects(some));
        Assert.Equal(5, ((ChangeZones)KeptPlace.Of(b.World, some)!).Apply(b.World) is { Zones: true } ? b.World.Zones[0].Kept.Length : 0);
    }

    [Fact]
    public void Edge_and_places_are_saved_and_count_as_changes()
    {
        using var t = new TempFolder();
        var b = NewBench();
        var zone = Forest(1, West, Pine, new ZoneEdge { Width = 17, Overlap = 4, Beside = BesideForest.Blend, BlendOver = 30, Clearings = false, Roads = true });
        zone.Kept = [new(7, new Vector2(310, 320), 1.5f), new(8, new Vector2(700, 1), 3.5f)];
        b.Fill(zone);
        var file = t.File("edge.dtsproj");
        ProjectFile.Save(file, b.World, null);
        var read = ProjectFile.Load(file).World.Zones.Single();
        Assert.Equal(zone.Kept, read.Kept);
        Assert.Equal(zone.Recipe.Layers[0].Edge, read.Recipe.Layers[0].Edge);
        Assert.True(read.Recipe.SameAs(zone.Recipe));
        read.Recipe.Layers[0].Edge = read.Recipe.Layers[0].Edge! with { Roads = false };
        Assert.False(read.Recipe.SameAs(zone.Recipe));
        Assert.Equal(new ZoneEdge { Width = 1, Overlap = 1 }, new ZoneEdge { Width = -5, Overlap = 40, BlendOver = float.NaN, Beside = (BesideForest)7 }.Clamped());
    }

    [Fact]
    public void Settings_of_before_get_the_second_recipe_once()
    {
        using var t = new TempFolder();
        var file = t.File("settings.json");
        File.WriteAllText(file, """{ "Recipes": [ { "Name": "My own", "Layers": [] } ] }""");
        var s = AppSettings.Load(file);
        Assert.Equal(["My own", "Pine forest with edge"], s.Recipes.Select(r => r.Name));
        var edge = s.Recipes[1].Layers[0];
        Assert.Equal(("Edge", 12f, 4), (edge.Name, edge.Edge!.Width, edge.Fill.Items.Count));
        Assert.Equal(ZoneRecipe.PineForest().Layers.Select(l => (l.Id, l.Name)), s.Recipes[1].Layers.Skip(1).Select(l => (l.Id, l.Name)));
        s.Recipes.RemoveAt(1);
        s.Save();
        Assert.Single(AppSettings.Load(file).Recipes);
        Assert.Null(ZoneRecipe.PineForest().EdgeLayer);
        Assert.Equal(["Pine forest, Altis", "Pine forest with edge"], AppSettings.Load(t.File("none.json")).Recipes.Select(r => r.Name));
    }
}
