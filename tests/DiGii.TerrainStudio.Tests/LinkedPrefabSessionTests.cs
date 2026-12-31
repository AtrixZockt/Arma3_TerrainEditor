using System.Numerics;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Linked prefabs in the editor: selected, moved and copied as a whole, opened, changed for all or for one, updated and released.</summary>
public sealed class LinkedPrefabSessionTests : IDisposable
{
    internal static readonly string House = ModelLibrary.Normalize(@"a3\structures_f\house.p3d"), Wall = ModelLibrary.Normalize(@"a3\structures_f\wall.p3d"), Lamp = ModelLibrary.Normalize(@"a3\structures_f\lamp.p3d");
    private readonly TempFolder folder = new();
    private readonly FakeDialogs dialogs = new();
    private readonly EditorSession s;
    private readonly StoredPrefab post;
    public void Dispose() => folder.Dispose();

    internal static TerrainWorld NewWorld()
    {
        var h = new float[128 * 128];
        for (int z = 0; z < 128; z++) for (int x = 0; x < 128; x++) h[z * 128 + x] = 10 + x * 0.6f + 2 * MathF.Sin(z / 9f);
        var w = new TerrainWorld("Slope", new HeightField(128, 128, 10, h));
        w.Layers.Add(new ObjectLayer("camp"));
        foreach (var (path, c, half) in new[] { (House, new Vector3(0.5f, 2, -0.25f), new Vector3(4, 2, 3)), (Wall, new Vector3(0, 1, 0), new Vector3(3, 1, 0.2f)), (Lamp, new Vector3(0, 3, 0), new Vector3(0.4f, 3, 0.4f)) })
        {
            var m = w.Models[w.Models.GetOrAdd(path)];
            (m.Center, m.BoundsMin, m.BoundsMax) = (c, -half, half);
        }
        return w;
    }

    internal static Prefab Post() => new()
    {
        Name = "Guard post", Id = "post", Items =
        [
            new() { Part = 1, Model = House },
            new() { Part = 2, Model = Wall, X = 9, Y = 2, Heading = 90, Pitch = 3, Roll = -4 },
            new() { Part = 3, Model = Wall, X = -4, Y = -9, Heading = 10, Height = 0.4f },
        ],
    };

    public LinkedPrefabSessionTests()
    {
        s = new EditorSession(HeadlessUi.Settings(folder)) { Terrain = new LoadedTerrain(NewWorld(), null, null, []), Dialogs = dialogs };
        s.Prefabs.Discard = File.Delete;
        post = s.Prefabs.Save(Post());
    }

    private TerrainWorld W => s.Terrain!.World;

    /// <summary>Drops it on the ground, as from the Assets panel, turned after that.</summary>
    internal static PlacedPrefab Drop(EditorSession s, StoredPrefab prefab, float x, float z, float turned = 0)
    {
        s.DraggedPrefab = prefab.Prefab;
        Assert.True(s.PlaceAt(new Vector3(x, s.Terrain!.World.Heights.SurfaceHeight(x, z), z)));
        s.EndPlacing();
        s.DraggedPrefab = null;
        var p = s.SelectedLinked!;
        if (turned != 0) s.PlaceLinkedAt("Turn", p, heading: turned);
        return p;
    }
    private PlacedPrefab Drop(float x, float z, float turned = 0) => Drop(s, post, x, z, turned);

    private PlacedPrefab Now(PlacedPrefab p) => s.LinkedOf(p.Id)!;
    private int Part(PlacedPrefab p, int part) => s.ObjectsOfLinked(p).Single(k => W.Objects[k].Part == part);
    private Vector2 InPrefab(PlacedPrefab p, int k) => s.FrameOf(p)!.Value.FromMap(new(Placement.ZeroPoint(W.Objects[k].Transform, W.Models[W.Objects[k].ModelIndex].Center!.Value) is var z ? z.X : 0, z.Z));

    private void Shift(int k, Vector3 by)
    {
        s.Select([k]);
        Assert.Equal([k], s.Selection);
        var drag = s.BeginDrag()!;
        s.DragMove(drag, by, vertical: by.Y != 0);
        s.EndDrag(drag);
    }

