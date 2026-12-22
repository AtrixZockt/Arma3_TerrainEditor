using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// A move, turn or scale in progress: the selected objects as they were when the mouse went down. The world is
/// changed live while dragging and the whole drag becomes one undo step when the mouse is released.
/// </summary>
public sealed class TransformDrag
{
    internal TransformDrag(int[] objects, Matrix4x4[] before, Vector3[] centers, float[] heights, Vector3 pivot, AddObjects? added, int[] previousSelection)
    {
        Objects = objects;
        Before = before;
        Centers = centers;
        Heights = heights;
        Pivot = pivot;
        Added = added;
        PreviousSelection = previousSelection;
    }

    public int[] Objects { get; }
    internal Matrix4x4[] Before { get; }
    internal Vector3[] Centers { get; }
    internal float[] Heights { get; }

    /// <summary>Where the gizmo stood when the drag started (turning and scaling happen about it).</summary>
    public Vector3 Pivot { get; }

    /// <summary>Copies made for an Alt+drag; undone with the drag.</summary>
    internal AddObjects? Added { get; }
    internal int[] PreviousSelection { get; }

    /// <summary>Recorded or taken back; the mouse button may still be down.</summary>
    public bool Ended { get; internal set; }

    /// <summary>What the drag did last, for the undo name.</summary>
    internal string Verb { get; set; } = "Move";

    /// <summary>Where the gizmo stands now.</summary>
    public Vector3 Origin { get; internal set; }
}

public sealed partial class EditorSession
{
    private TransformDrag? activeDrag;

    /// <summary>
    /// What is still in progress becomes its step now: a drag, a brush stroke, a zone's changed settings. Comes before
    /// every other step, undo included, and before saving.
    /// </summary>
    private void FinishPending()
    {
        if (activeDrag is { } drag) EndDrag(drag);
        EndStroke();
        CommitZone();
    }

    /// <summary>
    /// Starts dragging the selected objects that may be changed. With <paramref name="copy"/> (Alt) copies are
    /// made first and dragged instead, as one undo step with the drag. Null when nothing can be dragged.
    /// </summary>
    public TransformDrag? BeginDrag(bool copy = false)
    {
        if (Terrain is not { } t || History is null) return null;
        var previous = selection.ToArray();
        AddObjects? added = null;
        if (copy)
        {
            added = DuplicateSelection(record: false);
            if (added is null) return null;
        }
        var objects = EditableSelection();
        if (objects.Length == 0)
        {
            if (selection.Count > 0) Warn("The selected objects are in a locked layer.");
            return null;
        }
        var world = t.World;
        var before = new Matrix4x4[objects.Length];
        var centers = new Vector3[objects.Length];
        var heights = new float[objects.Length];
        var sum = Vector3.Zero;
        for (int i = 0; i < objects.Length; i++)
        {
            before[i] = world.Objects[objects[i]].Transform;
            centers[i] = CenterOf(objects[i]);
            heights[i] = Placement.HeightAboveGround(before[i], centers[i], world.Heights);
            sum += Placement.ZeroPoint(before[i], centers[i]);
        }
        var pivot = sum / objects.Length;
        return activeDrag = new TransformDrag(objects, before, centers, heights, pivot, added, previous) { Origin = pivot };
    }

