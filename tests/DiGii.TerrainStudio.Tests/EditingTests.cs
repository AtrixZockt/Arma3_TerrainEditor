using System.Numerics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The edit model: rotations, placement on the ground, undo, layers.</summary>
public class EditModelTests
{
    [Theory]
    [InlineData(0, 0, 0, 1)]
    [InlineData(37.5, 0, 0, 1)]
    [InlineData(350, -20, 15, 1.3)]
    [InlineData(123.4, 8.5, -4.25, 0.75)]
    [InlineData(271, 30, 0, 2)]
    public void Rotation_angles_come_back_from_the_matrix(double heading, double pitch, double roll, double scale)
    {
        var m = ObjectRotation.Compose(new Vector3(100, 20, 300), heading, pitch, roll, scale);
        var a = ObjectRotation.Angles(m);
        Assert.Equal(heading, a.Heading, 3);
        Assert.Equal(pitch, a.Pitch, 3);
        Assert.Equal(roll, a.Roll, 3);
        Assert.Equal(scale, a.Scale, 4);
    }

    [Fact]
    public void Turning_about_the_vertical_adds_to_the_heading()
    {
        var m = ObjectRotation.Compose(new Vector3(10, 0, 10), 10, 0, 0, 1);
        var turned = Placement.TurnAbout(m, new Vector3(10, 0, 10), 30);
        Assert.Equal(40, ObjectRotation.Angles(turned).Heading, 3);
        Assert.Equal(new Vector3(10, 0, 10), turned.Translation);
    }

    /// <summary>Ground rising 1 m in 5 to the east: an object moved east keeps its height over the ground.</summary>
    private static HeightField Slope() => new(64, 64, 10, Enumerable.Range(0, 64 * 64).Select(i => 2f * (i % 64)).ToArray());

    [Fact]
    public void Moving_on_a_slope_keeps_the_height_over_the_ground()
    {
        var heights = Slope();
        var center = new Vector3(0, 3, 0); // the zero point 3 m under the box middle
        var start = Placement.SetHeightAboveGround(Matrix4x4.CreateTranslation(200, 0, 200), center, 0.5f, heights);
        Assert.Equal(0.5f, Placement.HeightAboveGround(start, center, heights), 3);

        var moved = Placement.MoveBy(start, center, new Vector3(55, 0, 12), heights, onGround: true, tiltWithSlope: false);
        Assert.Equal(0.5f, Placement.HeightAboveGround(moved, center, heights), 3);
        Assert.Equal(255, moved.M41, 3);
        Assert.Equal(212, moved.M43, 3);
        Assert.Equal(0, ObjectRotation.Angles(moved).Pitch, 3); // upright stays upright

        var tilted = Placement.MoveBy(start, center, new Vector3(55, 0, 12), heights, onGround: true, tiltWithSlope: true);
        Assert.Equal(0.5f, Placement.HeightAboveGround(tilted, center, heights), 3);
        var a = ObjectRotation.Angles(tilted);
        var expected = ObjectRotation.Along(heights.Normal(255, 212));
        Assert.Equal(expected.Pitch, a.Pitch, 2);
        Assert.Equal(expected.Roll, a.Roll, 2);
        Assert.True(Math.Abs(a.Pitch) + Math.Abs(a.Roll) > 5, "the slope is 11°: the object leans");

        var free = Placement.MoveBy(start, center, new Vector3(0, 4, 0), heights, onGround: false, tiltWithSlope: false);
        Assert.Equal(4.5f, Placement.HeightAboveGround(free, center, heights), 3);
    }

    private static TerrainWorld World3Layers()
    {
        var world = new TerrainWorld("t", new HeightField(64, 64, 10, new float[64 * 64]));
        world.Layers.Add(new ObjectLayer("houses"));
        world.Layers.Add(new ObjectLayer("trees"));
        int m = world.Models.GetOrAdd(@"a3\structures_f\house.p3d");
        for (int k = 0; k < 9; k++)
            world.Objects.Add(new WorldObject(k + 1, m, Matrix4x4.CreateTranslation(10 * k, 0, 5), k % 3));
        return world;
    }

    private static string Snapshot(TerrainWorld w) =>
        string.Join("|", w.Layers.Select(l => $"{l.Name}:{l.Visible}:{l.Locked}")) + "#" +
        string.Join("|", w.Objects.Select(o => $"{o.Id},{o.ModelIndex},{o.Layer},{o.Deleted},{o.Transform}"));

