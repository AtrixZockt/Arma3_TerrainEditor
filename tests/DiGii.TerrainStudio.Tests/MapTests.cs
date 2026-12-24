using System.Numerics;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The terrain from straight above: its camera, what is written on it, and the names in the config.</summary>
public sealed class MapTests
{
    private const float W = 1200, H = 800;

    private static Camera Map()
    {
        var c = new Camera();
        c.LookDown(3000, 2000, 400); // half a metre a pixel
        return c;
    }

    [Fact]
    public void North_is_up_and_a_pixel_is_as_wide_everywhere()
    {
        var c = Map();
        foreach (float height in new[] { -50f, 0, 300 }) // high ground does not lean outwards
        {
            var middle = c.WorldToScreen(new Vector3(3000, height, 2000), W, H)!.Value;
            var corner = c.WorldToScreen(new Vector3(3100, height, 2050), W, H)!.Value;
            Assert.Equal(600, middle.X, 0.05f);
            Assert.Equal(400, middle.Y, 0.05f);
            Assert.Equal(800, corner.X, 0.05f);
            Assert.Equal(300, corner.Y, 0.05f);
        }
        Assert.Equal(0.5f, c.MetersPerPixel(new Vector3(9000, 10, 9000), H), 4);
    }

    [Fact]
    public void A_ray_through_a_pixel_hits_what_the_pixel_shows()
    {
        var c = Map();
        var ground = new HeightField(2, 2, 4000, [10, 30, 50, 70]);
        var hit = ground.Raycast(c.RayOrigin(800, 300, W, H), c.RayDirection(800, 300, W, H), 100_000);
        Assert.NotNull(hit);
        Assert.Equal(3100, hit.Value.X, 0.05f);
        Assert.Equal(2050, hit.Value.Z, 0.05f);
        var back = c.WorldToScreen(hit.Value, W, H)!.Value;
        Assert.Equal(800, back.X, 0.05f);
        Assert.Equal(300, back.Y, 0.05f);
    }

    [Fact]
    public void The_handle_that_points_at_the_eye_cannot_be_grabbed_on_a_map()
    {
        var c = Map();
        var at = new Vector3(3000, 20, 2000);
        var found = new HashSet<GizmoHandle>();
        for (int y = 250; y < 550; y += 3)
            for (int x = 450; x < 750; x += 3) found.Add(GizmoShape.HitTest(GizmoMode.Move, at, c, W, H, new Vector2(x, y)));
        Assert.Contains(GizmoHandle.AxisX, found);
        Assert.Contains(GizmoHandle.AxisZ, found);
        Assert.Contains(GizmoHandle.Centre, found);
        Assert.DoesNotContain(GizmoHandle.AxisY, found);
    }

    [Theory]
    [InlineData(-90, 430)]
    [InlineData(5, 40)]
    [InlineData(-0.01f, 3)]
    public void Height_colours_rise_and_fit_the_shader(float low, float high)
    {
        var stops = GroundStop.Heights(low, high);
        Assert.InRange(stops.Count, 2, GroundStop.Most);
        for (int i = 1; i < stops.Count; i++) Assert.True(stops[i].Value > stops[i - 1].Value);
        Assert.Equal(high, stops[^1].Value, 0.01f);
        Assert.Equal(stops[^1].Colour, GroundStop.ColourOf(stops, 9999));
    }

    [Fact]
    public void Contour_labels_lie_on_their_line_and_apart()
    {
        // A cone 100 m high in the middle of 1 km.
        const int n = 101;
        var h = new float[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) h[i + j * n] = 100 - 0.2f * Vector2.Distance(new Vector2(i, j) * 10, new Vector2(500));
        var field = new HeightField(n, n, 10, h);
        var labels = ContourLabels.Find(field, 0, 1000, 1, 1000, 1000, 25);
        Assert.True(labels.Count >= 4);
        foreach (var l in labels)
        {
            Assert.InRange(l.Angle, -90, 90);
            Assert.Equal(l.Height, field.Sample(l.At.X, 1000 - l.At.Y), 0.8f);
            Assert.All(labels.Where(o => o != l), o => Assert.True(Vector2.Distance(o.At, l.At) >= 110));
        }
        Assert.Empty(ContourLabels.Find(new HeightField(2, 2, 500, [25, 25, 25, 25]), 0, 1000, 1, 1000, 1000, 25));
    }

    [Fact]
    public void Place_names_come_from_the_config_and_the_files_it_includes()
    {
        var folder = Directory.CreateTempSubdirectory("dts-names").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "config.cpp"), """
                #define SOMETHING(x) x##_y
                class CfgWorlds { class Stratis; class Own : Stratis {
                    description = "class Names { in a text }";
                    // class Names { class Old { name = "Old"; position[] = {1,1}; type = "NameLocal"; }; };
                    class Names {
                        #include "names.hpp"
                        class Port { name = "$STR_port"; position[] = {30, 40}; type = "NameMarine"; };
                    };
                    class Later { values[] = {SOMETHING(1)}; };
                }; };
                """);
            File.WriteAllText(Path.Combine(folder, "names.hpp"), "class Item0 { name = \"Chora } town\"; position[]={6600.00,5500.00}; type=\"NameCityCapital\"; };");
            var names = PlaceNames.Read(Path.Combine(folder, "config.cpp"));
            Assert.Equal([new PlaceName("Chora } town", "NameCityCapital", 6600, 5500) { Id = 1, Class = "Item0" }, new PlaceName("Port", "NameMarine", 30, 40) { Id = 2, Class = "Port" }], names);
        }
        finally { Directory.Delete(folder, true); }
    }
}
