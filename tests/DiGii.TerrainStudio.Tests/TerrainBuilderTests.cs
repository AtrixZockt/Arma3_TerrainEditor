using DiGii.TerrainStudio.Editing;
using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Writes Terrain Builder's ALB1 files the way <see cref="AlbFile"/> reads them, for synthetic projects.</summary>
internal sealed class AlbWriter
{
    private readonly Dictionary<string, ushort> tags = new();
    private readonly Dictionary<string, ushort> classes = new();

    private ushort Tag(string name) => tags.TryGetValue(name, out var id) ? id : tags[name] = (ushort)(tags.Count + 1);
    private ushort Class(string name) => classes.TryGetValue(name, out var id) ? id : classes[name] = (ushort)(classes.Count + 1);

    private byte[] Entry(string tag, AlbType type, Action<BinaryWriter> value)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write((short)Tag(tag));
        w.Write((byte)type);
        value(w);
        return ms.ToArray();
    }

    private static void Text(BinaryWriter w, string s)
    {
        var b = Encoding.Latin1.GetBytes(s);
        w.Write((ushort)b.Length);
        w.Write(b);
    }

    public byte[] Str(string tag, string v) => Entry(tag, AlbType.String, w => Text(w, v));
    public byte[] Int(string tag, int v) => Entry(tag, AlbType.Int, w => w.Write(v));
    public byte[] Bool(string tag, bool v) => Entry(tag, AlbType.Bool, w => w.Write(v));
    public byte[] Dbl(string tag, double v) => Entry(tag, AlbType.Double, w => w.Write(v));
    public byte[] Doubles(string tag, params double[] v) => Entry(tag, AlbType.DoubleArray, w => { w.Write((byte)v.Length); foreach (var d in v) w.Write(d); });
    public byte[] List(string tag, params byte[][] entries) => Entry(tag, AlbType.List, w =>
    {
        w.Write(entries.Sum(e => e.Length) + 4);
        w.Write(entries.Length);
        foreach (var e in entries) w.Write(e);
    });
    public byte[] Pair(string tag, byte[] key, byte[] data) => Entry(tag, AlbType.Pair, w => { w.Write(key); w.Write(data); });
    public byte[] Obj(string tag, string className, params byte[][] entries) => Entry(tag, AlbType.Object, w =>
    {
        w.Write(6 + entries.Sum(e => e.Length));
        w.Write((short)Class(className));
        w.Write(0);
        foreach (var e in entries) w.Write(e);
    });

    /// <summary>A layer's object quadtree: one parent node with one leaf holding the objects, grouped by template hash.</summary>
    public byte[] Tree(string tag, IReadOnlyList<TbLayerObject> objects) => Entry(tag, AlbType.List, w =>
    {
        w.Write(objects.Count + 4); // size - 4 == count marks a tree
        w.Write(objects.Count);
        w.Write((sbyte)16);
        for (int i = 0; i < 4; i++) w.Write(0.0); // area
        w.Write(0); // level
        w.Write(0); // colour
        w.Write((byte)1); // one leaf
        for (int i = 0; i < 4; i++) w.Write(0.0);
        w.Write(0);
        w.Write(objects.Count > 0 ? objects[0].TemplateHash : 0);
        var groups = objects.GroupBy(o => o.TemplateHash).ToList();
        w.Write(groups.Count);
        foreach (var g in groups)
        {
            w.Write(g.Count());
            w.Write(g.Key);
            foreach (var o in g)
            {
                w.Write(o.X); w.Write(o.Y);
                w.Write(o.Yaw); w.Write(o.Pitch); w.Write(o.Roll); w.Write(o.Scale); w.Write(o.RelativeElevation);
                w.Write(o.Id);
            }
        }
    });

    public byte[] File(params byte[][] entries)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("ALB1"));
        w.Write(new byte[15]);
        // Tags and classes must be known before the tables are written: the entries are built first.
        w.Write(tags.Count);
        foreach (var (name, id) in tags) { w.Write(id); Text(w, name); }
        w.Write(new byte[3]);
        w.Write(classes.Count);
        foreach (var (name, id) in classes) { w.Write(id); Text(w, name); }
        w.Write(new byte[6]);
        foreach (var e in entries) w.Write(e);
        return ms.ToArray();
    }
}