    [Fact]
    public void Undo_and_redo_restore_transforms_and_the_saved_mark()
    {
        var world = World3Layers();
        var history = new EditHistory(world);
        var changes = new List<ObjectChange>();
        history.Changed += changes.Add;
        var before = world.Objects[4].Transform;
        var after = Matrix4x4.CreateTranslation(1, 2, 3);
        history.Do(new TransformObjects("Move object", [4], [before], [after]));
        Assert.True(history.IsDirty);
        Assert.Equal(after, world.Objects[4].Transform);
        Assert.Equal("Move object", history.UndoName);

        Assert.True(history.Undo());
        Assert.Equal(before, world.Objects[4].Transform);
        Assert.False(history.IsDirty);
        Assert.Equal("Move object", history.RedoName);

        Assert.True(history.Redo());
        Assert.Equal(after, world.Objects[4].Transform);
        history.MarkSaved();
        Assert.False(history.IsDirty);
        history.Undo();
        Assert.True(history.IsDirty);
        Assert.Equal(4, changes.Count);
        Assert.All(changes, c => Assert.Equal(new[] { 4 }, c.Objects));
    }

    [Fact]
    public void Deleting_a_layer_and_undoing_it_restores_everything()
    {
        var world = World3Layers();
        // One object of the layer was deleted before: undo must leave it deleted.
        var o1 = world.Objects[1];
        o1.Deleted = true;
        world.Objects[1] = o1;
        var history = new EditHistory(world);
        var start = Snapshot(world);

        history.Do(new DeleteLayer(world, 1));
        Assert.Equal(new[] { ObjectLayer.DefaultName, "trees" }, world.Layers.Select(l => l.Name).ToArray());
        Assert.All(new[] { 1, 4, 7 }, k => Assert.True(world.Objects[k].Deleted));
        Assert.All(new[] { 2, 5, 8 }, k => Assert.Equal(1, world.Objects[k].Layer)); // "trees" moved up one
        Assert.Equal(6, world.LiveObjectCount);

        history.Undo();
        Assert.Equal(start, Snapshot(world));
        history.Redo();
        history.Undo();
        Assert.Equal(start, Snapshot(world));
    }

    [Fact]
    public void Added_objects_keep_their_place_through_undo_and_redo()
    {
        var world = World3Layers();
        var history = new EditHistory(world);
        var add = new AddObjects("Paste 2 objects", [
            new WorldObject(world.NewObjectId(), 0, Matrix4x4.CreateTranslation(1, 0, 1), 2),
            new WorldObject(world.NewObjectId(), 0, Matrix4x4.CreateTranslation(2, 0, 2), 2)]);
        history.Do(add);
        Assert.Equal(9, add.First);
        Assert.Equal(11, world.Objects.Count);
        Assert.Equal(new[] { 10, 11 }, world.Objects.Skip(9).Select(o => o.Id).ToArray());
        history.Undo();
        Assert.Equal(11, world.Objects.Count); // kept, marked: indices of later edits stay right
        Assert.Equal(9, world.LiveObjectCount);
        history.Redo();
        Assert.Equal(11, world.LiveObjectCount);
        Assert.Equal(new Vector3(2, 0, 2), world.Objects[10].Position);
        Assert.Equal(12, world.NewObjectId());
    }

    [Fact]
    public void The_history_forgets_its_oldest_steps_past_its_limit()
    {
        var world = World3Layers();
        var history = new EditHistory(world, limit: 3);
        for (int i = 0; i < 5; i++)
            history.Do(new TransformObjects("Move", [0], [world.Objects[0].Transform], [Matrix4x4.CreateTranslation(i, 0, 0)]));
        int undone = 0;
        while (history.Undo()) undone++;
        Assert.Equal(3, undone);
        Assert.Equal(1, world.Objects[0].Position.X); // the state after the second move
        Assert.True(history.IsDirty); // the saved state can no longer be reached
    }
}

