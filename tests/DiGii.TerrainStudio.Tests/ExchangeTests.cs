using System.Numerics;
using Avalonia;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>WRP export, object text files and assets dragged into the scene, on small terrains.</summary>
public class ExchangeTests
{
    [Fact]
    public Task A_WRP_export_holds_the_edited_terrain_and_backs_up_the_old_file() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = SessionEditingTests.Open(t);
        s.Select([1]);
        s.DeleteSelection();
        var path = t.File("out.wrp");
        File.WriteAllText(path, "old");
        Assert.True(await s.ExportWrpAsync(path));
        var back = WrpImporter.Load(path);
        Assert.Equal("8WVR", back.SourceFormat);
        Assert.Equal(new[] { 1, 3, 4 }, back.Objects.Select(o => o.Id).ToArray());
        Assert.Equal(world.Objects[2].Transform, back.Objects[1].Transform);
        Assert.True(world.Heights.Heights.SequenceEqual(back.Heights.Heights));
        Assert.Equal(world.SizeMeters, back.SizeMeters);
        var backup = Assert.Single(Directory.GetFiles(t.File("backups")));
        Assert.Equal("old", File.ReadAllText(backup));
        Assert.False(File.Exists(path + ".saving"));
    });

    [Theory]
    [InlineData(TbHeights.AboveGround)]
    [InlineData(TbHeights.AboveSea)]
    public Task Objects_come_back_from_a_text_file_into_their_own_layer(TbHeights mode) => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = SessionEditingTests.Open(t);
        var o = world.Objects[0];
        o.Transform = Placement.SetHeightAboveGround(ObjectRotation.Compose(new Vector3(900, 0, 800), 200, 12, -7, 1.2), new Vector3(0, 2, 0), 0.75f, world.Heights);
        world.Objects[0] = o;
        s.Select([0, 1]);
        var path = t.File("relative_things.txt");
        Assert.True(await s.ExportObjectsAsync(path, selectedOnly: true, mode));
        File.AppendAllText(path, "\"nobody_knows_me\";200100.0;100.0;0;0;0;1;0;\r\n");

        Assert.True(await s.ImportObjectsAsync(path, mode));
        Assert.Equal(6, world.LiveObjectCount); // the unknown one is skipped
        Assert.Equal("relative_things", world.Layers[2].Name);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(2, world.Objects[4 + i].Layer);
            Matrix4x4 a = world.Objects[i].Transform, b = world.Objects[4 + i].Transform;
            SessionEditingTests.Near(a.Translation, b.Translation, 2e-3f);
            SessionEditingTests.Near(new(a.M31, a.M32, a.M33), new(b.M31, b.M32, b.M33), 1e-4f);
            SessionEditingTests.Near(new(a.M21, a.M22, a.M23), new(b.M21, b.M22, b.M23), 1e-4f);
        }
        s.Undo(); // layer and objects together
        Assert.Equal(4, world.LiveObjectCount);
        Assert.Equal(2, world.Layers.Count);
        s.Redo();
        Assert.Equal(6, world.LiveObjectCount);
        Assert.Equal(3, world.Layers.Count);
    });

    [Fact]
    public Task An_asset_dragged_into_the_scene_is_placed_where_it_is_dropped() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = SessionEditingTests.Open(t);
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        HeadlessUi.Pump(20);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Camera.LookAt(new Vector3(1200, 5, 1200), 0, -0.6f, 90);
        var middle = new Point(viewport.Bounds.Width / 2, viewport.Bounds.Height / 2);

        s.ActiveLayer = 1;
        s.Select([0]);
        s.DraggedAsset = (@"a3\structures_f\house.p3d", null);
        Assert.True(viewport.AssetOver(middle + new Point(100, 0)));
        Assert.Equal(5, world.LiveObjectCount);
        Assert.False(s.CanUndo);
        s.CancelPlacing(); // dragged out again
        Assert.Equal(4, world.LiveObjectCount);
        Assert.Equal(new[] { 0 }, s.Selection);

        Assert.True(viewport.AssetOver(middle + new Point(50, 0)));
        viewport.AssetDropped(middle);
        var placed = world.Objects[^1];
        SessionEditingTests.Near(new Vector3(1200, 5, 1200), Placement.ZeroPoint(placed.Transform, new Vector3(0, 2, 0)), 0.05f);
        Assert.Equal(1, placed.Layer);
        Assert.Equal("Place house", s.History!.UndoName);
        s.Undo();
        Assert.Equal(4, world.LiveObjectCount);
        s.Redo();
        Assert.Equal(placed.Transform, world.Objects[^1].Transform);
        window.Close();
        HeadlessUi.Pump(5);
    });
}

/// <summary>The same on the user's own terrain; read only, skipped where it is not on the machine.</summary>
public class MeravosExchangeTests
{
    private const string Tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
    private const string Wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
    private static readonly string Chora = OwnTerrain.Export(@"Chora\relative_chora_export.txt");

    [Fact]
    public void A_WRP_written_unchanged_is_the_one_Terrain_Builder_wrote()
    {
        if (!File.Exists(Wrp)) Assert.Skip("Meravos is not on this machine.");
        using var t = new TempFolder();
        var world = WrpImporter.Load(Wrp);
        var copy = t.File("copy.wrp");
        WrpExporter.Write(copy, world, world.Objects);
        byte[] a = File.ReadAllBytes(Wrp), b = File.ReadAllBytes(copy);
        int first = a.AsSpan().CommonPrefixLength(b);
        // The last 56 bytes are the empty end object; Terrain Builder leaves uninitialised memory in it.
        Assert.True(a.Length == b.Length && first >= a.Length - 56, $"{a.Length} and {b.Length} bytes, first difference at {first}");
    }

    [Fact]
    public void Text_export_and_import_agree_with_Terrain_Builder()
    {
        if (!File.Exists(Tv4p) || !File.Exists(Wrp) || !File.Exists(Chora)) Assert.Skip("Meravos is not on this machine.");
        var world = TerrainLoader.ImportTerrainBuilder(Tv4p, @"E:\PDrive").World;
        var theirs = TbObjectFile.Read(Chora);
        var byPlace = TbObjectExchange.ToLines(world, world.Objects, TbHeights.AboveGround)
            .Select((l, k) => (l, k)).ToLookup(p => (Math.Round(p.l.X, 1), Math.Round(p.l.Y, 1), p.l.Model.ToLowerInvariant()));
        var (paths, missing) = TbObjectExchange.ResolveNames(world, theirs.Select(l => l.Model));
        int found = 0, placed = 0;
        var off = new List<string>();
        foreach (var l in theirs)
        {
            var hit = byPlace[(Math.Round(l.X, 1), Math.Round(l.Y, 1), l.Model.ToLowerInvariant())].FirstOrDefault();
            if (hit.l.Model is null) continue;
            found++;
            var o = world.Objects[hit.k];
            var m = TbObjectExchange.ToTransform(l, TbHeights.AboveGround, world.Models[o.ModelIndex].Center ?? Vector3.Zero, world.Heights, world.Mapframe.Easting, 0);
            float d = Vector3.Distance(m.Translation, o.Position);
            if (d <= 0.02f) placed++;
            else off.Add($"{l.Model}: {d:0.000} m");
        }
        string stats = $"{theirs.Count} rows, {found} found by name and place, {placed} imported within 2 cm, missing: {string.Join(", ", missing)}; {string.Join("; ", off.Take(5))}";
        TestContext.Current.TestOutputHelper?.WriteLine(stats);
        Assert.True(found >= theirs.Count * 0.98 && placed >= found * 0.99 && missing.Count == 0, stats);
    }
}
