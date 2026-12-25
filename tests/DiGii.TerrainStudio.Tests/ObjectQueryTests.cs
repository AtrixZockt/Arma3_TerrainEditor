using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Finding objects by what they are and where they stand.</summary>
public class ObjectQueryTests
{
    /// <summary>Pines at x 100, 300, 500, 700, a bush at 700 and a house at 900, all on the ground at z 500.</summary>
    private static TerrainWorld World(float grade = 0)
    {
        var w = ObjectBrushTests.World(grade);
        foreach (var (x, model, scale) in new[] { (100f, 0, 1f), (300, 0, 1), (500, 0, 1.6f), (700, 0, 1), (700, 1, 1), (900, 2, 1) }) Add(w, x, model, scale);
        return w;
    }

    private static void Add(TerrainWorld w, float x, int model, float scale = 1, float above = 0)
    {
        var m = Matrix4x4.CreateScale(scale);
        m.Translation = new Vector3(x, (float)w.Heights.SurfaceHeight(x, 500) + above + w.Models[model].Center!.Value.Y * scale, 500);
        w.Objects.Add(new WorldObject(w.NewObjectId(), model, m));
    }

    private static int[] Find(TerrainWorld w, ObjectQuery q) => [.. q.Find(w)];

    [Theory]
    [InlineData("pine", true)]
    [InlineData("PLANTS_f pine", true)]
    [InlineData("tree/t_*ne", true)]
    [InlineData("pine oak", false)]
    [InlineData("ne*pi", false)]
    [InlineData("", true)]
    public void Every_word_has_to_be_in_the_path(string words, bool fits) => Assert.Equal(fits, ObjectQuery.Matches(@"a3\plants_f\tree\t_pine.p3d", words));

    [Fact]
    public void By_name_kind_layer_and_size()
    {
        var w = World();
        Assert.True(new ObjectQuery().AsksNothing);
        Assert.True(new ObjectQuery { RoadDistance = 9 }.AsksNothing);
        Assert.Equal([0, 1, 2, 3, 4, 5], Find(w, new()));
        Assert.Equal([0, 1, 2, 3], Find(w, new() { Model = "pine" }));
        Assert.Equal([4], Find(w, new() { Kind = ObjectCategory.Bush }));
        Assert.Equal([2], Find(w, new() { ScaleMin = 1.6f }));
        Assert.Equal([0, 1, 3], Find(w, new() { Model = "pine", ScaleMax = 1 }));
        w.Objects[0] = w.Objects[0] with { Deleted = true };
        Assert.Equal([1, 2, 3], Find(w, new() { Kind = ObjectCategory.Tree }));
        w.Objects[1] = w.Objects[1] with { Zone = 4 };
        Assert.Equal([1], Find(w, new() { By = PlacedBy.Tool }));
        Assert.Equal([2, 3], Find(w, new() { Model = "pine", By = PlacedBy.Hand }));
    }

    [Fact]
    public void Hidden_layers_count_only_when_asked()
    {
        var w = World();
        w.Layers.Add(new ObjectLayer("wood"));
        int wood = w.Layers.Count - 1;
        w.Objects[3] = w.Objects[3] with { Layer = wood };
        Assert.Equal([3], Find(w, new() { Layer = "WOOD" }));
        w.Layers[wood].Visible = false;
        Assert.Empty(Find(w, new() { Layer = "wood" }));
        Assert.Equal([3], new ObjectQuery { Layer = "wood" }.Find(w, hidden: true, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void By_the_ground_they_stand_on()
    {
        var w = World();
        Assert.Empty(Find(w, new() { Surface = "my_dirt" })); // no mask
        ObjectBrushTests.Halves(w);
        Assert.Equal([3, 4, 5], Find(w, new() { Surface = "my_dirt" }));
        Assert.Empty(Find(w, new() { Surface = "my_mud" }));
        w.Roads = new RoadNetwork([new RoadLine([new(300, 100), new(300, 900)], 8, 1)]);
        Assert.Equal([1], Find(w, new() { Road = RoadRule.Near }));
        Assert.Equal([0, 2, 3, 4, 5], Find(w, new() { Road = RoadRule.Away }));
        w.Zones.Add(new Zones.Zone { Id = 7, Name = "east", Points = [new(600, 400), new(800, 400), new(800, 600), new(600, 600)] });
        Assert.Equal([3, 4], Find(w, new() { Zone = "East" }));
        Assert.Empty(Find(w, new() { Zone = "west" }));
    }

    [Fact]
    public void By_height_and_slope()
    {
        var w = World(0.5f); // 26.6 degrees, 10 m high in the west
        Add(w, 500, 2, above: 2);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], Find(w, new() { SlopeMin = 26, SlopeMax = 27 }));
        Assert.Empty(Find(w, new() { SlopeMin = 27 }));
        Assert.Equal([0, 1], Find(w, new() { GroundMax = 200 }));
        Assert.Equal([6], Find(w, new() { AboveMin = 0.5f }));
        Assert.Equal([0, 1, 2, 3, 4, 5], Find(w, new() { AboveMin = 0, AboveMax = 0 }));
    }
}