/// <summary>Selection, dragging, copy and paste, layers and saving through the editor session.</summary>
public class SessionEditingTests
{
    /// <summary>A flat terrain at 5 m with a model whose zero point lies 2 m under its box middle.</summary>
    internal static (EditorSession Session, TerrainWorld World) Open(TempFolder t, int objects = 4)
    {
        var world = new TerrainWorld("Edit", new HeightField(256, 256, 10, Enumerable.Repeat(5f, 256 * 256).ToArray()));
        world.Layers.Add(new ObjectLayer("houses"));
        int m = world.Models.GetOrAdd(@"a3\structures_f\house.p3d");
        world.Models[m].Center = new Vector3(0, 2, 0);
        world.Models[m].BoundsMin = new Vector3(-4, -2, -3);
        world.Models[m].BoundsMax = new Vector3(4, 2, 3);
        for (int k = 0; k < objects; k++)
            world.Objects.Add(new WorldObject(k + 1, m, Matrix4x4.CreateTranslation(1000 + 20 * k, 7, 1000), 1));
        var session = new EditorSession(HeadlessUi.Settings(t));
        session.Terrain = new LoadedTerrain(world, null, null, []);
        return (session, world);
    }

    internal static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    [Fact]
    public Task Alt_drag_copies_and_one_undo_takes_the_copy_back() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.SnapMove = false;
        s.Select([0]);
        var original = world.Objects[0].Transform;

        var drag = s.BeginDrag(copy: true)!;
        Assert.Equal(new[] { 4 }, drag.Objects);
        Assert.Equal(new[] { 4 }, s.Selection);
        s.DragMove(drag, new Vector3(10, 3, 0), vertical: false);
        s.EndDrag(drag);

        Assert.Equal(original, world.Objects[0].Transform);
        Assert.Equal(original.Translation + new Vector3(10, 0, 0), world.Objects[4].Position); // on the ground: height kept
        Assert.Equal("Copy and move object", s.History!.UndoName);
        Assert.True(s.IsDirty);
        Assert.EndsWith("— DiGii Terrain Studio", s.Title);
        Assert.Contains("Edit*", s.Title);

