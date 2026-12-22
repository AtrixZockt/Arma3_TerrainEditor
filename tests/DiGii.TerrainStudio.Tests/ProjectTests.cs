using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dts-tests-" + Guid.NewGuid().ToString("N")[..8]);
    public TempFolder() => Directory.CreateDirectory(Path);
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

public class MapframeTests
{
    [Fact]
    public void Meravos_mapframe_gives_Terrain_Builders_tiles()
    {
        // Meravos: 2048 x 5 m, texture layer 256 cells (40 m), 1 m satellite, 512 px tiles.
        var m = new Mapframe { GridSize = 2048, CellSize = 5, LandRange = 256, SatelliteResolution = 1, TileSize = 512 };
        Assert.Equal(10240, m.SizeMeters);
        Assert.Equal(40, m.TextureLayerSize);
        Assert.Equal(10240, m.ImageSizePx);
        Assert.Equal(new TileLayout(512, 32, 480, 22, 12), m.Tiles);
        Assert.Empty(m.Check());
    }

    [Fact]
    public void Suggestions_follow_GameRealisticMap()
    {
        var m = Mapframe.Suggest(10240);
        Assert.Equal((2048, 5.0, 256, 1.0, 512), (m.GridSize, m.CellSize, m.LandRange, m.SatelliteResolution, m.TileSize));
        var big = Mapframe.Suggest(20480);
        Assert.Equal((4096, 5.0, 512, 2.0, 512), (big.GridSize, big.CellSize, big.LandRange, big.SatelliteResolution, big.TileSize));
        Assert.Equal(1024, Mapframe.Suggest(40960).TileSize); // 20480 px image
        var small = Mapframe.Suggest(5120);
        Assert.Equal((1024, 5.0, 128), (small.GridSize, small.CellSize, small.LandRange));
        Assert.DoesNotContain(small.Check(), p => p.IsError);
    }

    [Theory]
    [InlineData(7000, 1024, 6.875)]      // not a grid × cell size: the nearest by GameRealisticMap's rule, 7040 m
    [InlineData(6656, 1024, 6.5)]
    [InlineData(400, 256, 1.5)]          // below 512 m: the smallest grid
    [InlineData(100000, 8192, 12.25)]    // above 64 km: the largest grid
    public void Any_size_gets_the_nearest_grid_and_cell(double size, int grid, double cell)
    {
        var m = Mapframe.Suggest(size);
        Assert.Equal((grid, cell), (m.GridSize, m.CellSize));
        Assert.DoesNotContain(m.Check(), p => p.IsError);
    }

    [Fact]
    public void Small_terrains_keep_texture_cells_of_30_m_or_more()
    {
        Assert.Equal(64, Mapframe.SuggestedLandRange(2048, 1024));   // 32 m
        Assert.Equal(32, Mapframe.SuggestedLandRange(1000, 256));    // 31 m
        Assert.Equal(128, Mapframe.SuggestedLandRange(5120, 1024));  // unchanged from GameRealisticMap: 40 m
    }

    [Fact]
    public void Impossible_mapframes_are_refused_with_a_reason()
    {
        Assert.Contains(new Mapframe { GridSize = 3000 }.Check(), p => p.IsError && p.Message.Contains("height grid"));
        Assert.Contains(new Mapframe { GridSize = 512, CellSize = 20, LandRange = 1024 }.Check(), p => p.IsError && p.Message.Contains("smaller than a height cell"));
        // 80 m cells with 0.25 m pixels: a 512 px tile covers 128 m, fewer than 4 cells.
        Assert.Contains(new Mapframe { GridSize = 2048, CellSize = 10, LandRange = 256, SatelliteResolution = 0.25 }.Check(), p => p.IsError && p.Message.Contains("fewer than 4"));
        // 40 m cells at 0.3 m per pixel are 133.3 px.
        Assert.Contains(new Mapframe { SatelliteResolution = 0.3 }.Check(), p => p.IsError && p.Message.Contains("whole number"));
    }
}

