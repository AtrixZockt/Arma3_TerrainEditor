using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using SkiaSharp;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Pictures as files of every kind that can be imported.</summary>
internal static class Photo
{
    /// <summary>Red grows to the east, green to the south; blue tells the four quarters apart.</summary>
    public static byte[] Pattern(int w, int h)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (x + y * w) * 4;
                (p[i], p[i + 1], p[i + 2], p[i + 3]) = ((byte)(x * 255 / w), (byte)(y * 255 / h), (byte)((x < w / 2 ? 0 : 80) + (y < h / 2 ? 0 : 120)), 255);
            }
        return p;
    }

    public static byte[] Plain(int w, int h, byte r, byte g, byte b)
    {
        var p = new byte[w * h * 4];
        for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 1], p[i + 2], p[i + 3]) = (r, g, b, 255);
        return p;
    }

    public static string Save(string path, byte[] rgba, int w, int h)
    {
        switch (Path.GetExtension(path))
        {
            case ".tif": Tif(path, rgba, w, h); break;
            case ".bmp": Bmp(path, rgba, w, h); break;
            case var e:
                using (var b = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul)))
                {
                    System.Runtime.InteropServices.Marshal.Copy(rgba, 0, b.GetPixels(), rgba.Length);
                    using var data = b.Encode(e == ".png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 97);
                    File.WriteAllBytes(path, data.ToArray());
                }
                break;
        }
        return path;
    }

    private static void Bmp(string path, byte[] rgba, int w, int h)
    {
        int row = (w * 3 + 3) / 4 * 4;
        using var to = new BinaryWriter(File.Create(path));
        to.Write((byte)'B'); to.Write((byte)'M'); to.Write(54 + row * h); to.Write(0); to.Write(54);
        to.Write(40); to.Write(w); to.Write(h); to.Write((short)1); to.Write((short)24); to.Write(0); to.Write(row * h); to.Write(2835); to.Write(2835); to.Write(0); to.Write(0);
        for (int y = h - 1; y >= 0; y--)
        {
            var line = new byte[row];
            for (int x = 0; x < w; x++) (line[x * 3], line[x * 3 + 1], line[x * 3 + 2]) = (rgba[(x + y * w) * 4 + 2], rgba[(x + y * w) * 4 + 1], rgba[(x + y * w) * 4]);
            to.Write(line);
        }
    }

    /// <param name="tile">Pixels of a tile, 0 for strips.</param>
    /// <param name="place">West, north and metres a pixel.</param>
    /// <param name="degrees">The coordinates are degrees.</param>
    public static string Tif(string path, byte[] rgba, int w, int h, int tile = 0, (double West, double North, double Pixel)? place = null, bool degrees = false)
    {
        GeoTiffTags.Register();
        using var tif = Tiff.Open(path, "w");
        tif.SetField(TiffTag.IMAGEWIDTH, w);
        tif.SetField(TiffTag.IMAGELENGTH, h);
        tif.SetField(TiffTag.BITSPERSAMPLE, 8);
        tif.SetField(TiffTag.SAMPLESPERPIXEL, 3);
        tif.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);
        tif.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        tif.SetField(TiffTag.COMPRESSION, Compression.LZW);
        if (place is var (west, north, pixel))
        {
            tif.SetField((TiffTag)GeoTiffTags.ModelPixelScale, 3, new[] { pixel, pixel, 0 });
            tif.SetField((TiffTag)GeoTiffTags.ModelTiepoint, 6, new[] { 0, 0, 0, west, north, 0 });
            if (degrees) tif.SetField((TiffTag)34735, 8, new short[] { 1, 1, 0, 1, 1024, 0, 1, 2 });
        }
        byte[] Part(int x0, int y0, int pw, int ph)
        {
            var part = new byte[pw * ph * 3];
            for (int y = 0; y < ph && y0 + y < h; y++)
                for (int x = 0; x < pw && x0 + x < w; x++) Array.Copy(rgba, (x0 + x + (y0 + y) * w) * 4, part, (x + y * pw) * 3, 3);
            return part;
        }
        if (tile > 0)
        {
            tif.SetField(TiffTag.TILEWIDTH, tile);
            tif.SetField(TiffTag.TILELENGTH, tile);
            for (int y = 0; y < h; y += tile) for (int x = 0; x < w; x += tile) { var p = Part(x, y, tile, tile); tif.WriteEncodedTile(tif.ComputeTile(x, y, 0, 0), p, p.Length); }
        }
        else
        {
            tif.SetField(TiffTag.ROWSPERSTRIP, 7);
            for (int y = 0; y < h; y += 7) { var p = Part(0, y, w, Math.Min(7, h - y)); tif.WriteEncodedStrip(y / 7, p, p.Length); }
        }
        return path;
    }
}

