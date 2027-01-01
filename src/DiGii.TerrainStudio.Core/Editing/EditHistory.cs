using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>What an edit changed, so views update only that.</summary>
/// <param name="Objects">Indices of the objects whose transform, layer or deleted state changed, or that were added.</param>
/// <param name="Structure">Objects were added or deleted: counts change.</param>
/// <param name="Layers">The layer list changed, or objects moved between layers.</param>
/// <param name="Zones">The zones changed: outlines, what they are filled with, or which there are.</param>
/// <param name="Libraries">The template libraries changed.</param>
/// <param name="Ground">The height samples that changed, and with them the height layers; null when none did.</param>
/// <param name="Satellite">The terrain has another satellite picture.</param>
/// <param name="Roads">The roads changed.</param>
/// <param name="Lines">The lines objects are set along changed, or which there are.</param>
/// <param name="Places">The names on the map changed.</param>
/// <param name="Picture">The blocks of the satellite picture that were painted (see Terrain.PixelSheet); empty when the views show them already.</param>
/// <param name="Areas">The filled areas changed: outlines, settings, or which there are.</param>
/// <param name="Plants">What grows on the ground changed.</param>
/// <param name="GroundPictures">A picture of a surface looks different under the same name.</param>
/// <param name="Airfields">The airfields changed, or which there are.</param>
/// <param name="Prefabs">The placed prefabs changed, or which there are.</param>
/// <param name="Rivers">The rivers changed, or which there are.</param>
public sealed record ObjectChange(IReadOnlyList<int> Objects, bool Structure = false, bool Layers = false, bool Zones = false, bool Libraries = false, Terrain.GridArea? Ground = null, Terrain.PixelArea? Surface = null, bool Satellite = false, bool Roads = false, bool Lines = false, bool Places = false, IReadOnlyCollection<int>? Picture = null, bool Areas = false, bool Plants = false, bool GroundPictures = false, bool Airfields = false, bool Prefabs = false, bool Rivers = false)
{
    public static readonly ObjectChange None = new(Array.Empty<int>());
}

/// <summary>One step that can be undone. <see cref="Apply"/> and <see cref="Revert"/> alternate, starting with Apply.</summary>
public interface IEdit
{
    /// <summary>For the Edit menu: "Undo Move 3 objects".</summary>
    string Name { get; }

    ObjectChange Apply(TerrainWorld world);

    ObjectChange Revert(TerrainWorld world);
}

/// <summary>
/// The undo and redo lists of one terrain, and whether it changed since it was saved. Edits are made through
/// <see cref="Do"/>; a drag that already moved the objects while the mouse moved is recorded with
/// <see cref="Record"/>.
/// </summary>
public sealed class EditHistory
{
    private readonly TerrainWorld world;
    private readonly List<IEdit> undo = new();
    private readonly List<IEdit> redo = new();
    private int savedAt; // undo.Count when last saved; -1 when that state can no longer be reached

    public EditHistory(TerrainWorld world, int limit = 500)
    {
        this.world = world;
        Limit = limit;
    }

    /// <summary>Most steps kept; older ones are dropped.</summary>
    public int Limit { get; }

    /// <summary>
    /// Before an edit, an undo or a redo: something still in progress (a brush stroke) records itself first, so
    /// the steps stay in the order they happened.
    /// </summary>
    public event Action? Starting;

    /// <summary>An edit was made, undone or redone. The change says what to refresh.</summary>
    public event Action<ObjectChange>? Changed;

    public bool CanUndo => undo.Count > floor;
    public bool CanRedo => redo.Count > redoFloor;

    private int floor, redoFloor;

    /// <summary>
    /// Between <see cref="Begin"/> and <see cref="Fold"/> or <see cref="RollBack"/> the steps belong together: undo goes back to the
    /// beginning and no further.
    /// </summary>
    public bool IsGathering { get; private set; }

