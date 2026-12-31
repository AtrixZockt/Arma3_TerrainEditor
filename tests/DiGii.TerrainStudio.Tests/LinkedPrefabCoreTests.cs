using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Prefabs;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Placed prefabs that stay linked: where they stand, following another version, own changes, and the project file.</summary>
public class LinkedPrefabCoreTests
{
    private static readonly string Tower = ModelLibrary.Normalize(@"a3\structures_f\mil\tower.p3d"), Bag = ModelLibrary.Normalize(@"a3\structures_f\mil\bag.p3d"), Lamp = ModelLibrary.Normalize(@"a3\structures_f\mil\lamp.p3d");

    /// <summary>A slope, so heights over the ground and in one piece differ.</summary>
    private static TerrainWorld Slope()
    {
        var h = new float[65 * 65];
        for (int z = 0; z < 65; z++) for (int x = 0; x < 65; x++) h[z * 65 + x] = 10 + x * 0.8f + z * 0.3f;
        var w = new TerrainWorld("Slope", new HeightField(65, 65, 8, h));
        foreach (var (p, c) in new[] { (Tower, new Vector3(0.4f, 3, -0.2f)), (Bag, new Vector3(0, 0.5f, 0)), (Lamp, new Vector3(0, 2, 0.1f)) })
            w.Models[w.Models.GetOrAdd(p)].Center = c;
        return w;
    }

    private static Prefab Post() => new()
    {
        Name = "Post", Items =
        [
            new() { Part = 1, Model = Tower, Heading = 30 },
            new() { Part = 2, Model = Bag, X = 5, Y = 1, Heading = 90, Pitch = 4, Roll = 7 },
            new() { Part = 3, Model = Bag, X = -4, Y = -6, Height = 0.4f, Rise = 0.4f, Heading = 200 },
        ],
    };

    private static PlacedPrefab Put(TerrainWorld w, Prefab p, PrefabFrame at)
    {
        int id = w.NewPlacedId();
        var placed = new PlacedPrefab(id, p);
        new AddObjects("", [.. p.Items.Select(i => new WorldObject(w.NewObjectId(), w.Models.GetOrAdd(i.Model), at.Stand(i, w.Models[w.Models.GetOrAdd(i.Model)].Center!.Value, w.Heights)) { Group = id, Part = i.Part })], placed).Apply(w);
        return placed;
    }

    private static void Same(PrefabFrame a, PrefabFrame b)
    {
        Assert.InRange(Vector2.Distance(a.At, b.At), 0, 0.003f);
        Assert.InRange(MathF.Abs(MathF.IEEERemainder(a.Heading - b.Heading, 360)), 0, 0.02f);
        Assert.Equal(a.OnGround, b.OnGround);
        Assert.InRange(MathF.Abs(a.Level - b.Level), 0, 0.005f);
    }

    [Theory, InlineData(0, true, 0), InlineData(73, true, 0), InlineData(200.5f, true, 1.5f), InlineData(310, false, 40), InlineData(359, false, 55)]
    public void Where_one_stands_is_read_from_its_objects(float heading, bool onGround, float level)
    {
        var w = Slope();
        var at = new PrefabFrame(new(203, 251), heading, onGround, level);
        var p = Put(w, Post(), at);
        Same(at, PrefabFrame.Of(w, p, p.Objects(w))!.Value);
        // And an object read back is the part it was.
        foreach (int k in p.Objects(w))
        {
            var was = p.Parts[w.Objects[k].Part];
            var now = at.Read(w, k, was.Part, p.Parts.Values);
            Assert.InRange(Vector2.Distance(new(was.X, was.Y), new(now.X, now.Y)), 0, 0.002f);
            foreach (var (a, b) in new[] { (was.Height, now.Height), (was.Rise, now.Rise), (was.Pitch, now.Pitch), (was.Roll, now.Roll), (was.Scale, now.Scale) }) Assert.InRange(MathF.Abs(a - b), 0, 0.02f);
            Assert.InRange(MathF.Abs(MathF.IEEERemainder(was.Heading - now.Heading, 360)), 0, 0.02f);
        }
    }

    [Fact]
    public void One_of_a_single_object_knows_its_turn_and_a_turned_one_turns_clockwise()
    {
        var w = Slope();
        var one = new Prefab { Name = "One", Items = [new() { Part = 1, Model = Tower, Heading = 350, Pitch = 3 }] };
        var at = new PrefabFrame(new(100, 100), 40, true, 0);
        var p = Put(w, one, at);
        Same(at, PrefabFrame.Of(w, p, p.Objects(w))!.Value);
        // What lies north of the middle lies east of it after a quarter turn clockwise.
        var q = new PrefabFrame(new(100, 100), 90, true, 0).ToMap(new(0, 10));
        Assert.InRange(Vector2.Distance(q, new(110, 100)), 0, 0.001f);
    }