public class TerrainBuilderFormatTests
{
    [Fact]
    public void Template_hash_is_sdbm_of_the_name()
    {
        // Values from Terrain Builder's own libraries.
        Assert.Equal(1024586145, TemplateHash.Of("calvary_01_v1_f"));
        Assert.Equal(-768087694, TemplateHash.Of("powerline_02_pole_small_hook_f"));
        Assert.Equal(973329966, TemplateHash.Of("fishinggear_01_f"));
    }

    [Fact]
    public void Template_library_round_trips_as_Terrain_Builder_writes_it()
    {
        var lib = new TemplateLibrary { Name = "test & co", DefaultOutline = -1 };
        lib.Templates.Add(new ObjectTemplate
        {
            Name = "t_pinuss2s_f", File = @"a3\plants_f\tree\t_pinuss2s_f.p3d", Date = "Tue Mar 31 16:13:58 2026",
            Hash = TemplateHash.Of("t_pinuss2s_f"), XShift = -0f, ScaleRandMin = 0.8f, ScaleRandMax = 1.2f, AutoCenter = 1,
            BoundingMin = new Vector3(-5, -1, -5), BoundingMax = new Vector3(5, 14, 5), BoundingCenter = new Vector3(-2.27f, 6.9f, 0.045f),
        });
        lib.Templates.Add(new ObjectTemplate { Name = "no_bounds", File = @"a3\x.p3d", Placement = "slopelandcontact", AutoCenter = 0 });
        string text = TmlFile.Write(lib);
        Assert.Contains("<XShift>-0.000000</XShift>", text);
        Assert.Contains("\r\n", text);
        var back = TmlFile.Parse(System.Xml.Linq.XDocument.Parse(text));
        Assert.Equal(text, TmlFile.Write(back));
        Assert.Equal(lib.Templates[0], back.Templates[0]);
        Assert.Null(back.Templates[1].BoundingMin);
        Assert.Equal("slopelandcontact", back.Templates[1].Placement);
    }

    [Fact]
    public void Alb_reader_reads_values_objects_pairs_and_the_object_tree()
    {
        var a = new AlbWriter();
        var objects = new List<TbLayerObject>
        {
            new(111, 200010.5, 20.25, 45, 359.5f, 1.5f, 0.9f, 0.25f, 0),
            new(111, 200011.5, 21.25, 90, 0, 0, 1, 0, 1),
            new(222, 200012.5, 22.25, 180, 0, 0, 1.1f, -0.5f, 2),
        };
        var entries = new[]
        {
            a.Str("mname", "Layer one"),
            a.Int("mlayerVersion", 4),
            a.Bool("mbVisible", false),
            a.Obj("thing", "CThing", a.Dbl("x", 1.5), a.Doubles("mpos", 1, 2, 3, 4)),
            a.List("map", a.Pair("pair", a.Str("key", "k"), a.Obj("data", "SData", a.Int("v", 7)))),
            a.Tree("tree", objects),
        };
        var alb = AlbFile.Parse(a.File(entries));
        Assert.Equal("Layer one", alb.Root.String("mname"));
        Assert.False(alb.Root.Bool("mbVisible"));
        Assert.Equal("CThing", alb.Root["thing"]!.Class);
        Assert.Equal(1.5, alb.Root["thing"]!.Double("x"));
        Assert.Equal([1.0, 2, 3, 4], alb.Root["thing"]!.Doubles("mpos")!);
        Assert.Equal(7, alb.Root["map"]!.All("pair").Single()["data"]!.Int("v"));
        Assert.Equal(objects.OrderBy(o => o.Id), alb.Objects.OrderBy(o => o.Id));
    }

    [Fact]
    public void Raster_reader_puts_tiles_in_place_and_rows_south_first()
    {
        using var temp = new TempFolder();
        var path = temp.File("x_007.v4d");
        // 8 x 8 heights in four 4 x 4 tiles; value = 100 * fileRow + column, file rows north to south.
        V4dWriter.WriteHeights(path, 8, 4, (col, fileRow) => 100 * fileRow + col);
        var (info, h) = V4dRaster.ReadHeights(path);
        Assert.Equal((8, 8, 2, 2), (info.Width, info.Height, info.TilesX, info.TilesZ));
        Assert.Equal(700 + 0, h[0]);            // south-west = last file row
        Assert.Equal(700 + 7, h[7]);            // south-east
        Assert.Equal(0 + 5, h[7 * 8 + 5]);      // north row
        Assert.Equal(300 + 6, h[4 * 8 + 6]);    // inside tile 1 (north-east) / 3 boundary
    }