    /// <summary>
    /// Moves the dragged objects by <paramref name="delta"/> from where they started. <paramref name="vertical"/>
    /// (the up arrow) changes only their height; otherwise they keep their height over the ground when
    /// <see cref="StandOnGround"/> is on. <paramref name="invertSnap"/> is Ctrl: the opposite of <see cref="SnapMove"/>.
    /// </summary>
    public void DragMove(TransformDrag drag, Vector3 delta, bool vertical, bool invertSnap = false)
    {
        if (Terrain is not { } t || drag.Ended) return;
        if (SnapMove ^ invertSnap)
        {
            float step = Math.Max(MoveStep, 0.001f);
            delta = new Vector3(MathF.Round(delta.X / step) * step, MathF.Round(delta.Y / step) * step, MathF.Round(delta.Z / step) * step);
        }
        if (vertical) delta = new Vector3(0, delta.Y, 0);
        else delta.Y = StandOnGround ? 0 : delta.Y;
        var world = t.World;
        bool tilt = StandOnGround && TiltWithSlope && !vertical;
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            Matrix4x4 m;
            if (vertical)
            {
                m = drag.Before[i];
                m.M42 += delta.Y;
            }
            else
            {
                m = Placement.MoveBy(drag.Before[i], drag.Centers[i], delta, world.Heights, StandOnGround, tilt);
            }
            SetLive(drag.Objects[i], m);
        }
        drag.Verb = "Move";
        drag.Origin = DragOrigin(drag);
        PreviewChanged(drag.Objects);
    }

    /// <summary>Turns the dragged objects about the gizmo by <paramref name="degrees"/> (clockwise from above), snapped to <see cref="RotationStep"/>.</summary>
    public void DragTurn(TransformDrag drag, float degrees, bool invertSnap = false)
    {
        if (Terrain is not { } t || drag.Ended) return;
        if (SnapRotation ^ invertSnap)
        {
            float step = Math.Max(RotationStep, 0.01f);
            degrees = MathF.Round(degrees / step) * step;
        }
        var world = t.World;
        bool group = drag.Objects.Length > 1;
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            // One object turns about its own zero point, several about their middle.
            var pivot = group ? drag.Pivot : Placement.ZeroPoint(drag.Before[i], drag.Centers[i]);
            var m = Placement.TurnAbout(drag.Before[i], pivot, degrees);
            if (group && StandOnGround)
            {
                if (TiltWithSlope) m = Placement.TiltWithGround(m, drag.Centers[i], world.Heights);
                m = Placement.SetHeightAboveGround(m, drag.Centers[i], drag.Heights[i], world.Heights);
            }
            SetLive(drag.Objects[i], m);
        }
        drag.Verb = "Rotate";
        drag.Origin = DragOrigin(drag);
        PreviewChanged(drag.Objects);
    }

    /// <summary>Scales the dragged objects about the gizmo (Arma scales all three axes alike).</summary>
    public void DragScale(TransformDrag drag, float factor)
    {
        if (Terrain is not { } t || drag.Ended) return;
        var world = t.World;
        bool group = drag.Objects.Length > 1;
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            // Keeps every object between 5 % and 20 times its size, whatever it started at.
            double scale = ObjectRotation.Angles(drag.Before[i]).Scale;
            float f = (float)Math.Clamp(factor, 0.05 / Math.Max(scale, 1e-6), 20 / Math.Max(scale, 1e-6));
            var pivot = group ? drag.Pivot : Placement.ZeroPoint(drag.Before[i], drag.Centers[i]);
            var m = Placement.ScaleAbout(drag.Before[i], pivot, f);
            if (group && StandOnGround) m = Placement.SetHeightAboveGround(m, drag.Centers[i], drag.Heights[i], world.Heights);
            SetLive(drag.Objects[i], m);
        }
        drag.Verb = "Scale";
        drag.Origin = DragOrigin(drag);
        PreviewChanged(drag.Objects);
    }

    /// <summary>Ends a drag: one undo step if anything changed. An Alt+drag that moved nothing takes its copies back.</summary>
    public void EndDrag(TransformDrag drag)
    {
        activeDrag = null;
        if (Terrain is not { } t || History is null || drag.Ended) return;
        drag.Ended = true;
        var world = t.World;
        var after = drag.Objects.Select(k => world.Objects[k].Transform).ToArray();
        bool changed = false;
        for (int i = 0; i < after.Length && !changed; i++) changed = after[i] != drag.Before[i];
        if (!changed)
        {
            if (drag.Added is not null) TakeBackCopies(drag);
            return;
        }
        string what = drag.Objects.Length == 1 ? "object" : $"{drag.Objects.Length:N0} objects";
        string name = drag.Added is not null ? $"Copy and {drag.Verb.ToLowerInvariant()} {what}" : $"{drag.Verb} {what}";
        RecordTransforms(name, drag.Objects, drag.Before, after, drag.Added);
    }

    /// <summary>Puts everything back as it was before the drag (Escape, or the mouse lost).</summary>
    public void CancelDrag(TransformDrag drag)
    {
        activeDrag = null;
        if (Terrain is null || drag.Ended) return;
        drag.Ended = true;
        for (int i = 0; i < drag.Objects.Length; i++) SetLive(drag.Objects[i], drag.Before[i]);
        drag.Origin = drag.Pivot;
        PreviewChanged(drag.Objects);
        if (drag.Added is not null) TakeBackCopies(drag);
    }

    private void TakeBackCopies(TransformDrag drag)
    {
        if (Terrain is not { } t || drag.Added is null) return;
        var change = drag.Added.Revert(t.World);
        ObjectsChanged?.Invoke(change);
        LayersChanged?.Invoke();
        Select(drag.PreviousSelection);
    }

    private void SetLive(int index, Matrix4x4 transform)
    {
        var objects = Terrain!.World.Objects;
        var o = objects[index];
        o.Transform = transform;
        objects[index] = o;
    }

    private Vector3 DragOrigin(TransformDrag drag)
    {
        var objects = Terrain!.World.Objects;
        var sum = Vector3.Zero;
        for (int i = 0; i < drag.Objects.Length; i++) sum += Placement.ZeroPoint(objects[drag.Objects[i]].Transform, drag.Centers[i]);
        return sum / drag.Objects.Length;
    }

    /// <summary>The gizmo stands at the middle of the objects that can be changed; null when there are none.</summary>
    public Vector3? EditablePivot()
    {
        if (Terrain is not { } t) return null;
        var sum = Vector3.Zero;
        int n = 0;
        foreach (int k in selection)
        {
            if (!CanEdit(k)) continue;
            sum += Placement.ZeroPoint(t.World.Objects[k].Transform, CenterOf(k));
            n++;
        }
        return n == 0 ? null : sum / n;
    }
}
