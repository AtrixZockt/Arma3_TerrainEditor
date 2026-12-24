using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public class RoadTests
{
    /// <summary>1280 m of ground, 5 m a cell.</summary>
    private static HeightField Ground(Func<float, float, float> height)
    {
        const int n = 256;
        var h = new float[n * n];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) h[i + j * n] = height(i * 5, j * 5);
        return new HeightField(n, n, 5, h);
    }

    private static float Length(IReadOnlyList<Vector2> line) => line.Zip(line.Skip(1), Vector2.Distance).Sum();

    private static HeightField With(HeightField h, BedResult bed)
    {
        var world = new TerrainWorld("T", new HeightField(h.SamplesX, h.SamplesZ, h.CellSize, h.Heights.ToArray()));
        var edit = ChangeHeights.To(world, "Road", [new HeightLayer { Id = 1, Tiles = bed.Tiles }], bed.Area);
        edit.Apply(world);
        return world.Heights;
    }

    [Fact]
    public void The_curve_goes_through_every_point_without_swinging_out()
    {
        Vector2[] points = [new(0, 0), new(100, 0), new(110, 10), new(110, 200), new(400, 210)];
        var line = RoadCurve.Through(points);
        foreach (var p in points) Assert.True(line.Min(q => Vector2.Distance(p, q)) < 0.01f);
        Assert.InRange(Length(line), 590, 640); // the straight pieces are 594 m
        Assert.True(line.Zip(line.Skip(1), Vector2.Distance).All(d => d is > 0 and <= 61));
    }

    [Fact]
    public void Two_points_make_a_straight_road_and_doubled_points_do_no_harm()
    {
        Assert.Equal(2, RoadCurve.Through([new(0, 0), new(500, 0)]).Length);
        var line = RoadCurve.Through([new(0, 0), new(0, 0), new(50, 50), new(50, 50), new(100, 0)]);
        Assert.All(line, p => Assert.True(float.IsFinite(p.X) && float.IsFinite(p.Y)));
    }

    [Fact]
    public void The_sharpest_curve_of_a_circle_is_its_radius()
    {
        var circle = Enumerable.Range(0, 60).Select(k => new Vector2(MathF.Cos(k * 0.05f), MathF.Sin(k * 0.05f)) * 80).ToArray();
        Assert.InRange(RoadCurve.Tightest(circle), 74, 84);
        Assert.True(RoadCurve.Tightest([new(0, 0), new(300, 0)]) > 10_000);
    }

    [Fact]
    public void A_bed_is_level_across_and_no_steeper_than_wanted()
    {
        // A slope across the road and a hump along it that rises with up to 31 %.
        var h = Ground((x, z) => 40 + z * 0.15f + 20 * MathF.Exp(-(x - 640) * (x - 640) / (2 * 60 * 60)));
        Vector2[] line = [new(200, 600), new(1080, 600)];
        var bed = RoadBed.Make(h, [(line, 9, new BedSettings { Steepest = 8 })]);
        Assert.InRange(bed.Steepest[0], 1, 8.5f);
        var now = With(h, bed);
        for (float x = 260; x < 1020; x += 20)
        {
            Assert.True(MathF.Abs(now.Sample(x, 604) - now.Sample(x, 596)) < 0.3f, $"across at {x}"); // 1.2 m before
            Assert.True(MathF.Abs(now.Sample(x + 30, 600) - now.Sample(x, 600)) / 30 < 0.09f, $"along at {x}");
        }
        Assert.Equal(h.Sample(640, 800), now.Sample(640, 800)); // far beside it nothing moves
        Assert.True(bed.Cut > 0 && bed.Fill > 0);
    }

    [Fact]
    public void A_side_road_takes_the_height_of_the_road_it_ends_on()
    {
        var h = Ground((x, z) => 30 + 12 * MathF.Sin(x / 45) + 9 * MathF.Cos(z / 38));
        Vector2[] main = [new(100, 640), new(1180, 640)], side = [new(640, 640), new(640, 1100)];
        var now = With(h, RoadBed.Make(h, [(main, 9, new()), (side, 5, new() { Steepest = 15 })]));
        for (float z = 640; z < 700; z += 5) Assert.True(MathF.Abs(now.Sample(640, z + 5) - now.Sample(640, z)) < 1.3f, $"step at {z}");
    }

    [Fact]
    public void A_road_that_ends_on_a_standing_one_starts_at_the_ground_there()
    {
        var h = Ground((x, z) => 30 + 12 * MathF.Sin(x / 45));
        var bed = RoadBed.Make(h, [([new(300, 300), new(700, 300)], 9, new() { Steepest = 4 })], fixedAt: p => p.X < 310 ? h.Sample(p.X, p.Y) : null);
        Assert.InRange(With(h, bed).Sample(300, 300) - h.Sample(300, 300), -0.4f, 0.4f);
    }

    [Fact]
    public void The_sea_stays_and_what_is_guarded_stays()
    {
        var h = Ground((x, z) => (x - 600) * 0.05f);
        var bed = RoadBed.Make(h, [([new(400, 400), new(900, 400)], 9, new() { Steepest = 3 })], free: (i, _) => i > 150 ? 0 : 1);
        var now = With(h, bed);
        for (int i = 0; i < 256; i++)
        {
            if (h[i, 80] <= 0 || i > 150) Assert.Equal(h[i, 80], now[i, 80]);
            else Assert.True(now[i, 80] > 0);
        }
    }

    [Fact]
    public void A_way_up_a_steep_hill_winds_and_a_way_past_a_house_goes_around()
    {
        var hill = Ground((x, z) => 10 + MathF.Max(0, 110 - Vector2.Distance(new(x, z), new(640, 640)) * 0.3f));
        Vector2 from = new(240, 640), to = new(640, 640);
        var way = RoadRoute.Find(hill, from, to, 12, stop: TestContext.Current.CancellationToken);
        Assert.NotNull(way);
        Assert.Equal((from, to), (way[0], way[^1]));
        Assert.True(Length(RoadCurve.Through(way)) > 600, "straight up would be 400 m at 30 %");

        var flat = Ground((_, _) => 20);
        var around = RoadRoute.Find(flat, new(200, 600), new(1000, 600), 12, p => Vector2.Distance(p, new(600, 600)) < 100, TestContext.Current.CancellationToken)!;
        Assert.True(RoadCurve.Every(RoadCurve.Through(around), 5).Points.Min(p => Vector2.Distance(p, new(600, 600))) > 85);
        Assert.InRange(Length(around), 800, 900);
    }

    [Fact]
    public void No_way_leads_over_the_sea()
    {
        var h = Ground((x, _) => x is > 500 and < 700 ? -5 : 20);
        Assert.Null(RoadRoute.Find(h, new(300, 600), new(900, 600), 12, stop: TestContext.Current.CancellationToken));
    }
}