        s.Undo();
        Assert.True(world.Objects[4].Deleted);
        Assert.Equal(4, world.LiveObjectCount);
        Assert.Empty(s.Selection); // the copy was selected and is gone
        s.Redo();
        Assert.Equal(original.Translation + new Vector3(10, 0, 0), world.Objects[4].Position);
        Assert.False(world.Objects[4].Deleted);
    });

    [Fact]
    public Task Undo_or_another_step_during_a_drag_ends_the_drag_first() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.SnapMove = false;
        s.Select([0]);
        var original = world.Objects[0].Transform;
        var drag = s.BeginDrag()!;
        s.DragMove(drag, new Vector3(10, 0, 0), vertical: false);
        s.Undo(); // the mouse button is still down
        Assert.True(drag.Ended);
        Assert.Equal(original, world.Objects[0].Transform);
        s.DragMove(drag, new Vector3(20, 0, 0), vertical: false);
        s.EndDrag(drag);
        Assert.Equal(original, world.Objects[0].Transform);
        Assert.False(s.CanUndo);
        Assert.Equal("Redo Move object", s.RedoText);

        drag = s.BeginDrag()!;
        s.DragMove(drag, new Vector3(10, 0, 0), vertical: false);
        s.DeleteSelection();
        s.EndDrag(drag);
        s.Undo();
        Assert.Equal((false, original.M41 + 10), (world.Objects[0].Deleted, world.Objects[0].Transform.M41));
        s.Undo();
        Assert.Equal(original, world.Objects[0].Transform);
        Assert.False(s.CanUndo);
    });

    [Fact]
    public Task What_is_changed_while_saving_still_counts_as_unsaved() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var file = t.File("s.dtsproj");
        s.Select([0]);
        s.DeleteSelection();
        var save = s.SaveAsync(file);
        s.Select([1]);
        s.DeleteSelection();
        world.Layers[1].Name = "Later";
        Assert.True(s.IsDirty);
        Assert.True(await save);
        Assert.True(s.IsDirty);
        var saved = Formats.Project.ProjectFile.Load(file).World;
        Assert.Equal((3, 2), (saved.LiveObjectCount, world.LiveObjectCount));
        Assert.NotEqual("Later", saved.Layers[1].Name);
        s.Undo();
        Assert.False(s.IsDirty); // back at what the file holds

        // Until the file is written nothing counts as saved; a save that fails leaves it so.
        s.Select([2]);
        s.DeleteSelection();
        save = s.SaveAsync(file);
        Assert.True(s.IsDirty);
        var second = s.SaveAsync(file);
        Assert.True(await save && await second);
        Assert.False(s.IsDirty);
        s.Undo();
        Directory.CreateDirectory(t.File("folder.dtsproj"));
        Assert.False(await s.SaveAsync(t.File("folder.dtsproj")));
        Assert.True(s.IsDirty);
        Assert.Equal(file, s.ProjectPath);
    });

    [Fact]
    public Task An_alt_click_that_moves_nothing_leaves_no_copy() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.Select([1]);
        var drag = s.BeginDrag(copy: true)!;
        s.EndDrag(drag);
        Assert.Equal(4, world.LiveObjectCount);
        Assert.Equal(new[] { 1 }, s.Selection);
        Assert.False(s.CanUndo);
    });

    [Fact]
    public Task Snapping_rounds_moves_and_turns_and_ctrl_does_the_opposite() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.Select([0, 1]);
        s.SnapMove = true;
        s.MoveStep = 2;
        var start = world.Objects[0].Position;
        var drag = s.BeginDrag()!;
        s.DragMove(drag, new Vector3(3.2f, 0, -0.7f), vertical: false);
        Assert.Equal(start + new Vector3(4, 0, 0), world.Objects[0].Position);
        s.DragMove(drag, new Vector3(3.2f, 0, -0.7f), vertical: false, invertSnap: true);
        Assert.Equal(start.X + 3.2f, world.Objects[0].Position.X, 4);
        s.CancelDrag(drag);
        Assert.Equal(start, world.Objects[0].Position);
        Assert.False(s.CanUndo);

        s.Select([2]);
        s.SnapRotation = true;
        s.RotationStep = 15;
        drag = s.BeginDrag()!;
        s.DragTurn(drag, 20);
        Assert.Equal(15, ObjectRotation.Angles(world.Objects[2].Transform).Heading, 3);
        s.DragTurn(drag, 20, invertSnap: true);
        Assert.Equal(20, ObjectRotation.Angles(world.Objects[2].Transform).Heading, 3);
        s.EndDrag(drag);
        Assert.Equal("Rotate object", s.History!.UndoName);
        // One object turns in place, about its own zero point.
        Near(new Vector3(1040, 5, 1000), Placement.ZeroPoint(world.Objects[2].Transform, s.CenterOf(2)));
    });

    [Fact]
    public Task Scaling_a_group_keeps_each_object_on_the_ground() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.Select([0, 1, 2]);
        var drag = s.BeginDrag()!;
        s.DragScale(drag, 2);
        s.EndDrag(drag);
        foreach (int k in new[] { 0, 1, 2 })
        {
            Assert.Equal(2, ObjectRotation.Angles(world.Objects[k].Transform).Scale, 4);
            Assert.Equal(0, Placement.HeightAboveGround(world.Objects[k].Transform, s.CenterOf(k), world.Heights), 3);
        }
        // Spread out from their middle (object 1 stood in the middle).
        Assert.Equal(1020 - 40, Placement.ZeroPoint(world.Objects[0].Transform, s.CenterOf(0)).X, 3);
        Assert.Equal("Scale 3 objects", s.History!.UndoName);
    });

    [Fact]
    public Task Locked_layers_are_selectable_but_not_changed() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.SetLayerLocked(1, true);
        s.Select([0, 1]);
        Assert.Equal(2, s.Selection.Count);
        Assert.Null(s.BeginDrag());
        Assert.Null(s.EditablePivot());
        s.DeleteSelection();
        Assert.Equal(4, world.LiveObjectCount);
        Assert.True(s.IsDirty); // locking is a change to save
        s.SetLayerLocked(1, false);
        s.DeleteSelection();
        Assert.Equal(2, world.LiveObjectCount);
        Assert.Empty(s.Selection);
    });

    [Fact]
    public Task Paste_puts_the_copies_at_the_cursor_as_high_over_the_ground() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        // Object 0 floats 1.5 m over the ground.
        var o = world.Objects[0];
        o.Transform.M42 += 1.5f;
        world.Objects[0] = o;
        s.Select([0, 1]);
        s.CopySelection();
        s.CursorGround = new Vector3(1500, 5, 700);
        s.Paste();
        Assert.Equal(6, world.LiveObjectCount);
        Assert.Equal(new[] { 4, 5 }, s.Selection);
        // The copies' middle lands at the cursor; each keeps its height over the ground.
        var mid = (Placement.ZeroPoint(world.Objects[4].Transform, s.CenterOf(4)) + Placement.ZeroPoint(world.Objects[5].Transform, s.CenterOf(5))) / 2;
        Assert.Equal(1500, mid.X, 3);
        Assert.Equal(700, mid.Z, 3);
        Assert.Equal(1.5f, Placement.HeightAboveGround(world.Objects[4].Transform, s.CenterOf(4), world.Heights), 3);
        Assert.Equal(0f, Placement.HeightAboveGround(world.Objects[5].Transform, s.CenterOf(5), world.Heights), 3);
        Assert.Equal(1, world.Objects[4].Layer);
        Assert.NotEqual(world.Objects[0].Id, world.Objects[4].Id);
    });

    [Fact]
    public Task Deleted_objects_are_not_saved_and_saving_clears_the_star() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.Select([1, 2]);
        s.DeleteSelection();
        s.AddLayer("new things");
        s.RenameLayer(2, "new things renamed");
        Assert.True(s.IsDirty);
        var path = t.File("edit.dtsproj");
        Assert.True(await s.SaveAsync(path));
        Assert.False(s.IsDirty);
        Assert.DoesNotContain("*", s.Title);

        var (back, _) = ProjectFile.Load(path);
        Assert.Equal(2, back.Objects.Count);
        Assert.Equal(new[] { 1, 4 }, back.Objects.Select(x => x.Id).ToArray());
        Assert.Equal("new things renamed", back.Layers[^1].Name);

        s.Undo(); // the layer
        Assert.True(s.IsDirty);
        s.Undo(); // the delete
        Assert.Equal(4, world.LiveObjectCount);
    });

    [Fact]
    public Task Moving_the_selection_to_another_layer_is_undone() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        int layersChanged = 0;
        s.LayersChanged += () => layersChanged++;
        s.Select([0, 3]);
        s.MoveSelectionToLayer(0);
        Assert.Equal(0, world.Objects[0].Layer);
        Assert.Equal(0, world.Objects[3].Layer);
        Assert.Equal(1, world.Objects[1].Layer);
        Assert.True(layersChanged > 0);
        s.Undo();
        Assert.All(world.Objects, o => Assert.Equal(1, o.Layer));
    });

    [Fact]
    public Task Inspector_fields_change_the_object_as_one_undo_step_each() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var inspector = new InspectorViewModel(s);
        s.Select([1]);
        Assert.True(inspector.HasObject);
        Assert.Equal("1020.00", inspector.PosX);
        Assert.Equal("0.00", inspector.PosZ);
        Assert.Equal("0", inspector.HeadingValue);

        inspector.PosX = "1 025,5";
        Assert.Equal(1025.5f, world.Objects[1].Position.X, 3);
        Assert.Equal("1025.50", inspector.PosX);
        inspector.PosZ = "2";
        Assert.Equal(2, Placement.HeightAboveGround(world.Objects[1].Transform, s.CenterOf(1), world.Heights), 3);
        inspector.HeadingValue = "90°";
        Assert.Equal(90, ObjectRotation.Angles(world.Objects[1].Transform).Heading, 3);
        // Turning keeps the zero point where it is.
        Near(new Vector3(1025.5f, 7, 1000), Placement.ZeroPoint(world.Objects[1].Transform, s.CenterOf(1)));
        inspector.ScaleValue = "abc"; // not a number: nothing happens
        Assert.Equal(1, ObjectRotation.Angles(world.Objects[1].Transform).Scale, 4);
        Assert.Equal("1", inspector.ScaleValue);

        s.Undo();
        s.Undo();
        s.Undo();
        Assert.Equal(Matrix4x4.CreateTranslation(1020, 7, 1000), world.Objects[1].Transform);
        Assert.Equal("1020.00", inspector.PosX);

        s.Select([1, 2]);
        Assert.True(inspector.HasGroup);
        Assert.False(inspector.HasObject);
        Assert.Equal("2 objects selected", inspector.Heading);
    });

    [Fact]
    public Task Hierarchy_menus_add_rename_lock_and_delete_layers() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var dialogs = new FakeDialogs();
        s.Dialogs = dialogs;
        var hierarchy = new HierarchyViewModel(s);
        Assert.Equal(2, hierarchy.Nodes.Count);
        HierarchyRow Houses() => hierarchy.Rows.Single(r => r.Node == hierarchy.Nodes[1]);
        hierarchy.ToggleOpenCommand.Execute(Houses());

        dialogs.TextAnswers.Enqueue("Pier");
        await hierarchy.NewLayerCommand.ExecuteAsync(null);
        await HeadlessUi.Until(() => hierarchy.Nodes.Count == 3);
        Assert.Equal("Pier", hierarchy.Nodes[2].Name);
        Assert.Equal(2, s.ActiveLayer); // a new layer is where new objects go
        Assert.True(Houses().IsOpen, "open layers stay open when the tree is rebuilt");

        dialogs.TextAnswers.Enqueue("Harbour pier");
        await hierarchy.RenameLayerCommand.ExecuteAsync(hierarchy.Nodes[2]);
        await HeadlessUi.Until(() => hierarchy.Nodes[2].Name == "Harbour pier");

        s.Select([0]);
        hierarchy.MoveSelectionHereCommand.Execute(hierarchy.Nodes[2]);
        await HeadlessUi.Until(() => hierarchy.Nodes[2].Count == 1);

        hierarchy.ToggleLockCommand.Execute(hierarchy.Nodes[1]);
        await HeadlessUi.Until(() => hierarchy.Nodes[1].Locked);

        // Deleting a layer with objects asks first; "no" keeps it.
        dialogs.ConfirmAnswers.Enqueue(false);
        await hierarchy.DeleteLayerCommand.ExecuteAsync(hierarchy.Nodes[2]);
        Assert.Equal(3, world.Layers.Count);
        dialogs.ConfirmAnswers.Enqueue(true);
        await hierarchy.DeleteLayerCommand.ExecuteAsync(hierarchy.Nodes[2]);
        await HeadlessUi.Until(() => hierarchy.Nodes.Count == 2);
        Assert.True(world.Objects[0].Deleted);

        hierarchy.SelectAllInCommand.Execute(hierarchy.Nodes[1]);
        Assert.Equal(new[] { 1, 2, 3 }, s.Selection);
    });

    [Fact]
    public Task Closing_with_changes_asks_to_save() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var dialogs = new FakeDialogs();
        var m = new MainWindowViewModel(s, dialogs);
        await m.CloseTerrainCommand.ExecuteAsync(null);
        Assert.Null(s.Terrain); // nothing changed: no question
        Assert.Equal(0, dialogs.SaveQuestions);

        s.Terrain = new LoadedTerrain(world, null, null, []);
        s.Select([0]);
        s.DeleteSelection();
        await m.CloseTerrainCommand.ExecuteAsync(null); // no answer queued: Cancel
        Assert.Equal(1, dialogs.SaveQuestions);
        Assert.NotNull(s.Terrain);

        dialogs.SaveAnswers.Enqueue(SaveChoice.Save);
        dialogs.Answers.Enqueue(t.File("saved.dtsproj")); // never saved: asks where
        await m.CloseTerrainCommand.ExecuteAsync(null);
        Assert.Null(s.Terrain);
        Assert.True(File.Exists(t.File("saved.dtsproj")));
        var (saved, _) = ProjectFile.Load(t.File("saved.dtsproj"));
        Assert.Equal(3, saved.Objects.Count);
    });
}

