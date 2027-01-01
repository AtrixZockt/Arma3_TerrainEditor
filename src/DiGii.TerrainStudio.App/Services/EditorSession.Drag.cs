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
    internal TransformDrag(int[] objects, Matrix4x4[] before, Vector3[] centers, float[] heights, Vector3 pivot, AddObjects? added, int[] previousSelection, SurfaceFinder.Mover mover)
    {
        Objects = objects;
        Before = before;
        Centers = centers;
        Heights = heights;
        Pivot = pivot;
        Added = added;
        PreviousSelection = previousSelection;
        Mover = mover;
    }

    public int[] Objects { get; }
    internal Matrix4x4[] Before { get; }
    internal Vector3[] Centers { get; }
    internal float[] Heights { get; }

    /// <summary>The dragged objects, which do not stand on each other while they are dragged.</summary>
    internal SurfaceFinder.Mover Mover { get; }

    /// <summary>Height over what each stood on (a floor, or the ground), and the height of that; null until it is known.</summary>
    internal float[]? OverSurface { get; set; }
    internal float[]? Under { get; set; }

    /// <summary>Where the gizmo stood when the drag started (turning and scaling happen about it).</summary>
    public Vector3 Pivot { get; }

    /// <summary>Copies made for an Alt+drag; undone with the drag.</summary>
    internal AddObjects? Added { get; }
    internal int[] PreviousSelection { get; }

    /// <summary>Recorded or taken back; the mouse button may still be down.</summary>
    public bool Ended { get; internal set; }

    /// <summary>What goes onto the grid: the zero point of the last object, or the middle of the linked prefab it belongs to.</summary>
    internal Vector3 GridAt { get; init; }
    internal bool Told { get; set; }

    /// <summary>What the drag did last, for the undo name.</summary>
    internal string Verb { get; set; } = Tr("Move");

    /// <summary>Where the gizmo stands now.</summary>
    public Vector3 Origin { get; internal set; }
}

public sealed partial class EditorSession
{
    private TransformDrag? activeDrag;

    /// <summary>
    /// What is still in progress becomes its step now: a drag, a brush stroke, the changed settings of a zone, a line, a place name, an airfield or a road. Comes before
    /// every other step, undo included, and before saving.
    /// </summary>
    private void FinishPending()
    {
        if (activeDrag is { } drag) EndDrag(drag);
        EndStroke();
        CommitZone();
        CommitLine();
        CommitPlace();
        CommitAirfield();
        EndSculpt();
        CommitHeights();
        EndPaint();
        CommitRoad();
        CommitArea();
        CommitRiver();
        CommitPlants();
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
            if (selection.Count > 0) Warn(Tr("The selected objects are in a locked layer."));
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
        return activeDrag = new TransformDrag(objects, before, centers, heights, pivot, added, previous, SurfaceFinder.Mover.Of(world, objects)) { Origin = pivot, GridAt = GridPoint(objects[^1]) };
    }

