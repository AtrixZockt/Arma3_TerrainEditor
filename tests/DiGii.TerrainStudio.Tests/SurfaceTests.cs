using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Painting the surface mask: the tools, and the six surfaces a tile may hold.</summary>
public class SurfaceTests
{
    // 1,280 m at 1 m a pixel: tiles of 512 px that start 480 px apart, three a side.
    private static (TerrainWorld World, SurfaceMask Mask) Ground(int surfaces = 9, float grade = 0, Func<int, int, byte>? lies = null)
    {
        var world = ObjectBrushTests.World(grade);
        var pixels = new byte[1280 * 1280];
        if (lies is not null) for (int y = 0; y < 1280; y++) for (int x = 0; x < 1280; x++) pixels[x + y * 1280] = lies(x, y);
        var mask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), Enumerable.Range(0, surfaces).Select(i => new GroundSurface("s" + i)), pixels);
        world.Mask = mask;
        return (world, mask);
    }

    private static (SurfaceStroke Stroke, ChangeSurfaces? Edit) Paint(TerrainWorld w, SurfaceBrush brush, params Vector2[] path)
    {
        var stroke = new SurfaceStroke(w, w.Mask!, brush);
        stroke.Begin(path.FirstOrDefault());
        foreach (var p in path.Skip(1)) stroke.Move(p);
        return (stroke, stroke.Finish());
    }

    /// <summary>The counts kept while painting are those of a fresh count.</summary>
    private static void CountsHold(SurfaceMask mask)
    {
        var fresh = new SurfaceMask(mask.Size, mask.Resolution, mask.Tiles, mask.Surfaces, (byte[])mask.Pixels.Clone());
        for (int r = 0; r < mask.Tiles.Count; r++)
            for (int c = 0; c < mask.Tiles.Count; c++) Assert.True(mask.CountsOf(c, r).SequenceEqual(fresh.CountsOf(c, r)), $"tile {c},{r}");
    }

    /// <summary>Surfaces 0 to 5 in the first tile: 1 to 5 as spots away from its overlap, the first of them smallest.</summary>
    private static byte SixInFirstTile(int x, int y)
    {
        for (int s = 1; s <= 5; s++)
            if (y >= 100 && y < 100 + 5 + s && x >= 50 * s && x < 50 * s + 5 + s) return (byte)s;
        return 0;
    }

    [Fact]
    public void Paint_covers_a_disc_and_undo_brings_back_every_pixel()
    {
        var (w, m) = Ground();
        var was = (byte[])m.Pixels.Clone();
        var (_, edit) = Paint(w, new() { Surface = 3, Radius = 20, SoftEdge = 0 }, new Vector2(500, 500));
        Assert.NotNull(edit);
        Assert.Equal(MathF.PI * 400, edit.Pixels, 40f);
        var (x, y) = m.PixelAt(500, 500);
        Assert.Equal((3, 0), (m[x, y], m.Imported(x, y)));
        Assert.Equal(edit.Pixels, m.Painted());
        CountsHold(m);

        var now = (byte[])m.Pixels.Clone();
        var change = edit.Revert(w);
        Assert.False(change.Surface!.Value.IsEmpty);
        Assert.Equal(was, m.Pixels);
        Assert.Equal(0, m.Painted());
        edit.Apply(w);
        Assert.Equal(now, m.Pixels);
        CountsHold(m);
    }

    [Fact]
    public void Cover_paints_that_share_of_the_ground_and_a_second_stroke_adds_nothing()
    {
        var (w, m) = Ground();
        var brush = new SurfaceBrush { Surface = 2, Radius = 200, SoftEdge = 0, Cover = 0.3f, Grain = 5 };
        var (_, first) = Paint(w, brush, new Vector2(640, 640));
        Assert.InRange(first!.Pixels / (MathF.PI * 200 * 200), 0.2f, 0.4f);
        Assert.Null(Paint(w, brush, new Vector2(640, 640)).Edit);
    }

    [Fact]
    public void In_a_full_tile_the_rarest_surface_gives_way_when_it_is_small()
    {
        var (w, m) = Ground(lies: SixInFirstTile);
        Assert.Equal(6, m.SurfacesIn(0, 0));
        var (stroke, edit) = Paint(w, new() { Surface = 7, Radius = 10, GiveWay = 50 }, new Vector2(200, 900));
        Assert.NotNull(edit);
        Assert.Equal((0, 0, (byte)1, 36), Assert.Single(stroke.Gone));
        Assert.Empty(stroke.Full);
        Assert.Equal(6, m.SurfacesIn(0, 0));
        Assert.Equal(0, m.CountsOf(0, 0)[1]);
        CountsHold(m);
        edit.Revert(w);
        Assert.Equal(36, m.CountsOf(0, 0)[1]);
    }

    [Fact]
    public void In_a_full_tile_the_brush_stops_when_nothing_small_is_there()
    {
        var (w, m) = Ground(lies: SixInFirstTile);
        var (stroke, edit) = Paint(w, new() { Surface = 7, Radius = 10, GiveWay = 0 }, new Vector2(200, 900));
        Assert.Null(edit);
        Assert.Contains((0, 0), stroke.Full);
        // Surfaces it has already go on.
        Assert.NotNull(Paint(w, new() { Surface = 5, Radius = 10, GiveWay = 0 }, new Vector2(200, 900)).Edit);
    }

    [Fact]
    public void No_stroke_puts_a_seventh_surface_into_a_tile()
    {
        var (w, m) = Ground();
        var random = new Random(4);
        for (int k = 0; k < 120; k++)
            Paint(w, new() { Surface = (byte)random.Next(9), Radius = random.Next(5, 60), Cover = 0.7f, GiveWay = random.Next(0, 800), Seed = k }, new(random.Next(1280), random.Next(1280)), new(random.Next(1280), random.Next(1280)));
        for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) Assert.InRange(m.SurfacesIn(c, r), 1, 6);
        Assert.Contains(Enumerable.Range(0, 9), t => m.SurfacesIn(t % 3, t / 3) == 6);
        CountsHold(m);
    }

    [Fact]
    public void Fit_brings_every_tile_down_to_six()
    {
        var (w, m) = Ground(lies: (x, y) => (byte)(y % 160 < 40 ? Math.Min(8, x % 160 / 12) : 0));
        Assert.Equal(9, m.SurfacesIn(1, 1));
        var (stroke, edit) = Paint(w, new() { Tool = SurfaceTool.Fit });
        Assert.NotNull(edit);
        Assert.Empty(stroke.Full);
        for (int r = 0; r < 3; r++) for (int c = 0; c < 3; c++) Assert.InRange(m.SurfacesIn(c, r), 1, 6);
        CountsHold(m);
        Assert.Null(Paint(w, new() { Tool = SurfaceTool.Fit }).Edit);
    }

    [Fact]
    public void Fill_changes_the_connected_patch_only_and_leaves_large_ones_alone()
    {
        var (w, m) = Ground(lies: (x, y) => (byte)(y is >= 600 and < 620 && (x is >= 100 and < 130 || x is >= 140 and < 170) ? 1 : 0));
        var at = new Vector2(110.5f, 1280 - 610.5f);
        var (_, edit) = Paint(w, new() { Tool = SurfaceTool.Fill, Surface = 4 }, at);
        Assert.Equal(600, edit!.Pixels);
        Assert.Equal((4, 1), (m[110, 610], m[150, 610]));
        var (large, none) = Paint(w, new() { Tool = SurfaceTool.Fill, Surface = 4, FillAtMost = 5000 }, new Vector2(900, 900));
        Assert.Null(none);
        Assert.True(large.TooLarge);
    }

    [Fact]
    public void Rules_paint_the_whole_terrain_where_slope_height_and_surface_fit()
    {
        var (w, m) = Ground(grade: 0.5f, lies: (x, _) => (byte)(x < 640 ? 0 : 1)); // 26.6 degrees, rising to the east
        var rules = new SurfaceBrush { Tool = SurfaceTool.Everywhere, Surface = 2, Slope = (20, 90), Height = (110, 10_000), Over = new HashSet<byte> { 0 } };
        Assert.Null(Paint(w, rules with { Slope = (0, 20) }).Edit);
        Assert.NotNull(Paint(w, rules).Edit);
        Assert.Equal((0, 2, 1), (m[190, 700], m[210, 700], m[650, 700])); // 110 m of height lie at 200 m
        CountsHold(m);
    }

    [Fact]
    public void Restore_goes_back_to_what_was_imported()
    {
        var (w, m) = Ground();
        Paint(w, new() { Surface = 3, Radius = 30, SoftEdge = 0 }, new Vector2(300, 300), new Vector2(500, 300));
        Paint(w, new() { Tool = SurfaceTool.Restore, Radius = 60, SoftEdge = 0 }, new Vector2(500, 300));
        var (x, y) = m.PixelAt(500, 300);
        var (x2, _) = m.PixelAt(300, 300);
        Assert.Equal((0, 3), (m[x, y], m[x2, y]));
        Paint(w, new() { Tool = SurfaceTool.Restore, Radius = 60, SoftEdge = 0 }, new Vector2(300, 300), new Vector2(500, 300));
        Assert.Equal(0, m.Painted());
    }

    [Fact]
    public void Roads_get_a_strip_beside_them_and_nothing_further_out()
    {
        var (w, m) = Ground();
        w.Roads = new RoadNetwork([new RoadLine([new Vector2(400, 600), new Vector2(800, 600)], 6, 6)]);
        var (_, edit) = Paint(w, new() { Tool = SurfaceTool.Roads, Surface = 5, Radius = 25, SoftEdge = 0, Beside = 3 }, new Vector2(500, 600), new Vector2(700, 600));
        Assert.NotNull(edit);
        byte At(float x, float z) { var (i, j) = m.PixelAt(x, z); return m[i, j]; }
        Assert.Equal((5, 5, 0), (At(600.5f, 600.5f), At(600.5f, 604.5f), At(600.5f, 609.5f)));
    }

    [Fact]
    public void Blend_moves_borders_and_makes_no_surface_of_its_own()
    {
        var (w, m) = Ground(lies: (x, _) => (byte)(x < 640 ? 1 : 2));
        var (_, edit) = Paint(w, new() { Tool = SurfaceTool.Blend, Radius = 40, Grain = 8, SoftEdge = 0.2f }, new Vector2(640, 500), new Vector2(640, 700));
        Assert.True(edit!.Pixels > 200);
        Assert.True(m.Totals() is var t && t[1] + t[2] == 1280 * 1280);
        for (int y = 0; y < 1280; y++) Assert.Equal((1, 2), (m[590, y], m[690, y]));
    }

    [Fact]
    public void Paint_does_not_join_a_surface_an_overfull_tile_will_lose()
    {
        // Seven bands in the tiles of the first column: the last is a single metre wide.
        var (w, m) = Ground(lies: (x, _) => (byte)(x >= 400 ? 0 : x == 399 ? 6 : x / 70));
        Assert.Equal(7, m.SurfacesIn(0, 1));
        var (stroke, edit) = Paint(w, new() { Surface = 6, Radius = 10, SoftEdge = 0 }, new Vector2(200, 600));
        Assert.Null(edit);
        Assert.Contains((0, 1), stroke.Full);
        // A common one can still be painted there, and with room made the rare ones go.
        Assert.NotNull(Paint(w, new() { Surface = 1, Radius = 10, SoftEdge = 0 }, new Vector2(200, 600)).Edit);
        Assert.NotNull(Paint(w, new() { Surface = 6, Radius = 10, SoftEdge = 0, GiveWay = 1e9f }, new Vector2(200, 600)).Edit);
        Assert.Equal((6, 6), (m.SurfacesIn(0, 1), m[200, 1280 - 600]));
        CountsHold(m);
    }

    [Fact]
    public void The_satellite_picture_tells_the_colour_of_each_surface()
    {
        // One tile over the whole terrain, red in its western half, blue in the eastern one; BC1 blocks of one colour.
        var (_, m) = Ground(lies: (x, _) => (byte)(x < 640 ? 1 : 2));
        const int px = 64;
        var data = new byte[px / 4 * (px / 4) * 8];
        for (int b = 0; b < data.Length / 8; b++) (data[b * 8 + 0], data[b * 8 + 1]) = b % 16 < 8 ? ((byte)0x00, (byte)0xF8) : ((byte)0x1F, (byte)0x00);
        var tiles = new SatelliteTileSet(1, 1, 1280, 1280, 0, 1280, new string?[,] { { "s" } }, new string?[1, 1]);
        var found = BlockColours.InSatellite(m, new SatelliteTextures(tiles, BlockFormat.Bc1, px, px, 1, new byte[][]?[,] { { [data] } }));
        Assert.Equal(new Vector3(1, 0, 0), found[1]);
        Assert.Equal(new Vector3(0, 0, 1), found[2]);
        Assert.Null(found[0]);

        // With the eastern half under the sea and some of its surface on land, the land decides.
        var sat = new SatelliteTextures(tiles, BlockFormat.Bc1, px, px, 1, new byte[][]?[,] { { [data] } });
        var heights = new HeightField(128, 128, 10, [.. Enumerable.Range(0, 128 * 128).Select(i => i % 128 < 70 ? 5f : -5f)]);
        var (_, mixed) = Ground(lies: (x, _) => (byte)(x is >= 400 and < 640 or >= 800 ? 1 : 2));
        found = BlockColours.InSatellite(mixed, sat, heights);
        Assert.Equal(new Vector3(1, 0, 0), found[1]);
        Assert.InRange(found[2]!.Value.X, 0.7f, 1);
    }

    [Fact]
    public void The_reader_tells_six_surfaces_by_colour_and_blue_s_alpha()
    {
        var root = Path.Combine(Path.GetTempPath(), "dts-mask-" + Guid.NewGuid().ToString("N"));
        var layers = Path.Combine(root, "t", "data", "layers");
        Directory.CreateDirectory(layers);
        try
        {
            // Bands of the six colours; the alpha of the ones without blue is noise and must not count.
            const int px = 64;
            (byte R, byte G, byte B, byte A)[] colours = [(0, 0, 0, 0), (255, 0, 0, 130), (0, 255, 0, 10), (0, 0, 255, 255), (0, 0, 255, 128), (0, 0, 255, 0)];
            var bgra = new byte[px * px * 4];
            for (int y = 0; y < px; y++)
                for (int x = 0; x < px; x++)
                {
                    var c = colours[Math.Min(5, x / 10)];
                    (bgra[(x + y * px) * 4], bgra[(x + y * px) * 4 + 1], bgra[(x + y * px) * 4 + 2], bgra[(x + y * px) * 4 + 3]) = (c.B, c.G, c.R, c.A);
                }
            PngWriter.WriteBgra(Path.Combine(layers, "M_000_000_lca.png"), bgra, px, px, keepAlpha: true);
            File.WriteAllText(Path.Combine(layers, "P_000-000_L06_L00_L03_L01_L05_L02.rvmat"), "class Stage4 { texture = \"t\\data\\gdt_six_co.paa\"; };");
            File.WriteAllText(Path.Combine(root, "t", "data", "layers.cfg"),
                "class Layers {" + string.Concat(Enumerable.Range(0, 7).Select(i => $"class g{i} {{ material = \"t\\g{i}.rvmat\"; }};")) + "}; class Legend { class Colors { g6[] = {{ 1, 2, 3 }}; }; };");
            var world = new TerrainWorld("t", new HeightField(64, 64, 1, new float[64 * 64]))
            {
                LayersFolder = layers,
                Satellite = new SatelliteTileSet(1, 1, 64, 64, 0, 64, new string?[1, 1], new string?[,] { { @"t\data\layers\M_000_000_lca.paa" } }),
            };
            var log = new List<string>();
            var mask = SurfaceMaskReader.Read(world, new ProjectDrive(root), log);
            Assert.NotNull(mask);
            Assert.Equal([6, 0, 3, 1, 5, 2], Enumerable.Range(0, 6).Select(k => (int)mask[k * 10 + 5, 30]));
            Assert.Equal(("g6", (byte)1, (byte)2, (byte)3, @"t\data\gdt_six_co.paa"), (mask.Surfaces[6].Name, mask.Surfaces[6].Red, mask.Surfaces[6].Green, mask.Surfaces[6].Blue, mask.Surfaces[6].Texture));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}

/// <summary>The mask of a real terrain against the picture it was imported from.</summary>
public class MeravosSurfaceTests
{
    [Fact]
    public void The_mask_read_from_the_tiles_is_the_picture_that_was_imported()
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var picture = OwnTerrain.Export("idmap.png");
        Assert.SkipUnless(File.Exists(wrp) && File.Exists(picture), "needs the terrain on the project drive");
        var loaded = TerrainLoader.OpenWrp(wrp, @"E:\PDrive");
        var mask = SurfaceMaskReader.Read(loaded.World, loaded.Drive!, []);
        Assert.NotNull(mask);
        var (width, height, rgba) = PngReader.ReadRgba(File.OpenRead(picture), picture);
        Assert.Equal((mask.Size, mask.Size), (width, height));
        long other = 0;
        for (int i = 0; i < mask.Pixels.Length; i++)
        {
            var s = mask.Surfaces[mask.Pixels[i]];
            if ((rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]) != (s.Red, s.Green, s.Blue)) other++;
        }
        // Terrain Builder swaps surfaces in tiles with more than six; everywhere else the two are the same.
        Assert.InRange(other, 0, mask.Pixels.Length / 1000);
    }
}