    private void AddLamp(float x, float z)
    {
        s.DraggedAsset = (Lamp, null);
        Assert.True(s.PlaceAt(new Vector3(x, W.Heights.SurfaceHeight(x, z), z)));
        s.EndPlacing();
        s.DraggedAsset = null;
    }

    /// <summary>All objects there are, to compare before and after.</summary>
    private string State() => string.Join("\n", W.Objects.Where(o => !o.Deleted).OrderBy(o => o.Id).Select(o => $"{o.Id} {o.ModelIndex} {o.Group} {o.Part} {o.Layer} {o.Transform}"));

    [Fact]
    public void What_is_dragged_in_is_one_thing_and_follows_the_prefab_only_when_linked()
    {
        var p = Drop(300, 300);
        Assert.Equal(3, s.Selection.Count);
        s.ClearSelection();
        s.Select([Part(p, 2)]);
        Assert.Equal(3, s.Selection.Count);
        Assert.Equal(p.Id, s.SelectedLinked!.Id);
        s.Select([Part(p, 3)], SelectMode.Toggle); // off again, all of it
        Assert.Empty(s.Selection);

        s.PlaceLinked = false;
        s.DraggedPrefab = post.Prefab;
        Assert.True(s.PlaceAt(new Vector3(600, 0, 600)));
        s.EndPlacing();
        s.DraggedPrefab = null;
        Assert.Null(s.SelectedLinked);
        Assert.Equal(3, s.Selection.Count);
        Assert.All(s.Selection, k => Assert.Equal(0, W.Objects[k].Group));
        Assert.Single(s.LinkedList);
        s.Undo(); s.Undo();
        Assert.Empty(s.LinkedList);
        s.Redo();
        Assert.Equal(p.Id, Assert.Single(s.LinkedList).Id);
    }

    [Fact]
    public void It_is_moved_turned_copied_and_deleted_as_a_whole()
    {
        var p = Drop(300, 300);
        s.PlaceLinkedAt("Move", p, at: new(420, 380), heading: 90);
        var f = s.FrameOf(p)!.Value;
        Assert.InRange(Vector2.Distance(f.At, new(420, 380)), 0, 0.01f);
        Assert.InRange(f.Heading, 89.95f, 90.05f);
        Assert.Equal(0, p.Differences(W, s.ObjectsOfLinked(p)));
        s.PlaceLinkedAt("Higher", p, height: 2);
        Assert.InRange(s.HeightOf(s.FrameOf(p)!.Value), 1.98f, 2.02f);
        s.PlaceLinkedAt("Back", p, height: 0);

        // Alt+drag, and the clipboard.
        var drag = s.BeginDrag(copy: true)!;
        s.DragMove(drag, new(100, 0, 0), false);
        s.EndDrag(drag);
        var copy = s.SelectedLinked!;
        Assert.NotEqual(p.Id, copy.Id);
        Assert.Equal(2, s.LinkedList.Count);
        Assert.InRange(Vector2.Distance(s.FrameOf(copy)!.Value.At, new(520, 380)), 0, 0.01f);
        s.CopySelection();
        s.Paste();
        Assert.Equal(3, s.LinkedList.Count);
        Assert.Equal(3, s.SameLinked(p).Count);
        Assert.Equal(3, s.LinkedList.SelectMany(s.ObjectsOfLinked).Select(k => W.Objects[k].Id).Distinct().Count() / 3);

        s.DeleteSelection();
        Assert.Equal(2, s.LinkedList.Count);
        s.SelectLinked(p, all: true);
        Assert.Equal(6, s.Selection.Count);
        Assert.Null(s.SelectedLinked);
        s.DeleteSelection();
        Assert.Empty(s.LinkedList);
        s.Undo();
        Assert.Equal(2, s.LinkedList.Count);
    }

    [Fact]
    public void Tools_for_single_objects_leave_it_alone()
    {
        var p = Drop(300, 300);
        var before = State();
        var drag = s.BeginDrag()!;
        s.DragScale(drag, 2);
        s.EndDrag(drag);
        Assert.Equal(before, State());
        // A locked layer holds all of it.
        s.SetLayerLocked(0, true);
        Assert.Null(s.BeginDrag());
        Assert.False(s.EditPrefab(p));
        s.DeleteSelection();
        Assert.Equal(before, State());
    }