public class PictureFileTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private static PictureFile Read(string path) => PictureFile.Read(path, cancel: Stop);

    private static void Alike(byte[] rgba, PixelSheet sheet, int off)
    {
        var got = new byte[rgba.Length];
        sheet.Lay(0, 0, sheet.Width, sheet.Height, got);
        for (int i = 0; i < rgba.Length; i++) if (i % 4 != 3 && Math.Abs(got[i] - rgba[i]) > off) Assert.Fail($"pixel {i / 4 % sheet.Width}, {i / 4 / sheet.Width}: {got[i]} instead of {rgba[i]}");
    }

    [Theory]
    [InlineData("a.png", 0)]
    [InlineData("a.tif", 0)]
    [InlineData("a.bmp", 0)]
    [InlineData("a.jpg", 70)] // the edges of the quarters run a little
    public void Every_kind_of_picture_is_read_as_it_is(string name, int off)
    {
        using var t = new TempFolder();
        var p = Photo.Pattern(300, 270);
        var file = Read(Photo.Save(t.File(name), p, 300, 270));
        Assert.Equal((300, 270, name), (file.Width, file.Height, file.Name));
        Assert.True(file.Pixels.IsWhole);
        Alike(p, file.Pixels, off);
        Assert.Null(file.Place);
        Assert.Null(file.Note);
    }

    [Fact]
    public void A_GeoTIFF_says_where_it_lies()
    {
        using var t = new TempFolder();
        var p = Photo.Pattern(300, 270);
        var file = Read(Photo.Tif(t.File("a.tif"), p, 300, 270, tile: 64, place: (200100, 900, 2)));
        Alike(p, file.Pixels, 0);
        Assert.Equal(new PicturePlace(200100, 900 - 540, 600, 540), file.Place);

        file = Read(Photo.Tif(t.File("b.tif"), p, 300, 270, place: (12.5, 47.1, 0.0001), degrees: true));
        Assert.Null(file.Place);
        Assert.Contains("degrees", file.Note);
    }

    [Fact]
    public void A_file_beside_the_picture_says_where_it_lies()
    {
        using var t = new TempFolder();
        Photo.Save(t.File("a.jpg"), Photo.Pattern(100, 50), 100, 50);
        File.WriteAllText(t.File("a.jgw"), "2.0\n0.0\n0.0\n-2.0\n1001.0\n499.0\n");
        Assert.Equal(new PicturePlace(1000, 400, 200, 100), Read(t.File("a.jpg")).Place);
        File.WriteAllText(t.File("a.jgw"), "2.0\n0.5\n0.5\n-2.0\n1001.0\n499.0\n");
        var turned = Read(t.File("a.jpg"));
        Assert.Null(turned.Place);
        Assert.Contains("a.jgw turns", turned.Note);
    }

    [Fact]
    public void A_file_that_is_no_picture_says_so()
    {
        using var t = new TempFolder();
        foreach (var name in new[] { "a.png", "a.tif", "a.jpg", "a.gif" })
        {
            File.WriteAllText(t.File(name), "not a picture at all, only some text that goes on for a while");
            var e = Record.Exception(() => Read(t.File(name)));
            Assert.True(e is InvalidDataException or NotSupportedException, $"{name}: {e?.GetType().Name} {e?.Message}");
        }
    }
}

/// <summary>Making satellite pictures for a terrain of 1,280 m with 3 x 3 tiles.</summary>
public class SatelliteMakerTests
{
    private const string Layers = @"P\z\t\addons\yard\data\layers";
    private static readonly IReadOnlyList<Vector3?> Colours = [new(0.2f, 0.3f, 0.1f), new(0.5f, 0.35f, 0.2f)];
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private static FileSource File(TempFolder t, byte[] rgba, int w, int h, PictureSpot? spot = null) =>
        new(PictureFile.Read(Photo.Save(t.File($"p{Guid.NewGuid():N}.png"), rgba, w, h), cancel: Stop), spot ?? PictureSpot.Whole(1280), null);

    private static PixelSheet Make(TerrainWorld w, TempFolder t, SatelliteSource s) => SatelliteMaker.Make(w, w.Mask!, new ProjectDrive(t.File("P")), s, Colours, cancel: Stop);

    /// <summary>The colour of a new picture at a place, metres from the south-west corner.</summary>
    private static Vector3 At(PixelSheet s, double x, double z)
    {
        var p = new byte[4];
        s.Lay((int)x, (int)(1280 - z), 1, 1, p);
        return new(p[0], p[1], p[2]);
    }