    /// <summary>
    /// Moves the dragged objects by <paramref name="delta"/> from where they started. <paramref name="vertical"/>
    /// (the up arrow) changes only their height; otherwise they keep their height over the ground when
    /// <see cref="StandOnGround"/> is on. <paramref name="invertSnap"/> is Ctrl: the opposite of <see cref="SnapMove"/>, or without the grid
    /// (<see cref="GridOn"/>), which goes before steps and the ends of walls.
    /// </summary>
    /// <param name="on">The height of the surface the mouse points at, when it points at one.</param>
    /// <param name="reach">How near, in metres, a surface or the end of a wall has to be to hold on to it; 0 for never.</param>
    /// <param name="free">Shift: hold on to nothing but the ground.</param>
    /// <param name="along">The direction on the map of the arrow that is dragged; null for any other way of moving.</param>
    public void DragMove(TransformDrag drag, Vector3 delta, bool vertical, bool invertSnap = false, float? on = null, float reach = 0, bool free = false, Vector2? along = null)
    {
        if (Terrain is null || drag.Ended) return;
        bool grid = GridOn && !vertical;
        if (grid && !invertSnap) delta = OntoGrid(drag, delta, along);
        else if (!grid && SnapMove ^ invertSnap)
        {
            float step = Math.Max(MoveStep, 0.001f);
            delta = new Vector3(MathF.Round(delta.X / step) * step, MathF.Round(delta.Y / step) * step, MathF.Round(delta.Z / step) * step);
        }
        bool useSurfaces = SnapToSurfaces && !free && drag.Objects.Length <= MostOnSurfaces;
        if (vertical)
        {
            delta = new Vector3(0, delta.Y, 0);
            if (useSurfaces && reach > 0) delta.Y += SettleRise(drag, delta.Y, reach);
        }
        else
        {
            delta.Y = StandOnGround ? 0 : delta.Y;
            if (SnapEnds && !free && reach > 0 && (!grid || invertSnap)) delta += JoinEnds(drag, delta, reach);
            useSurfaces &= StandOnGround && FindSupports(drag);
        }
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            var m = drag.Before[i];
            m.Translation += delta;
            if (!vertical && StandOnGround) m = SetDown(drag, i, m, useSurfaces, TiltWithSlope && !IsLinked(drag.Objects[i]), on);
            SetLive(drag.Objects[i], m);
        }
        drag.Verb = Tr("Move");
        drag.Origin = DragOrigin(drag);
        PreviewChanged(drag.Objects);
    }

    /// <summary>Turns the dragged objects about the gizmo by <paramref name="degrees"/> (clockwise from above), snapped to <see cref="RotationStep"/>.</summary>
    public void DragTurn(TransformDrag drag, float degrees, bool invertSnap = false)
    {
        if (Terrain is null || drag.Ended) return;
        if (SnapRotation ^ invertSnap)
        {
            float step = Math.Max(RotationStep, 0.01f);
            degrees = MathF.Round(degrees / step) * step;
        }
        bool group = drag.Objects.Length > 1;
        bool useSurfaces = group && StandOnGround && SnapToSurfaces && drag.Objects.Length <= MostOnSurfaces && FindSupports(drag);
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            // One object turns about its own zero point, several about their middle.
            var pivot = group ? drag.Pivot : Placement.ZeroPoint(drag.Before[i], drag.Centers[i]);
            var m = Placement.TurnAbout(drag.Before[i], pivot, degrees);
            if (group && StandOnGround) m = SetDown(drag, i, m, useSurfaces, TiltWithSlope && !IsLinked(drag.Objects[i]), null);
            SetLive(drag.Objects[i], m);
        }
        drag.Verb = Tr("Rotate");
        drag.Origin = DragOrigin(drag);
        PreviewChanged(drag.Objects);
    }

    /// <summary>Scales the dragged objects about the gizmo (Arma scales all three axes alike).</summary>
    public void DragScale(TransformDrag drag, float factor)
    {
        if (Terrain is null || drag.Ended) return;
        if (!drag.Told && HasLinked) { drag.Told = true; NotLinked(drag.Objects); }
        bool group = drag.Objects.Length > 1;
        bool useSurfaces = group && StandOnGround && SnapToSurfaces && drag.Objects.Length <= MostOnSurfaces && FindSupports(drag);
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            if (IsLinked(drag.Objects[i])) continue; // keeps its size
            // Keeps every object between 5 % and 20 times its size, whatever it started at.
            double scale = ObjectRotation.Angles(drag.Before[i]).Scale;
            float f = (float)Math.Clamp(factor, 0.05 / Math.Max(scale, 1e-6), 20 / Math.Max(scale, 1e-6));
            var pivot = group ? drag.Pivot : Placement.ZeroPoint(drag.Before[i], drag.Centers[i]);
            var m = Placement.ScaleAbout(drag.Before[i], pivot, f);
            if (group && StandOnGround) m = SetDown(drag, i, m, useSurfaces, false, null);
            SetLive(drag.Objects[i], m);
        }
        drag.Verb = Tr("Scale");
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
        string what = drag.Objects.Length == 1 ? Tr("object") : Tr($"{drag.Objects.Length:N0} objects");
        string name = drag.Added is not null ? Tr($"Copy and {drag.Verb.ToLowerInvariant()} {what}") : Tr($"{drag.Verb} {what}||what was done to them");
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