    [Fact]
    public void Surface_height_uses_Arma_triangles()
    {
        // One cell with corners 0 (SW), 0 (SE), 0 (NW), 4 (NE): bilinear and triangles differ inside.
        var hf = new HeightField(2, 2, 10, [0, 0, 0, 4]);
        Assert.Equal(0, hf.SurfaceHeight(3, 3), 4);          // south-west triangle is flat
        Assert.Equal(4 * 0.4f, hf.SurfaceHeight(7, 7), 4);    // north-east triangle: 4 - 4 * (0.3 + 0.3)
        Assert.Equal(4 * 0.49f, hf.Sample(7, 7), 4);          // bilinear for comparison
    }

    [Fact]
    public void Upright_object_puts_its_centre_where_Terrain_Builder_does()
    {
        var flat = new HeightField(4, 4, 10, Enumerable.Repeat(10f, 16).ToArray());
        var c = new Vector3(1, 2, 3);
        var t = TbPlacement.ToTransform(15, 15, yaw: 90, pitch: 0, roll: 0, scale: 2, relativeHeight: 0.5, c, flat);
        // Heading 90: the model's forward points east, its side south.
        Assert.Equal(new Vector3(15 + 6, 10 + 0.5f + 4, 15 - 2), new Vector3(t.M41, t.M42, t.M43));
        Assert.Equal(new Vector3(0, 0, -2), new Vector3(t.M11, t.M12, t.M13), new VectorComparer(1e-5f));
        Assert.Equal(new Vector3(2, 0, 0), new Vector3(t.M31, t.M32, t.M33), new VectorComparer(1e-5f));
    }

    [Fact]
    public void Tilted_object_pivots_on_its_axis_and_stands_on_the_ground_below_its_zero()
    {
        var slope = new HeightField(16, 16, 10, Enumerable.Range(0, 256).Select(i => 0.2f * (i % 16) * 10).ToArray()); // h = 0.2 x
        var c = new Vector3(0.6f, 7, -0.3f);
        double x = 70, z = 70, scale = 1.1, rel = 0.25;
        var t = TbPlacement.ToTransform(x, z, yaw: 30, pitch: 4, roll: -6, scale, rel, c, slope);
        var (side, up, forward) = TbPlacement.Axes(30, 4, -6);
        var origin = new Vector3(t.M41, t.M42, t.M43);
        var zero = origin - (c.X * side + c.Y * up + c.Z * forward) * (float)scale;
        Assert.Equal(slope.SurfaceHeight(zero.X, zero.Z) + rel, zero.Y, 3);
        var pivot = zero + up * c.Y * (float)scale;
        Assert.Equal(x, pivot.X, 3);
        Assert.Equal(z, pivot.Z, 3);
        Assert.Equal(1.0, up.Length(), 5);
        Assert.Equal(0, Vector3.Dot(up, forward), 5);
    }

    private sealed class VectorComparer(float tolerance) : IEqualityComparer<Vector3>
    {
        public bool Equals(Vector3 a, Vector3 b) => Vector3.Distance(a, b) <= tolerance;
        public int GetHashCode(Vector3 v) => 0;
    }
}

internal static class V4dWriter
{
    public static void WriteHeights(string path, int size, int tile, Func<int, int, float> valueAt)
    {
        using var fs = File.Create(path);
        var w = new BinaryWriter(fs);
        int tiles = (size + tile - 1) / tile;
        int[] header = [2, 0, -100, 60, 0, 60, 1, 2, tile, tiles, tiles, size, size, 0, 0, 0, 0, 0, 0, 0, 0];
        foreach (var v in header) w.Write(v);
        for (int index = 0; index < tiles * tiles; index++)
        {
            var raw = new float[tile * tile];
            int ox = index % tiles * tile, oy = index / tiles * tile;
            for (int y = 0; y < tile; y++)
                for (int x = 0; x < tile; x++)
                    raw[y * tile + x] = ox + x < size && oy + y < size ? valueAt(ox + x, oy + y) : 0;
            var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(raw.AsSpan()).ToArray();
            var packed = new MemoryStream();
            using (var z = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true)) z.Write(bytes);
            w.Write(index);
            w.Write(bytes.Length);
            w.Write(3);
            w.Write((int)packed.Length);
            w.Write(packed.ToArray());
        }
    }
}

