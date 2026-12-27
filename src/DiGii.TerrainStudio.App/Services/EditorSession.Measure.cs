using System.Numerics;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The measuring tool: points on the ground or on objects, and what lies between them. Nothing of it changes the terrain or is saved with it.</summary>
public sealed partial class EditorSession
{
    private readonly List<MeasuredPoint> measurePoints = [];
    private Measurement? measured;
    private MeasuredPoint measureBefore; // the point that is dragged, as it was

    public bool IsMeasure => Tool == EditTool.Measure;

    /// <summary>The area between the points is measured, not the way along them.</summary>
    [ObservableProperty] private bool measuresArea;

    /// <summary>What the status bar says about it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string measureText = "";

    public IReadOnlyList<MeasuredPoint> MeasurePoints => measurePoints;

    /// <summary>No more points are added; the next click starts anew.</summary>
    public bool MeasureEnded { get; private set; }

    /// <summary>What was measured; null without points.</summary>
    public Measurement? Measured => measurePoints.Count == 0 || Terrain is not { } t ? null : measured ??= new(measurePoints, t.World.Heights, MeasuresArea, MeasureOnGround);

    /// <summary>Points were set, moved or taken back, or are measured in another way.</summary>
    public event Action? MeasureChanged;

    /// <summary>Points and the way between them lie on the ground; otherwise points can be set on roofs and walls too.</summary>
    public bool MeasureOnGround
    {
        get => Settings.MeasureOnGround;
        set
        {
            if (Settings.MeasureOnGround == value) return;
            Settings.MeasureOnGround = value;
            Settings.Save();
            OnPropertyChanged();
            RaiseMeasure();
        }
    }

    /// <summary>The length is written on each side.</summary>
    public bool MeasureLengths
    {
        get => Settings.MeasureLengths;
        set
        {
            if (Settings.MeasureLengths == value) return;
            Settings.MeasureLengths = value;
            Settings.Save();
            OnPropertyChanged();
            RaiseMeasure();
        }
    }

    partial void OnMeasuresAreaChanged(bool value) => RaiseMeasure();

    private void RaiseMeasure()
    {
        measured = null;
        MeasureText = measurePoints.Count switch { 0 => "", 1 => Tr("1 point"), _ => Measured is { } m ? Tr("Measured ") + (m.IsClosed ? SquareMetres(m.Area) : Metres(m.Shown, whole: true)) : "" };
        MeasureChanged?.Invoke();
    }

    /// <summary>"51.3 m", from 100 m on "502 m".</summary>
    public static string Metres(float metres, bool whole = false) => metres.ToString(metres >= 100 || whole && metres >= 10 ? "#,0" : "0.0", Inv) + " m";

    public static string SquareMetres(double area) => area.ToString(area >= 100 ? "#,0" : "0.0", Inv) + " m²";

    /// <summary>What the mouse points at: the ground, or what stands on it. Null in the sky.</summary>
    public MeasuredPoint? MeasureUnder(Vector3 origin, Vector3 direction)
    {
        if (Terrain is not { } t) return null;
        if (!MeasureOnGround && t.Drive is not null) return Finder.PointAt(origin, direction, SurfaceFinder.Mover.None) is { } p ? new(new(p.X, p.Z), p.Y) : null;
        return t.World.Heights.Raycast(origin, direction, 100_000f) is { } g ? new(new(g.X, g.Z)) : null;
    }

    /// <summary>The same for a click: models not read yet are waited for.</summary>
    public MeasuredPoint? MeasureAt(Vector3 origin, Vector3 direction)
    {
        MeasuredPoint? found = null;
        WithSurfaces(() => found = MeasureUnder(origin, direction));
        return found;
    }

    /// <summary>One more point, or the first one of a new measurement when the last one was ended.</summary>
    public void AddMeasurePoint(MeasuredPoint at)
    {
        if (Terrain is not { } t) return;
        at = at with { At = Inside(at.At, t.World.Heights) };
        if (MeasureEnded) measurePoints.Clear();
        MeasureEnded = false;
        if (measurePoints.Count > 0 && Vector2.Distance(measurePoints[^1].At, at.At) < 0.02f && measurePoints[^1].On == at.On) return;
        measurePoints.Add(at);
        RaiseMeasure();
    }

    /// <summary>No more points. A way that was closed is an area from then on.</summary>
    public void EndMeasure(bool closed = false)
    {
        if (measurePoints.Count < 2) return;
        MeasureEnded = true;
        if (closed && measurePoints.Count > 2) MeasuresArea = true;
        RaiseMeasure();
    }

    /// <summary>A click on the first point closes the way or the area.</summary>
    public bool CanCloseMeasure => !MeasureEnded && measurePoints.Count > 2;

    public void BeginMeasureDrag(int point) => measureBefore = measurePoints[point];

    public void MoveMeasurePoint(int point, MeasuredPoint to)
    {
        if (Terrain is not { } t || (uint)point >= (uint)measurePoints.Count) return;
        measurePoints[point] = to with { At = Inside(to.At, t.World.Heights) };
        RaiseMeasure();
    }

    public void CancelMeasureDrag(int point)
    {
        if ((uint)point < (uint)measurePoints.Count) MoveMeasurePoint(point, measureBefore);
    }

