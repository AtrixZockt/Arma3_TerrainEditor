using System.Numerics;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Textures as the game reads them.</summary>
public class PaaWriterTests
{
    private static byte[] Hills(int size, Func<int, int, byte> alpha)
    {
        var p = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int i = (x + y * size) * 4;
                float v = MathF.Sin(x * 0.07f) * MathF.Cos(y * 0.05f);
                (p[i], p[i + 1], p[i + 2], p[i + 3]) = ((byte)(120 + 60 * v), (byte)(110 + 50 * v), (byte)(70 + 30 * v), alpha(x, y));
            }
        return p;
    }

    [Theory]
    [InlineData(64, false)]
    [InlineData(512, false)]
    [InlineData(512, true)]
    public void A_texture_reads_back_as_it_was_written(int size, bool alpha)
    {
        var from = Hills(size, (x, _) => (byte)(!alpha ? 255 : x < size / 3 ? 0 : x < size / 2 ? 128 : 255));
        var paa = PaaImage.Read(new MemoryStream(PaaWriter.Encode(from, size, alpha)));
        Assert.Equal((size, size, alpha ? PaaFormat.Dxt5 : PaaFormat.Dxt1), (paa.Width, paa.Height, paa.Format));
        Assert.Equal((int)Math.Log2(size) - 1, paa.Mips.Count); // down to 4 x 4
        for (int m = 0; m < 3; m++)
        {
            var back = BlockColours.Decode(paa.Mips[m], size >> m, size >> m, alpha ? BlockFormat.Bc3 : BlockFormat.Bc1);
            double error = 0;
            for (int i = 0; i < back.Length; i++) if (i % 4 != 3) error += Math.Pow(back[i] - from[((i / 4 % (size >> m)) * (1 << m) + i / 4 / (size >> m) * (1 << m) * size) * 4 + i % 4], 2);
            Assert.InRange(Math.Sqrt(error / (back.Length / 4 * 3)), 0, 4 + 3 * m);
        }
        if (!alpha) return;
        var top = BlockColours.Decode(paa.Mips[0], size, size, BlockFormat.Bc3);
        for (int x = 0; x < size; x++) Assert.InRange(top[x * 4 + 3], from[x * 4 + 3] - 2, from[x * 4 + 3] + 2);
    }

    [Fact]
    public void One_colour_stays_exactly_that_colour()
    {
        // The six colours of a mask tile must not run into each other.
        foreach (var (r, g, b, a) in new (byte, byte, byte, byte)[] { (0, 0, 0, 255), (255, 0, 0, 255), (0, 255, 0, 255), (0, 0, 255, 255), (0, 0, 255, 128), (0, 0, 255, 0) })
        {
            var p = new byte[64 * 64 * 4];
            for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 1], p[i + 2], p[i + 3]) = (r, g, b, a);
            var paa = PaaImage.Read(new MemoryStream(PaaWriter.Encode(p, 64, alpha: true)));
            Assert.Equal(p, BlockColours.Decode(paa.Mips[0], 64, 64, BlockFormat.Bc3));
        }
    }
}

/// <summary>Generating the layers of a small terrain: 1,280 m, 3 x 3 tiles, ground cells of 40 m.</summary>
public class LayerWriterTests
{
    private const string Addon = @"z\t\addons\yard";
    private static readonly IReadOnlyList<Vector3?> Colours = [new(0.2f, 0.3f, 0.1f), new(0.5f, 0.35f, 0.2f), new(0.5f, 0.5f, 0.5f), new(0.8f, 0.7f, 0.4f), new(0.1f, 0.2f, 0.1f), new(0.6f, 0.6f, 0.5f), new(0.3f, 0.2f, 0.1f), new(0.7f, 0.6f, 0.2f)];