    [Fact]
    public void Following_another_version_touches_only_what_changed_and_can_be_undone()
    {
        var w = Slope();
        var post = Post();
        var a = Put(w, post, new(new(100, 100), 0, true, 0));
        var b = Put(w, post, new(new(300, 200), 90, true, 0));
        var before = w.Objects.ToArray();
        // The first bag moved, the second gone, the tower another model, a lamp new.
        var next = post.With([post.Items[0] with { Model = Lamp }, post.Items[1] with { X = 6 }, new() { Part = 77, Model = Lamp, X = 1, Y = 2 }]);
        Assert.Equal(post.Id, next.Id);
        Assert.NotEqual(post.Print, next.Print);
        var u = new PrefabUpdate(w, w.Models.GetOrAdd);
        foreach (var p in new[] { a, b }) Assert.True(u.Add(p, p.Objects(w), next));
        var history = new EditHistory(w);
        history.Do(new CompositeEdit("Follow", [.. u.Edits()]));

        Assert.All(w.PlacedPrefabs, p => Assert.Same(next, p.Of));
        foreach (var p in w.PlacedPrefabs)
        {
            var objects = p.Objects(w);
            Assert.Equal([1, 2, 77], objects.Select(k => w.Objects[k].Part).Order());
            var frame = PrefabFrame.Of(w, p, objects)!.Value;
            Same(p.Id == a.Id ? new(new(100, 100), 0, true, 0) : new(new(300, 200), 90, true, 0), frame);
        }
        Assert.Equal(4, w.LiveObjectCount - 2);
        history.Undo();
        Assert.Equal([a, b], w.PlacedPrefabs);
        Assert.Equal(before.Select(o => (o.Id, o.ModelIndex, o.Transform)), w.Objects.Where(o => !o.Deleted).Select(o => (o.Id, o.ModelIndex, o.Transform)));
        history.Redo();
        Assert.Equal(6, w.LiveObjectCount);
    }

    [Fact]
    public void What_was_changed_in_one_only_stays_when_the_rest_follows()
    {
        var w = Slope();
        var post = Post();
        var p = Put(w, post, new(new(100, 100), 30, true, 0));
        // Here the first bag stands elsewhere, a lamp was added, and the second bag was taken out.
        var own = p with { Own = [post.Items[1] with { X = 9 }, new() { Part = 500, Model = Lamp, Y = 8 }] };
        var start = new PrefabUpdate(w, w.Models.GetOrAdd);
        w.PlacedPrefabs = [own];
        var frame = PrefabFrame.Of(w, p, p.Objects(w))!.Value;
        var objects = p.Objects(w);
        var o = w.Objects[objects[1]];
        o.Transform = frame.Stand(own.Own[0], new(0, 0.5f, 0), w.Heights);
        w.Objects[objects[1]] = o;
        new AddObjects("", [new WorldObject(w.NewObjectId(), w.Models.GetOrAdd(Lamp), frame.Stand(own.Own[1], new(0, 2, 0.1f), w.Heights)) { Group = p.Id, Part = 500 }]).Apply(w);
        new DeleteObjects([objects[2]]).Apply(w);
        Assert.Equal(3, own.Differences(w, own.Objects(w)));
        var (bag, lamp) = (w.Objects[objects[1]].Transform, w.Objects[^1].Transform);

        // The prefab moves all three and gets a fourth.
        var next = post.With([.. post.Items.Select(i => i with { Y = i.Y + 1 }), new() { Part = 9, Model = Bag }]);
        Assert.True(start.Add(own, own.Objects(w), next));
        foreach (var e in start.Edits()) e.Apply(w);
        var now = w.PlacedPrefabs.Single();
        Assert.Equal([1, 2, 9, 500], now.Objects(w).Select(k => w.Objects[k].Part).Order());
        Assert.Equal(bag, w.Objects[objects[1]].Transform);
        Assert.Equal(lamp, w.Objects[now.Objects(w).Single(k => w.Objects[k].Part == 500)].Transform);

        // Back to the prefab: no own changes, and all of it there.
        var anew = new PrefabUpdate(w, w.Models.GetOrAdd);
        Assert.True(anew.Add(now, now.Objects(w), next, anew: true));
        foreach (var e in anew.Edits()) e.Apply(w);
        now = w.PlacedPrefabs.Single();
        Assert.Empty(now.Own);
        Assert.Equal([1, 2, 3, 9], now.Objects(w).Select(k => w.Objects[k].Part).Order());
        Assert.Equal(0, now.Differences(w, now.Objects(w)));
        Same(frame, PrefabFrame.Of(w, now, now.Objects(w))!.Value);
    }

