using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using GroundLayers = DiGii.TerrainStudio.Terrain.HeightLayers;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// Rivers: which one is worked on, drawing and changing its line, and digging. As with filled areas a copy is changed, and goes into
/// the terrain as one undo step together with the bed, the plants, the surfaces and the stones.
/// </summary>
public sealed partial class EditorSession
{
    private readonly List<Vector2> riverDrawing = [];
    private River? river;
    private string? riverStep; // changes not in the terrain yet, and what their undo step is called
    private bool recordingRiver, riverUnsaved;
    private DispatcherTimer? riverTimer;

    /// <summary>The left mouse button works on rivers: their tool in the Terrain mode.</summary>
    public bool IsRiver => IsSculpt && Sculpt.Tool == HeightTool.River;

    /// <summary>The next clicks are the points of a new river; else they pick rivers and change their points.</summary>
    [ObservableProperty] private bool drawsRiver;
    partial void OnDrawsRiverChanged(bool value)
    {
        riverDrawing.Clear();
        if (value) SelectRiver(0);
        if (IsRiver) SculptText = "";
        RiversChanged?.Invoke();
    }

    /// <summary>The river worked on, with what was changed just now; null when none is picked. Changed with <see cref="EditRiver"/>.</summary>
    public River? SelectedRiver => river;

    /// <summary>The point of <see cref="SelectedRiver"/> picked last, or -1.</summary>
    public int RiverPoint { get; private set; } = -1;
    public IReadOnlyList<Vector2> RiverDrawing => riverDrawing;
    public IReadOnlyList<River> RiverList => Terrain?.World.Rivers ?? [];

    /// <summary>The settings of the river worked on, or else those the next one starts with.</summary>
    public River RiverNow => river ?? Settings.River;

    /// <summary>Another river was picked, or rivers or their settings changed.</summary>
    public event Action? RiversChanged;

    /// <summary>Only what the views show changed: a point moved or was picked, the line drawn grew.</summary>
    public event Action? RiverLineChanged;

    private bool HasRiverChanges => riverStep is not null;

    /// <summary>It was changed since it was dug: with "Dig again as I edit" off it waits for Enter.</summary>
    public bool RiverIsStale => riverStep is not null && river is { Dug: true } r && RiverList.FirstOrDefault(o => o.Id == r.Id) is { } was && !was.DigsAs(r);

    /// <summary>A river is dug again after each change.</summary>
    public bool RedigRivers
    {
        get => Settings.RedigRivers;
        set
        {
            if (Settings.RedigRivers == value) return;
            Settings.RedigRivers = value;
            Settings.Save();
            OnPropertyChanged();
            if (value) CommitRiver();
        }
    }

    /// <summary>The ground as it is without rivers and roads; what beds are worked out from.</summary>
    internal HeightField? GroundWithoutRivers => Terrain is { } t ? withoutRivers ??= GroundLayers.WithoutRivers(t.World) : null;
    private HeightField? withoutRivers;

    /// <summary>How the bed of the river worked on runs.</summary>
    public RiverBed? SelectedBed
    {
        get
        {
            if (river is not { Points.Length: > 1 } r || GroundWithoutRivers is not { } h) return null;
            if (bed is { } known && ReferenceEquals(known.Of, r) && ReferenceEquals(known.On, h)) return known.Bed;
            var made = RiverBed.Of(r, h);
            bed = (r, h, made);
            return made;
        }
    }
    private (River Of, HeightField On, RiverBed Bed)? bed;

    private void RiverToolChanged()
    {
        OnPropertyChanged(nameof(IsRiver));
        if (!IsRiver) return;
        _ = EnsureMaskAsync(); // the bed gets a surface
        DrawsRiver = river is null && RiverList.Count == 0;
        RiversChanged?.Invoke();
    }

    private void LeaveRivers()
    {
        CommitRiver();
        DrawsRiver = false;
        SelectRiver(0);
        if (!riverUnsaved) return;
        riverUnsaved = false;
        Settings.Save();
    }

    private void ForgetRivers()
    {
        riverTimer?.Stop();
        (riverStep, river, RiverPoint, withoutRivers, bed) = (null, null, -1, null, null);
        riverDrawing.Clear();
        DrawsRiver = false;
        RiversChanged?.Invoke();
    }