    private static void Near(Vector3 want, Vector3 got, float off = 3) => Assert.True(Vector3.Distance(want, got) <= off, $"{got} instead of {want}");

    private static void Take(TerrainWorld w, PixelSheet sheet) => w.NewSatellite = new NewSatellite(sheet, w.Mask!.Tiles, 1, null);

    private static LayerPlan Plan(TerrainWorld w, TempFolder t) =>
        LayerWriter.Plan(w, w.Mask!.Copy(), new ProjectDrive(t.File("P")), t.File(Layers), new LayerOptions { Colours = Colours, BackupFolder = t.File("backups") }, cancel: Stop);

    private static LayerReport Write(TerrainWorld w, LayerPlan plan)
    {
        var r = LayerWriter.Write(plan, cancel: Stop);
        plan.Written(r);
        w.Mask!.ShowAs(plan.Shown);
        w.Mask.FromTiles = false;
        (w.Surfaces, w.LayersFolder) = (plan.Grid, plan.Folder);
        w.Satellite ??= SatelliteTileScanner.Scan(plan.Folder);
        if (w.NewSatellite is { } n) n.Sheet = null;
        return r;
    }

    [Theory]
    [InlineData(320)]  // coarser than the terrain
    [InlineData(1280)]
    [InlineData(2560)] // finer
    public void A_picture_over_the_whole_terrain_has_north_on_top(int size)
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t);
        var sheet = Make(w, t, File(t, Photo.Pattern(size, size), size, size));
        Assert.Equal((1280, 1280, true), (sheet.Width, sheet.Height, sheet.IsWhole));
        Near(new(0, 255, 120), At(sheet, 1, 1), 6);        // south-west
        Near(new(255, 0, 80), At(sheet, 1278, 1278), 6);   // north-east
        Near(new(64, 128 + 64, 120), At(sheet, 320, 320), 4);
        Near(new(191, 26, 80), At(sheet, 960, 1152), 4);
    }

    [Fact]
    public void A_smaller_picture_leaves_the_rest_and_blends_in()
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t);
        Take(w, Make(w, t, File(t, Photo.Plain(64, 64, 40, 80, 120), 64, 64)));
        // 400 m wide, its west and south side on the terrain, up to the northern edge of it.
        var red = File(t, Photo.Plain(200, 400, 240, 20, 20), 200, 400, new(300, 480, 400, 800, Edge: 100));
        var sheet = Make(w, t, red);
        Assert.False(sheet.IsWhole);
        Assert.False(sheet.Touches(1024, 0, 256, 1280));
        Near(new(240, 20, 20), At(sheet, 500, 900));
        Near(new(240, 20, 20), At(sheet, 500, 1279)); // no soft edge where the terrain ends
        Near(new(40, 80, 120), At(sheet, 299, 900));
        Near(new(140, 50, 70), At(sheet, 350, 900), 5); // halfway in
        Near(new(140, 50, 70), At(sheet, 500, 530), 5);

        var whole = sheet.Over(w.NewSatellite!.Sheet!);
        Assert.True(whole.IsWhole);
        Near(new(40, 80, 120), At(whole, 1200, 100));
        Near(new(240, 20, 20), At(whole, 500, 900));
    }

    [Fact]
    public void Beside_the_terrain_nothing_is_made()
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t);
        Take(w, Make(w, t, File(t, Photo.Plain(64, 64, 40, 80, 120), 64, 64)));
        Assert.Empty(Make(w, t, File(t, Photo.Plain(16, 16, 1, 1, 1), 16, 16, new(5000, 0, 100, 100))).Blocks);
    }

    [Fact]
    public void The_land_takes_on_the_colours_of_a_map_and_the_sea_only_gets_darker()
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t);
        var h = w.Heights;
        for (int z = 0; z < h.SamplesZ; z++) for (int x = 0; x < h.SamplesX; x++) if (x < h.SamplesX / 2) h.HeightsMutable[z * h.SamplesX + x] = -30;
        // Blue sea in the west, bright land in the east.
        var p = Photo.Plain(256, 256, 60, 110, 150);
        for (int i = 0; i < p.Length; i += 4) if (i / 4 % 256 >= 128) (p[i], p[i + 1], p[i + 2]) = ((byte)(130 + i / 4 % 7 * 4), 140, 100);
        var photo = File(t, p, 256, 256);
        foreach (var like in ColourModel.All)
        {
            var draft = new Draft(w, w.Mask, null, null, 256);
            draft.Render(photo with { Like = like });
            var sheet = Make(w, t, photo with { Like = like });
            Assert.InRange(draft.LandNow, SatelliteMaker.Luma(like.Mean) - 2, SatelliteMaker.Luma(like.Mean) + 2);
            Near(like.Mean, At(sheet, 1000, 640), 22);
            var sea = At(sheet, 200, 640);
            Assert.InRange(sea.Z / 150, 0.2f, 0.9f);
            Near(new(60 / 150f, 110 / 150f, 1), sea / sea.Z, 0.05f); // the same blue
        }
        var plain = new Draft(w, w.Mask, null, null, 256);
        plain.Render(photo);
        Assert.InRange(plain.LandNow, 130, 142);
        plain.Render(photo with { Brightness = -0.5f });
        Assert.InRange(plain.LandNow, 64, 72);
        var grey = At(Make(w, t, photo with { Saturation = -1 }), 1000, 640);
        Assert.InRange(grey.X - grey.Z, -2, 2);
    }

    [Fact]
    public void From_the_ground_it_has_the_surfaces_slopes_roads_and_the_depth_of_the_sea()
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t, (x, _) => (byte)(x < 640 ? 0 : 1));
        var h = w.Heights;
        // A hill in the north, sea in the south that gets deeper.
        for (int z = 0; z < h.SamplesZ; z++)
            for (int x = 0; x < h.SamplesX; x++)
                h.HeightsMutable[z * h.SamplesX + x] = z < 40 ? -40 + z : z > 90 ? 5 + 6 * MathF.Max(0, 14 - Vector2.Distance(new(x, z), new(64, 110))) : 5;
        w.Roads = new RoadNetwork([new RoadLine([new(0, 700), new(1280, 700)], 10, 1)]);
        var (a, b, shallow, deep) = (new Vector3(80, 90, 50), new Vector3(120, 100, 80), new Vector3(52, 92, 92), new Vector3(26, 43, 58));
        var plain = new GroundSource([a, b], 0, 0, false, shallow, deep, 18);
        var sheet = Make(w, t, plain);
        Assert.True(sheet.IsWhole);
        Near(a, At(sheet, 200, 600));
        Near(b, At(sheet, 1000, 600));
        Near(deep, At(sheet, 300, 20), 6);
        Assert.True(At(sheet, 300, 340).Y > At(sheet, 300, 150).Y);

        // Lighter where the slope looks to the sun in the north-west.
        var lit = Make(w, t, plain with { Light = 0.6f });
        Assert.True(At(lit, 590, 1150).Length() > At(lit, 690, 1050).Length() * 1.05f, $"{At(lit, 590, 1150)} and {At(lit, 690, 1050)}");
        Near(a, At(lit, 200, 600), 4); // level ground stays

        var spots = Make(w, t, plain with { Variation = 1 });
        var seen = Enumerable.Range(0, 60).Select(i => At(spots, 20 + i * 10, 600).Y).ToList();
        Assert.InRange(seen.Max() - seen.Min(), 8, 80);
        Assert.InRange(seen.Average(), 75, 105);

        var roads = Make(w, t, plain with { Roads = true });
        Assert.True(Vector3.Distance(At(roads, 200, 700), a) > 12, $"{At(roads, 200, 700)}");
        Near(a, At(roads, 200, 730));

        // The preview shows the same.
        var draft = new Draft(w, w.Mask, null, null, 640).Render(plain with { Roads = true, Light = 0.6f });
        Vector3 Shown(int x, int z) { int i = (x / 2 + (1280 - z) / 2 * 640) * 4; return new(draft[i], draft[i + 1], draft[i + 2]); }
        Near(a, Shown(200, 600), 5);
        Near(b, Shown(1000, 600), 5);
        Near(deep, Shown(300, 20), 8);
    }

    [Fact]
    public void The_tiles_get_the_new_picture_and_only_those_it_touches()
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t);
        // A terrain that never had tiles: all of them, with the picture instead of plain colours.
        Take(w, Make(w, t, File(t, Photo.Pattern(1280, 1280), 1280, 1280)));
        var plan = Plan(w, t);
        Assert.False(plan.MakesSatellite);
        Assert.Equal((9, 9), (plan.MaskTiles, plan.SatelliteTiles));
        var r = Write(w, plan);
        Assert.DoesNotContain(r.Notes, n => n.Contains("no satellite picture"));
        // Tile 1, 1 begins 480 - 16 m from the west and north.
        var tile = PngReader.ReadRgba(new MemoryStream(System.IO.File.ReadAllBytes(Path.Combine(t.File(Layers), "S_001_001_lco.png")))).Rgba;
        int i = (100 + 200 * 512) * 4;
        Near(new((464 + 100) * 255 / 1280, (464 + 200) * 255 / 1280, 120), new(tile[i], tile[i + 1], tile[i + 2]), 2);
        Assert.True(Plan(w, t).Nothing);

        // Another picture in the south-west corner: one tile, its old one is kept, the masks stay.
        var before = Directory.GetFiles(t.File(Layers)).ToDictionary(f => Path.GetFileName(f), System.IO.File.ReadAllBytes);
        Take(w, Make(w, t, File(t, Photo.Plain(20, 20, 200, 10, 10), 20, 20, new(0, 0, 200, 200, Edge: 20))));
        plan = Plan(w, t);
        Assert.Equal((0, 1), (plan.MaskTiles, plan.SatelliteTiles));
        r = Write(w, plan);
        Assert.Equal(before["S_000_002_lco.png"], System.IO.File.ReadAllBytes(Path.Combine(r.Backup!, "S_000_002_lco.png")));
        foreach (var (name, was) in before.Where(b => !b.Key.StartsWith("S_000_002"))) Assert.Equal(was, System.IO.File.ReadAllBytes(Path.Combine(t.File(Layers), name)));
        tile = PngReader.ReadRgba(new MemoryStream(System.IO.File.ReadAllBytes(Path.Combine(t.File(Layers), "S_000_002_lco.png")))).Rgba;
        i = (16 + 100 + (1280 - 100 - 960 + 16) * 512) * 4;
        Near(new(200, 10, 10), new(tile[i], tile[i + 1], tile[i + 2]), 2);
        i = (16 + 300 + (1280 - 100 - 960 + 16) * 512) * 4;
        Near(new(300 * 255 / 1280, 1180 * 255 / 1280, 120), new(tile[i], tile[i + 1], tile[i + 2]), 3);
    }

    [Fact]
    public void A_project_keeps_the_picture_until_the_tiles_have_it()
    {
        using var t = new TempFolder();
        var w = LayerWriterTests.World(t);
        w.SavedMask = w.Mask!.Saved();
        var sheet = Make(w, t, File(t, Photo.Pattern(640, 640), 640, 640));
        Take(w, sheet);
        ProjectFile.Save(t.File("a.dtsproj"), w, null);
        var again = ProjectFile.Load(t.File("a.dtsproj")).World;
        var back = again.NewSatellite!;
        Assert.Equal((w.Mask.Tiles with { TextureCellsPerTile = 0 }, 1f, true), (back.Tiles, back.Resolution, back.Sheet!.IsWhole));
        foreach (int b in sheet.Blocks) Assert.Equal(sheet.Get(b), back.Sheet.Get(b));

        w.NewSatellite!.Sheet = null;
        ProjectFile.Save(t.File("a.dtsproj"), w, null);
        Assert.Null(ProjectFile.Load(t.File("a.dtsproj")).World.NewSatellite?.Sheet);
    }
}

