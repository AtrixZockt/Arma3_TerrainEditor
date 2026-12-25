using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Brushes on the satellite picture, on a made-up picture of 512 m at 1 m a pixel.</summary>
public class PictureBrushTests
{
    private const int N = PixelSheet.Block, Size = 512;

    /// <summary>Light in the west, dark in the east, with a red square of 20 m around 100, 412 (metres from the south-west).</summary>
    private static Vector3 Picture(int x, int y) => Math.Abs(x - 100) < 10 && Math.Abs(y - 100) < 10 ? new(200, 0, 0) : x < 256 ? new(120, 110, 90) : new(60, 55, 45);

    private static byte[] Block(int block, Func<int, int, Vector3> of)
    {
        var rgb = new byte[N * N * 3];
        for (int i = 0; i < N * N; i++)
        {
            var c = of(block % 2 * N + i % N, block / 2 * N + i / N);
            (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = ((byte)c.X, (byte)c.Y, (byte)c.Z);
        }
        return rgb;
    }

    private static PictureStroke Stroke(PictureBrush brush, Func<int, int, Vector3>? now = null) =>
        new(new TerrainWorld("t", new HeightField(65, 65, 8, new float[65 * 65])),
            new(Size, 1, b => Block(b, now ?? Picture), b => Block(b, (_, _) => new(20, 40, 60)), b => b == 0 ? Block(b, (_, _) => new(1, 2, 3)) : null), brush);

    private static Vector3 At(PictureStroke s, float x, float z)
    {
        int px = (int)x, py = Size - 1 - (int)z, block = px / N + py / N * 2, i = px % N + py % N * N;
        var rgb = s.Blocks.Where(b => b.Block == block).Select(b => b.Rgb).FirstOrDefault() ?? s.Before(block);
        return new(rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]);
    }

    private static readonly PictureBrush Plain = new() { Tool = PictureTool.Colour, Colour = new(50, 100, 150), Radius = 20, SoftEdge = 0, Detail = 0, Variation = 0 };

    [Fact]
    public void A_colour_is_laid_where_the_brush_goes_and_nowhere_else()
    {
        var s = Stroke(Plain);
        s.Begin(new(200, 300));
        s.Move(new(300, 300));
        Assert.Equal(new(50, 100, 150), At(s, 200, 300));
        Assert.Equal(new(50, 100, 150), At(s, 300, 300)); // over the border of two blocks
        Assert.Equal(new(120, 110, 90), At(s, 200, 325));
        Assert.Equal(new(60, 55, 45), At(s, 325, 300));
        Assert.Equal([0, 1], s.Finish().Select(b => b.Block)); // the northern half
    }

    [Fact]
    public void Going_over_a_place_again_does_not_make_a_weak_stroke_stronger()
    {
        var s = Stroke(Plain with { Strength = 0.5f });
        s.Begin(new(150, 250));
        for (int k = 0; k < 8; k++) s.Move(new(150 + k % 2, 250));
        Assert.Equal(new(85, 105, 120), At(s, 150, 250));
    }

    [Fact]
    public void Shading_shows_through_a_colour()
    {
        Vector3 Stripes(int x, int y) => new(x / 3 % 2 == 0 ? 80 : 120);
        float Spread(float detail)
        {
            var s = Stroke(Plain with { Detail = detail }, Stripes);
            s.Begin(new(150, 250));
            return Enumerable.Range(140, 20).Max(x => At(s, x, 250).Y) - Enumerable.Range(140, 20).Min(x => At(s, x, 250).Y);
        }
        Assert.Equal(0, Spread(0));
        Assert.InRange(Spread(1), 30, 50); // 40 of 100, on a colour of 100
    }

    [Fact]
    public void A_copy_covers_a_thing_and_takes_on_the_colours_around_it()
    {
        var brush = Plain with { Tool = PictureTool.Copy, Radius = 24, SoftEdge = 0.2f, Offset = new(300, 0) }; // from the dark east
        var s = Stroke(brush);
        s.Begin(new(100, 412));
        Assert.Equal(new(120, 110, 90), At(s, 100, 412)); // the red square is gone, as light as what lies around
        s = Stroke(brush with { Match = false });
        s.Begin(new(100, 412));
        Assert.Equal(new(60, 55, 45), At(s, 100, 412));
    }

    [Fact]
    public void Adjusting_changes_light_and_colour()
    {
        var s = Stroke(Plain with { Tool = PictureTool.Adjust, Brightness = -0.5f });
        s.Begin(new(150, 250));
        Assert.Equal(new(60, 55, 45), At(s, 150, 250));
        s = Stroke(Plain with { Tool = PictureTool.Adjust, Saturation = -1 });
        s.Begin(new(150, 250));
        var c = At(s, 150, 250);
        Assert.True(c.X == c.Y && c.Y == c.Z);
        s = Stroke(Plain with { Tool = PictureTool.Adjust, Warmth = 1 });
        s.Begin(new(150, 250));
        Assert.True(At(s, 150, 250) is { X: 150, Z: < 70 });
    }

    [Fact]
    public void Softening_runs_an_edge_together()
    {
        var s = Stroke(Plain with { Tool = PictureTool.Soften, Softness = 8 });
        s.Begin(new(256, 250));
        Assert.InRange(At(s, 256, 250).X, 80, 100);
        Assert.InRange(At(s, 252, 250).X, 95, 119);
        Assert.Equal(120, At(s, 240, 250).X);
    }

    [Fact]
    public void The_ground_and_what_was_there_before_come_back()
    {
        var s = Stroke(Plain with { Tool = PictureTool.Ground, Match = false });
        s.Begin(new(150, 250));
        Assert.Equal(new(20, 40, 60), At(s, 150, 250));
        s = Stroke(Plain with { Tool = PictureTool.Restore });
        s.Begin(new(256, 400));
        Assert.Equal(new(1, 2, 3), At(s, 250, 400));
        Assert.Equal(new(60, 55, 45), At(s, 262, 400)); // nothing was painted there: it stays
        Assert.Equal([0], s.Finish().Select(b => b.Block));
    }

    [Fact]
    public void A_stroke_may_leave_the_terrain()
    {
        var s = Stroke(Plain with { Tool = PictureTool.Copy, Offset = new(-400, -400) });
        s.Begin(new(5, 5));
        s.Move(new(-300, -300));
        s.Move(new(505, 505));
        Assert.NotEmpty(s.Finish());
    }
}
