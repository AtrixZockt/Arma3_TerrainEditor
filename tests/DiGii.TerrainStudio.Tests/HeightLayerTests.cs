using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Height layers as steps of the history, in the project file, and the ground written out for other programs.</summary>
public class HeightLayerTests
{
    private static float Hills(float x, float z) => 40 + 12 * MathF.Sin(x / 60) + 9 * MathF.Cos(z / 47);

    private static TerrainWorld World(int samples = 200, float cell = 6.25f)
    {
        var h = new float[samples * samples];
        for (int j = 0; j < samples; j++) for (int i = 0; i < samples; i++) h[i + j * samples] = Hills(i * cell, j * cell);
        var world = new TerrainWorld("Test", new HeightField(samples, samples, cell, h));
        int m = world.Models.GetOrAdd(@"a3\structures_f\crate.p3d");
        (world.Models[m].BoundsMin, world.Models[m].BoundsMax, world.Models[m].Center) = (new(-1), new(1), Vector3.Zero);
        for (int k = 0; k < 60; k++)
        {
            float x = 300 + k * 10, z = 500 + k % 7 * 9;
            world.Objects.Add(new WorldObject(world.NewObjectId(), m, Matrix4x4.CreateTranslation(x, world.Heights.SurfaceHeight(x, z), z), 0));
        }
        return world;
    }

    private static void Paint(TerrainWorld world, HeightBrush brush, int layer, HeightLayer? create, params Vector2[] path)
    {
        var s = new HeightStroke(world, new ObjectIndex(world), brush, layer, null, true, create);
        s.Begin(path[0]);
        foreach (var p in path) s.Move(p, 0.4);
        s.Finish();
    }

    /// <summary>A raised hill and over it a flattened place and a ramp, each on its own layer.</summary>
    private static TerrainWorld Shaped()
    {
        var world = World();
        Paint(world, new HeightBrush { Radius = 90, Speed = 20 }, 0, new HeightLayer { Id = 1, Name = "Hill" }, new(500, 520), new(620, 530));
        Paint(world, new HeightBrush { Tool = HeightTool.Flatten, Radius = 60, Strength = 0.6f }, 0, new HeightLayer { Id = 2, Name = "Base" }, new(560, 520), new(600, 540));
        Paint(world, new HeightBrush { Tool = HeightTool.Ramp, Radius = 20 }, 1, null, new(640, 500), new(760, 560));
        return world;
    }

    private static void Near(ReadOnlySpan<float> a, ReadOnlySpan<float> b, float by)
    {
        Assert.Equal(a.Length, b.Length);
        float most = 0;
        for (int k = 0; k < a.Length; k++) most = MathF.Max(most, MathF.Abs(a[k] - b[k]));
        Assert.InRange(most, 0, by);
    }

    private static float Off(TerrainWorld w, int k) => w.Objects[k].Transform.M42 - w.Heights.SurfaceHeight(w.Objects[k].Position.X, w.Objects[k].Position.Z);

    [Fact]
    public void Merging_two_layers_makes_the_same_ground_also_at_part_of_their_strength()
    {
        var world = Shaped();
        var history = new EditHistory(world);
        foreach (var (low, high) in new[] { (1f, 1f), (0.6f, 0.35f) })
        {
            var some = new[] { world.HeightLayers[0] with { Strength = low }, world.HeightLayers[1] with { Strength = high } };
            history.Do(ChangeHeights.To(world, "Strength", some, some[0].Area(world.Heights).With(some[1].Area(world.Heights))));
            var before = world.Heights.Heights.ToArray();
            var merged = world.HeightLayers[1].MergedInto(world.HeightLayers[0]);
            Assert.Equal(("Hill", 1f), (merged.Name, merged.Strength));
            history.Do(ChangeHeights.To(world, "Merge", [merged], GridArea.Whole(world.Heights)));
            Near(before, world.Heights.Heights, 1e-3f);
            history.Undo();
            Assert.Equal(before, world.Heights.Heights.ToArray());
        }
    }

    [Fact]
    public void Hiding_a_layer_takes_the_objects_along_and_undo_is_exact()
    {
        var world = Shaped();
        var (ground, objects) = (world.Heights.Heights.ToArray(), world.Objects.Select(o => o.Transform).ToArray());
        var history = new EditHistory(world);
        var all = world.HeightLayers.Select(l => l with { Visible = false }).ToArray();
        var edit = ChangeHeights.To(world, "Hide", all, GridArea.Whole(world.Heights));
        Assert.InRange(edit.ObjectCount, 10, 60);
        history.Do(edit);
        Near(world.BaseHeights, world.Heights.Heights, 0);
        for (int k = 0; k < world.Objects.Count; k++) Assert.InRange(Off(world, k), -0.01f, 0.01f);
        history.Undo();
        Assert.Equal(ground, world.Heights.Heights.ToArray());
        Assert.Equal(objects, world.Objects.Select(o => o.Transform).ToArray());

        // Told to stay, they do.
        history.Do(ChangeHeights.To(world, "Hide", all, GridArea.Whole(world.Heights), objectsFollow: false));
        Assert.Equal(objects, world.Objects.Select(o => o.Transform).ToArray());
    }

