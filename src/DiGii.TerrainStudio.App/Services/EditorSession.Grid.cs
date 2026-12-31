using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The grid moved and placed objects are set on. That it is on and how wide it is belongs to the program, where it lies to the open terrain.</summary>
public sealed partial class EditorSession
{
    public static IReadOnlyList<float> GridSteps { get; } = [1, 2, 5, 10];

    private Vector2 gridOrigin;
    private float gridTurned;

    public bool GridOn
    {
        get => Settings.GridOn;
        set
        {
            if (Settings.GridOn == value) return;
            Settings.GridOn = value;
            Settings.Save();
            GridChanged(nameof(GridOn));
        }
    }

    public float GridEvery
    {
        get => Settings.GridEvery;
        set
        {
            if (Settings.GridEvery == value || !(value > 0)) return;
            Settings.GridEvery = value;
            Settings.Save();
            GridChanged(nameof(GridEvery));
        }
    }

    /// <summary>The lines are counted from an object, not from the terrain's south-west corner.</summary>
    public bool GridFromObject { get; private set; }

    /// <summary>Degrees the lines are turned, 0 to 90: further on they are the same lines again.</summary>
    public float GridTurned
    {
        get => gridTurned;
        set
        {
            float v = ((value % 90) + 90) % 90;
            if (!float.IsFinite(v) || v == gridTurned) return;
            gridTurned = v;
            GridChanged(nameof(GridTurned));
        }
    }

    public MoveGrid MoveGrid => new(gridOrigin, GridEvery, gridTurned);

    private void GridChanged(string name)
    {
        OnPropertyChanged(name);
        SnappingChanged?.Invoke();
    }

    public void CountGridFromCorner() => CountGrid(Vector2.Zero, false);

    /// <summary>Two lines cross where the selected object stands now.</summary>
    public void CountGridFromObject()
    {
        if (Terrain is null || SelectedObject < 0) return;
        var zero = GridPoint(SelectedObject);
        CountGrid(new(zero.X, zero.Z), true);
    }

    private void CountGrid(Vector2 origin, bool fromObject)
    {
        if (gridOrigin == origin && GridFromObject == fromObject) return;
        (gridOrigin, GridFromObject) = (origin, fromObject);
        GridChanged(nameof(GridFromObject));
    }

    public void TurnGridAsObject()
    {
        if (Terrain is { } t && SelectedObject >= 0) GridTurned = (float)Math.Round(ObjectRotation.Angles(t.World.Objects[SelectedObject].Transform).Heading, 2);
    }

    private void ForgetGrid()
    {
        CountGridFromCorner();
        GridTurned = 0;
    }

    /// <summary>
    /// The way dragged objects go so that the one picked last lands on the grid; the others keep their distance to it.
    /// </summary>
    /// <param name="along">The direction of the arrow that is dragged; null when they move freely.</param>
    private Vector3 OntoGrid(TransformDrag drag, Vector3 delta, Vector2? along)
    {
        var from = drag.GridAt;
        var to = new Vector2(from.X + delta.X, from.Z + delta.Z);
        var on = along is { } way ? MoveGrid.NearestAlong(to, way) : MoveGrid.Nearest(to);
        return new(on.X - from.X, delta.Y, on.Y - from.Z);
    }

    /// <summary>The point of an object that is set on the grid: its zero point, where the handles are.</summary>
    public Vector3 GridPoint(int index) => IsLinked(index) && LinkedOf(Terrain!.World.Objects[index].Group) is { } p && FrameOf(p) is { } f ? new(f.At.X, Terrain.World.Heights.SurfaceHeight(f.At.X, f.At.Y), f.At.Y) : Placement.ZeroPoint(Terrain!.World.Objects[index].Transform, CenterOf(index));

    /// <summary>Moves each selected object to the crossing nearest to it, as high over what it stands on as it was.</summary>
    public void PutOnGrid()
    {
        if (Terrain is null || BeginDrag() is not { } drag) return;
        var after = new Matrix4x4[drag.Objects.Length];
        bool useSurfaces = SnapToSurfaces && StandOnGround && after.Length <= MostOnSurfaces;
        WithSurfaces(() =>
        {
            bool known = useSurfaces && FindSupports(drag);
            for (int i = 0; i < after.Length; i++)
            {
                var m = drag.Before[i];
                var zero = GridPoint(drag.Objects[i]);
                var on = MoveGrid.Nearest(new(zero.X, zero.Z));
                if (Vector2.Distance(on, new(zero.X, zero.Z)) < 0.002f) { after[i] = m; continue; } // it is there
                m.Translation += new Vector3(on.X - zero.X, 0, on.Y - zero.Z);
                after[i] = StandOnGround ? SetDown(drag, i, m, known, TiltWithSlope && !IsLinked(drag.Objects[i]), null) : m;
            }
        });
        CancelDrag(drag);
        if (after.AsSpan().SequenceEqual(drag.Before)) return;
        SetTransforms(Tr($"Put {(after.Length == 1 ? Tr("object") : Tr($"{after.Length:N0} objects"))} on the grid"), drag.Objects, after);
    }
}
