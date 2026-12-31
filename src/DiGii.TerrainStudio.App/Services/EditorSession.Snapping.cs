using System.Numerics;
using Avalonia.Threading;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// What moved and placed objects hold on to, with the two switches of the Eden editor. Vertical mode: over the terrain
/// (objects keep their height over the ground, a prefab follows the slope) or over the sea (heights stay, a prefab stays as
/// it was built). Surface snapping: objects stand on floors, roofs and piers too. And, as Eden has not: ends of walls meet.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>With more objects than this at once only the ground counts.</summary>
    private const int MostOnSurfaces = 3000;

    /// <summary>How deep something may sit in a floor and still count as standing on it.</summary>
    private const float Sunk = 0.3f;

    private SurfaceReader? surfaces;
    private SurfaceFinder? finder;
    private PieceEnds? pieceEnds;
    private bool guessed, arrivalPosted;

    /// <summary>The other side of <see cref="StandOnGround"/>, for the switch.</summary>
    public bool SeaLevel
    {
        get => !StandOnGround;
        set => StandOnGround = !value;
    }

    partial void OnStandOnGroundChanged(bool value)
    {
        OnPropertyChanged(nameof(SeaLevel));
        SnappingChanged?.Invoke();
    }

    /// <summary>Objects stand on what is under them or under the mouse, not only on the ground.</summary>
    public bool SnapToSurfaces
    {
        get => Settings.SnapToSurfaces;
        set
        {
            if (Settings.SnapToSurfaces == value) return;
            Settings.SnapToSurfaces = value;
            Settings.Save();
            OnPropertyChanged();
            SnappingChanged?.Invoke();
        }
    }

    /// <summary>Walls, fences and piers join end to end.</summary>
    public bool SnapEnds
    {
        get => Settings.SnapEnds;
        set
        {
            if (Settings.SnapEnds == value) return;
            Settings.SnapEnds = value;
            Settings.Save();
            OnPropertyChanged();
            SnappingChanged?.Invoke();
        }
    }

    /// <summary>A switch was set, or a model's faces are known now: what is being dragged is placed again.</summary>
    public event Action? SnappingChanged;

    private void ForgetSurfaces()
    {
        if (surfaces is not null) surfaces.Arrived -= OnSurfacesArrived;
        surfaces = null;
        finder = null;
        pieceEnds = null;
        guessed = false;
    }

    private void OnSurfacesArrived()
    {
        if (arrivalPosted) return;
        arrivalPosted = true;
        Dispatcher.UIThread.Post(() => { arrivalPosted = false; SnappingChanged?.Invoke(); });
    }

    private ModelSurface? FacesOf(int model)
    {
        if (Terrain is not { Drive: { } drive } t) return null;
        if (surfaces is null)
        {
            surfaces = new SurfaceReader(drive);
            surfaces.Arrived += OnSurfacesArrived;
        }
        var s = surfaces.Get(t.World.Models[model], out bool ready);
        guessed |= !ready;
        return s;
    }

    private SurfaceFinder Finder => finder ??= new SurfaceFinder(Terrain!.World, Index, FacesOf);
    private PieceEnds PieceEnds => pieceEnds ??= new PieceEnds(Terrain!.World, Index, FacesOf);

    /// <summary>
    /// Waits for the models that were not read yet when something was placed last. True when there were any: place it again,
    /// it may stand on one of them.
    /// </summary>
    public bool SettleSurfaces()
    {
        if (!guessed || surfaces is null) return false;
        guessed = false;
        surfaces.Wait(TimeSpan.FromSeconds(2));
        return true;
    }

    /// <summary>Does something that asks for surfaces until all it asked for were known.</summary>
    private void WithSurfaces(Action act)
    {
        guessed = false;
        act();
        for (int n = 0; n < 4 && SettleSurfaces(); n++) act();
    }

    /// <summary>Where the mouse points: on the ground, or with surface snapping on what is in front of it. Null in the sky.</summary>
    /// <param name="drag">What is being dragged; it is looked through.</param>
    public Vector3? PlaceUnder(Vector3 origin, Vector3 direction, TransformDrag? drag = null, bool free = false)
    {
        if (Terrain is not { } t) return null;
        if (!SnapToSurfaces || free || drag?.Objects.Length > MostOnSurfaces) return t.World.Heights.Raycast(origin, direction, 100_000f);
        return Finder.PointAt(origin, direction, drag?.Mover ?? placingMover ?? SurfaceFinder.Mover.None);
    }

    /// <summary>Reads what the selected objects stand on before they are dragged.</summary>
    private void PrepareSurfaces()
    {
        if (!SnapToSurfaces && !SnapEnds || Terrain?.Drive is null || selection.Count is 0 or > 50) return;
        Finder.Prepare(selection);
    }

    /// <summary>How high each dragged object stood over what is under it. False while that is not known yet.</summary>
    private bool FindSupports(TransformDrag drag)
    {
        if (drag.OverSurface is not null) return true;
        bool before = guessed;
        guessed = false;
        var over = new float[drag.Objects.Length];
        var under = new float[over.Length];
        for (int i = 0; i < over.Length; i++)
        {
            var zero = Placement.ZeroPoint(drag.Before[i], drag.Centers[i]);
            under[i] = Finder.Beneath(zero.X, zero.Z, zero.Y + Sunk, drag.Mover);
            over[i] = zero.Y - under[i];
        }
        bool known = !guessed;
        guessed |= before;
        if (known) (drag.OverSurface, drag.Under) = (over, under);
        return known;
    }

    /// <summary>
    /// Sets a dragged object that has its place on the map to its height: over the ground, or over what is under it there.
    /// </summary>
    /// <param name="on">The height the mouse points at; null when it does not point at a surface.</param>
    private Matrix4x4 SetDown(TransformDrag drag, int i, in Matrix4x4 m, bool useSurfaces, bool tilt, float? on)
    {
        var heights = Terrain!.World.Heights;
        var center = drag.Centers[i];
        if (!useSurfaces)
            return Placement.SetHeightAboveGround(tilt ? Placement.TiltWithGround(m, center, heights) : m, center, drag.Heights[i], heights);
        var zero = Placement.ZeroPoint(m, center);
        float ground = heights.SurfaceHeight(zero.X, zero.Z);
        float under = Finder.Beneath(zero.X, zero.Z, (on ?? MathF.Max(drag.Under![i], ground)) + SurfaceFinder.StepUp, drag.Mover);
        var r = m;
        if (tilt)
        {
            if (under <= ground + 0.01f) r = Placement.TiltWithGround(r, center, heights);
            else { var a = ObjectRotation.Angles(r); r = Placement.WithRotation(r, center, a.Heading, 0, 0, a.Scale); } // floors are level
        }
        return Placement.WithZeroPoint(r, center, zero with { Y = under + drag.OverSurface![i] });
    }

    /// <summary>How far objects raised by <paramref name="rise"/> go on to stand on a surface nearer than <paramref name="reach"/>.</summary>
    private float SettleRise(TransformDrag drag, float rise, float reach)
    {
        float best = reach;
        bool found = false;
        for (int i = 0; i < drag.Objects.Length; i++)
        {
            var zero = Placement.ZeroPoint(drag.Before[i], drag.Centers[i]);
            float y = zero.Y + rise, gap = Finder.Beneath(zero.X, zero.Z, y + reach, drag.Mover) - y;
            if (MathF.Abs(gap) >= MathF.Abs(best)) continue;
            (best, found) = (gap, true);
        }
        return found ? best : 0;
    }

    /// <summary>The way dragged objects still have to go so that an end meets that of a piece that stands.</summary>
    private Vector3 JoinEnds(TransformDrag drag, Vector3 delta, float reach)
    {
        var moved = new (int, Matrix4x4)[drag.Objects.Length];
        for (int i = 0; i < moved.Length; i++) { var m = drag.Before[i]; m.Translation += delta; moved[i] = (drag.Objects[i], m); }
        if (PieceEnds.Join(moved, drag.Mover.Objects, reach) is not { } by) return Vector3.Zero;
        // Over the sea they join in height as well, as piers do; over the terrain each stands on its own ground.
        return StandOnGround || MathF.Abs(by.Y) > 1 ? by with { Y = 0 } : by;
    }

    /// <summary>A new piece near the end of one that stands goes on in line with it.</summary>
    private Matrix4x4? ContinueRow(int k, in Matrix4x4 now, Vector3 at, bool useSurfaces, bool onGround)
    {
        var world = Terrain!.World;
        var mover = placingMover!;
        if (PieceEnds.Continue(world.Objects[k].ModelIndex, now, at, mover.Objects) is not { } next) return null;
        var center = CenterOf(k);
        var other = world.Objects[next.After];
        var otherZero = Placement.ZeroPoint(other.Transform, CenterOf(next.After));
        var zero = Placement.ZeroPoint(next.At, center);
        bool same = other.ModelIndex == world.Objects[k].ModelIndex;
        float over = otherZero.Y - UnderOf(otherZero, new SurfaceFinder.Mover(mover.Objects.Append(next.After).ToHashSet(), 0));
        // As high over the ground as the one before it. High over it (a pier over the sea floor) both are level.
        zero.Y = same && (!onGround || MathF.Abs(over) > 2) ? otherZero.Y : UnderOf(zero with { Y = MathF.Max(at.Y, world.Heights.SurfaceHeight(zero.X, zero.Z)) + SurfaceFinder.StepUp }, mover) + (same ? over : 0);
        return Placement.WithZeroPoint(next.At, center, zero);

        float UnderOf(Vector3 p, SurfaceFinder.Mover except) => useSurfaces ? Finder.Beneath(p.X, p.Z, p.Y + Sunk, except) : world.Heights.SurfaceHeight(p.X, p.Z);
    }

    /// <summary>How high an object stands once it is put down: a part of a linked prefab as high as in the prefab.</summary>
    private float OverGround(int k) => IsLinked(k) && LinkedOf(Terrain!.World.Objects[k].Group) is { } p && p.Parts.TryGetValue(Terrain.World.Objects[k].Part, out var item) ? item.Height : 0;

    /// <summary>
    /// Puts the selected objects down where they are: on the ground, or with surface snapping on the floor, roof or pier under them.
    /// </summary>
    public void PutOnGround()
    {
        var objects = EditableSelection();
        if (Terrain is not { } t || !SnapToSurfaces || t.Drive is null || objects.Length is 0 or > MostOnSurfaces)
        {
            if (Terrain is not { } plain || objects.Length == 0) return;
            SetTransforms(string.Format(Tr("Put {0} on the ground"), objects.Length == 1 ? Tr("object") : Tr($"{objects.Length:N0} objects")), objects,
                [.. objects.Select(k => Placement.SetHeightAboveGround(plain.World.Objects[k].Transform, CenterOf(k), OverGround(k), plain.World.Heights))]);
            return;
        }
        var mover = SurfaceFinder.Mover.Of(t.World, objects);
        var after = new Matrix4x4[objects.Length];
        WithSurfaces(() =>
        {
            for (int i = 0; i < objects.Length; i++)
            {
                var m = t.World.Objects[objects[i]].Transform;
                var zero = Placement.ZeroPoint(m, CenterOf(objects[i]));
                after[i] = Placement.WithZeroPoint(m, CenterOf(objects[i]), zero with { Y = Finder.Beneath(zero.X, zero.Z, zero.Y + SurfaceFinder.StepUp, mover) + OverGround(objects[i]) });
            }
        });
        SetTransforms(Tr($"Put {(objects.Length == 1 ? Tr("object") : Tr($"{objects.Length:N0} objects"))} down"), objects, after);
    }
}