    /// <summary>Takes the last point back; from there it goes on.</summary>
    public void MeasureBackspace()
    {
        if (measurePoints.Count == 0) return;
        measurePoints.RemoveAt(measurePoints.Count - 1);
        MeasureEnded = false;
        RaiseMeasure();
    }

    public void ClearMeasure()
    {
        if (measurePoints.Count == 0) return;
        measurePoints.Clear();
        MeasureEnded = false;
        RaiseMeasure();
    }

    /// <summary>Escape: drops what was measured, then the tool.</summary>
    public void MeasureEscape()
    {
        if (measurePoints.Count > 0) ClearMeasure();
        else Tool = EditTool.Select;
    }

    private void ForgetMeasure()
    {
        measurePoints.Clear();
        MeasureEnded = false;
        RaiseMeasure();
    }

    /// <summary>The ground is another one now.</summary>
    private void MeasureChangedBy(ObjectChange change)
    {
        if (change.Ground is not null && measurePoints.Count > 0) RaiseMeasure();
    }

    // ---- What becomes of it ----

    /// <summary>A road through the points, with what new roads get.</summary>
    public void MeasureToRoad()
    {
        if (Measured is not { Points.Length: > 1 } m) return;
        Tool = EditTool.Roads;
        AddRoad(m.Points);
    }

    /// <summary>A wall, fence or power line along the points, of the recipe used last.</summary>
    public void MeasureToLine()
    {
        if (Measured is not { Points.Length: > 1 } m) return;
        Tool = EditTool.Line;
        AddLine(m.Points);
    }

    /// <summary>A zone of the area, of the recipe used last.</summary>
    public void MeasureToZone()
    {
        if (Measured is not { IsClosed: true } m) return;
        Tool = EditTool.Zone;
        AddZone(m.Points, clearing: false);
    }

    /// <summary>Fills the area with the height or the surface used last.</summary>
    public async Task MeasureToFill(Areas.AreaKind kind)
    {
        if (Measured is not { IsClosed: true } m) return;
        if (kind == Areas.AreaKind.Surface)
        {
            SetSurfaceTool(SurfaceTool.Area);
            if (!await EnsureMaskAsync() || !IsFill) return;
        }
        else SetHeightTool(HeightTool.Area);
        AddAreas([m.Points]);
    }

    public async Task CopyMeasureAsync()
    {
        if (Measured is not { Points.Length: > 1 } m || Dialogs is null) return;
        await Dialogs.CopyTextAsync(MeasureReport(m));
        MeasureText = Tr("Copied the numbers");
    }

    /// <summary>What the panel says of a measurement, by its rows.</summary>
    public static IReadOnlyList<(string Name, string Value)> MeasureRows(Measurement m)
    {
        static string One(float v) => v.ToString("#,0.0", Inv);
        if (m.IsClosed) return
        [
            (Tr("Size"), $"{SquareMetres(m.Area)}, {AreaText(m.Area)}"),
            (Tr("Around it"), One(m.Length) + " m"),
            (Tr("Corners"), Tr($"{One(m.Heights.Min())} to {One(m.Heights.Max())} m")),
        ];
        if (m.Points.Length < 2) return [];
        return
        [
            (Tr("Length"), One(m.Length) + " m"),
            (m.OnGround ? Tr("On the ground") : Tr("Point to point"), One(m.Slanted) + " m"),
            (Tr("Straight line"), Tr($"{One(m.Straight)} m, towards {(MathF.Round(m.Heading) % 360).ToString("0", Inv)}°")),
            (Tr("From, to"), Tr($"{One(m.Heights[0])} m to {One(m.Heights[^1])} m")),
            (Tr("Difference"), (m.Rise >= 0.05f ? "+" : "") + One(MathF.Abs(m.Rise) < 0.05f ? 0 : m.Rise) + " m"),
            (Tr("Up, down"), Tr($"{One(m.Up)} m up, {One(m.Down)} m down")),
            (Tr("Slope"), Tr($"{(m.Length > 0 ? MathF.Abs(m.Rise) / m.Length * 100 : 0):0.0} % on average, {m.Steepest.ToString(m.Steepest < 10 ? "0.0" : "0", Inv)} % at most")),
        ];
    }

    /// <summary>"6745.0, 5782.0, after 160 m, 8.6 m high"</summary>
    public static string MeasurePointText(Measurement m, int i) => Tr($"{m.Points[i].X:0.0}, {m.Points[i].Y:0.0}, {(i > 0 && !m.IsClosed ? Tr($"after {Metres(m.After[i])}, ") : "")}{m.Heights[i]:0.0} m high");

    internal static string MeasureReport(Measurement m)
    {
        var text = new StringBuilder();
        foreach (var (name, value) in MeasureRows(m)) text.AppendLine($"{name}: {value}");
        for (int i = 0; i < m.Points.Length; i++) text.AppendLine(Tr($"Point {i + 1}: {MeasurePointText(m, i)}"));
        return text.ToString();
    }

    private void FocusMeasure(Measurement m)
    {
        var (low, high) = (m.Points.Aggregate(Vector2.Min), m.Points.Aggregate(Vector2.Max));
        var middle = (low + high) / 2;
        Focus(new Vector3(middle.X, Terrain!.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(30, Vector2.Distance(low, high) * 1.1f));
    }
}
