using System.Numerics;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Rendering;
using Xunit;
using CubeAssets = DiGii.TerrainStudio.Tests.ModelRenderingTests.CubeAssets;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Model pictures for the asset browser: how they are framed, cached and shown.</summary>
public class ThumbnailTests
{
    private const string Cube = @"a3\test\cube.p3d";

    private static GpuDevice? Gpu()
    {
        try { return GpuDevice.Create(); }
        catch (Exception) { return null; }
    }

    private static bool HasGpu()
    {
        using var gpu = Gpu();
        return gpu is not null;
    }

    [Fact]
    public void A_thumbnail_shows_the_finest_LOD_filling_the_picture_on_a_transparent_background()
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }
        const int size = 96;
        using var thumbs = new ThumbnailRenderer(gpu, new CubeAssets(), size);

        var px = thumbs.Render(Cube);
        Assert.NotNull(px);
        Assert.Equal(size * size * 4, px!.Length);

        // Corners stay transparent; the model is red, the colour of the cube's finest LOD.
        Assert.Equal(0, px[3]);
        Assert.Equal(0, px[(size * size - 1) * 4 + 3]);
        int minX = size, minY = size, maxX = -1, maxY = -1;
        long red = 0, green = 0, blue = 0, opaque = 0;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int k = (y * size + x) * 4;
                if (px[k + 3] < 128) continue;
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                blue += px[k]; green += px[k + 1]; red += px[k + 2]; opaque++;
            }
        Assert.True(opaque > 0, "nothing drawn");
        Assert.True(red > 4 * green && red > 4 * blue, $"colour {red / opaque},{green / opaque},{blue / opaque} is not the finest LOD's red");

        // It fills the picture without touching its edges.
        int width = maxX - minX + 1, height = maxY - minY + 1;
        Assert.True(Math.Max(width, height) >= size * 0.8, $"model covers only {width} x {height} of {size}");
        Assert.True(minX > 0 && minY > 0 && maxX < size - 1 && maxY < size - 1, $"model touches the edge: {minX}..{maxX}, {minY}..{maxY}");

        Assert.Throws<InvalidDataException>(() => thumbs.Render(@"a3\test\broken.p3d"));
    }

    [Theory]
    [InlineData(-0.2f, 0f, -0.2f, 0.2f, 12f, 0.2f)]   // lamp post: tall and thin
    [InlineData(-10f, 0f, -0.3f, 10f, 2f, 0.3f)]     // wall: long and low
    [InlineData(-9f, -1f, -6f, 9f, 8f, 6f)]          // house
    public void The_camera_sees_the_whole_box_and_little_else(float x0, float y0, float z0, float x1, float y1, float z1)
    {
        var min = new Vector3(x0, y0, z0);
        var max = new Vector3(x1, y1, z1);
        var camera = ThumbnailRenderer.Frame(min, max);
        float lo = float.MaxValue, hi = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? x0 : x1, (i & 2) == 0 ? y0 : y1, (i & 4) == 0 ? z0 : z1);
            var p = camera.WorldToScreen(corner, 100, 100);
            Assert.NotNull(p);
            lo = Math.Min(lo, p!.Value.X); hi = Math.Max(hi, p.Value.X);
            top = Math.Min(top, p.Value.Y); bottom = Math.Max(bottom, p.Value.Y);
        }
        Assert.True(lo >= 0 && hi <= 100 && top >= 0 && bottom <= 100, $"box spans x {lo:0}..{hi:0}, y {top:0}..{bottom:0}");
        Assert.True(Math.Max(hi - lo, bottom - top) >= 85, $"box fills only {hi - lo:0} x {bottom - top:0} of 100");
    }

    [Fact]
    public Task Thumbnails_are_rendered_once_and_then_read_from_the_cache() => HeadlessUi.Run(async () =>
    {
        if (!HasGpu()) { Assert.Skip("No Direct3D 11 device"); return; }
        using var t = new TempFolder();
        var drive = new ProjectDrive(t.File("drive"));
        Directory.CreateDirectory(t.File(@"drive\a3\test"));
        var file = t.File(@"drive\a3\test\cube.p3d");
        File.WriteAllText(file, "test model");
        const string missing = @"a3\test\missing.p3d";
        var cache = t.File("cache");
        var got = new Dictionary<string, Bitmap?>();

        using (var first = new ModelThumbnails(cache, _ => new CubeAssets()))
        {
            first.Ready += (p, b) => got[p] = b;
            first.Request([Cube, missing], drive);
            await HeadlessUi.Until(() => got.Count == 2);
            Assert.Equal(ModelThumbnails.Size / 2, got[Cube]!.PixelSize.Width); // tiles
            Assert.Equal(ModelThumbnails.Size, first.Large(Cube)!.PixelSize.Width); // the inspector's preview
            Assert.Null(got[missing]); // no file: the tile keeps its placeholder
            Assert.Equal(1, first.Rendered);
            Assert.True(first.TryGet(Cube, out var kept) && kept is not null);
        }
        Assert.Single(Directory.GetFiles(cache, "*.png"));

        // The next start reads the picture instead of rendering it again.
        got.Clear();
        using (var second = new ModelThumbnails(cache, _ => new CubeAssets()))
        {
            second.Ready += (p, b) => got[p] = b;
            second.Request([Cube], drive);
            await HeadlessUi.Until(() => got.Count == 1);
            Assert.NotNull(got[Cube]);
            Assert.Equal(0, second.Rendered);
        }

        // A model that changed on disk is rendered again.
        File.WriteAllText(file, "test model, changed");
        got.Clear();
        using (var third = new ModelThumbnails(cache, _ => new CubeAssets()))
        {
            third.Ready += (p, b) => got[p] = b;
            third.Request([Cube], drive);
            await HeadlessUi.Until(() => got.Count == 1);
            Assert.Equal(1, third.Rendered);
        }
    });

    [Fact]
    public Task A_picture_that_lacks_parts_is_not_kept() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(Path.GetDirectoryName(drive.Resolve(@"a3\test\cube.p3d"))!);
        File.WriteAllText(drive.Resolve(@"a3\test\cube.p3d"), "x");
        var assets = new CubeAssets { Missing = [@"a3\test\door.p3d"] };
        string problem = "";
        async Task<bool> Ask(ModelThumbnails from)
        {
            from.Unavailable += m => problem = m;
            from.Request([@"a3\test\cube.p3d"], drive);
            await HeadlessUi.Until(() => problem.Length > 0 || from.TryGet(@"a3\test\cube.p3d", out _));
            return problem.Length == 0;
        }
        using (var first = new ModelThumbnails(t.File("cache"), _ => assets))
        {
            if (!await Ask(first)) Assert.Skip(problem);
            Assert.NotNull(first.Large(@"a3\test\cube.p3d")); // there for now
            assets.Missing = [];
            first.ForgetPartial();
            Assert.False(first.TryGet(@"a3\test\cube.p3d", out _));
            assets.Missing = [@"a3\test\door.p3d"];
            await Ask(first);
            Assert.Equal(2, first.Rendered);
        }
        assets.Missing = [];
        using (var second = new ModelThumbnails(t.File("cache"), _ => assets)) { await Ask(second); Assert.Equal(1, second.Rendered); }
        using (var third = new ModelThumbnails(t.File("cache"), _ => assets)) { await Ask(third); Assert.Equal(0, third.Rendered); }
    });

    [Fact]
    public Task The_assets_panel_shows_model_pictures_and_the_inspector_the_selected_one() => HeadlessUi.Run(async () =>
    {
        if (!HasGpu()) { Assert.Skip("No Direct3D 11 device"); return; }
        using var t = new TempFolder();
        var tv4p = TerrainBuilderImportTests.MakeProject(t, out _);
        // A project drive above the project (it holds an a3 folder) with the model the project places.
        Directory.CreateDirectory(t.File(@"a3\test"));
        File.WriteAllText(t.File(@"a3\test\box_a.p3d"), "test model");
        using var thumbs = new ModelThumbnails(t.File("thumbs"), _ => new CubeAssets());
        var session = new EditorSession(HeadlessUi.Settings(t), thumbs);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(session, new FakeDialogs());
        window.Show();
        await session.OpenAsync(tv4p);
        await HeadlessUi.Until(() => session.Terrain is not null && !session.IsLoading);
        HeadlessUi.Pump(5);

        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        Assert.True(assets.ShowTiles);
        var item = assets.Items.Single(i => i.Path.EndsWith("box_a.p3d", StringComparison.OrdinalIgnoreCase));
        await HeadlessUi.Until(() => item.HasThumbnail);
        Assert.Equal("Other, 1 placed", item.Meta);

        // The inspector shows the picture of the selected model.
        var inspector = (InspectorViewModel)window.GetVisualDescendants().OfType<InspectorView>().First().DataContext!;
        session.SelectedModel = item.ModelIndex;
        await HeadlessUi.Until(() => inspector.HasPicture);
        EditorWindowTests.Shot(window, "assets-tiles.png");

        // The table is one click away; a library lists its templates, placed or not, with the same pictures.
        assets.ShowList = true;
        Assert.False(assets.ShowTiles);
        assets.SourceIndex = assets.Sources.ToList().FindIndex(s => s.Library is not null);
        Assert.Contains(assets.Items, i => i.Name == "box_a" && i.HasThumbnail);
        window.Close();
    });

    [Fact]
    public Task Adding_to_the_brush_does_not_drop_the_pictures_the_assets_panel_waits_for() => HeadlessUi.Run(async () =>
    {
        if (!HasGpu()) { Assert.Skip("No Direct3D 11 device"); return; }
        using var t = new TempFolder();
        var tv4p = TerrainBuilderImportTests.MakeProject(t, out _);
        Directory.CreateDirectory(t.File(@"a3\test"));
        File.WriteAllText(t.File(@"a3\test\box_a.p3d"), "test model");
        using var thumbs = new ModelThumbnails(t.File("thumbs"), _ => new CubeAssets()) { Paused = true };
        var session = new EditorSession(HeadlessUi.Settings(t), thumbs);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(session, new FakeDialogs());
        window.Show();
        await session.OpenAsync(tv4p);
        await HeadlessUi.Until(() => session.Terrain is not null && !session.IsLoading);
        HeadlessUi.Pump(5);
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        var item = assets.Items.Single(i => i.Path.EndsWith("box_a.p3d", StringComparison.OrdinalIgnoreCase));
        Assert.False(item.HasThumbnail);

        session.AddToBrush(@"a3\test\another.p3d", "another", null);
        HeadlessUi.Pump(5);
        thumbs.Paused = false;
        await HeadlessUi.Until(() => item.HasThumbnail, 15);
        window.Close();
    });
}