public class HeightmapTests
{
    [Fact]
    public void Asc_rows_run_north_to_south_and_keep_Terrain_Builders_origin()
    {
        using var t = new TempFolder();
        var f = t.File("h.asc");
        File.WriteAllText(f, "ncols 3\r\nnrows 2\r\nxllcorner 200000\r\nyllcorner 0\r\ncellsize 5\r\nNODATA_value -9999\r\n1 2 3\r\n4 -9999 6.5\r\n");
        var r = HeightmapReader.Read(f);
        Assert.Equal((3, 2), (r.Width, r.Height));
        Assert.Equal(4, r.Values[0]);            // south-west: last row of the file
        Assert.Equal(6.5f, r.Values[2]);
        Assert.True(float.IsNaN(r.Values[1]));
        Assert.Equal(3, r.Values[5]);            // north-east
        Assert.Equal((5.0, 200000.0, 0.0, 1), (r.CellSize!.Value, r.OriginX!.Value, r.OriginY!.Value, r.MissingSamples));
    }

    [Fact]
    public void Xyz_points_in_any_order_make_a_grid()
    {
        using var t = new TempFolder();
        var f = t.File("h.xyz");
        var sb = new StringBuilder();
        foreach (var (x, y) in new[] { (1, 1), (0, 0), (2, 1), (1, 0), (0, 1), (2, 0) })
            sb.Append(CultureInfo.InvariantCulture, $"{200000 + x * 2.5} {100 + y * 2.5} {x * 10 + y}\n");
        File.WriteAllText(f, sb.ToString());
        var r = HeightmapReader.Read(f);
        Assert.Equal((3, 2, 2.5, 200000.0, 100.0), (r.Width, r.Height, r.CellSize!.Value, r.OriginX!.Value, r.OriginY!.Value));
        Assert.Equal(21, r.Values[2 + 1 * 3]);
    }

    [Fact]
    public void Png16_and_raw_have_no_units_and_flip_to_south_first()
    {
        using var t = new TempFolder();
        ushort[] top = [0, 65535, 1000, 2000, 3000, 4000]; // 3 x 2, row 0 = north
        PngWriter.WriteGray16(t.File("h.png"), top, 3, 2);
        var png = HeightmapReader.Read(t.File("h.png"));
        Assert.False(png.HasUnits);
        Assert.Equal("PNG 16-bit", png.Format);
        Assert.Equal(2000 / 65535f, png.Values[0], 6); // south-west = first pixel of the bottom row
        Assert.Equal(1f, png.Values[4], 6);

        var raw = new byte[2 * 2 * 2];
        BitConverter.GetBytes((ushort)65535).CopyTo(raw, 0); // top-left
        File.WriteAllBytes(t.File("h.r16"), raw);
        var r16 = HeightmapReader.Read(t.File("h.r16"));
        Assert.Equal(1f, r16.Values[2], 6); // north-west after the flip
    }