    /// <summary>An edit, undo or redo changed rivers: what is shown follows.</summary>
    private void RiversChangedBy(ObjectChange change)
    {
        if (change.Ground is not null) (withoutRivers, bed) = (null, null);
        if (change.Rivers && !recordingRiver)
        {
            TakeRiver(river?.Id ?? 0);
            DrawWhenNoRiver();
        }
        if (change.Rivers || IsRiver && (change.Ground is not null || change.Roads || change.Structure)) RiversChanged?.Invoke();
    }

    /// <summary>The last river is gone: with nothing left to pick the next click draws again.</summary>
    private void DrawWhenNoRiver()
    {
        if (IsRiver && !DrawsRiver && RiverList.Count == 0) DrawsRiver = true;
    }

    // ---- Picking ----

    private void TakeRiver(int id)
    {
        river = RiverList.FirstOrDefault(r => r.Id == id);
        if (river is null || RiverPoint >= river.Points.Length) RiverPoint = -1;
    }

    /// <summary>Works on another river; 0 = on none.</summary>
    public void SelectRiver(int id)
    {
        if ((river?.Id ?? 0) == id) return;
        CommitRiver();
        TakeRiver(id);
        RiverPoint = -1;
        if (river is not null) DrawsRiver = false;
        if (IsRiver) SculptText = "";
        RiversChanged?.Invoke();
    }

    /// <summary>Takes up the tool and works on a river.</summary>
    public void OpenRiver(int id)
    {
        if (RiverList.All(r => r.Id != id)) return;
        SetHeightTool(HeightTool.River);
        SelectRiver(id);
    }

    /// <summary>The river at a place on the map: in its bed or close beside it.</summary>
    public River? RiverAt(Vector2 at) => RiverList.Where(r => r.Way.Covers(at, 4)).MinBy(r => r.Way.FromEdge(at));

    public void SelectRiverPoint(int point)
    {
        RiverPoint = river is not null && (uint)point < (uint)river.Points.Length ? point : -1;
        RiverLineChanged?.Invoke();
        RiversChanged?.Invoke(); // the panel shows its width
    }

    // ---- Drawing ----

    public void AddRiverPoint(Vector2 at)
    {
        if (Terrain is null || !DrawsRiver) return;
        if (riverDrawing.Count > 0 && Vector2.Distance(riverDrawing[^1], at) < 0.5f) return; // a double click
        riverDrawing.Add(at);
        ShowRiverDrawing();
    }

    public void RemoveLastRiverPoint()
    {
        if (riverDrawing.Count == 0) return;
        riverDrawing.RemoveAt(riverDrawing.Count - 1);
        ShowRiverDrawing();
    }

    private void ShowRiverDrawing()
    {
        SculptText = riverDrawing.Count == 0 ? "" : Tr("Drawing a river");
        RiverLineChanged?.Invoke();
        RiversChanged?.Invoke();
    }

    /// <summary>The surfaces are read, or there are none. Else they are read now, and what was asked for is done then.</summary>
    private bool SurfacesKnown(Action then)
    {
        if (Terrain is not { } t || Mask is not null || readingMask is { IsCompleted: true } || maskFailed) return true;
        if (IsRiver) SculptText = Tr("The surfaces of the ground are not read yet");
        _ = Wait();
        return false;

        async Task Wait()
        {
            await EnsureMaskAsync();
            if (Terrain == t) then();
        }
    }