    internal static TerrainWorld World(TempFolder t, Func<int, int, byte>? lies = null)
    {
        var heights = new float[128 * 128];
        Array.Fill(heights, 5f);
        var world = new TerrainWorld("yard", new HeightField(128, 128, 10, heights)) { AddonPath = Addon, Mapframe = new Mapframe { GridSize = 128, CellSize = 10, LandRange = 32 } };
        var pixels = new byte[1280 * 1280];
        for (int y = 0; y < 1280; y++) for (int x = 0; x < 1280; x++) pixels[x + y * 1280] = lies?.Invoke(x, y) ?? 0;
        world.Mask = new SurfaceMask(1280, 1, world.Mapframe.Tiles, Enumerable.Range(0, 8).Select(k => new GroundSurface("s" + k, null, $@"a3\map_data\gdt_{k}_co.paa", (byte)(k * 20), 0, 0)), pixels);
        world.Mask.Count();
        return world;
    }

    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private static byte[] Pixels(string file) => PngReader.ReadRgba(new MemoryStream(File.ReadAllBytes(file))).Rgba;
    private static string Folder(TempFolder t) => t.File(@"P\z\t\addons\yard\data\layers");
    private static LayerPlan Plan(TerrainWorld w, TempFolder t, string? folder = null) =>
        LayerWriter.Plan(w, w.Mask!.Copy(), new ProjectDrive(t.File("P")), folder ?? Folder(t), new LayerOptions { Colours = Colours, BackupFolder = t.File("backups") }, cancel: Stop);

    /// <summary>What the editor does after it wrote the terrain's own tiles.</summary>
    private static LayerReport Write(TerrainWorld w, LayerPlan plan)
    {
        var r = LayerWriter.Write(plan, cancel: Stop);
        plan.Written(r);
        w.Mask!.ShowAs(plan.Shown);
        w.Mask.FromTiles = false;
        w.Surfaces = plan.Grid;
        w.LayersFolder = plan.Folder;
        w.Satellite ??= SatelliteTileScanner.Scan(plan.Folder);
        return r;
    }

    private static void Paint(TerrainWorld w, byte surface, Vector2 from, Vector2 to, float radius = 15, SurfaceTool tool = SurfaceTool.Paint)
    {
        var s = new SurfaceStroke(w, w.Mask!, new SurfaceBrush { Tool = tool, Surface = surface, Radius = radius, SoftEdge = 0 });
        s.Begin(from);
        s.Move(to);
        Assert.NotNull(s.Finish());
    }

    private static byte[] ReadBack(TerrainWorld w, TempFolder t)
    {
        var again = new TerrainWorld("yard", w.Heights) { AddonPath = Addon, LayersFolder = Folder(t), Satellite = SatelliteTileScanner.Scan(Folder(t)) };
        var mask = SurfaceMaskReader.Read(again, new ProjectDrive(t.File("P")), []);
        Assert.NotNull(mask);
        Assert.Equal(1280, mask.Size);
        return mask.Pixels;
    }

    /// <summary>Every ground cell names a file that is there and has all surfaces of the cell.</summary>
    private static void CellsHold(TerrainWorld w, TempFolder t)
    {
        var g = w.Surfaces!;
        Assert.Equal((32, 32, 40f), (g.CellsX, g.CellsZ, g.CellSize));
        for (int j = 0; j < 32; j++)
            for (int i = 0; i < 32; i++)
            {
                var name = g.MaterialNames[g.MaterialIndex[i + j * 32]];
                Assert.StartsWith(Addon + @"\data\layers\P_", name);
                Assert.True(File.Exists(Path.Combine(t.File("P"), name)), name);
                var has = name[(name.LastIndexOf('\\') + 11)..^6].Split('_').Where(p => p != "N").Select(p => int.Parse(p[1..])).ToHashSet();
                for (int y = (31 - j) * 40; y < (32 - j) * 40; y += 3) for (int x = i * 40; x < (i + 1) * 40; x += 3) Assert.Contains(w.Mask![x, y], has);
            }
    }

    [Fact]
    public void A_new_terrain_gets_all_its_tiles_and_they_read_back_as_the_ground()
    {
        using var t = new TempFolder();
        // Six surfaces in every tile, so all six colours of a mask are used.
        var w = World(t, (x, y) => (byte)((x / 90 + y / 70) % 6));
        var plan = Plan(w, t);
        Assert.True(plan.MakesSatellite);
        Assert.Equal((9, 9), (plan.MaskTiles, plan.SatelliteTiles));
        Assert.False(Directory.Exists(Folder(t))); // a plan writes nothing
        var r = Write(w, plan);
        Assert.Null(r.Backup);
        Assert.Contains(r.Notes, n => n.Contains("no satellite picture"));
        Assert.Equal(9 * 4 + r.Materials, Directory.GetFiles(Folder(t)).Length);
        Assert.Equal(w.Mask!.Pixels, ReadBack(w, t));
        CellsHold(w, t);
        Assert.Equal((3, 3, 480f), (w.Satellite!.Columns, w.Satellite.Rows, w.Satellite.TileStep));

        // The mask survives the compression of the game's own texture too.
        foreach (var f in Directory.GetFiles(Folder(t), "M_*.png")) File.Delete(f);
        var compressed = ReadBack(w, t);
        Assert.InRange(compressed.Zip(w.Mask.Pixels).Count(p => p.First != p.Second), 0, 1280 * 1280 / 100);
    }