    [Fact]
    public void A_change_applied_to_all_reaches_the_prefab_and_the_others_in_one_step()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500, 90));
        int other = -1;
        s.PlaceLinked = false;
        s.DraggedPrefab = post.Prefab;
        s.PlaceAt(new Vector3(900, 0, 300)); s.EndPlacing(); s.DraggedPrefab = null; s.PlaceLinked = true;
        other = s.Selection[0];
        var before = State();
        var file = File.ReadAllText(post.File);

        Assert.True(s.EditPrefab(a));
        Assert.True(s.IsEditingPrefab && s.CanApplyToAll);
        Assert.Equal((1f, "Editing Guard post", "2 are placed", "3"), (s.View.Dim, s.EditedName, s.EditedNote, s.EditedObjects));
        // Only its own objects can be picked.
        s.Select([other]);
        Assert.Empty(s.Selection);
        s.Select([Part(b, 1)]);
        Assert.Empty(s.Selection);
        s.SelectAll();
        Assert.Equal(3, s.Selection.Count);

        Shift(Part(a, 2), new(5, 0, 0));
        s.Select([Part(a, 3)]);
        s.DeleteSelection();
        AddLamp(300, 310);
        Assert.Equal("3, 1 changed, 1 added, 1 taken out", s.EditedObjects);
        Assert.Equal(6 + 3, W.LiveObjectCount);
        Assert.Equal(3, s.ObjectsOfLinked(b).Count);

        s.ApplyToAll();
        Assert.False(s.IsEditingPrefab);
        Assert.Equal(0, s.View.Dim);
        Assert.Equal(a.Id, s.SelectedLinked!.Id);
        var made = s.Prefabs.FindId("post")!.Prefab;
        Assert.Equal(new[] { House, Wall, Lamp }, made.Items.Select(i => i.Model));
        Assert.InRange(made.Items[1].X, 13.99f, 14.01f);
        Assert.All(s.LinkedList, p => Assert.True(!s.IsOlder(p) && p.Differences(W, s.ObjectsOfLinked(p)) == 0));
        Assert.InRange(Vector2.Distance(InPrefab(Now(b), Part(b, 2)), new(14, 2)), 0, 0.02f);
        Assert.Contains(s.ObjectsOfLinked(b), k => W.Models[W.Objects[k].ModelIndex].Path == Lamp);
        Assert.InRange(Vector2.Distance(s.FrameOf(Now(b))!.Value.At, new(600, 500)), 0, 0.02f);
        Assert.Equal("Change the prefab Guard post", s.History!.UndoName);
        var after = State();

        s.Undo();
        Assert.Equal(before, State());
        Assert.Equal(3, s.Prefabs.FindId("post")!.Prefab.Items.Count);
        Assert.Equal(file, File.ReadAllText(post.File));
        s.Redo();
        Assert.Equal(after, State());
        Assert.True(s.Prefabs.FindId("post")!.Prefab.SameItems(made));
    }

    [Fact]
    public void One_changed_alone_stays_as_it_is_until_it_is_updated_or_reset()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500, 200));
        Assert.True(s.EditPrefab(a));
        Shift(Part(a, 2), new(0, 0, 6));
        AddLamp(296, 300);
        s.KeepForThisOne();
        Assert.Equal("Change this Guard post", s.History!.UndoName);
        Assert.Equal(3, s.Prefabs.FindId("post")!.Prefab.Items.Count);
        Assert.Equal(2, Now(a).Differences(W, s.ObjectsOfLinked(a)));
        Assert.Equal(0, Now(b).Differences(W, s.ObjectsOfLinked(b)));
        Assert.False(s.IsOlder(Now(a)));

        // The other one is changed for all: this one stays as it is, all of it, and nothing asks about it.
        var c = Drop(900, 300);
        var own = W.Objects[Part(a, 2)].Transform;
        string Alone() => string.Join("\n", s.ObjectsOfLinked(a).Select(k => $"{k} {W.Objects[k].Part} {W.Objects[k].Transform}"));
        var alone = Alone();
        Assert.True(s.EditPrefab(Now(b)));
        int wall = Part(b, 3), moved = Part(b, 2);
        Shift(wall, new(4, 0, 0));
        Shift(moved, new(0, 0, 9));
        Assert.Equal("3 are placed, 1 changed alone", s.EditedNote);
        s.ApplyToAll();
        Assert.Equal(alone, Alone());
        Assert.InRange(Vector2.Distance(InPrefab(Now(c), Part(c, 3)), InPrefab(Now(b), wall)), 0, 0.02f);
        Assert.True(s.IsOlder(Now(a)) && s.IsOnItsOwn(Now(a)) && !s.IsOnItsOwn(Now(c)));
        Assert.False(s.AsksOlder);
        Assert.Equal(2, Now(a).Differences(W, s.ObjectsOfLinked(a)));

        // Updated by hand: what was not touched here follows, what was stays.
        s.UpdateLinked([Now(a)]);
        Assert.Equal(own, W.Objects[Part(a, 2)].Transform);
        Assert.InRange(Vector2.Distance(InPrefab(Now(a), Part(a, 3)), InPrefab(Now(b), wall)), 0, 0.02f);
        Assert.Equal(4, s.ObjectsOfLinked(a).Count);

        // Taken back, from before that update: it is as the prefab is now.
        s.Undo();
        Assert.Equal(alone, Alone());
        s.ResetLinked(Now(a));
        Assert.False(s.IsOlder(Now(a)));
        Assert.InRange(Vector2.Distance(InPrefab(Now(a), Part(a, 3)), InPrefab(Now(b), wall)), 0, 0.02f);
        Assert.Equal(0, Now(a).Differences(W, s.ObjectsOfLinked(a)));
        Assert.Equal(3, s.ObjectsOfLinked(a).Count);
        Assert.InRange(Vector2.Distance(InPrefab(Now(a), Part(a, 2)), InPrefab(Now(b), moved)), 0, 0.02f);
        s.Undo();
        Assert.Equal(own, W.Objects[Part(a, 2)].Transform);
        Assert.Equal(2, Now(a).Differences(W, s.ObjectsOfLinked(a)));
    }

    [Fact]
    public async Task Cancelled_everything_is_as_it_was_and_escape_asks_when_there_is_something_to_lose()
    {
        var a = Drop(300, 300);
        var before = State();
        string undo = s.History!.UndoName!;
        s.EditPrefab(a);
        await s.LeavePrefabEditAsync();
        Assert.False(s.IsEditingPrefab);
        Assert.Equal("", dialogs.Confirmed);

        s.EditPrefab(a);
        Shift(Part(a, 1), new(3, 0, 0));
        AddLamp(300, 310);
        s.Undo();
        Assert.Equal(3, s.ObjectsOfLinked(a).Count);
        s.Undo();
        Assert.False(s.History.CanUndo); // not past the point where it was opened
        s.Redo();
        await s.LeavePrefabEditAsync(); // not confirmed
        Assert.True(s.IsEditingPrefab);
        dialogs.ConfirmAnswers.Enqueue(true);
        await s.LeavePrefabEditAsync();
        Assert.False(s.IsEditingPrefab);
        Assert.Equal(before, State());
        Assert.Equal(undo, s.History.UndoName);
        Assert.False(s.History.CanRedo);
    }

    [Fact]
    public async Task What_was_changed_can_become_a_prefab_of_its_own()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500));
        s.EditPrefab(a);
        AddLamp(300, 310);
        dialogs.TextAnswers.Enqueue("Lit post");
        await s.SaveEditedAsNewAsync();
        Assert.False(s.IsEditingPrefab);
        Assert.Equal(new[] { "Guard post", "Lit post" }, s.Prefabs.All.Select(p => p.Name));
        Assert.Equal("Lit post", s.NameOf(Now(a)));
        Assert.Equal(("Guard post", 3), (s.NameOf(Now(b)), s.ObjectsOfLinked(b).Count));
        Assert.Single(s.SameLinked(Now(a)));
        Assert.Equal(0, Now(a).Differences(W, s.ObjectsOfLinked(a)));

        // And one takes the place of another.
        s.SwapLinked(Now(b), s.Prefabs.Find("Lit post")!);
        Assert.Equal(2, s.SameLinked(Now(a)).Count);
        Assert.Equal(4, s.ObjectsOfLinked(b).Count);
        Assert.InRange(Vector2.Distance(s.FrameOf(Now(b))!.Value.At, new(600, 500)), 0, 0.02f);
    }

    [Fact]
    public async Task One_changed_elsewhere_is_asked_about_once_and_saved_with_the_terrain()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500));
        Assert.False(s.AsksOlder);
        var path = folder.File("t.dtsproj");
        Assert.True(await s.SaveAsync(path));

        // Changed by another terrain.
        s.Prefabs.Change(Post().With([.. Post().Items, new() { Part = 9, Model = Lamp, Y = 7 }]));
        Assert.Equal("Guard post was changed. 2 are placed here as they were before.", s.OlderText);
        s.LeaveOlder();
        Assert.False(s.AsksOlder);
        Assert.True(s.IsOlder(Now(a)));
        Assert.True(s.EditPrefab(Now(a)));
        Assert.False(s.CanApplyToAll);
        s.ApplyToAll();
        Assert.True(s.IsEditingPrefab);
        s.CancelPrefabEdit();
        s.UpdateLinked([Now(a)]);
        Assert.False(s.IsOlder(Now(a)));
        Assert.Equal((4, 3), (s.ObjectsOfLinked(a).Count, s.ObjectsOfLinked(b).Count));
        s.Undo(); s.Undo();
        Assert.True(s.AsksOlder);
        s.UpdateOlder();
        Assert.False(s.AsksOlder);
        Assert.Equal((4, 4), (s.ObjectsOfLinked(a).Count, s.ObjectsOfLinked(b).Count));
        s.Undo();

        // Opened again: asked, in the words for that.
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        await s.OpenAsync(path);
        Assert.Equal(2, s.LinkedList.Count);
        Assert.Equal("Guard post was changed since this terrain was last open. 2 are placed here as they were before.", s.OlderText);
    }

    [Fact]
    public async Task Another_tool_or_saving_keeps_the_change_in_this_one()
    {
        var a = Drop(300, 300);
        s.EditPrefab(a);
        Shift(Part(a, 2), new(5, 0, 0));
        s.Tool = EditTool.Zone;
        Assert.False(s.IsEditingPrefab);
        Assert.Equal(EditTool.Zone, s.Tool);
        Assert.Equal(1, Now(a).Differences(W, s.ObjectsOfLinked(a)));

        Assert.True(s.EditPrefab(Now(a)));
        Assert.True(s.IsTransformTool);
        Shift(Part(a, 3), new(5, 0, 0));
        Assert.True(await s.SaveAsync(folder.File("x.dtsproj")));
        Assert.False(s.IsEditingPrefab || s.IsDirty);
        Assert.Equal(2, Now(a).Differences(W, s.ObjectsOfLinked(a)));

        // Nothing left of it: undo or cancel.
        s.EditPrefab(Now(a));
        s.SelectAll();
        s.DeleteSelection();
        s.ApplyToAll();
        Assert.True(s.IsEditingPrefab);
        s.Tool = EditTool.Zone;
        Assert.Equal(3, s.ObjectsOfLinked(a).Count);
    }

    [Fact]
    public async Task What_a_check_puts_right_in_one_of_them_is_a_change_of_that_one()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500));
        s.EditPrefab(a);
        Shift(Part(a, 1), new(0, 6, 0));
        s.KeepForThisOne();
        var own = Now(a);
        await s.CheckAsync();
        var air = s.Findings.Where(f => f.Kind == CheckKind.InTheAir && f.Object == Part(a, 1)).ToList();
        Assert.Single(air);
        await s.FixAsync(air, CheckFix.ToGround);
        Assert.InRange(Placement.HeightAboveGround(W.Objects[Part(a, 1)].Transform, W.Models[0].Center!.Value, W.Heights), -0.01f, 0.01f);
        Assert.NotEqual(own, Now(a));
        // The rest is where it was. It is not updated with the others, and when it is by hand, that does not lift it again.
        s.Prefabs.Change(Post().With([.. Post().Items, new() { Part = 9, Model = Lamp, Y = 7 }]));
        Assert.Equal(b.Id, Assert.Single(s.OlderToAsk).Id);
        s.UpdateOlder();
        Assert.Equal((3, 4), (s.ObjectsOfLinked(a).Count, s.ObjectsOfLinked(b).Count));
        s.UpdateLinked([Now(a)]);
        Assert.InRange(Placement.HeightAboveGround(W.Objects[Part(a, 1)].Transform, W.Models[0].Center!.Value, W.Heights), -0.01f, 0.01f);
        Assert.Equal((4, 4), (s.ObjectsOfLinked(a).Count, s.ObjectsOfLinked(b).Count));
    }

    [Fact]
    public void Released_they_are_ordinary_objects()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500));
        var places = s.ObjectsOfLinked(a).Select(k => W.Objects[k].Transform).ToList();
        int k = Part(a, 1);
        s.ReleaseLinked([a]);
        Assert.Equal(b.Id, Assert.Single(s.LinkedList).Id);
        Assert.Equal(3, s.Selection.Count);
        Assert.Equal(places, s.Selection.Select(i => W.Objects[i].Transform));
        s.Select([k]);
        Assert.Equal([k], s.Selection);
        s.Undo();
        Assert.Equal(2, s.LinkedList.Count);
        s.Select([k]);
        Assert.Equal(3, s.Selection.Count);
    }

    [Fact]
    public void Its_prefab_deleted_or_renamed_it_goes_on_as_it_is()
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500));
        s.Prefabs.Rename(post, "Checkpoint");
        Assert.Equal("Checkpoint", s.NameOf(a));
        s.Prefabs.Delete(s.Prefabs.FindId("post")!);
        Assert.Equal("Guard post", s.NameOf(a));
        Assert.False(s.AsksOlder);
        s.EditPrefab(a);
        AddLamp(300, 310);
        s.ApplyToAll();
        Assert.Equal((4, 4), (s.ObjectsOfLinked(a).Count, s.ObjectsOfLinked(b).Count));
        Assert.Empty(s.Prefabs.All);
    }

    [Fact]
    public Task The_inspector_and_the_tree_know_them() => HeadlessUi.Run(() =>
    {
        var (a, b) = (Drop(300, 300), Drop(600, 500, 90));
        var inspector = new InspectorViewModel(s);
        var tree = new HierarchyViewModel(s);
        Assert.Equal((true, false, false, true), (inspector.HasLinked, inspector.HasGroup, inspector.HasObject, inspector.HasLayer));
        Assert.Equal(("Guard post", "Linked prefab, 3 objects"), (inspector.Heading, inspector.ShortPath));
        var l = inspector.Linked;
        Assert.Equal(("600.00", "500.00", "0.00", "90"), (l.PosX, l.PosY, l.PosZ, l.HeadingValue));
        Assert.Equal(("2 on this terrain", "Select all 2", false, false), (l.PlacedText, l.SelectText, l.HasOwn, l.IsOlder));
        l.PosX = "640";
        l.HeadingValue = "-90";
        Assert.Equal(("640.00", "270"), (l.PosX, l.HeadingValue));
        l.EditCommand.Execute(null);
        Assert.True(l.IsEditing && !l.IsOne && !inspector.HasNothing);
        Assert.Equal("Guard post", inspector.Heading);
        s.Select([Part(b, 2)]);
        Assert.True(inspector.HasObject);
        s.DeleteSelection();
        s.KeepForThisOne();
        Assert.True(l.IsOne);
        Assert.Equal("Linked prefab, 2 objects", inspector.ShortPath);

        HeadlessUi.Pump(3);
        var row = tree.Rows.Single(r => r.Kind == HierarchyKind.Prefab);
        Assert.Equal(("Guard post", "2", true), (row.Name, row.CountText, row.IsOpen));
        var placed = tree.Rows.Where(r => r.Kind == HierarchyKind.Placed).ToList();
        Assert.Equal(new[] { "300, 300", "640, 500" }, placed.Select(r => r.Name));
        Assert.Equal(b.Id, tree.SelectedRow?.Placed?.Id);
        tree.SelectedRow = placed[0];
        Assert.Equal(a.Id, s.SelectedLinked?.Id);
        Assert.Equal(a.Id, tree.SelectedRow?.Placed?.Id);
        tree.SelectPlacedCommand.Execute(row);
        Assert.Equal(5, s.Selection.Count);
    });
}