public class TerrainBuilderImportTests
{
    /// <summary>
    /// A complete small Terrain Builder project: 8 x 8 heights at 10 m, two libraries (the first one wins
    /// for a name both hold), one layer with a known object and one whose template no library has.
    /// </summary>
    internal static string MakeProject(TempFolder temp, out int unknownHash)
    {
        var folder = temp.File("Synth");
        Directory.CreateDirectory(Path.Combine(folder, "TemplateLibs"));
        Directory.CreateDirectory(Path.Combine(folder, "synth.Layers"));

        var first = new TemplateLibrary { Name = "first" };
        first.Templates.Add(new ObjectTemplate { Name = "box_a", File = @"a3\test\box_a.p3d", Hash = TemplateHash.Of("box_a"), AutoCenter = 1, BoundingCenter = new Vector3(0.5f, 1, 0.25f) });
        TmlFile.Save(first, Path.Combine(folder, "TemplateLibs", "first.tml"));
        var second = new TemplateLibrary { Name = "second" };
        second.Templates.Add(new ObjectTemplate { Name = "box_a", File = @"a3\test\other.p3d", Hash = TemplateHash.Of("box_a"), AutoCenter = 0, BoundingCenter = new Vector3(-999) });
        TmlFile.Save(second, Path.Combine(folder, "TemplateLibs", "second.tml"));

        // Heights h = column + 10 * row-from-south; the file holds rows north to south.
        V4dWriter.WriteHeights(Path.Combine(folder, "Synth_003.v4d"), 8, 8, (col, fileRow) => col + 10 * (7 - fileRow));

        var a = new AlbWriter();
        var entries = new[]
        {
            a.Int("Version", 21),
            a.Str("mname", "synth"),
            a.List("libs", a.Str("item", @"TemplateLibs\first.tml"), a.Str("item", @"TemplateLibs\second.tml"), a.Str("item", @"TemplateLibs\gone.tml")),
            a.Obj("objManager", "CVisitor4ObjectManager",
                a.Int("mlTotalObjectCount", 2),
                a.Obj("mapFrame", "CMapFrame",
                    a.Int("mselected", 0),
                    a.List("mframe",
                        a.Obj("item", "SMapFrame",
                            a.Str("name", "Synth"),
                            a.Int("size", 8),
                            a.Str("cacheterrain", "Synth-heightfield"),
                            a.Obj("config", "SMapFrameConfiguration",
                                a.Str("wrpdirexport", @"p:\z\test\addons\synth"),
                                a.Int("gridX", 20),
                                a.Int("texcell", 512),
                                a.Int("texoverlap", 16),
                                a.Int("imageryResolution", 1)),
                            a.Doubles("mpos", 200000, 0, 200080, 80)))),
                a.List("mobjectsDelta", a.Pair("pair", a.Str("key", @"a3\test\box_a.p3d"), a.Obj("data", "SObjectCenterDelta", a.Dbl("x", 0.5), a.Dbl("z", 0.25))))),
            a.Obj("world", "CWorld",
                a.Obj("mcontents", "CWorldContentManager",
                    a.List("mcontents",
                        a.Pair("pair", a.Int("key", 3), a.Obj("data", "CWorldContent",
                            a.Str("name", "Synth-heightfield"), a.Str("filename", ""), a.Bool("locked", true), a.Int("type", 0), a.Int("mid", 3)))))),
        };
        File.WriteAllBytes(Path.Combine(folder, "synth.tv4p"), a.File(entries));

        unknownHash = TemplateHash.Of("not_in_any_library");
        var l = new AlbWriter();
        var layer = new[]
        {
            l.Str("mname", "houses"),
            l.Int("mlayerVersion", 4),
            l.Int("mnPriority", 3),
            l.Bool("mbVisible", false),
            l.Bool("mbLocked", true),
            l.Tree("tree", [
                new TbLayerObject(TemplateHash.Of("box_a"), 200040, 40, 0, 0, 0, 1, 0, 0),
                new TbLayerObject(unknownHash, 200030, 30, 0, 0, 0, 1, 0, 1)]),
        };
        File.WriteAllBytes(Path.Combine(folder, "synth.Layers", "houses.tv4l"), l.File(layer));
        return Path.Combine(folder, "synth.tv4p");
    }