    [Fact]
    public void Only_what_was_painted_is_written_and_the_old_files_are_kept()
    {
        using var t = new TempFolder();
        var w = World(t, (x, _) => (byte)(x < 640 ? 0 : 1));
        Write(w, Plan(w, t));
        var before = Directory.GetFiles(Folder(t)).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        Assert.True(Plan(w, t).Nothing);
        Assert.Same(w.Surfaces, Plan(w, t).Grid);

        // Far from every border: one tile, x 480 to 960 and the southern row.
        Paint(w, 3, new(700, 150), new(760, 150));
        var plan = Plan(w, t);
        Assert.Equal((1, 1), (plan.MaskTiles, plan.SatelliteTiles));
        var r = Write(w, plan);
        Assert.Equal(w.Mask!.Pixels, ReadBack(w, t));
        CellsHold(w, t);
        Assert.Equal(before["M_001_002_lca.png"], File.ReadAllBytes(Path.Combine(r.Backup!, "M_001_002_lca.png")));
        foreach (var (name, was) in before.Where(b => !b.Key.Contains("001_002") && !b.Key.StartsWith("P_001-002"))) Assert.Equal(was, File.ReadAllBytes(Path.Combine(Folder(t), name)));
        Assert.True(Plan(w, t).Nothing);

        // The satellite picture has the sand's colour there now, and is as before beside it.
        var now = Pixels(Path.Combine(Folder(t), "S_001_002_lco.png"));
        var (_, _, old) = PngReader.ReadRgba(new MemoryStream(before["S_001_002_lco.png"]));
        int At(int x, int z) => (x - 480 + 16 + (1280 - z - 960 + 16) * 512) * 4;
        Assert.InRange(now[At(730, 150)], 150, 255);
        Assert.InRange(old[At(730, 150)], 90, 160);
        Assert.Equal(old[At(900, 150)], now[At(900, 150)]);
        Assert.Equal((3, 3, 1), (w.Mask[730, 1130], w.Mask.Shown(730, 1130), w.Mask.Imported(730, 1130)));

        // Taken back again: the tile follows, in its picture too.
        Paint(w, 0, new(690, 150), new(770, 150), 30, SurfaceTool.Restore);
        var back = Plan(w, t);
        Assert.Equal((1, 1), (back.MaskTiles, back.SatelliteTiles));
        Write(w, back);
        Assert.Equal(w.Mask.Pixels, ReadBack(w, t));
        now = Pixels(Path.Combine(Folder(t), "S_001_002_lco.png"));
        Assert.InRange(now[At(730, 150)], 90, 160);
        Assert.True(Plan(w, t).Nothing);
    }

    [Fact]
    public void Paint_at_a_corner_reaches_every_tile_that_shows_it()
    {
        using var t = new TempFolder();
        var w = World(t);
        Write(w, Plan(w, t));
        Paint(w, 2, new(480, 800), new(481, 800), 5); // where four tiles meet
        var plan = Plan(w, t);
        Assert.Equal((4, 4), (plan.MaskTiles, plan.SatelliteTiles));
        Write(w, plan);
        Paint(w, 0, new(470, 800), new(490, 800), 20, SurfaceTool.Restore);
        Assert.Equal((4, 4), (Plan(w, t).MaskTiles, Plan(w, t).SatelliteTiles)); // the overlaps must not keep the old paint
        Write(w, Plan(w, t));
        Assert.True(Plan(w, t).Nothing);
        Assert.Equal(w.Mask!.Pixels, ReadBack(w, t));
    }