    /// <summary>Steps made since <see cref="Begin"/> and not undone.</summary>
    public int Gathered => IsGathering ? undo.Count - floor : 0;

    public void Begin()
    {
        Starting?.Invoke();
        (IsGathering, floor, redoFloor) = (true, undo.Count, redo.Count);
    }

    /// <summary>Makes one step of all since <see cref="Begin"/>, together with <paramref name="more"/>, which is done now.</summary>
    public void Fold(string name, params IEdit[] more)
    {
        Starting?.Invoke();
        int from = floor, ahead = redoFloor;
        End();
        redo.RemoveRange(ahead, redo.Count - ahead);
        var changes = more.Select(e => e.Apply(world)).ToList();
        IEdit[] steps = [.. undo.Skip(from), .. more];
        undo.RemoveRange(from, undo.Count - from);
        if (steps.Length == 0) return;
        if (savedAt > from) savedAt = -1;
        Push(new CompositeEdit(name, steps));
        Changed?.Invoke(CompositeEdit.Merge(changes));
    }

    /// <summary>Takes back all since <see cref="Begin"/>; it cannot be redone.</summary>
    public void RollBack()
    {
        Starting?.Invoke();
        int from = floor, ahead = redoFloor;
        End();
        var changes = new List<ObjectChange>();
        for (int i = undo.Count - 1; i >= from; i--) changes.Add(undo[i].Revert(world));
        undo.RemoveRange(from, undo.Count - from);
        redo.RemoveRange(ahead, redo.Count - ahead);
        if (savedAt > from + ahead) savedAt = -1;
        Changed?.Invoke(CompositeEdit.Merge(changes));
    }

    private void End() => (IsGathering, floor, redoFloor) = (false, 0, 0);

    /// <summary>The step that Undo would take back.</summary>
    public IEdit? Last => undo.Count > 0 ? undo[^1] : null;

    /// <summary>All steps that can be undone or redone.</summary>
    public IEnumerable<IEdit> Edits => undo.Concat(redo);

    public string? UndoName => CanUndo ? undo[^1].Name : null;
    public string? RedoName => CanRedo ? redo[^1].Name : null;

    /// <summary>The terrain differs from what was last saved (or opened).</summary>
    public bool IsDirty => savedAt != undo.Count;

    public void Do(IEdit edit)
    {
        Starting?.Invoke();
        var change = edit.Apply(world);
        Push(edit);
        Changed?.Invoke(change);
    }

    /// <summary>Adds an edit whose effect is already in the world (a finished drag).</summary>
    public void Record(IEdit edit, ObjectChange change)
    {
        Push(edit);
        Changed?.Invoke(change);
    }

    public bool Undo()
    {
        Starting?.Invoke();
        if (!CanUndo) return false;
        var edit = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        redo.Add(edit);
        // Not inside Changed?.Invoke(...): its argument is skipped when nobody listens.
        var change = edit.Revert(world);
        Changed?.Invoke(change);
        return true;
    }

    public bool Redo()
    {
        Starting?.Invoke();
        if (!CanRedo) return false;
        var edit = redo[^1];
        redo.RemoveAt(redo.Count - 1);
        undo.Add(edit);
        var change = edit.Apply(world);
        Changed?.Invoke(change);
        return true;
    }

    public void MarkSaved() => savedAt = undo.Count;

    /// <summary>Something outside the history changed the terrain (a layer renamed): it differs from the saved file.</summary>
    public void MarkChanged() => savedAt = -1;

    private void Push(IEdit edit)
    {
        // A new step after undoing makes the undone steps unreachable, and with them perhaps the saved state.
        if (redo.Count > 0 && savedAt > undo.Count) savedAt = -1;
        redo.Clear();
        redoFloor = 0;
        undo.Add(edit);
        if (undo.Count > Limit)
        {
            undo.RemoveAt(0);
            floor = Math.Max(0, floor - 1);
            savedAt = savedAt > 0 ? savedAt - 1 : -1;
        }
    }
}