    [Fact]
    public void Imports_a_synthetic_project_completely()
    {
        using var temp = new TempFolder();
        var tv4p = MakeProject(temp, out _);
        var (world, report) = TbProjectImporter.Import(tv4p, drive: null);

        Assert.Equal("Synth", world.Name);
        Assert.Equal(8, world.Mapframe.GridSize);
        Assert.Equal(10, world.Mapframe.CellSize);
        Assert.Equal(4, world.Mapframe.LandRange); // 80 m / 20 m texture layer
        Assert.Equal(200000, world.Mapframe.Easting);
        Assert.Contains("Synth_003.v4d", report.HeightSource);
        Assert.Equal(0 + 10 * 7, world.Heights[0, 7]); // north-west: column 0, row 7 from south

        Assert.Equal(2, world.Libraries.Count); // gone.tml is reported, not fatal
        Assert.Contains(report.Log, l => l.Contains("gone.tml"));
        var layer = Assert.Single(world.Layers);
        Assert.Equal(("houses", false, true, 3), (layer.Name, layer.Visible, layer.Locked, layer.Priority));

        Assert.Equal(1, report.UnknownObjects);
        var o = Assert.Single(world.Objects);
        Assert.Equal(@"a3\test\box_a.p3d", world.Models[o.ModelIndex].Path); // the first library wins
        // Centre (0.5, 1, 0.25) over the ground at (40, 40): grid (4, 4) = 4 + 40.
        Assert.Equal(new Vector3(40.5f, 44 + 1, 40.25f), o.Position);
        Assert.True(o.Id > 0);
        Assert.Null(report.ExportedWrp);
    }

    [Fact]
    public void Project_keeps_layers_and_libraries_and_format_1_still_opens()
    {
        using var temp = new TempFolder();
        var tv4p = MakeProject(temp, out _);
        var (world, _) = TbProjectImporter.Import(tv4p, drive: null);
        world.Layers.Add(new ObjectLayer("extra"));
        world.Objects.Add(new WorldObject(99, world.Objects[0].ModelIndex, Matrix4x4.CreateTranslation(10, 20, 30), 1));

        var path = temp.File("synth.dtsproj");
        ProjectFile.Save(path, world, null);
        var (back, _) = ProjectFile.Load(path);
        Assert.Equal(["houses", "extra"], back.Layers.Select(l => l.Name));
        Assert.False(back.Layers[0].Visible);
        Assert.True(back.Layers[0].Locked);
        Assert.Equal([0, 1], back.Objects.Select(o => o.Layer));
        Assert.Equal(["first", "second"], back.Libraries.Select(l => l.Name));

        // A library file that is gone comes from the copy in the project.
        File.Delete(Path.Combine(Path.GetDirectoryName(tv4p)!, "TemplateLibs", "first.tml"));
        (back, _) = ProjectFile.Load(path);
        Assert.Equal("box_a", back.Libraries[0].Templates.Single().Name);

        // Format 1: no layers, no libraries, no layer column.
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DROP TABLE layers; DROP TABLE libraries; ALTER TABLE objects DROP COLUMN layer; PRAGMA user_version = 1;";
            cmd.ExecuteNonQuery();
        }
        (back, _) = ProjectFile.Load(path);
        Assert.Equal(ObjectLayer.DefaultName, Assert.Single(back.Layers).Name);
        Assert.All(back.Objects, o => Assert.Equal(0, o.Layer));
        Assert.Equal(2, back.Objects.Count);
    }

    [Fact]
    public void Hidden_layers_cannot_be_picked()
    {
        var world = new TerrainWorld("t", new HeightField(4, 4, 10, new float[16]));
        int model = world.Models.GetOrAdd(@"a3\x.p3d");
        world.Layers.Add(new ObjectLayer("second"));
        world.Objects.Add(new WorldObject(1, model, Matrix4x4.CreateTranslation(10, 0, 10), 1));
        var hit = ObjectPicker.Pick(world, new Vector3(10, 10, 10), -Vector3.UnitY, 100);
        Assert.NotNull(hit);
        world.Layers[1].Visible = false;
        Assert.Null(ObjectPicker.Pick(world, new Vector3(10, 10, 10), -Vector3.UnitY, 100));
    }
}