    [Fact]
    public void GeoTiff_float_heights_are_placed_by_their_georeference()
    {
        using var t = new TempFolder();
        var f = t.File("h.tif");
        GeoTiffTags.Register();
        using (var tif = Tiff.Open(f, "w"))
        {
            tif.SetField(TiffTag.IMAGEWIDTH, 4);
            tif.SetField(TiffTag.IMAGELENGTH, 3);
            tif.SetField(TiffTag.BITSPERSAMPLE, 32);
            tif.SetField(TiffTag.SAMPLESPERPIXEL, 1);
            tif.SetField(TiffTag.SAMPLEFORMAT, SampleFormat.IEEEFP);
            tif.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISBLACK);
            tif.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
            tif.SetField(TiffTag.ROWSPERSTRIP, 3);
            tif.SetField(TiffTag.COMPRESSION, Compression.DEFLATE);
            tif.SetField((TiffTag)GeoTiffTags.ModelPixelScale, 3, new double[] { 10, 10, 0 });
            tif.SetField((TiffTag)GeoTiffTags.ModelTiepoint, 6, new double[] { 0, 0, 0, 500000, 4000030, 0 });
            for (int y = 0; y < 3; y++)
            {
                var row = new float[4];
                for (int x = 0; x < 4; x++) row[x] = y * 100 + x;
                var bytes = new byte[16];
                Buffer.BlockCopy(row, 0, bytes, 0, 16);
                tif.WriteScanline(bytes, y);
            }
        }
        var r = HeightmapReader.Read(f);
        Assert.True(r.HasUnits);
        Assert.Equal((4, 3), (r.Width, r.Height));
        Assert.Equal(200, r.Values[0]);   // bottom row first
        Assert.Equal(3, r.Values[11]);    // top-right
        // Pixel-is-area: the south-west sample's centre is half a pixel in from the corner.
        Assert.Equal((10.0, 500005.0, 4000005.0), (r.CellSize!.Value, r.OriginX!.Value, r.OriginY!.Value));
    }

    [Fact]
    public void Fitting_places_by_coordinates_or_stretches()
    {
        var values = new float[4 * 4];
        for (int j = 0; j < 4; j++) for (int i = 0; i < 4; i++) values[i + j * 4] = i + 10 * j;
        var withCoords = new HeightRaster(4, 4, values, "test") { CellSize = 10, OriginX = 200000, OriginY = 0 };
        // 256 samples spanning exactly the file's 30 m: placed by coordinates and resampled.
        var frame = new Mapframe { GridSize = 256, CellSize = 30.0 / 255, LandRange = 32 };
        var (hf, notes) = HeightmapFitter.Fit(withCoords, frame);
        Assert.DoesNotContain(notes, n => n.Contains("covers"));
        Assert.Contains(notes, n => n.Contains("Resampled"));
        Assert.Equal(0, hf[0, 0], 4);
        Assert.Equal(33, hf[255, 255], 3);
        Assert.Equal(1.5f, hf.Sample(15, 0), 2);

        var image = new HeightRaster(2, 2, [0, 1, 0, 1], "img") { HasUnits = false };
        var (img, imgNotes) = HeightmapFitter.Fit(image, new Mapframe { GridSize = 256, CellSize = 1, LandRange = 32 }, new HeightFitOptions { Lowest = -20, Highest = 80 });
        Assert.Equal(-20, img[0, 0], 3);
        Assert.Equal(80, img[255, 0], 3);
        Assert.Contains(imgNotes, n => n.Contains("Stretched"));
    }
}

public class ProjectFileTests
{
    [Fact]
    public void A_project_comes_back_exactly_as_saved()
    {
        using var t = new TempFolder();
        var heights = new float[300 * 300]; // not a multiple of the 256 tile size
        var rnd = new Random(3);
        for (int k = 0; k < heights.Length; k++) heights[k] = (float)(rnd.NextDouble() * 400 - 50);
        var world = new TerrainWorld("Testa", new HeightField(300, 300, 2.5f, heights))
        {
            AddonPath = @"z\test\addons\testa",
            Mapframe = new Mapframe { GridSize = 256, CellSize = 2.5, LandRange = 32, Easting = 123 },
            Surfaces = new SurfaceGrid(2, 2, 375, [0, 1, 1, 0], ["a.rvmat", "b.rvmat"]),
        };
        int m0 = world.Models.GetOrAdd(@"a3\plants_f\tree\t_pinuss2s_f.p3d");
        int m1 = world.Models.GetOrAdd(@"a3\structures_f\house.p3d");
        var transform = Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(10, 20, 30);
        world.Objects.Add(new WorldObject(5, m1, transform));
        world.Objects.Add(new WorldObject(5, m0, Matrix4x4.CreateTranslation(1, 2, 3))); // a repeated id survives

        var path = t.File("testa.dtsproj");
        ProjectFile.Save(path, world, @"E:\PDrive");
        ProjectFile.Save(path, world, @"E:\PDrive"); // saving over an existing project
        var (back, header) = ProjectFile.Load(path);

        Assert.Equal(heights, back.Heights.Heights.ToArray());
        Assert.Equal((300, 300, 2.5f), (back.Heights.SamplesX, back.Heights.SamplesZ, back.Heights.CellSize));
        Assert.Equal(world.Mapframe, back.Mapframe);
        Assert.Equal(@"z\test\addons\testa", back.AddonPath);
        Assert.Equal(@"E:\PDrive", header.ProjectDrive);
        Assert.Equal(new ushort[] { 0, 1, 1, 0 }, back.Surfaces!.MaterialIndex);
        Assert.Equal(new[] { "a.rvmat", "b.rvmat" }, back.Surfaces.MaterialNames);
        Assert.Equal(2, back.Models.Count);
        Assert.Equal(2, back.Objects.Count);
        Assert.Equal(transform, back.Objects[0].Transform);
        Assert.Equal((5, m1), (back.Objects[0].Id, back.Objects[0].ModelIndex));
        Assert.False(File.Exists(path + ".saving"));
    }