    [Fact]
    public void The_project_keeps_them_with_the_version_they_follow()
    {
        var w = Slope();
        var post = Post();
        var a = Put(w, post, new(new(100, 100), 30, true, 0));
        var b = Put(w, post, new(new(200, 100), 60, true, 0));
        var gone = Put(w, post, new(new(300, 100), 60, true, 0));
        w.PlacedPrefabs = [a with { Own = [post.Items[1] with { X = 9 }], Left = "ABC" }, b, gone];
        new DeleteObjects(gone.Objects(w)).Apply(w);
        w.Objects.Add(new WorldObject(w.NewObjectId(), 0, Matrix4x4.CreateTranslation(50, 0, 50)));
        var file = Path.Combine(Path.GetTempPath(), $"dts-linked-{Guid.NewGuid():N}{ProjectFile.Extension}");
        try
        {
            ProjectFile.Save(file, w.Snapshot(), null);
            var (read, _) = ProjectFile.Load(file);
            Assert.Equal([a.Id, b.Id], read.PlacedPrefabs.Select(p => p.Id));
            Assert.Same(read.PlacedPrefabs[0].Of, read.PlacedPrefabs[1].Of);
            Assert.True(read.PlacedPrefabs[0].Of.SameItems(post));
            Assert.Equal((post.Id, post.Print, "ABC"), (read.PlacedPrefabs[0].Of.Id, read.PlacedPrefabs[0].Of.Print, read.PlacedPrefabs[0].Left));
            Assert.Equal(w.PlacedPrefabs[0].Own, read.PlacedPrefabs[0].Own);
            Assert.Equal(w.Objects.Where(o => !o.Deleted).Select(o => (o.Id, o.Group, o.Part)), read.Objects.Select(o => (o.Id, o.Group, o.Part)));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); File.Delete(file); }
    }

    [Fact]
    public void A_prefab_file_keeps_its_id_and_parts_and_one_of_an_earlier_version_gets_the_same_each_time()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dts-linked-{Guid.NewGuid():N}{PrefabFile.Extension}");
        try
        {
            var post = Post();
            PrefabFile.Write(file, post);
            var read = PrefabFile.Read(file);
            Assert.Equal((post.Id, post.Print), (read.Id, read.Print));
            var text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), "\\s*\"(Id|Part)\":[^,]*,", "");
            Assert.DoesNotContain("\"Id\"", text);
            File.WriteAllText(file, text);
            var (one, two) = (PrefabFile.Read(file), PrefabFile.Read(file));
            Assert.Equal(one.Id, two.Id);
            Assert.Equal([1, 2, 3], one.Items.Select(i => i.Part));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Steps_gathered_become_one_or_none()
    {
        var w = Slope();
        for (int i = 0; i < 3; i++) w.Objects.Add(new WorldObject(i + 1, 0, Matrix4x4.Identity));
        var h = new EditHistory(w);
        h.Do(new DeleteObjects([0]));
        h.MarkSaved();
        h.Begin();
        Assert.False(h.CanUndo);
        h.Do(new DeleteObjects([1]));
        h.Do(new DeleteObjects([2]));
        Assert.True(h.Undo());
        Assert.False(h.Undo() && h.Undo());
        Assert.True(h.CanRedo);
        h.RollBack();
        Assert.Equal([true, false, false], w.Objects.Select(o => o.Deleted));
        Assert.False(h.CanRedo);
        Assert.False(h.IsDirty);

        h.Undo();
        h.Begin();
        Assert.False(h.CanRedo); // what was undone before is not part of it
        h.RollBack();
        Assert.True(h.CanRedo);
        h.Redo();

        h.Begin();
        h.Do(new DeleteObjects([1]));
        h.Fold("Both", new DeleteObjects([2]));
        Assert.Equal("Both", h.UndoName);
        Assert.True(h.IsDirty);
        h.Undo();
        Assert.Equal([true, false, false], w.Objects.Select(o => o.Deleted));
        Assert.False(h.IsDirty);
        h.Redo();
        Assert.All(w.Objects, o => Assert.True(o.Deleted));
    }
}