/// <summary>Checks on the user's own Terrain Builder project; skipped where it is not on the machine. Read only.</summary>
public class MeravosTerrainBuilderTests
{
    private const string Project = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos";
    private const string Tv4p = Project + @"\meravos.tv4p";
    private const string Wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";

    private static void Need(params string[] files)
    {
        foreach (var f in files)
            if (!File.Exists(f)) Assert.Skip(f + " is not on this machine.");
    }

    /// <summary>
    /// The inspector's Z and angles are Terrain Builder's: every object of the user's Chora export, found in the
    /// imported project at the same place, shows the height and heading Terrain Builder wrote for it.
    /// </summary>
    [Fact]
    public void Inspector_values_match_the_Terrain_Builder_object_export()
    {
        string export = OwnTerrain.Export(@"Chora\relative_chora_export.txt");
        Need(Tv4p, Wrp, export);
        var loaded = TerrainLoader.ImportTerrainBuilder(Tv4p, @"E:\PDrive");
        var world = loaded.World;
        // Objects by where Terrain Builder puts them (the middle of the box, easting added).
        var byPlace = new Dictionary<(long, long), List<int>>();
        for (int k = 0; k < world.Objects.Count; k++)
        {
            var p = world.Objects[k].Position;
            var key = ((long)Math.Round((p.X + world.Mapframe.Easting) * 10), (long)Math.Round(p.Z * 10));
            if (!byPlace.TryGetValue(key, out var list)) byPlace[key] = list = new();
            list.Add(k);
        }
        int rows = 0, found = 0, heightOk = 0, headingOk = 0, tiltOk = 0;
        var worst = new List<string>();
        foreach (var line in File.ReadLines(export))
        {
            var f = line.Split(';');
            if (f.Length < 8) continue;
            rows++;
            string name = f[0].Trim('"');
            double x = double.Parse(f[1], CultureInfo.InvariantCulture), y = double.Parse(f[2], CultureInfo.InvariantCulture);
            double heading = double.Parse(f[3], CultureInfo.InvariantCulture), pitch = double.Parse(f[4], CultureInfo.InvariantCulture);
            double roll = double.Parse(f[5], CultureInfo.InvariantCulture), height = double.Parse(f[7], CultureInfo.InvariantCulture);
            if (!byPlace.TryGetValue(((long)Math.Round(x * 10), (long)Math.Round(y * 10)), out var candidates)) continue;
            int k = candidates.FirstOrDefault(c => string.Equals(world.Models[world.Objects[c].ModelIndex].Name, name, StringComparison.OrdinalIgnoreCase), -1);
            if (k < 0) continue;
            found++;
            var t = world.Objects[k].Transform;
            var center = world.Models[world.Objects[k].ModelIndex].Center ?? Vector3.Zero;
            var a = ObjectRotation.Angles(t);
            double dh = Math.Abs(Placement.HeightAboveGround(t, center, world.Heights) - height);
            double dHeading = Math.Abs(((a.Heading - heading) % 360 + 540) % 360 - 180);
            double dTilt = Math.Max(Math.Abs(((a.Pitch - pitch) % 360 + 540) % 360 - 180), Math.Abs(((a.Roll - roll) % 360 + 540) % 360 - 180));
            if (dh <= 0.02) heightOk++;
            else if (worst.Count < 8) worst.Add($"{name} at {x:0.0} {y:0.0}: Z {Placement.HeightAboveGround(t, center, world.Heights):0.000} here, {height:0.000} in the export (pitch {pitch:0.0}, roll {roll:0.0})");
            if (dHeading <= 0.05) headingOk++;
            if (dTilt <= 0.05) tiltOk++;
        }
        string stats = $"{rows} rows, {found} found, height within 2 cm {heightOk}, heading within 0.05° {headingOk}, pitch and roll {tiltOk}";
        Assert.True(found > rows * 0.9, stats);
        Assert.True(heightOk >= found * 0.99, stats + "\n" + string.Join("\n", worst));
        Assert.True(headingOk >= found * 0.99, stats);
        Assert.True(tiltOk >= found * 0.99, stats);
    }