    [Fact]
    public void A_seventh_surface_gives_way_and_that_is_told()
    {
        using var t = new TempFolder();
        // Seven bands in the tiles of the first column, the seventh the narrowest.
        var w = World(t, (x, _) => (byte)(x >= 440 ? 0 : x >= 420 ? 6 : x / 70));
        var plan = Plan(w, t);
        Assert.Contains(plan.Notes, n => n.StartsWith("Tile 0, 0 holds more than 6") && n.Contains("s6"));
        Write(w, plan);
        var back = ReadBack(w, t);
        Assert.Equal(6, back.Distinct().Count());
        Assert.True(Plan(w, t).Nothing); // and it does not begin anew every time
    }

    [Fact]
    public void A_write_that_is_stopped_changes_nothing()
    {
        using var t = new TempFolder();
        var w = World(t);
        Write(w, Plan(w, t));
        var before = Directory.GetFiles(Folder(t)).ToDictionary(f => f, File.ReadAllBytes);
        Paint(w, 2, new(480, 800), new(481, 800), 40);
        // Another program holds one of the files, a new one before it is written or an old one that has to go.
        foreach (var (held, mode) in new[] { ("M_000_000_lca.paa.saving", FileMode.Create), ("S_001_001_lco.png", FileMode.Open) })
        {
            using (new FileStream(Path.Combine(Folder(t), held), mode, FileAccess.Read | (mode == FileMode.Create ? FileAccess.Write : 0), FileShare.None))
                Assert.ThrowsAny<Exception>(() => LayerWriter.Write(Plan(w, t), cancel: Stop));
            if (mode == FileMode.Create) File.Delete(Path.Combine(Folder(t), held));
            Assert.Equal(before.Keys.Order(), Directory.GetFiles(Folder(t)).Order());
        }
        foreach (var (f, was) in before) Assert.Equal(was, File.ReadAllBytes(f));
    }

    [Fact]
    public Task Exporting_the_WRP_brings_the_painted_ground_along() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var w = World(t, (x, _) => (byte)(x < 640 ? 0 : 1));
        Write(w, Plan(w, t));
        w.Mask = null;
        w.SavedMask = null;
        var drive = new ProjectDrive(t.File("P"));
        var dialogs = new FakeDialogs();
        var session = new EditorSession(HeadlessUi.Settings(t)) { Terrain = new LoadedTerrain(w, SatelliteTextureLoader.Load(w.Satellite!, drive).Textures, drive, []) };
        _ = new MainWindowViewModel(session, dialogs);
        var wrp = t.File(@"P\z\t\addons\yard\yard.wrp");

        // Nothing painted, nothing asked.
        Assert.True(await session.ExportWrpAsync(wrp));
        Assert.Equal(0, dialogs.Chosen);
        var first = WrpImporter.Load(wrp).Surfaces!;

        Assert.True(await session.EnsureMaskAsync());
        void Sand(float x)
        {
            session.Paint.Tool = SurfaceTool.Paint;
            session.SetActiveSurface(3);
            Assert.True(session.BeginPaint(new(x, 5, 150)));
            session.EndPaint();
        }
        var satellite = session.Terrain!.Satellite;
        Assert.True(session.Mask!.FromTiles);
        session.Mask.Surfaces.Add(new GroundSurface("s2x")); // the tiles name two surfaces only
        session.Mask.Surfaces.Add(new GroundSurface("s3x", null, @"a3\map_data\gdt_3_co.paa"));
        Sand(730);

        // Cancelled: no WRP. Declined: a WRP with the old ground.
        File.Delete(wrp);
        Assert.False(await session.ExportWrpAsync(wrp));
        Assert.False(File.Exists(wrp));
        Assert.Contains("1 tile and", dialogs.Confirmed);
        dialogs.Choices.Enqueue(false);
        Assert.True(await session.ExportWrpAsync(wrp));
        Assert.Equal(first.MaterialNames, WrpImporter.Load(wrp).Surfaces!.MaterialNames);