    /// <summary>Ends the line being drawn and digs the river.</summary>
    public bool FinishRiver()
    {
        if (Terrain is not { } t || History is null || !DrawsRiver) return false;
        if (riverDrawing.Count < 2) { SculptText = Tr("It takes two points at least"); return false; }
        if (!SurfacesKnown(() => FinishRiver())) return false;
        var points = riverDrawing.ToArray();
        FinishPending();
        var world = t.World;
        var kept = Settings.River;
        float width = kept.Widths is [var w, ..] ? w : 12;
        string name = Enumerable.Range(1, RiverList.Count + 1).Select(n => Tr("River ") + n).First(n => !RiverList.Any(r => string.Equals(r.Name, n, StringComparison.OrdinalIgnoreCase)));
        var made = kept with
        {
            Id = world.NewZoneId(), Name = name, Points = points, Widths = [.. points.Select(_ => width)], Dug = true,
            Bed = BedSurface(kept.Bed), Bank = BankSurface(kept.Bank),
        };
        float reach = RiverChecks.SuggestedReach(made, GroundWithoutRivers!);
        made = made with { FromSea = reach > 0, Reach = reach > 0 ? reach : kept.Reach };
        riverDrawing.Clear();
        (river, RiverPoint) = (made, -1);
        DrawsRiver = false;
        RecordRivers(Tr("Draw a river"), [.. world.Rivers, made]);
        if (SelectedBed is { } b && river is not null)
            SayRiver(b.Wet > 0 ? Tr($"Made a river: {b.Length:0} m, {b.Wet:0} m of it with water") : Tr($"Made a river: {b.Length:0} m, a dry bed"));
        return true;
    }

    internal string? BedSurface(string? wanted) => SurfaceFor(wanted, ["stony", "stone", "gravel", "pebble", "rock", "sand", "beach", "dirt"]);
    internal string? BankSurface(string? wanted) => SurfaceFor(wanted, ["dirt", "mud", "soil", "gravel", "sand", "dry"]);

    /// <summary>The surface asked for, or the one of this terrain that comes nearest to it; null when none was asked for.</summary>
    private string? SurfaceFor(string? wanted, string[] words)
    {
        if (wanted is null || Mask is not { } mask) return null;
        if (mask.Surfaces.Any(s => string.Equals(s.Name, wanted, StringComparison.OrdinalIgnoreCase))) return wanted;
        foreach (var word in words.Prepend(wanted))
            if (mask.Surfaces.FirstOrDefault(s => s.Name.Contains(word, StringComparison.OrdinalIgnoreCase)) is { } found) return found.Name;
        return null;
    }

    // ---- Changing ----

    /// <summary>
    /// Changes a setting of the river worked on, or without one those of the next. It goes into the terrain after a short pause, so
    /// typing and dragging a slider are one undo step.
    /// </summary>
    public void EditRiver(Func<River, River> change, string? step = null)
    {
        var asked = change(RiverNow);
        var now = asked.Clamped();
        if (river is null) now = now with { Widths = asked.Widths }; // without points there is none to clamp
        if (now.SameAs(RiverNow)) return;
        // The next one starts with the same; how far the sea comes up is right for one place only.
        Settings.River = now with { Id = 0, Name = "", Points = [], Widths = [now.Widths is { Length: > 0 } w ? w[Math.Clamp(RiverPoint, 0, w.Length - 1)] : 12], Cleared = [], Paint = null, Dug = true };
        riverUnsaved = true;
        if (river is not null)
        {
            river = now;
            RiverEdited(step);
        }
        RiverLineChanged?.Invoke();
        RiversChanged?.Invoke();
    }

    /// <summary>How wide the next river is.</summary>
    public void SetNextRiverWidth(float metres)
    {
        Settings.River = Settings.River with { Widths = [Math.Clamp(metres, River.LeastWidth, River.MostWidth)] };
        riverUnsaved = true;
        RiversChanged?.Invoke();
    }