    [Fact]
    public void Template_libraries_save_byte_for_byte()
    {
        Need(Tv4p);
        var files = Directory.GetFiles(Path.Combine(Project, "TemplateLibs"), "*.tml");
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            var original = File.ReadAllBytes(f);
            var written = new UTF8Encoding(false).GetBytes(TmlFile.Write(TmlFile.Load(f)));
            Assert.True(original.AsSpan().SequenceEqual(written), Path.GetFileName(f) + " differs after a round trip");
        }
    }

    [Fact]
    public void Project_heightfield_is_the_exported_terrain()
    {
        Need(Tv4p, Wrp);
        var project = TbProject.Read(Tv4p);
        var file = project.ContentFile(project.HeightfieldContent!);
        Assert.NotNull(file);
        var (info, heights) = V4dRaster.ReadHeights(file!);
        var wrp = WrpImporter.Load(Wrp);
        Assert.Equal(wrp.Heights.SamplesX, info.Width);
        // The WRP on the drive may be one the owner exported from Terrain Studio, with the ground levelled under a few new roads.
        int differ = 0;
        for (int i = 0; i < heights.Length; i++) if (wrp.Heights.Heights[i] != heights[i]) differ++;
        TestContext.Current.TestOutputHelper?.WriteLine($"{differ} of {heights.Length} heights differ");
        Assert.True(differ < heights.Length * 0.005, $"{differ} of {heights.Length} heights differ");
    }

    [Fact]
    public void Import_places_every_object_where_Terrain_Builder_exported_it()
    {
        Need(Tv4p, Wrp);
        var drive = new ProjectDrive(@"E:\PDrive");
        var (world, report) = TbProjectImporter.Import(Tv4p, drive);
        Assert.Equal(38, world.Layers.Count);
        Assert.Equal(204_311, world.Objects.Count);
        Assert.Equal(0, report.UnknownObjects);
        Assert.Equal(13, world.Libraries.Count);
        // Also while P: is mounted: the addon counts as lying on the drive in use (its roads.shp was lost before).
        Assert.Equal(@"z\arm\addons\Meravos", world.AddonPath, ignoreCase: true);
        // The WRP on the drive may by now be one the owner exported from Terrain Studio, with some objects moved:
        // those keep Terrain Builder's places (checked below), all others take the WRP's.
        Assert.InRange(report.FromWrp, world.Objects.Count * 0.99, world.Objects.Count);
        TestContext.Current.TestOutputHelper?.WriteLine($"{report.FromWrp} from the WRP, {report.WrpUnmatched} of the WRP unmatched");
        Assert.Equal(world.Objects.Count, world.Objects.Select(o => o.Id).Distinct().Count());

        // The formula alone, in the same order: upright objects exact, nearly all within a centimetre.
        var (formula, _) = TbProjectImporter.Import(Tv4p, drive, useExportedWrp: false);
        Assert.Equal(world.Objects.Count, formula.Objects.Count);
        int upright = 0, uprightClose = 0, close = 0;
        for (int i = 0; i < world.Objects.Count; i++)
        {
            float d = Vector3.Distance(world.Objects[i].Position, formula.Objects[i].Position);
            if (d <= 0.01f) close++;
            var t = world.Objects[i].Transform;
            if (t.M22 / new Vector3(t.M21, t.M22, t.M23).Length() > 0.99999f)
            {
                upright++;
                if (d <= 0.011f) uprightClose++;
            }
        }
        // All of them, but for a few that went up or down with the ground in the owner's own export.
        Assert.InRange(upright - uprightClose, 0, upright * 0.002);
        Assert.True(close >= world.Objects.Count * 0.95, $"{close} of {world.Objects.Count} within 1 cm");
    }
}