    [Fact]
    public void Other_files_are_refused()
    {
        using var t = new TempFolder();
        var f = t.File("x.dtsproj");
        File.WriteAllText(f, "not a database");
        Assert.ThrowsAny<Exception>(() => ProjectFile.Load(f));
    }
}

/// <summary>On the owner's machine: the ASC imported into Terrain Builder, and Meravos saved as a project.</summary>
public class MeravosProjectTests(ITestOutputHelper output)
{
    private static readonly string Asc = OwnTerrain.Export(@"elevation.asc");
    private const string Wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";

    [Fact]
    public void Asc_import_matches_the_wrp_Terrain_Builder_made_from_it()
    {
        if (!File.Exists(Asc) || !File.Exists(Wrp)) Assert.Skip("Meravos files are not on this machine.");
        var sw = Stopwatch.StartNew();
        var raster = HeightmapReader.Read(Asc);
        output.WriteLine($"ASC read in {sw.ElapsedMilliseconds} ms: {raster.Describe()}");
        var frame = raster.SuggestMapframe()!;
        Assert.Equal((2048, 5.0, 200000.0, 0.0), (frame.GridSize, frame.CellSize, frame.Easting, frame.Northing));
        var (hf, notes) = HeightmapFitter.Fit(raster, frame);
        Assert.Empty(notes);

        var wrp = HeightmapReader.Read(Wrp);
        double maxDiff = 0; long differing = 0;
        for (int k = 0; k < wrp.Values.Length; k++)
        {
            double d = Math.Abs(wrp.Values[k] - hf.Heights[k]);
            if (d > 0.01) differing++;
            maxDiff = Math.Max(maxDiff, d);
        }
        output.WriteLine($"WRP vs ASC: max difference {maxDiff:0.###} m, {differing:N0} of {wrp.Values.Length:N0} samples differ by more than 1 cm");
        // The ASC has two decimals; the WRP may have been edited since. Most samples must agree.
        Assert.True(differing < wrp.Values.Length / 10, "the ASC and the WRP disagree on more than 10 % of the samples");
    }

    [Fact]
    public void Meravos_saves_and_opens_as_a_project()
    {
        if (!File.Exists(Wrp)) Assert.Skip("Meravos.wrp is not on this machine.");
        using var t = new TempFolder();
        var loaded = TerrainLoader.OpenWrp(Wrp);
        output.WriteLine($"Mapframe from the WRP: {loaded.World.Mapframe}");
        Assert.Equal(new TileLayout(512, 32, 480, 22, 12), loaded.World.Mapframe.Tiles);
        Assert.Equal(@"z\arm\addons\Meravos", loaded.World.AddonPath);

        var path = t.File("Meravos.dtsproj");
        var sw = Stopwatch.StartNew();
        ProjectFile.Save(path, loaded.World, loaded.Drive?.Root);
        long saveMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var reopened = TerrainLoader.OpenProject(path);
        output.WriteLine($"Saved in {saveMs} ms ({new FileInfo(path).Length / 1e6:0.0} MB), opened with model sizes and satellite in {sw.ElapsedMilliseconds} ms");
        foreach (var line in reopened.Log) output.WriteLine("  " + line);

        Assert.Equal(loaded.World.Objects.Count, reopened.World.Objects.Count);
        Assert.Equal(loaded.World.Heights.Heights.ToArray(), reopened.World.Heights.Heights.ToArray());
        Assert.Equal(loaded.World.Mapframe, reopened.World.Mapframe);
        Assert.Equal(loaded.Satellite?.LoadedTiles, reopened.Satellite?.LoadedTiles);
        Assert.Equal(loaded.World.Objects[^1].Transform, reopened.World.Objects[^1].Transform);
    }
}