    private void RiverEdited(string? step)
    {
        if (History is null) return;
        bool first = riverStep is null;
        riverStep = step ?? riverStep ?? Tr("Change river ") + river!.Name;
        if (first) RaiseHistoryState();
        if (!RedigRivers && RiverIsStale) { riverTimer?.Stop(); SculptText = Tr("Changed, but not dug again: press Enter"); return; }
        riverTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => CommitRiver()) { IsEnabled = false };
        riverTimer.Stop();
        riverTimer.Start();
    }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitRiver()
    {
        riverTimer?.Stop();
        if (riverStep is not { } step) return;
        if (river is not { } r || RiverList.FirstOrDefault(o => o.Id == r.Id) is not { } before) { riverStep = null; return; }
        if (r.SameAs(before)) { riverStep = null; river = before; RaiseHistoryState(); return; } // changed and changed back
        if (!r.DigsAs(before) && !SurfacesKnown(CommitRiver)) return;
        riverStep = null;
        RecordRivers(step, [.. RiverList.Select(o => o.Id == r.Id ? r : o)]);
        if (SelectedBed is { } b && river is { Dug: true }) SayRiver(b.Wet > 0 ? Tr($"Dug {r.Name}: {b.Length:0} m, {b.Wet:0} m of it with water") : Tr($"Dug {r.Name}: {b.Length:0} m, a dry bed"));
    }

    public void MoveRiverPoint(Vector2 to)
    {
        if (river is null || RiverPoint < 0) return;
        var points = (Vector2[])river.Points.Clone();
        points[RiverPoint] = to;
        river = river with { Points = points };
        RiverLineChanged?.Invoke();
    }

    /// <summary>The bed reaches to a place beside the point picked.</summary>
    public void WidenRiver(Vector2 to)
    {
        if (river is null || RiverPoint < 0) return;
        var widths = (float[])river.Widths.Clone();
        widths[RiverPoint] = Math.Clamp(MathF.Round(Vector2.Distance(river.Points[RiverPoint], to) * 2), River.LeastWidth, River.MostWidth);
        river = river with { Widths = widths };
        SculptText = Tr($"{widths[RiverPoint]:0} m wide at point {RiverPoint + 1}");
        RiverLineChanged?.Invoke();
    }

    /// <summary>The sea comes up to the place on the line nearest to this one.</summary>
    public void MoveWaterEnd(Vector2 to)
    {
        if (river is null || SelectedBed is not { } b) return;
        river = river with { FromSea = true, Reach = MathF.Round(Math.Clamp(b.AlongFromMouth(RoadLines.Along(river.Line, to)), 5, river.Length)) };
        SculptText = Tr($"Water {river.Reach:0} m up the river");
        RiverLineChanged?.Invoke();
    }

    /// <summary>A new point on the line; it is picked, so it can be dragged on.</summary>
    public void InsertRiverPoint(Vector2 at)
    {
        if (river is null) return;
        (river, int k) = river.WithPoint(at);
        SelectRiverPoint(k);
    }

    /// <summary>The line was changed with the mouse; the button is up again.</summary>
    public void EndRiverLine(string step)
    {
        if (river is null) return;
        RiverEdited(step);
        if (RedigRivers || !RiverIsStale) CommitRiver();
        RiversChanged?.Invoke();
    }

    /// <summary>Escape while dragging: the river as it was before.</summary>
    public void CancelRiverLine(River was)
    {
        river = was;
        SculptText = "";
        RiverLineChanged?.Invoke();
    }

    /// <summary>Delete: the last point drawn, the point picked, or the river.</summary>
    public void RiverDelete()
    {
        if (DrawsRiver) { RemoveLastRiverPoint(); return; }
        if (river is null) return;
        if (RiverPoint < 0) { DeleteRiver(river.Id); return; }
        if (river.Points.Length <= 2) { SculptText = Tr("A river keeps two points at least"); return; }
        int gone = RiverPoint;
        RiverPoint = -1;
        river = river.Without(gone);
        EndRiverLine(Tr("Remove point"));
        RiverLineChanged?.Invoke();
    }

    /// <summary>Enter: ends the line being drawn or digs a river that is not as it says, else is done with it.</summary>
    public void RiverEnter()
    {
        if (DrawsRiver) { FinishRiver(); return; }
        if (river is null) return;
        if (riverStep is not null) CommitRiver();
        else if (!river.Dug) DigRiver();
        else SelectRiver(0);
    }

    /// <summary>Escape: drops the line being drawn, then the point picked, then the river, then the mode.</summary>
    public void RiverEscape()
    {
        if (riverDrawing.Count > 0) { riverDrawing.Clear(); ShowRiverDrawing(); }
        else if (DrawsRiver && RiverList.Count > 0) DrawsRiver = false;
        else if (RiverPoint >= 0) SelectRiverPoint(-1);
        else if (river is not null) SelectRiver(0);
        else SwitchMode();
    }

    // ---- The whole river ----

    /// <summary>Digs the river worked on.</summary>
    public void DigRiver()
    {
        if (river is null) return;
        if (river.Dug) { CommitRiver(); return; }
        river = river with { Dug = true };
        riverStep = Tr("Dig river ") + river.Name;
        CommitRiver();
    }

    /// <summary>The ground, the plants and the surfaces as they were before the river worked on. Its line and settings stay.</summary>
    public void TakeBackRiver()
    {
        CommitRiver();
        if (river is not { Dug: true } r) return;
        river = r with { Dug = false };
        riverStep = Tr("Take back river ") + r.Name;
        CommitRiver();
        SculptText = Tr($"Took back {r.Name}: the ground is as it was");
    }

    /// <summary>Leaves all the river made and takes it out of the list: the bed is an ordinary height layer then.</summary>
    public void ReleaseRiver(int id)
    {
        CommitRiver();
        if (Terrain is null || RiverList.FirstOrDefault(r => r.Id == id) is not { } gone) return;
        if (river?.Id == id) (river, RiverPoint) = (null, -1);
        recordingRiver = true;
        try { Record(Tr("Release river ") + gone.Name, steps => RiverWorker(steps).Release(gone)); }
        finally { recordingRiver = false; }
        SculptText = gone.Dug ? Tr($"{gone.Name} is ordinary ground now, in a height layer of its own") : Tr($"Deleted {gone.Name}");
        DrawWhenNoRiver();
        RiversChanged?.Invoke();
    }

    public void RenameRiver(int id, string name)
    {
        if (Terrain is not { } t || string.IsNullOrWhiteSpace(name)) return;
        FinishPending();
        if (RiverList.Any(r => r.Id == id)) History?.Do(new ChangeRivers(Tr("Rename river"), t.World.Rivers.ToArray(), [.. RiverList.Select(r => r.Id == id ? r with { Name = name.Trim() } : r)]));
    }

    /// <summary>Deletes a river; the ground is as it was without it.</summary>
    public void DeleteRiver(int id)
    {
        CommitRiver();
        if (RiverList.FirstOrDefault(r => r.Id == id) is not { } gone) return;
        if (gone.Paint is not null && !SurfacesKnown(() => DeleteRiver(id))) return;
        if (river?.Id == id) (river, RiverPoint) = (null, -1);
        RecordRivers(Tr("Delete river ") + gone.Name, [.. RiverList.Where(r => r.Id != id)]);
        DrawWhenNoRiver();
        SculptText = Tr($"Deleted {gone.Name}");
    }

    public void FocusRiver(River on)
    {
        if (Terrain is not { } t || on.Points.Length < 2) return;
        var middle = RoadLines.Nearest(on.Line, (on.Way.Low + on.Way.High) / 2).At;
        Focus(new Vector3(middle.X, t.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(40, Vector2.Distance(on.Way.Low, on.Way.High) * 1.1f));
    }

    /// <summary>Shows a place on the ground close by.</summary>
    public void FocusPlace(Vector2 at, float across = 60)
    {
        if (Terrain is { } t) Focus(new Vector3(at.X, t.World.Heights.SurfaceHeight(at.X, at.Y), at.Y), across);
    }

    /// <summary>How many stones a river has in its bed.</summary>
    public int StonesOf(River r) => Terrain is { } t ? ObjectZones.Of(t.World, r.Id).Length : 0;

    private RiverWork RiverWorker(Steps steps) => new(Terrain!.World, Index, LineModel, steps.Do, steps.Done);

    private (int Kept, string? NoStones, int FullTiles) riverNotes;

    private void RecordRivers(string step, IReadOnlyList<River> after)
    {
        if (Terrain is null) return;
        recordingRiver = true;
        riverNotes = default;
        try
        {
            Record(step, steps =>
            {
                var work = RiverWorker(steps);
                work.Change(after);
                riverNotes = (work.Kept, work.NoStones, work.FullTiles);
            });
        }
        finally { recordingRiver = false; }
        TakeRiver(river?.Id ?? 0);
        RiversChanged?.Invoke();
    }

    /// <summary>What was done, and what of it could not be.</summary>
    private void SayRiver(string done)
    {
        if (riverNotes.Kept > 0) done += Tr($"; {riverNotes.Kept:N0} plants stay, their layer is locked or hidden");
        if (riverNotes.NoStones is { } why) done += Tr("; no stones: ") + why;
        if (riverNotes.FullTiles > 0) done += Tr("; where a tile has its 6 surfaces already the ground is not painted");
        SculptText = done;
    }
}
