using System.Numerics;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Models put together from other models.</summary>
public class PartTests
{
    private static ProjectDrive Drive(TempFolder t, params (string Path, byte[] Data)[] files)
    {
        var drive = new ProjectDrive(t.File("P"));
        foreach (var (path, data) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(drive.Resolve(path))!);
            File.WriteAllBytes(drive.Resolve(path), data);
        }
        return drive;
    }

    private static void Near(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 0.001f, $"{actual} is not {expected}");

    [Fact]
    public void Parts_stand_where_the_model_marks_them()
    {
        using var t = new TempFolder();
        var drive = Drive(t,
            (@"my\house.p3d", Box(10, 6, 10, @"my\wall_co.paa", "", [],
            [
                (@"\my\wing.001", new(20, 1, 0), Vector3.UnitY, Vector3.UnitX), // turned: its front looks along +X
                (@"\my\column.001", new(-8, 0, 3), Vector3.UnitY, Vector3.UnitZ),
                (@"\my\column.002", new(-8, 0, 6), Vector3.UnitY, Vector3.UnitZ),
                (@"\my\gone.001", new(0, 0, 0), Vector3.UnitY, Vector3.UnitZ),
                (@"\a3\data_f\volumelight.001", new(0, 0, 0), Vector3.UnitY, Vector3.UnitZ),
            ])),
            (@"my\wing.p3d", Box(2, 4, 8, @"my\wall_co.paa", "", [], [(@"my\lamp.p3d", new(0, 4, 4), Vector3.UnitY, Vector3.UnitZ)])),
            (@"my\lamp.p3d", Box(1, 1, 1, @"my\lamp_co.paa")),
            (@"my\column.p3d", Box(1, 5, 1, @"my\column_co.paa")));
        var mesh = new ModelAssetReader(drive).LoadMesh(@"my\house.p3d");

        var lod = Assert.Single(mesh.Lods);
        Assert.Equal([@"my\gone.p3d"], mesh.MissingParts); // the cone of light is not missed
        Assert.Equal(12 * 5, lod.Triangles); // house, wing, its lamp, two columns; no marks
        Assert.Equal([@"my\wall_co.paa", @"my\lamp_co.paa", @"my\column_co.paa"], lod.Sections.Select(s => s.Texture)); // what looks the same in one go
        Assert.Equal([72, 36, 72], lod.Sections.Select(s => s.IndexCount));
        Assert.Equal(lod.Indices.Length, lod.Sections[^1].FirstIndex + lod.Sections[^1].IndexCount);

        (Vector3 Min, Vector3 Max) Of(int section)
        {
            var s = lod.Sections[section];
            var p = lod.Indices.Skip(s.FirstIndex).Take(s.IndexCount).Select(i => lod.Vertices[i].Position).ToList();
            return (p.Aggregate(Vector3.Min), p.Aggregate(Vector3.Max));
        }
        Near(new(-5, 0, -5), Of(0).Min);
        Near(new(24, 6, 5), Of(0).Max); // the wing is 8 m long along X now, from 16 to 24
        Near(new(23.5f, 5, -0.5f), Of(1).Min); // the lamp at the wing's front, on its top
        Near(new(24.5f, 6, 0.5f), Of(1).Max);
        Near(new(-8.5f, 0, 2.5f), Of(2).Min);
        Near(new(-7.5f, 5, 6.5f), Of(2).Max);
        Assert.All(lod.Vertices, v => Assert.Equal(1, v.Normal.Length(), 3));
        Near(mesh.BoundsMax, new(24.5f, 6, 6.5f));
    }

    [Fact]
    public void A_model_that_is_a_part_of_itself_ends()
    {
        using var t = new TempFolder();
        var drive = Drive(t,
            (@"my\a.p3d", Box(1, 1, 1, "", "", [], [(@"my\b", new(2, 0, 0), Vector3.UnitY, Vector3.UnitZ)])),
            (@"my\b.p3d", Box(1, 1, 1, "", "", [], [(@"my\a", new(2, 0, 0), Vector3.UnitY, Vector3.UnitZ), (@"my\b", new(3, 0, 0), Vector3.UnitY, Vector3.UnitZ)])));
        var mesh = new ModelAssetReader(drive).LoadMesh(@"my\a.p3d");
        Assert.InRange(mesh.Lods[0].Triangles, 24, 12 * 8);
        Assert.Empty(mesh.MissingParts);
    }

    /// <summary>Marks as Bohemia's own sample models have them, in any order of corners.</summary>
    [Fact]
    public void The_right_angle_is_the_place_the_long_side_up_the_short_one_forward()
    {
        Vector3 a = new(0.52f, -0.16f, 2.22f), up = new(0.52f, 1.84f, 2.22f), front = new(1.21f, -0.16f, 2.94f);
        foreach (var (x, y, z) in new[] { (a, up, front), (up, front, a), (front, a, up), (front, up, a) })
        {
            var m = ModelAssetReader.Place(x, y, z)!.Value;
            Near(a, m.Translation);
            Near(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, m));
            Near(Vector3.Normalize(front - a), Vector3.TransformNormal(Vector3.UnitZ, m));
            Assert.Equal(1, m.GetDeterminant(), 3); // turned, neither mirrored nor scaled
        }
        Near(new(5, 6, 7), ModelAssetReader.Place(new(5, 6, 7), new(5, 8, 7), new(5, 6, 8))!.Value.Translation);
        Assert.True(ModelAssetReader.Place(new(0, 0, 0), new(0, 2, 0), new(0, 0, 1))!.Value.IsIdentity);
        Assert.Null(ModelAssetReader.Place(a, a, a));
        Assert.Null(ModelAssetReader.Place(new(0, 0, 0), new(1, 0, 0), new(2, 0, 0)));
    }

    [Theory]
    [InlineData(@"\ca\structures_e\proxy_buildingparts\house_a\a_villa_ep1_wingl", @"ca\structures_e\proxy_buildingparts\house_a\a_villa_ep1_wingl.p3d")]
    [InlineData(@"\my\chair.001", @"my\chair.p3d")]
    [InlineData(@"my\chair.p3d", @"my\chair.p3d")]
    [InlineData(@"\a3\props_f_jets\military\trolley\proxies\prop_bomb_04_f", @"a3\props_f_jets\military\trolley\proxies\prop_bomb_04_f.p3d")]
    [InlineData(@"\A3\Data_f\proxies\driver_mid01\Driver.001", null)]
    [InlineData(@"\a3\data_f\volumelightcar", null)]
    [InlineData(@"\A3\Data_f\proxies\muzzle_flash\mf_machineGun.001", null)]
    [InlineData(@"\a3\structures_f\mil\flags\flag_f", null)]
    [InlineData("weapon", null)]
    [InlineData("", null)]
    public void Parts_are_files_and_what_only_shows_in_use_is_left_out(string name, string? path) => Assert.Equal(path, ModelAssetReader.PartPath(name), ignoreCase: true);

    /// <summary>The villa of CUP Terrains the owner missed the walls of: its wings, columns and furniture are models of their own.</summary>
    [Fact]
    public void The_villa_has_its_wings()
    {
        const string villa = @"ca\structures_e\housea\a_villa\a_villa_ep1.p3d";
        var drive = new ProjectDrive(@"E:\PDrive");
        if (!drive.Exists(villa)) Assert.Skip("CUP Terrains is not on this drive.");
        var mesh = new ModelAssetReader(drive).LoadMesh(villa);
        Assert.Empty(mesh.MissingParts);
        Assert.Equal(6, mesh.Lods.Count);
        Assert.InRange(mesh.Lods[0].Triangles, 72_000, 73_000); // 18,000 of its own
        Assert.InRange(mesh.Lods[0].Sections.Length, 10, 25);
        // The size of the house without them, which has its far wings and its roof itself: no part sticks out. The box in the file is larger, it counts what is not drawn.
        Assert.True(Vector3.Distance(new(-20.860f, -8.213f, -21.044f), mesh.BoundsMin) < 0.01f && Vector3.Distance(new(20.849f, 9.046f, 21.021f), mesh.BoundsMax) < 0.01f, $"{mesh.BoundsMin} .. {mesh.BoundsMax}");
    }
}