/// <summary>The scene view's mouse and keys: handles, clicks, the selection box, tool keys, undo.</summary>
public class SceneEditingTests
{
    [Fact]
    public Task Handles_clicks_and_boxes_edit_the_scene() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = SessionEditingTests.Open(t);
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        Assert.True(viewport.Bounds.Width > 400, "the editor shows once a terrain is open");
        float w = (float)viewport.Bounds.Width, h = (float)viewport.Bounds.Height;
        viewport.Camera.LookAt(new Vector3(1030, 5, 1000), 0, -0.6f, 90);
        Point ToWindow(Vector3 p)
        {
            var sp = viewport.Camera.WorldToScreen(p, w, h)!.Value;
            return viewport.TranslatePoint(new Point(sp.X, sp.Y), window)!.Value;
        }

        // Click an object: selected, and the move gizmo stands on its zero point.
        var house1 = ToWindow(world.Objects[1].Position);
        window.MouseDown(house1, MouseButton.Left);
        window.MouseUp(house1, MouseButton.Left);
        HeadlessUi.Pump(2);
        Assert.Equal(new[] { 1 }, s.Selection);
        Assert.Equal(GizmoMode.Move, s.View.Gizmo?.Mode);
        var origin = s.View.Gizmo!.Origin;
        SessionEditingTests.Near(new Vector3(1020, 5, 1000), origin);
        EditorWindowTests.Shot(window, "edit-one.png");