/// <summary>The window for the satellite picture, and what the editor does with what comes of it.</summary>
public class SatelliteWindowTests
{
    private static LoadedTerrain Terrain(TempFolder t)
    {
        var w = LayerWriterTests.World(t, (x, _) => (byte)(x < 640 ? 0 : 1));
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Root);
        w.SavedMask = w.Mask!.Saved();
        w.Mask = null;
        return new(w, null, drive, []);
    }

    private static async Task<(EditorSession, FakeDialogs)> Open(TempFolder t)
    {
        var dialogs = new FakeDialogs();
        for (int i = 0; i < 3; i++) dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var session = new EditorSession(HeadlessUi.Settings(t)) { Terrain = Terrain(t) };
        _ = new MainWindowViewModel(session, dialogs);
        Assert.True(await session.EnsureMaskAsync());
        return (session, dialogs);
    }

    /// <summary>The colour the views show there.</summary>
    private static Vector3 Shown(EditorSession s, int x, int z)
    {
        var p = SatellitePicture.Render(s.Terrain!.Satellite!, 1280, 1280);
        int i = (x + (1280 - z) * 1280) * 4;
        return new(p[i], p[i + 1], p[i + 2]);
    }

    private static void Near(Vector3 want, Vector3 got, float off = 9) => Assert.True(Vector3.Distance(want, got) <= off, $"{got} instead of {want}");

    private static void Click(Window w, Control c)
    {
        var p = c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), w)!.Value;
        w.MouseMove(p);
        w.MouseDown(p, MouseButton.Left);
        w.MouseUp(p, MouseButton.Left);
        HeadlessUi.Pump(5);
    }

    private static T Named<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.Name == name && c.IsEffectivelyVisible);

    [Fact]
    public Task A_picture_is_chosen_placed_and_coloured_in_the_window() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (session, dialogs) = await Open(t);
        // Half as wide as the terrain, with coordinates counted as Terrain Builder does.
        var photo = Photo.Tif(t.File("photo.tif"), Photo.Plain(320, 320, 190, 170, 140), 320, 320, place: (200000 + 200, 1000, 2));
        dialogs.OnSatellite = async form =>
        {
            var w = new SatelliteWindow { DataContext = form };
            w.Show();
            HeadlessUi.Pump(10);
            await form.Settled();
            HeadlessUi.Pump(5);
            // Without any picture the ground is where one can come from.
            Assert.True(form.FromGround);
            EditorWindowTests.Shot(w, "satellite-ground.png");
            Named<ColourButton>(w, "ShallowButton").Picker.Colour = Avalonia.Media.Color.FromRgb(16, 32, 48);
            Assert.Equal(("#102030", true), (form.ShallowText, form.ShallowChanged));
            form.ResetCommand.Execute("shallow");
            form.Surfaces[1].Pick = Avalonia.Media.Color.FromRgb(200, 100, 50);
            Assert.Equal(("#C86432", true), (form.Surfaces[1].Text, form.SurfacesChanged));
            form.ResetCommand.Execute("surfaces");
            Assert.False(form.SurfacesChanged);
            Click(w, Named<Button>(w, "FromFileButton"));
            Assert.True(form.IsFromFile);
            Assert.False(form.UseCommand.CanExecute(null));

            dialogs.Answers.Enqueue(photo);
            Click(w, Named<Button>(w, "BrowseButton"));
            await form.Settled();
            HeadlessUi.Pump(5);
            Assert.Equal("photo.tif", form.FileName);
            Assert.Equal("320 × 320 px, 2 m a pixel", form.FileText);
            Assert.Equal(PicturePlacing.Coordinates, form.Placing!.Placing);
            Assert.Equal(("200", "360", "640", "640", true, true), (form.WestText, form.SouthText, form.WidthText, form.HeightText, form.IsPart, form.IsFixed));
            Assert.True(form.IsLandOff);
            Assert.Contains("too bright", form.LandText);
            Named<ComboBox>(w, "LikeBox").SelectedIndex = 1;
            await form.Settled();
            Assert.False(form.IsLandOff);
            Assert.StartsWith("6", form.LandText);

            // The line between the pictures follows the mouse.
            var compare = Named<PictureCompare>(w, "Compare");
            Assert.NotNull(compare.Before);
            Assert.NotNull(compare.After);
            Assert.Equal(compare.Bounds.Width, compare.Bounds.Height);
            var at = compare.TranslatePoint(new(compare.Bounds.Width / 4, 100), w)!.Value;
            w.MouseMove(at);
            w.MouseDown(at, MouseButton.Left);
            w.MouseUp(at, MouseButton.Left);
            Assert.InRange(form.Split, 0.24, 0.26);

            // By hand, from where it is.
            Named<ComboBox>(w, "PlacingBox").SelectedItem = form.Placings[2];
            Assert.False(form.IsFixed);
            form.WestText = "100";
            form.WidthText = "nonsense";
            Assert.Equal(("100", "640"), (form.WestText, form.WidthText));
            form.EdgeText = "20";
            Assert.True(form.EdgeChanged);
            form.WestText = "9000";
            Assert.True(form.HasProblem);
            Assert.False(form.UseCommand.CanExecute(null));
            form.WestText = "100";
            await form.Settled();
            EditorWindowTests.Shot(w, "satellite-file.png");
            Click(w, Named<Button>(w, "UseButton"));
            Assert.NotNull(form.Result);
        };
        var colours = session.SatelliteColours;
        await session.AskSatelliteAsync();
        Assert.DoesNotContain(session.Log, l => l.Level == LogLevel.Error);
        var s = session.Terrain!.World.NewSatellite!;
        Assert.True(s.Sheet!.IsWhole); // nothing was there before, so the rest has the colours of the surfaces
        Near(new(65, 72, 53), Shown(session, 420, 700), 12);
        Near(colours[0]!.Value * 255, Shown(session, 40, 100));
        Near(colours[1]!.Value * 255, Shown(session, 1000, 100));
        Assert.True(session.IsDirty);

        session.Undo();
        Assert.Null(session.Terrain.Satellite);
        session.Redo();
        Assert.NotNull(session.Terrain.Satellite);

        // Opened again it has the same file.
        dialogs.OnSatellite = async form =>
        {
            await form.Settled();
            Assert.Equal((photo, true), (form.FilePath, form.IsFromFile));
            form.CancelCommand.Execute(null);
        };
        await session.AskSatelliteAsync();
        Assert.Same(s, session.Terrain.World.NewSatellite);
    });

    [Fact]
    public Task The_picture_goes_through_undo_the_tiles_the_project_and_a_file() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (session, _) = await Open(t);
        var layers = t.File(@"P\z\t\addons\yard\data\layers");
        FileSource Plain(byte r, byte g, byte b, PictureSpot? spot = null) =>
            new(PictureFile.Read(Photo.Save(t.File($"p{Guid.NewGuid():N}.png"), Photo.Plain(64, 64, r, g, b), 64, 64)), spot ?? PictureSpot.Whole(1280), null);
        var (blue, red, green) = (new Vector3(40, 80, 140), new Vector3(200, 40, 40), new Vector3(40, 160, 40));

        Assert.True(await session.UseSatelliteAsync(Plain(40, 80, 140)));
        Near(blue, Shown(session, 300, 300));
        async Task Write()
        {
            var plan = await session.PlanLayersAsync(layers, everything: false);
            Assert.True(await session.WriteLayersAsync(session.Terrain!, plan!), session.Log.LastOrDefault()?.Text);
        }
        await Write();
        Assert.Null(session.Terrain!.World.NewSatellite!.Sheet);
        Assert.Equal(9, Directory.GetFiles(layers, "S_*.png").Length);
        Assert.NotNull(session.Terrain.World.Satellite);
        Near(blue, Shown(session, 300, 300));

        // Another one over a part, and that goes into the tiles too.
        Assert.True(await session.UseSatelliteAsync(Plain(200, 40, 40, new(0, 0, 400, 400))));
        Near(red, Shown(session, 300, 300));
        Near(blue, Shown(session, 900, 900));
        await Write();
        Near(red, Shown(session, 300, 300));

        // Undo brings the blue back, though the tiles are red: it has to be written again.
        session.Undo();
        Near(blue, Shown(session, 300, 300));
        Assert.NotNull(session.Terrain.World.NewSatellite!.Sheet);
        await Write();
        var tile = PngReader.ReadRgba(new MemoryStream(File.ReadAllBytes(Path.Combine(layers, "S_000_002_lco.png")))).Rgba;
        int i = (300 + 200 * 512) * 4;
        Near(blue, new(tile[i], tile[i + 1], tile[i + 2]), 3);
        session.Redo();
        Near(red, Shown(session, 300, 300));

        // Kept in the project while the tiles do not have it.
        Assert.True(await session.SaveAsync(t.File("yard.dtsproj")));
        var saved = ProjectFile.Load(t.File("yard.dtsproj")).World.NewSatellite;
        Assert.NotNull(saved?.Sheet);
        var px = new byte[4];
        saved.Sheet.Lay(300, 980, 1, 1, px);
        Near(red, new(px[0], px[1], px[2]), 3);

        // Out into a file and in again: the same picture.
        var file = t.File("out.png");
        Assert.True(await session.ExportSatelliteAsync(file), session.Log.LastOrDefault()?.Text);
        var read = PictureFile.Read(file);
        Assert.Equal((1280, 1280), (read.Width, read.Height));
        read.Pixels.Lay(300, 980, 1, 1, px);
        Near(red, new(px[0], px[1], px[2]), 3);
        Assert.True(await session.UseSatelliteAsync(Plain(40, 160, 40)));
        Near(green, Shown(session, 300, 300));
        Assert.True(await session.UseSatelliteAsync(new FileSource(read, PictureSpot.Whole(1280), null)));
        Near(red, Shown(session, 300, 300));
        Near(blue, Shown(session, 900, 900));
        Assert.DoesNotContain(session.Log, l => l.Level == LogLevel.Error);
    });

    [Fact]
    public Task Paint_shows_in_a_picture_made_from_the_ground_and_over_one_from_a_file() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (session, _) = await Open(t);
        var mask = session.Mask!;
        void Paint(float x, float z, byte surface)
        {
            session.Paint.Tool = SurfaceTool.Paint;
            session.SetActiveSurface(surface);
            Assert.True(session.BeginPaint(new(x, 5, z)));
            session.EndPaint();
        }
        Paint(300, 300, 1);
        Assert.Equal((1, 0), (mask[300, 980], mask.Shown(300, 980)));
        var made = new GroundSource([new(40, 80, 40), new(180, 120, 80), .. Enumerable.Repeat(new Vector3(99), 6)], 0, 0, false, default, default, 18);
        Assert.True(await session.UseSatelliteAsync(made));
        Near(new(180, 120, 80), Shown(session, 300, 300));
        Near(new(40, 80, 40), Shown(session, 200, 300));
        Assert.Equal((1, 1), (mask[300, 980], mask.Shown(300, 980))); // the picture has the paint now

        // Painted afterwards it is laid over the picture, and undone the picture is as before.
        Paint(200, 300, 1);
        Assert.Equal((1, 0), (mask[200, 980], mask.Shown(200, 980)));
        session.Undo();
        Assert.Equal((0, 0), (mask[200, 980], mask.Shown(200, 980)));
        session.Undo();
        Assert.Equal((1, 0), (mask[300, 980], mask.Shown(300, 980)));
        Assert.Null(session.Terrain!.Satellite);
    });

    /// <summary>On request (DTS_TEST_SHOTS): the window and the times on a real terrain. Its files are only read; tiles go into a temporary folder.</summary>
    [Fact]
    public Task Meravos_gets_a_new_picture() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is { Length: > 0 } && File.Exists(wrp), "only on request");
        using var t = new TempFolder();
        var times = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Lap(string what) { times.Add($"{what}: {clock.Elapsed.TotalSeconds:0.0} s"); clock.Restart(); }
        var dialogs = new FakeDialogs();
        for (int i = 0; i < 3; i++) dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var session = new EditorSession(HeadlessUi.Settings(t)) { Terrain = TerrainLoader.OpenWrp(wrp, @"E:\PDrive") };
        _ = new MainWindowViewModel(session, dialogs);
        Assert.True(await session.EnsureMaskAsync());
        Lap("open");
        Assert.True(await session.ExportSatelliteAsync(t.File("now.png")));
        Lap("export");

        // A brighter copy stands for an aerial photo.
        var small = SatellitePicture.Render(session.Terrain!.Satellite!, 10240, 4096);
        for (int i = 0; i < small.Length; i++) if (i % 4 != 3) small[i] = (byte)Math.Min(255, small[i] * 1.8);
        var photo = Photo.Tif(t.File("meravos_aerial.tif"), small, 4096, 4096, place: (200000 + 1433.6, 1228.8 + 7987.2, 1.95));
        Lap("photo");
        dialogs.OnSatellite = async form =>
        {
            var w = new SatelliteWindow { DataContext = form };
            w.Show();
            form.Open(photo);
            await form.Settled();
            Lap("window");
            EditorWindowTests.Shot(w, "meravos-satellite-file.png");
            form.Placing = form.Placings[0];
            form.LikeIndex = 1;
            clock.Restart();
            await form.Settled();
            Lap("preview, other colours and place");
            form.BrightnessText = "5";
            await form.Settled();
            Lap("preview, one slider");
            EditorWindowTests.Shot(w, "meravos-satellite-like.png");
            form.FromGround = true;
            await form.Settled();
            Lap("preview, from the ground");
            EditorWindowTests.Shot(w, "meravos-satellite-ground.png");
            Click(w, Named<Button>(w, "SurfacesButton"));
            EditorWindowTests.Shot(w, "meravos-satellite-colours.png");
            form.UseCommand.Execute(null);
        };
        await session.AskSatelliteAsync();
        Lap("made from the ground");
        var px = SatellitePicture.Render(session.Terrain.Satellite!, 10240, 1600);
        Photo.Save(Path.Combine(Environment.GetEnvironmentVariable("DTS_TEST_SHOTS")!, "meravos-made.png"), px, 1600, 1600);
        clock.Restart();
        Assert.True(await session.SaveAsync(t.File("m.dtsproj")));
        times.Add($"project {new FileInfo(t.File("m.dtsproj")).Length / 1e6:0} MB");
        Lap("save");
        ProjectFile.Load(t.File("m.dtsproj"));
        Lap("load");
        var plan = await session.PlanLayersAsync(t.File("layers"), everything: false);
        Lap("plan");
        Assert.True(await session.WriteLayersAsync(session.Terrain, plan!));
        Lap("write");
        Assert.True(await session.UseSatelliteAsync(new FileSource(PictureFile.Read(t.File("now.png")), PictureSpot.Whole(10240), null)));
        Lap("from a file of 10,240 pixels, read and made");
        Assert.DoesNotContain(session.Log, l => l.Level == LogLevel.Error);
        File.WriteAllLines(Path.Combine(Environment.GetEnvironmentVariable("DTS_TEST_SHOTS")!, "meravos-satellite.txt"), times);
    });
}
