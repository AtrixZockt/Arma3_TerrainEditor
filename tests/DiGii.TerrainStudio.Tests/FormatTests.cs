using System.Numerics;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public class ConfigParserTests
{
    [Fact]
    public void Reads_classes_arrays_strings_and_numbers()
    {
        var root = ConfigParser.Parse("""
            // comment
            #include "x.hpp"
            class Layers
            {
                class dry_grass { texture = "a3\map_data\gdt_dry_grass_co.paa"; material = "p:\x.rvmat"; };
            };
            class Legend : Base
            {
                picture = "legend.png";
                class Colors { dry_grass[] = {{120, 110, 60}}; sea[] = {{0,0,255},{0,0,250}}; };
            };
            value = 1.5e+2;
            list[] += {1, 2};
            """);

        Assert.Equal(@"a3\map_data\gdt_dry_grass_co.paa", root.ClassAt("Layers/dry_grass")!.GetString("texture"));
        Assert.Equal("Base", root.Class("Legend")!.BaseName);
        var sea = root.ClassAt("legend/colors")!.GetArray("sea")!;
        Assert.Equal(2, sea.Count);
        Assert.Equal(150.0, root.GetNumber("value"));
        Assert.Equal(new[] { 1.0, 2.0 }, root.GetNumbers("list"));
    }
}

public class SatelliteTileTests
{
    // The tile RVMAT Terrain Builder wrote for Meravos tile 000-000 (texgen part).
    private const string Rvmat = """
        class Stage0 { texture="z\arm\addons\meravos\data\layers\s_000_000_lco.png"; texGen=3; };
        class Stage1 { texture="z\arm\addons\meravos\data\layers\m_000_000_lca.png"; texGen=4; };
        class TexGen3 { uvSource="worldPos"; class uvTransform {
            aside[]={0.001953125,0,0}; up[]={0,0,0.001953125}; dir[]={0,-0.001953125,0}; pos[]={0.03125,20.03125,0}; }; };
        """;

    [Fact]
    public void Placement_comes_from_the_world_texgen()
    {
        var p = SatelliteTileScanner.ReadPlacement(Rvmat)!;
        Assert.Equal(512, p.WorldSize, 6);
        Assert.Equal(-16, p.West, 6);
        Assert.Equal(10256, p.North, 6);
        Assert.EndsWith("s_000_000_lco.png", p.SatellitePath);
        Assert.EndsWith("m_000_000_lca.png", p.MaskPath);
    }

    [Fact]
    public void Grid_is_built_from_tile_positions_not_names()
    {
        var tiles = new[]
        {
            new SatelliteTileScanner.TilePlacement("a", null, -16, 10256, 512),
            new SatelliteTileScanner.TilePlacement("b", null, 464, 10256, 512),
            new SatelliteTileScanner.TilePlacement("c", null, -16, 9776, 512),
        };
        var set = SatelliteTileScanner.Build(tiles)!;
        Assert.Equal(2, set.Columns);
        Assert.Equal(2, set.Rows);
        Assert.Equal(480, set.TileStep, 3);
        Assert.Equal(16, set.Inset, 3);
        Assert.Equal("b", set.SatellitePaths[1, 0]);
        Assert.Equal("c", set.SatellitePaths[0, 1]);
        Assert.Equal(1, set.MissingTiles());
    }
}

public class TbObjectFileTests
{
    [Fact]
    public void Round_trip_keeps_every_value()
    {
        var lines = new List<TbObjectLine>
        {
            new("a3\\structures_f\\households\\house_small03\\i_house_small_03_v1_f.p3d", 204812.4, 2377.15, 37.5, 0, 356.9, 1, 0),
        };
        var path = Path.GetTempFileName();
        try
        {
            TbObjectFile.Write(path, lines);
            var text = File.ReadAllText(path);
            Assert.Contains("\r\n", text);
            Assert.StartsWith("\"a3\\structures_f", text);
            Assert.Equal(lines, TbObjectFile.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class HeightFieldTests
{
    [Fact]
    public void Sample_is_bilinear_and_raycast_hits_the_surface()
    {
        // 3 x 3 samples, 10 m cells, a ramp rising 1 m per metre eastwards.
        var h = new float[9];
        for (int j = 0; j < 3; j++)
            for (int i = 0; i < 3; i++)
                h[i + j * 3] = i * 10;
        var field = new HeightField(3, 3, 10, h);

        Assert.Equal(5f, field.Sample(5, 7), 4);
        var hit = field.Raycast(new Vector3(5, 100, 5), -Vector3.UnitY, 500);
        Assert.NotNull(hit);
        Assert.Equal(5f, hit!.Value.Y, 2);
    }
}

public class ModelLibraryTests
{
    [Theory]
    [InlineData(@"a3\plants_f\tree\t_pinuss2s_f.p3d", ObjectCategory.Tree)]
    [InlineData(@"a3\plants_f\bush\b_ficusc1s_f.p3d", ObjectCategory.Bush)]
    [InlineData(@"a3\rocks_f\sharp\sharpstone_02_lc.p3d", ObjectCategory.Rock)]
    [InlineData(@"a3\structures_f\households\house_small03\i_house_small_03_v1_f.p3d", ObjectCategory.Building)]
    public void Classifies_by_path(string path, ObjectCategory expected) => Assert.Equal(expected, ModelLibrary.Classify(path));

    [Fact]
    public void Paths_compare_case_insensitively()
    {
        var lib = new ModelLibrary();
        int a = lib.GetOrAdd(@"A3\Plants_F\x.p3d");
        int b = lib.GetOrAdd(@"\a3/plants_f/x.p3d");
        Assert.Equal(a, b);
        Assert.Equal(1, lib.Count);
    }
}

/// <summary>Runs on the owner's Meravos terrain when it is on this machine; passes trivially elsewhere.</summary>
public class MeravosIntegrationTests
{
    private static readonly string Wrp = Environment.GetEnvironmentVariable("DTS_TEST_WRP")
        ?? @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";

    [Fact]
    public void Meravos_wrp_loads_with_known_figures()
    {
        if (!File.Exists(Wrp))
            Assert.Skip("Meravos.wrp is not on this machine.");

        var world = WrpImporter.Load(Wrp);
        Assert.Equal("8WVR", world.SourceFormat);
        Assert.Equal(10240f, world.SizeMeters, 1);
        Assert.Equal(2048, world.Heights.SamplesX);
        Assert.Equal(5f, world.Heights.CellSize, 3);
        Assert.Equal(0, world.Surfaces!.CellsWithoutMaterial());
        Assert.True(world.Objects.Count > 100_000);
    }
}
