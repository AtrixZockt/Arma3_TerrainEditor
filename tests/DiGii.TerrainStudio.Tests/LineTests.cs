using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public class LineTests
{
    /// <summary>1280 m of ground, 5 m a cell.</summary>
    private static HeightField Ground(Func<float, float, float> height)
    {
        const int n = 256;
        var h = new float[n * n];
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) h[i + j * n] = height(i * 5, j * 5);
        return new HeightField(n, n, 5, h);
    }

    private static readonly LineRecipe Wall = new() { Name = "Wall", Pieces = [new("long.p3d")], Short = "short.p3d", Slope = true };

    /// <summary>Made-up pieces: 8 and 4 m long along X with their zero point on the ground, a gate whose box is deeper than it is wide, posts and the game's poles and wires.</summary>
    private static ModelInfo? Model(string path)
    {
        Vector3? size = path switch
        {
            "long.p3d" => new(8, 2, 0.4f), "short.p3d" => new(4, 2, 0.4f), "gate.p3d" => new(4, 2, 9), "post.p3d" => new(0.4f, 2.4f, 0.4f), "tree.p3d" => new(4, 10, 4),
            _ => path.Contains("wire") ? new(0.1f, 0.8f, 50) : path.Contains("pole") ? new(2, 11, 0.6f) : null,
        };
        if (size is not { } s) return null;
        // The poles reach 1.6 m into the ground, everything else stands on it.
        return new(path) { BoundsMin = -s / 2, BoundsMax = s / 2, Center = path.Contains("wire") ? Vector3.Zero : new(0, s.Y / 2 - (path.Contains("pole") ? 1.6f : 0), 0) };
    }

    private static PieceEnds.Ends? Ends(ModelInfo m) => m.Path is "long.p3d" or "short.p3d" ? new(new(m.BoundsMin!.Value.X, -m.Center!.Value.Y, 0), new(m.BoundsMax!.Value.X, -m.Center.Value.Y, 0)) : null;

    private static LinePlacer Placer(HeightField h, RoadNetwork? roads = null, Func<Vector2, bool>? blocked = null) => new(h, Model, Ends, roads, blocked);

    private static (Vector3 A, Vector3 B) Placed(LinePlacement p) { var e = Ends(Model(p.Path)!)!.Value.In(p.Transform); return (e.A, e.B); }
    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);

    [Fact]
    public void A_wall_reaches_from_end_to_end_without_gaps()
    {
        var result = Placer(Ground((_, _) => 10)).Place(Wall, [new(100, 100), new(203, 100)]);
        var ends = result.Objects.Select(Placed).ToList();
        Assert.True(Vector2.Distance(Flat(ends[0].A), new(100, 100)) < 0.05f);
        Assert.True(Vector2.Distance(Flat(ends[^1].B), new(203, 100)) < 0.1f);
        foreach (var (a, b) in ends.Zip(ends.Skip(1))) Assert.True(Vector2.Dot(Flat(b.A) - Flat(a.B), Vector2.UnitX) < 0.02f, "a gap");
        Assert.InRange(result.Objects.Count, 13, 14);
        Assert.All(ends, e => Assert.InRange(e.A.Y, 9.99f, 10.01f));
    }

    [Fact]
    public void Pieces_end_at_a_corner_and_a_closed_line_meets_itself()
    {
        Vector2[] square = [new(100, 100), new(160, 100), new(160, 150), new(100, 150), new(100, 100)];
        var ends = Placer(Ground((_, _) => 10)).Place(Wall, square).Objects.Select(Placed).ToList();
        foreach (var corner in square) Assert.True(ends.Count(e => Vector2.Distance(Flat(e.A), corner) < 0.1f || Vector2.Distance(Flat(e.B), corner) < 0.1f) >= 2, $"corner {corner}: " + string.Join(", ", ends.SelectMany(e => new[] { Flat(e.A), Flat(e.B) }).Where(p => Vector2.Distance(p, corner) < 6)));
    }

    [Theory]
    [InlineData(4.5f)]
    [InlineData(7)]
    [InlineData(13)]
    [InlineData(18.5f)]
    [InlineData(41)]
    public void Nothing_sticks_out_at_the_ends(float length)
    {
        var ends = Placer(Ground((_, _) => 10)).Place(Wall, [new(100, 100), new(100 + length, 100)]).Objects.Select(Placed).ToList();
        Assert.InRange(ends.Min(e => e.A.X), 99.9f, 100.1f);
        Assert.InRange(ends.Max(e => e.B.X), 99.85f + length, 100.1f + length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void On_a_slope_pieces_lean_with_it_or_stand_upright(bool lean)
    {
        var h = Ground((x, _) => x * 0.2f);
        var result = Placer(h).Place(Wall with { Slope = lean }, [new(100, 100), new(180, 100)]);
        foreach (var o in result.Objects)
        {
            var (a, b) = Placed(o);
            if (lean) { Assert.InRange(a.Y - h.SurfaceHeight(a.X, a.Z), -0.05f, 0.05f); Assert.InRange(b.Y - h.SurfaceHeight(b.X, b.Z), -0.05f, 0.05f); }
            else Assert.InRange(a.Y - b.Y, -0.001f, 0.001f);
            var up = new Vector3(o.Transform.M21, o.Transform.M22, o.Transform.M23);
            Assert.Equal(!lean, up.Y > 0.9999f);
        }
    }

    [Fact]
    public void A_gate_lies_along_its_wall_even_if_its_box_is_deeper_than_wide()
    {
        // The wire fence's gate and nearly all of Tanoa and Livonia: the box reaches as far as the wings swing.
        var result = Placer(Ground((_, _) => 10)).Place(Wall with { Gate = "gate.p3d", Post = "post.p3d" }, [new(100, 100), new(200, 100)], [new(50, 0)]);
        var gate = Assert.Single(result.Objects, o => o.Path == "gate.p3d");
        Assert.True(Math.Abs(gate.Transform.M11) > 0.999f, "set crosswise");
        Assert.True(Vector2.Distance(Flat(gate.Transform.Translation), new(150, 100)) < 0.05f);
        var (from, to) = Assert.Single(result.Openings);
        Assert.Equal((48f, 52f), (from, to));
        Assert.All(result.Objects.Where(o => Ends(Model(o.Path)!) is not null).Select(Placed), e => Assert.True(MathF.Max(e.A.X, e.B.X) < 148.1f || MathF.Min(e.A.X, e.B.X) > 151.9f, "a piece stands in the gate"));
        Assert.Equal(4, result.Objects.Count(o => o.Path == "post.p3d")); // both ends and both sides of the gate
    }

    [Fact]
    public void A_wall_opens_where_a_road_crosses_it()
    {
        var roads = new RoadNetwork([new RoadLine([new(150, 0), new(150, 300)], 8, 3)]);
        var result = Placer(Ground((_, _) => 10), roads).Place(Wall, [new(100, 100), new(200, 100)]);
        var (from, to) = Assert.Single(result.Openings);
        Assert.InRange(from, 44, 46.1f); Assert.InRange(to, 53.9f, 56);
        Assert.All(result.Objects.Select(Placed), e => Assert.True(MathF.Max(e.A.X, e.B.X) < 146.6f || MathF.Min(e.A.X, e.B.X) > 153.4f, "a piece stands on the road"));
        Assert.Empty(Placer(Ground((_, _) => 10), roads).Place(Wall with { OffRoads = false }, [new(100, 100), new(200, 100)]).Openings);
    }

    [Fact]
    public void Trees_stand_in_a_row_and_come_out_the_same_again()
    {
        var row = new LineRecipe { Name = "Trees", Kind = LineKind.Spaced, Pieces = [new("tree.p3d")], Spacing = 9, Scatter = 0.7f, RandomTurn = true, ScaleMin = 0.8f, ScaleMax = 1.2f };
        var placer = Placer(Ground((_, _) => 10));
        var a = placer.Place(row, [new(100, 100), new(190, 100)], seed: 5);
        Assert.Equal(11, a.Objects.Count);
        Assert.Equal(a.Objects, placer.Place(row, [new(100, 100), new(190, 100)], seed: 5).Objects);
        Assert.NotEqual(a.Objects, placer.Place(row, [new(100, 100), new(190, 100)], seed: 6).Objects);
    }

    [Theory]
    [InlineData("Telephone", 1)]
    [InlineData("Power", 3)]
    public void Wires_hang_from_insulator_to_insulator(string wires, int each)
    {
        // Over a hill and round a corner.
        var h = Ground((x, z) => 10 + 8 * MathF.Sin(x / 40) + z * 0.05f);
        var set = WireSet.All.Single(s => s.Name == wires);
        var result = Placer(h).Place(new LineRecipe { Name = "Line", Kind = LineKind.Wired, Wires = wires, Spacing = 45 }, [new(100, 100), new(280, 110), new(330, 240)]);
        Assert.Empty(result.Notes);
        var poles = result.Objects.Where(o => o.Path == set.Pole || o.Path == set.End).ToList();
        var spans = result.Objects.Except(poles).ToList();
        Assert.Equal(2, poles.Count(p => p.Path == set.End));
        Assert.Contains(poles, p => Vector2.Distance(Flat(p.Transform.Translation), new(280, 110)) < 0.05f); // one on the corner
        Assert.Equal((poles.Count - 1) * each, spans.Count);

        // Where wires may end: every insulator of every pole.
        var hooks = poles.SelectMany(p =>
        {
            var e = p.Path == set.End ? set.AtEnd : set.AtPole;
            float[] zs = e.Out > 0 ? [e.Out, -e.Out] : [e.Z];
            return new[] { e.Middle }.Concat(e.Sides).SelectMany(x => zs.Select(z => Vector3.Transform(new(x, e.Height - Model(p.Path)!.Center!.Value.Y, z), p.Transform)));
        }).ToList();
        foreach (var s in spans)
        {
            foreach (float z in new[] { -25f, 25f })
            {
                var end = Vector3.Transform(new(0, WireSet.Sag, z), s.Transform);
                Assert.True(hooks.Min(k => Vector3.Distance(k, end)) < 0.02f, $"{wires}: a wire ends {hooks.Min(k => Vector3.Distance(k, end)):0.00} m beside its insulator");
            }
            Assert.InRange(s.Transform.M12, -0.001f, 0.001f); // never tilted sideways
        }
    }

    [Fact]
    public void Poles_step_aside_from_a_road_and_a_house()
    {
        var roads = new RoadNetwork([new RoadLine([new(190, 0), new(190, 300)], 10, 3)]);
        bool House(Vector2 p) => p.X is > 270 and < 290;
        var result = Placer(Ground((_, _) => 10), roads, House).Place(new LineRecipe { Name = "Line", Kind = LineKind.Wired, Wires = "Telephone", Spacing = 45 }, [new(100, 100), new(460, 100)]);
        Assert.Empty(result.Notes);
        var at = result.Objects.Where(o => o.Path.Contains("pole")).Select(o => o.Transform.Translation.X).ToList();
        Assert.Equal(9, at.Count);
        Assert.DoesNotContain(at, x => x is > 185 and < 195 or > 270 and < 290);
    }

    [Fact]
    public void What_is_missing_on_the_project_drive_is_told()
    {
        var placer = Placer(Ground((_, _) => 10));
        foreach (var kind in Enum.GetValues<LineKind>())
        {
            var r = new LinePlacer(Ground((_, _) => 10), _ => null, _ => null).Place(new LineRecipe { Name = "x", Kind = kind, Pieces = [new("nothing.p3d")], Wires = "Power" }, [new(100, 100), new(200, 100)]);
            Assert.Empty(r.Objects);
            Assert.NotEmpty(r.Notes);
        }
        Assert.Empty(placer.Place(Wall, [new(100, 100)]).Objects);
        Assert.Empty(placer.Place(Wall, []).Objects);
    }

    [Fact]
    public void A_line_beside_a_road_keeps_its_distance_and_its_side()
    {
        Vector2[] road = [new(100, 100), new(200, 100), new(270, 150), new(300, 260)];
        foreach (int side in new[] { 1, -1 })
        {
            var line = LinePlacer.Beside(road, 8, 3, side);
            foreach (var p in line) Assert.InRange(road.Zip(road.Skip(1)).Min(s => Distance(p, s.First, s.Second)), 6, 8);
            Assert.Equal(side > 0, line[0].Y < 100); // going east, the right side is south
        }
        static float Distance(Vector2 p, Vector2 a, Vector2 b) { var d = b - a; return Vector2.Distance(p, a + d * Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1)); }
    }
}
