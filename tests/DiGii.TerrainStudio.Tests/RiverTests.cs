using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Rivers: the bed, the water, what goes out of their way, and taking all of it back.</summary>
public class RiverTests
{
    private const int N = 256;

    /// <summary>Land that rises from the sea in the west (the shore lies at 100 m) to the east, with humps on the way.</summary>
    private static TerrainWorld World(bool mask = false)
    {
        var h = new float[N * N];
        for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) h[i + j * N] = (i * 5 - 100) * 0.02f + (i * 5 > 250 ? 1.2f * MathF.Sin(i * 5 / 30f) : 0);
        var world = new TerrainWorld("T", new HeightField(N, N, 5, h));
        if (mask)
        {
            world.Mask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), [new GroundSurface("grass"), new GroundSurface("stony"), new GroundSurface("dirt")], new byte[1280 * 1280]);
        }
        return world;
    }

    [Fact]
    public void Another_mask_and_a_crop_keep_the_river_and_what_taking_it_back_needs()
    {
        var world = World(mask: true);
        var history = new EditHistory(world);
        var ground = world.Heights.Heights.ToArray();
        Change(world, history, Stream(world.NewZoneId()));

        // A new mask below: its surfaces are what comes back.
        var before = world.Mask!;
        var made = before.Over(Enumerable.Repeat((byte)2, 1280 * 1280).ToArray(), "new.png");
        history.Do(new CompositeEdit("Import mask", new ReplaceMask(before, made), new ChangeRivers("", world.Rivers.ToArray(), RiverWork.OnMask(world.Rivers, before, made))));
        var (x, y) = world.Mask!.PixelAt(600, 640);
        Assert.Equal(1, world.Mask![x, y]);
        Change(world, history);
        Assert.Equal(2, world.Mask![x, y]);
        Assert.Equal(0, Apart(world.Heights, ground), 3);
    }

    private static River Stream(int id = 1) => new() { Id = id, Name = "Stream", Points = [new(900, 600), new(600, 640), new(300, 600), new(90, 600)], Widths = [8, 10, 12, 16], Reach = 150, Bed = "stony", Bank = "dirt" };

    private static ModelInfo? Model(string path) => new(path) { BoundsMin = new(-1), BoundsMax = new(1), Center = Vector3.Zero };

    private static RiverWork Change(TerrainWorld world, EditHistory history, params River[] after) => Step(world, history, w => w.Change(after));

    private static RiverWork Step(TerrainWorld world, EditHistory history, Action<RiverWork> what)
    {
        var index = new ObjectIndex(world);
        var (edits, changes) = (new List<IEdit>(), new List<ObjectChange>());
        void Done(IEdit e, ObjectChange c) { edits.Add(e); changes.Add(c); index.Update(c.Objects); }
        var work = new RiverWork(world, index, Model, e => Done(e, e.Apply(world)), Done);
        what(work);
        history.Record(new CompositeEdit("Rivers", [.. edits]), CompositeEdit.Merge(changes));
        return work;
    }

    private static float Apart(HeightField a, float[] b)
    {
        float most = 0;
        for (int i = 0; i < b.Length; i++) most = MathF.Max(most, MathF.Abs(a.Heights[i] - b[i]));
        return most;
    }

    private static int Plant(TerrainWorld world, string path, float x, float z)
    {
        world.Objects.Add(new WorldObject(world.NewObjectId(), world.Models.Adopt(Model(path)!), Matrix4x4.CreateTranslation(x, world.Heights.SurfaceHeight(x, z) + 1, z), 0));
        return world.Objects.Count - 1;
    }

    private static byte[] Pixels(SurfaceMask m) => [.. Enumerable.Range(0, m.Size * m.Size).Select(k => m[k % m.Size, k / m.Size])];

    [Fact]
    public void The_sea_comes_up_as_far_as_asked_and_the_bed_above_it_never_climbs_on_its_way_down()
    {
        var world = World();
        var natural = world.Heights.Heights.ToArray();
        var river = Stream();
        Change(world, new EditHistory(world), river);
        var bed = RiverBed.Of(river, HeightLayers.WithoutRivers(world));
        Assert.True(bed.MouthIsLast);
        Assert.Equal(150, bed.Wet);

        // On the ground itself, as the game will see it, from the source to the mouth.
        float before = float.MaxValue;
        for (float s = bed.Length - 10; s > 0; s -= 2)
        {
            var p = Lines.ObjectLine.On(river.Line, bed.AlongFromMouth(s));
            float here = world.Heights.SurfaceHeight(p.X, p.Y);
            Assert.True(here <= before + 0.12f, $"climbs from {before} to {here} {s} m from the mouth");
            before = MathF.Min(before, here);
            if (s < 140) Assert.True(here < 0, $"no water {s} m from the mouth: {here}");
            if (s > 160) Assert.True(here > 0, $"water {s} m from the mouth: {here}");
        }
        // It only ever digs.
        for (int k = 0; k < natural.Length; k++) Assert.True(world.Heights.Heights[k] <= natural[k] + 1e-3f);
        Assert.Contains(world.Heights.Heights.ToArray().Zip(natural), h => h.Second - h.First > 1.2f);
        Assert.True(RiverChecks.ReachesSea(bed, HeightLayers.WithoutRivers(world)));
        Assert.InRange(RiverChecks.SuggestedReach(river, HeightLayers.WithoutRivers(world)), 100, 200);
    }

    [Fact]
    public void Changing_taking_back_and_undoing_leave_everything_as_it_was()
    {
        var world = World(mask: true);
        int tree = Plant(world, @"a3\plants_f\tree\t_oak.p3d", 600, 640), far = Plant(world, @"a3\plants_f\tree\t_oak.p3d", 600, 700), bush = Plant(world, @"a3\plants_f\bush\b_fig.p3d", 300, 603);
        var (natural, pixels) = (world.Heights.Heights.ToArray(), Pixels(world.Mask!));
        var places = world.Objects.Select(o => o.Transform).ToArray();
        var history = new EditHistory(world);
        Change(world, history, Stream());
        var one = world.Heights.Heights.ToArray();
        Assert.True(world.Objects[tree].Deleted && world.Objects[bush].Deleted && !world.Objects[far].Deleted);
        Assert.Equal(2, world.Rivers[0].Cleared.Count);
        Assert.Contains((byte)1, Pixels(world.Mask!));
        Assert.Contains((byte)2, Pixels(world.Mask!));
        int[] stones = ObjectZones.Of(world, 1);
        Assert.InRange(stones.Length, 90, 140);
        Assert.All(stones, k => Assert.True(world.Objects[k].Transform.M42 > 0));
        Assert.True(Assert.Single(world.HeightLayers).OfRivers);

        // Moved away from the first tree and to the other one; the first one stands as it did.
        Change(world, history, world.Rivers[0] with { Points = [new(900, 760), new(600, 700), new(300, 700), new(90, 700)] });
        Assert.True(!world.Objects[tree].Deleted && !world.Objects[bush].Deleted && world.Objects[far].Deleted);
        Assert.Equal(places[bush].M42, world.Objects[bush].Transform.M42, 1e-3f);
        for (int i = 0; i < N; i++) Assert.Equal(natural[i + 118 * N], world.Heights[i, 118], 1e-3f);

        // Taken back: only its line is left.
        Change(world, history, world.Rivers[0] with { Dug = false });
        Assert.True(Apart(world.Heights, natural) < 1e-3f);
        Assert.Equal(pixels, Pixels(world.Mask!));
        Assert.Empty(ObjectZones.Of(world, 1));
        Assert.Empty(world.HeightLayers);
        for (int k = 0; k < places.Length; k++) Assert.True(!world.Objects[k].Deleted && MathF.Abs(places[k].M42 - world.Objects[k].Transform.M42) < 1e-3f);

        history.Undo();
        history.Undo();
        Assert.True(Apart(world.Heights, one) < 1e-3f);
        Assert.Equal(stones, ObjectZones.Of(world, 1));
        history.Undo();
        Assert.True(Apart(world.Heights, natural) < 1e-3f);
        Assert.Equal(pixels, Pixels(world.Mask!));
        Assert.Empty(world.Rivers);
        Assert.Equal(places.Length, world.LiveObjectCount);
        history.Redo();
        Assert.True(Apart(world.Heights, one) < 1e-3f);
    }

    [Fact]
    public void A_road_that_crosses_makes_no_dam_and_has_its_ground_back_when_the_river_goes()
    {
        var world = World();
        var history = new EditHistory(world);
        var road = new Road { Id = 1, Name = "Coast road", Points = [new(500, 300), new(500, 900)], Fit = true, Smooth = false, Bed = new BedSettings { Tilt = 0 } };
        new RoadWork(world, new ObjectIndex(world)).Change([road], e => e.Apply(world), (_, _) => { });
        var with = world.Heights.Heights.ToArray();
        var river = Stream() with { Reach = 60 };
        Change(world, history, river);
        var bed = RiverBed.Of(river, HeightLayers.WithoutRivers(world));
        var crossing = Assert.Single(RiverChecks.Crossings(world, new ObjectIndex(world), bed));
        Assert.Equal((1, false), (crossing.Road.Id, crossing.Bridge));
        Assert.True(world.Heights.SurfaceHeight(crossing.At.X, crossing.At.Y) < bed.Height.Max());
        float before = float.MaxValue;
        for (float s = bed.Length - 10; s > 0; s -= 2)
        {
            var p = Lines.ObjectLine.On(river.Line, bed.AlongFromMouth(s));
            float here = world.Heights.SurfaceHeight(p.X, p.Y);
            Assert.True(here <= before + 0.15f, $"a dam of {here - before} m {s} m from the mouth");
            before = MathF.Min(before, here);
        }
        Assert.Equal([true, false], world.HeightLayers.Select(l => l.OfRivers));
        // A layer that is added now goes below both.
        Assert.Equal(0, HeightLayers.Top(world.HeightLayers));
        int bridge = Plant(world, @"a3\structures_f\bridges\bridge_01.p3d", crossing.At.X, crossing.At.Y);
        Assert.True(Assert.Single(RiverChecks.Crossings(world, new ObjectIndex(world), bed)).Bridge);
        float high = world.Objects[bridge].Transform.M42;
        Change(world, history, world.Rivers[0] with { Depth = 3 });
        Assert.Equal(high, world.Objects[bridge].Transform.M42); // it does not go down with the bed
        new DeleteObjects([bridge]).Apply(world); // it holds the ground a road is fitted to, as it always did
        Change(world, history);
        Assert.True(Apart(world.Heights, with) < 1e-3f, $"{Apart(world.Heights, with)} m");
    }

    [Fact]
    public void Buildings_keep_their_ground_and_are_reported()
    {
        var world = World();
        int house = Plant(world, @"a3\structures_f\households\house_big\i_house_big.p3d", 450, 622);
        float ground = world.Heights.SurfaceHeight(450, 622);
        Change(world, new EditHistory(world), Stream());
        Assert.Equal(ground, world.Heights.SurfaceHeight(450, 622), 1e-3f);
        var bed = RiverBed.Of(world.Rivers[0], HeightLayers.WithoutRivers(world));
        Assert.Equal(house, RiverChecks.NearestBuilding(world, new ObjectIndex(world), bed)!.Value.Object);
    }

    [Fact]
    public void Two_rivers_that_meet_give_each_other_back()
    {
        var world = World(mask: true);
        var history = new EditHistory(world);
        var (natural, pixels) = (world.Heights.Heights.ToArray(), Pixels(world.Mask!));
        var side = Stream(2) with { Points = [new(700, 900), new(420, 622)], Widths = [6, 6], FromSea = false, Bed = "dirt", Bank = null };
        Change(world, history, Stream());
        var (alone, painted) = (world.Heights.Heights.ToArray(), Pixels(world.Mask!));
        Change(world, history, world.Rivers[0], side);
        Change(world, history, world.Rivers[0]);
        Assert.True(Apart(world.Heights, alone) < 1e-3f);
        Assert.Equal(painted, Pixels(world.Mask!));
        // The other way round: the first one goes first.
        Change(world, history, world.Rivers[0], side);
        Change(world, history, world.Rivers[1]);
        Change(world, history);
        Assert.True(Apart(world.Heights, natural) < 1e-3f);
        Assert.Equal(pixels, Pixels(world.Mask!));
    }

    [Fact]
    public void Let_go_it_stays_in_the_ground_as_an_ordinary_layer()
    {
        var world = World(mask: true);
        var history = new EditHistory(world);
        Change(world, history, Stream(), Stream(2) with { Points = [new(900, 300), new(90, 300)], Widths = [9, 9] });
        var (ground, pixels) = (world.Heights.Heights.ToArray(), Pixels(world.Mask!));
        int all = world.LiveObjectCount;
        Step(world, history, w => w.Release(world.Rivers[0]));
        Assert.True(Apart(world.Heights, ground) < 1e-2f);
        Assert.Equal(pixels, Pixels(world.Mask!));
        Assert.Equal(all, world.LiveObjectCount);
        Assert.Empty(ObjectZones.Of(world, 1));
        Assert.Equal(2, Assert.Single(world.Rivers).Id);
        Assert.Equal([("Stream", false), ("Rivers", true)], world.HeightLayers.Select(l => (l.Name, l.OfRivers)));
        history.Undo();
        Assert.True(Apart(world.Heights, ground) < 1e-3f);
        Assert.Equal(2, world.Rivers.Count);
    }

    [Fact]
    public void A_project_keeps_the_river_and_can_take_it_back_after_it_was_opened_again()
    {
        var folder = Directory.CreateTempSubdirectory("dts-river").FullName;
        try
        {
            var world = World(mask: true);
            int tree = Plant(world, @"a3\plants_f\tree\t_oak.p3d", 600, 640);
            var (natural, pixels, at) = (world.Heights.Heights.ToArray(), Pixels(world.Mask!), world.Objects[tree].Transform);
            Change(world, new EditHistory(world), Stream());
            var file = Path.Combine(folder, "r.dtsproj");
            ProjectFile.Save(file, world, null);
            var read = ProjectFile.Load(file).World;
            var river = Assert.Single(read.Rivers);
            Assert.True(river.SameAs(world.Rivers[0]));
            Assert.Equal(world.LiveObjectCount, read.LiveObjectCount);
            Assert.True(Apart(read.Heights, world.Heights.Heights.ToArray()) < 1e-3f);
            read.Mask = world.Mask; // painted as it is; the tiles it would come from are not there
            for (int i = 0; i < read.Models.Count; i++) (read.Models[i].BoundsMin, read.Models[i].BoundsMax, read.Models[i].Center) = (new(-1), new(1), Vector3.Zero);
            Change(read, new EditHistory(read));
            Assert.True(Apart(read.Heights, natural) < 1e-3f);
            Assert.Equal(pixels, Pixels(read.Mask!));
            var back = Assert.Single(read.Objects, o => !o.Deleted);
            Assert.Equal(at.M42, back.Transform.M42, 1e-3f);
        }
        finally { Directory.Delete(folder, true); }
    }
}