        // Hover the red arrow, then drag it to the right: the object moves east only.
        float size = GizmoState.SizeFor(viewport.Camera, origin, h);
        var onX = ToWindow(origin + Vector3.UnitX * size * 0.6f);
        window.MouseMove(onX);
        HeadlessUi.Pump(1);
        Assert.Equal(GizmoHandle.AxisX, viewport.Gizmo.Hot);
        window.MouseDown(onX, MouseButton.Left);
        window.MouseMove(onX + new Point(40, 0));
        window.MouseMove(onX + new Point(90, 3));
        window.MouseUp(onX + new Point(90, 3), MouseButton.Left);
        HeadlessUi.Pump(2);
        var moved = world.Objects[1].Position;
        Assert.True(moved.X > 1022, $"moved east to {moved.X}");
        Assert.Equal(1000, moved.Z, 3);
        Assert.Equal(7, moved.Y, 3);
        Assert.Equal("Move object", s.History!.UndoName);
        Assert.Equal(moved.X, s.View.Gizmo!.Origin.X, 3); // the gizmo followed

        // Ctrl+Z in the scene undoes it.
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        HeadlessUi.Pump(2);
        Assert.Equal(Matrix4x4.CreateTranslation(1020, 7, 1000), world.Objects[1].Transform);

        // Alt+drag copies; letting go of Alt afterwards does not send the keyboard to the menu bar.
        window.KeyPressQwerty(PhysicalKey.AltLeft, RawInputModifiers.Alt);
        window.MouseDown(onX, MouseButton.Left, RawInputModifiers.Alt);
        window.MouseMove(onX + new Point(30, 0), RawInputModifiers.Alt);
        window.MouseMove(onX + new Point(70, 0), RawInputModifiers.Alt);
        window.MouseUp(onX + new Point(70, 0), MouseButton.Left, RawInputModifiers.Alt);
        window.KeyReleaseQwerty(PhysicalKey.AltLeft, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.Equal(5, world.LiveObjectCount);
        Assert.Equal(Matrix4x4.CreateTranslation(1020, 7, 1000), world.Objects[1].Transform);
        Assert.True(world.Objects[4].Position.X > 1022);
        Assert.Equal("Copy and move object", s.History.UndoName);
        Assert.True(viewport.IsFocused, "the scene keeps the keyboard after Alt");
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        HeadlessUi.Pump(2);
        Assert.Equal(4, world.LiveObjectCount);
        s.Select([1]);

        // 3 gives the rotate tool, 1 the select tool without handles.
        window.KeyPressQwerty(PhysicalKey.Digit3, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Digit3, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.Equal(EditTool.Rotate, s.Tool);
        Assert.Equal(GizmoMode.Rotate, s.View.Gizmo?.Mode);
        window.KeyPressQwerty(PhysicalKey.Digit1, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Digit1, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.Equal(EditTool.Select, s.Tool);
        Assert.Null(s.View.Gizmo);

        // Ctrl+click adds another; a box over the first three selects those; Escape clears.
        var house3 = ToWindow(world.Objects[3].Position);
        window.MouseDown(house3, MouseButton.Left, RawInputModifiers.Control);
        window.MouseUp(house3, MouseButton.Left, RawInputModifiers.Control);
        HeadlessUi.Pump(2);
        Assert.Equal(new[] { 1, 3 }, s.Selection);
        var a = ToWindow(new Vector3(990, 5, 1010));
        var b = ToWindow(new Vector3(1050, 5, 990));
        window.MouseDown(a, MouseButton.Left);
        window.MouseMove(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2));
        EditorWindowTests.Shot(window, "edit-box.png");
        window.MouseMove(b);
        window.MouseUp(b, MouseButton.Left);
        HeadlessUi.Pump(2);
        Assert.Equal(new[] { 0, 1, 2 }, s.Selection.Order().ToArray());
        EditorWindowTests.Shot(window, "edit-group.png");
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.Empty(s.Selection);

        // Delete deletes; closing then asks to save (answered "don't save").
        s.Select([2]);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.True(world.Objects[2].Deleted);
        window.Close();
        HeadlessUi.Pump(5);
        Assert.Equal(1, dialogs.SaveQuestions);
        Assert.False(window.IsVisible);
    });
}