    [Fact]
    public void Heights_imported_again_go_below_the_layers()
    {
        var world = Shaped();
        var (old, below) = (world.Heights.Heights.ToArray(), world.BaseHeights!);
        var history = new EditHistory(world);
        history.Do(ChangeHeights.To(world, "Import heights", [.. world.HeightLayers], GridArea.Whole(world.Heights), below.Select(h => h + 5).ToArray()));
        Assert.Equal(old[0] + 5, world.Heights[0, 0], 3);
        for (int k = 0; k < world.Objects.Count; k++) Assert.InRange(Off(world, k), -0.01f, 0.01f);
        history.Undo();
        Assert.Same(below, world.BaseHeights);
        Assert.Equal(old, world.Heights.Heights.ToArray());
        history.Redo();
        Assert.Equal(old[0] + 5, world.Heights[0, 0], 3);
    }

    [Fact]
    public void A_stroke_can_make_its_layer_and_undo_takes_both_away()
    {
        var world = World();
        var history = new EditHistory(world);
        var before = world.Heights.Heights.ToArray();
        var s = new HeightStroke(world, new ObjectIndex(world), new HeightBrush { Radius = 50, Speed = 10 }, 0, create: new HeightLayer { Id = 1, Name = "By hand" });
        s.Begin(new(400, 520));
        s.Move(new(400, 520), 0.5);
        Assert.NotEmpty(s.Moved);
        var edit = s.Finish()!;
        history.Record(edit, edit.Change);
        Assert.Same(edit, history.Last);
        Assert.Single(world.HeightLayers);
        history.Undo();
        Assert.Empty(world.HeightLayers);
        Assert.Equal(before, world.Heights.Heights.ToArray());
        history.Redo();
        Assert.Equal("By hand", world.HeightLayers.Single().Name);

        // A stroke beside the terrain changes nothing and leaves no layer.
        history.Undo();
        var none = new HeightStroke(world, new ObjectIndex(world), new HeightBrush { Radius = 20 }, 0, create: new HeightLayer { Id = 1 });
        none.Begin(new(-500, -500));
        none.Move(new(-500, -500), 0.5);
        Assert.Null(none.Finish());
        Assert.Empty(world.HeightLayers);
    }

    [Fact]
    public void A_ramp_goes_between_two_set_heights()
    {
        var world = World();
        var s = new HeightStroke(world, new ObjectIndex(world), new HeightBrush { Tool = HeightTool.Ramp, Radius = 15, Height = 60, EndHeight = 72 }, 0, create: new HeightLayer { Id = 1 });
        s.Begin(new(400, 700));
        s.Move(new(550, 700), 0.1);
        Assert.Equal((60f, 72f, 150f), s.RampMade);
        s.Finish();
        Assert.Equal(66, world.Heights.SurfaceHeight(475, 700), 1);
    }

    [Fact]
    public void A_project_keeps_the_layers_and_the_heights_below_them()
    {
        using var t = new TempFolder();
        var world = Shaped();
        world.HeightSource = "island.asc";
        world.HeightLayers[0] = world.HeightLayers[0] with { Strength = 0.7f, Locked = true };
        world.HeightLayers.Add(new HeightLayer { Id = 9, Name = "Empty", Visible = false });
        HeightLayers.Compose(world, GridArea.Whole(world.Heights));
        world.Heights.RecomputeRange();
        var path = Path.Combine(t.Path, "Test.dtsproj");
        ProjectFile.Save(path, world, null);
        var (read, _) = ProjectFile.Load(path);

        Assert.Equal("island.asc", read.HeightSource);
        Assert.Equal(world.Heights.Heights.ToArray(), read.Heights.Heights.ToArray());
        Assert.Equal(world.BaseHeights, read.BaseHeights);
        Assert.Equal(world.HeightLayers.Select(l => (l.Id, l.Name, l.Visible, l.Locked, l.Strength, l.Tiles.Count)), read.HeightLayers.Select(l => (l.Id, l.Name, l.Visible, l.Locked, l.Strength, l.Tiles.Count)));
        Assert.Equal((world.Heights.MinHeight, world.Heights.MaxHeight), (read.Heights.MinHeight, read.Heights.MaxHeight));
    }

    [Theory]
    [InlineData("asc", 0f)]
    [InlineData("xyz", 0f)]
    [InlineData("tif", 0f)]
    [InlineData("png", 0.001f)]
    public void Heights_written_to_a_file_come_back(string kind, float off)
    {
        using var t = new TempFolder();
        var h = Shaped().Heights;
        var frame = new Mapframe { Easting = 200000, Northing = 0, GridSize = h.SamplesX, CellSize = h.CellSize };
        var path = Path.Combine(t.Path, "heights." + kind);
        string said = HeightmapWriter.Write(path, h, frame);
        var read = HeightmapReader.Read(path);
        Assert.Equal((h.SamplesX, h.SamplesZ), (read.Width, read.Height));
        if (kind == "png")
        {
            Assert.Contains("Black is", said);
            var back = read.Values.Select(v => h.MinHeight + v * (h.MaxHeight - h.MinHeight)).ToArray();
            Near(h.Heights, back, off);
            return;
        }
        Assert.Equal((6.25, 200000.0, 0.0), (read.CellSize, read.OriginX, read.OriginY));
        Assert.Equal(h.Heights.ToArray(), read.Values);
    }
}