        int told = 0;
        session.SatelliteChanged += () => told++;
        await session.SaveAsync(t.File("yard.dtsproj"));
        Assert.False(session.IsDirty);
        dialogs.Choices.Enqueue(true);
        Assert.True(await session.ExportWrpAsync(wrp));
        Assert.Equal(1, told);
        Assert.NotSame(satellite, session.Terrain.Satellite);
        Assert.NotEqual(satellite!.Data[1, 2]![0], session.Terrain.Satellite!.Data[1, 2]![0]);
        Assert.Same(satellite.Data[0, 0], session.Terrain.Satellite.Data[0, 0]);
        Assert.Contains(WrpImporter.Load(wrp).Surfaces!.MaterialNames, n => n?.Contains("L03") == true);
        Assert.True(session.IsDirty); // what was imported lies in the project alone now
        int asked = dialogs.Chosen;
        Assert.True(await session.ExportWrpAsync(wrp));
        Assert.Equal(asked, dialogs.Chosen);

        // Saved and opened again, painting can still be taken back.
        Assert.True(await session.SaveAsync(t.File("yard.dtsproj")));
        var (again, _) = ProjectFile.Load(t.File("yard.dtsproj"));
        var log = new List<string>();
        var mask = SurfaceMaskFiles.Open(again, null, drive, log)!.Mask;
        Assert.Equal((3, 3, 1), (mask[730, 1130], mask.Shown(730, 1130), mask.Imported(730, 1130)));
        Assert.Single(mask.ShownFiles);

        // Another program wrote the satellite tile anew: it shows the imported ground again.
        File.WriteAllBytes(Path.Combine(Folder(t), "S_001_002_lco.png"), [1, 2, 3]);
        (again, _) = ProjectFile.Load(t.File("yard.dtsproj"));
        mask = SurfaceMaskFiles.Open(again, null, drive, log)!.Mask;
        Assert.Equal((3, 1), (mask[730, 1130], mask.Shown(730, 1130)));
    });
}

/// <summary>The layers of a real terrain against those Terrain Builder generated. Written into a temporary folder.</summary>
public class MeravosLayerTests
{
    [Fact]
    public void The_layers_are_those_Terrain_Builder_made()
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp", layers = @"E:\PDrive\z\arm\addons\Meravos\data\layers";
        Assert.SkipUnless(File.Exists(wrp) && Directory.Exists(layers), "needs the terrain on the project drive");
        var stop = TestContext.Current.CancellationToken;
        var loaded = TerrainLoader.OpenWrp(wrp, @"E:\PDrive");
        var mask = SurfaceMaskReader.Read(loaded.World, loaded.Drive!, [])!;
        Assert.True(LayerWriter.Plan(loaded.World, mask, loaded.Drive!, layers, new LayerOptions(), cancel: stop).Nothing);

        using var t = new TempFolder();
        var plan = LayerWriter.Plan(loaded.World, mask, loaded.Drive!, t.Path, new LayerOptions(), cancel: stop);
        Assert.Same(loaded.World.Surfaces, plan.Grid);
        LayerWriter.Write(plan, cancel: stop);
        // Tiles the editor wrote since leave materials behind that the WRP names no more; all others have to be the same.
        var (there, made) = (Directory.GetFiles(layers).Select(f => Path.GetFileName(f)).ToHashSet(), Directory.GetFiles(t.Path).Select(f => Path.GetFileName(f)).ToHashSet());
        var named = loaded.World.Surfaces!.MaterialNames.Select(n => Path.GetFileName(n ?? "")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Empty(made.Except(there));
        Assert.All(there.Except(made), f => Assert.True(f.EndsWith(".rvmat") && !named.Contains(f), f));
        foreach (var f in Directory.GetFiles(layers, "P_*.rvmat").Where(f => made.Contains(Path.GetFileName(f)))) Assert.Equal(File.ReadAllText(f), File.ReadAllText(t.File(Path.GetFileName(f))));
        Parallel.ForEach(Directory.GetFiles(layers, "?_*.png").Where((_, i) => i % 4 == 0), f =>
        {
            var (_, _, a) = PngReader.ReadRgba(new MemoryStream(File.ReadAllBytes(f)));
            var (_, _, b) = PngReader.ReadRgba(new MemoryStream(File.ReadAllBytes(t.File(Path.GetFileName(f)))));
            if (Path.GetFileName(f)[0] == 'S') Assert.Equal(a, b);
            else for (int i = 0; i < a.Length; i += 4) if (SurfaceMaskReader.PlaceOf(a.AsSpan(i, 4)) != SurfaceMaskReader.PlaceOf(b.AsSpan(i, 4))) Assert.Fail($"{f}: another surface at pixel {i / 4 % 512}, {i / 4 / 512}");
        });
    }
}