/// <summary>The graphics side of edits: moved, added and deleted objects are drawn where they are now.</summary>
public class EditRenderingTests
{
    [Fact]
    public void Edited_objects_are_drawn_where_they_are_now()
    {
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); return; }

        using (gpu)
        {
            var world = new TerrainWorld("grid", new HeightField(256, 256, 10, new float[256 * 256]));
            int model = world.Models.GetOrAdd(@"a3\structures_f\house.p3d");
            world.Models[model].BoundsMin = new Vector3(-2, -2, -2);
            world.Models[model].BoundsMax = new Vector3(2, 2, 2);
            for (int j = 0; j < 20; j++)
                for (int i = 0; i < 20; i++)
                    world.Objects.Add(new WorldObject(world.Objects.Count + 1, model, Matrix4x4.CreateTranslation(1200 + 8 * i, 2, 1200 + 8 * j)));

            using var scene = new TerrainScene(gpu, world, null);
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, 320, 240, shared: false);
            var camera = new Camera();
            camera.LookAt(new Vector3(1276, 0, 1276), 0, -1.45f, 400);
            var view = new ViewSettings();
            int Drawn()
            {
                renderer.Render(target, camera, scene, view);
                return scene.Objects.LastDrawn;
            }
            Assert.Equal(400, Drawn());

            // Ten deleted.
            var gone = Enumerable.Range(0, 10).ToArray();
            foreach (int k in gone) { var o = world.Objects[k]; o.Deleted = true; world.Objects[k] = o; }
            scene.Objects.Update(gone);
            Assert.Equal(390, Drawn());

            // One moved out of view, one moved within it.
            var far = world.Objects[50];
            far.Transform = Matrix4x4.CreateTranslation(200, 2, 200);
            world.Objects[50] = far;
            var near = world.Objects[60];
            near.Transform = Matrix4x4.CreateTranslation(1300, 2, 1250);
            world.Objects[60] = near;
            scene.Objects.Update([50, 60]);
            Assert.Equal(389, Drawn());

            // One gets a much taller model that was not on the terrain before: more of the picture changes than its old box.
            var before = target.ReadPixels(gpu);
            int tower = world.Models.GetOrAdd(@"a3\structures_f\tower.p3d");
            world.Models[tower].BoundsMin = new Vector3(-2, -2, -30);
            world.Models[tower].BoundsMax = new Vector3(2, 2, 30);
            var replace = new ReplaceModels("Replace", [210], [tower], [world.Objects[210].Transform]);
            scene.Objects.Update(replace.Apply(world).Objects);
            Assert.Equal(389, Drawn());
            var after = target.ReadPixels(gpu);
            int changed = Enumerable.Range(0, after.Length / 4).Count(k => after[4 * k] != before[4 * k] || after[4 * k + 2] != before[4 * k + 2]);
            Assert.True(changed > 60, $"only {changed} pixels changed with the new model");
            scene.Objects.Update(replace.Revert(world).Objects);
            Drawn();
            Assert.Equal(before, target.ReadPixels(gpu));

            // Five added at the end, then 5,000 more (the grid is rebuilt past 4,096 loose ones).
            for (int i = 0; i < 5; i++) world.Objects.Add(new WorldObject(world.Objects.Count + 1, model, Matrix4x4.CreateTranslation(1250 + 3 * i, 2, 1180)));
            scene.Objects.Update([]);
            Assert.Equal(394, Drawn());
            for (int i = 0; i < 5000; i++) world.Objects.Add(new WorldObject(world.Objects.Count + 1, model, Matrix4x4.CreateTranslation(1200 + i % 100 * 1.5f, 2, 1300 + i / 100 * 1.5f)));
            scene.Objects.Update([]);
            Assert.Equal(5394, Drawn());

            // Highlights and the gizmo draw without trouble; the gizmo changes the picture.
            scene.Objects.SetHighlights([], Enumerable.Range(100, 3000).ToArray());
            renderer.Render(target, camera, scene, view);
            var plain = target.ReadPixels(gpu);
            view.Gizmo = new GizmoState { Mode = GizmoMode.Move, Origin = new Vector3(1276, 0, 1276), Hot = GizmoHandle.AxisX };
            renderer.Render(target, camera, scene, view);
            var withGizmo = target.ReadPixels(gpu);
            int differ = 0;
            for (int k = 0; k < plain.Length; k += 4) if (plain[k] != withGizmo[k] || plain[k + 2] != withGizmo[k + 2]) differ++;
            Assert.True(differ > 200, $"only {differ} pixels changed with the gizmo");
        }
    }
}
