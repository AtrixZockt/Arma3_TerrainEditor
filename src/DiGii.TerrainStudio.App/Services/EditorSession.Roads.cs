using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using GroundLayers = DiGii.TerrainStudio.Terrain.HeightLayers;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the left mouse button does in the Roads mode (keys 1 to 4).</summary>
public enum RoadTool
{
    /// <summary>Picks roads, moves their points and adds new ones.</summary>
    Edit,
    /// <summary>Sets the points of a new road, one click each.</summary>
    Draw,
    /// <summary>Looks for a way that is not steep between two clicks.</summary>
    Way,
    /// <summary>Cuts the road that is clicked in two.</summary>
    Cut,
}

/// <summary>
/// Roads: which one is worked on, drawing, looking for a way, and changing. The panel and the scene change a copy of the road;
/// once a change is finished it goes into the terrain as one undo step, with the ground fitted to it and the plants it clears.
/// </summary>
public sealed partial class EditorSession
{
    private static readonly TimeSpan RoadPause = TimeSpan.FromMilliseconds(400);

    private readonly List<Vector2> roadDrawing = new();
    private Road? road;
    private string? roadStep; // changes not in the terrain yet, and what their undo step is called
    private DispatcherTimer? roadTimer;
    private HeightField? withoutRoads;
    private CancellationTokenSource? wayStop;

    /// <summary>The left mouse button works on roads: the Roads mode.</summary>
    public bool IsRoads => Tool == EditTool.Roads;

    [ObservableProperty] private RoadTool roadTool;

    /// <summary>What the road tools have to say; shown in the status bar.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string roadText = "";

    public RoadSettings RoadDefaults => Settings.Roads;

    public IReadOnlyList<Road> RoadList => Terrain?.World.RoadList ?? [];

    /// <summary>The road worked on, with what was changed just now; null when none is picked.</summary>
    public Road? SelectedRoad => road;

    /// <summary>The point of <see cref="SelectedRoad"/> picked last: an index into its handles, or -1.</summary>
    public int SelectedRoadPoint { get; private set; } = -1;

    /// <summary>The points set so far of the road being drawn.</summary>
    public IReadOnlyList<Vector2> RoadDrawing => roadDrawing;

    /// <summary>The two ends a way is looked for between, as far as they are set, and the way found.</summary>
    public Vector2? WayFrom { get; private set; }
    public Vector2? WayTo { get; private set; }
    public Vector2[]? Way { get; private set; }

    /// <summary>The search for a way that is running, for those who wait for it.</summary>
    public Task WaySearch { get; private set; } = Task.CompletedTask;

    /// <summary>Another road was picked, or roads, their kinds or settings changed.</summary>
    public event Action? RoadsChanged;

    /// <summary>Only a line changed: a point moved or was picked, the road drawn grew, a way was found.</summary>
    public event Action? RoadLineChanged;

    /// <summary>The place on the road that the mouse points at in the height profile, for the scene to mark.</summary>
    public Vector2? ProfilePlace
    {
        get => profilePlace;
        set
        {
            if (profilePlace == value) return;
            profilePlace = value;
            ProfilePlaceChanged?.Invoke();
        }
    }
    private Vector2? profilePlace;
    public event Action? ProfilePlaceChanged;

    private bool HasRoadChanges => roadStep is not null;

    /// <summary>Between the roads and the tool for objects used before (R).</summary>
    public void SwitchRoads() => Tool = IsRoads ? objectsTool : EditTool.Roads;

    public void SetRoadTool(RoadTool tool)
    {
        Tool = EditTool.Roads;
        RoadTool = tool;
    }

    partial void OnRoadToolChanged(RoadTool value)
    {
        CommitRoad();
        DropDrawing();
        if (value is RoadTool.Draw or RoadTool.Way) SelectRoad(0);
        RoadText = "";
        RoadsChanged?.Invoke();
        RoadLineChanged?.Invoke();
    }

    /// <summary>What a new road gets was changed.</summary>
    public void RoadDefaultsEdited()
    {
        RoadDefaults.Clamp();
        Settings.Save();
        RoadsChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    private void DropDrawing()
    {
        wayStop?.Cancel();
        roadDrawing.Clear();
        (WayFrom, WayTo, Way) = (null, null, null);
    }

    private void LeaveRoads()
    {
        CommitRoad();
        RoadTool = RoadTool.Edit;
        RoadText = "";
    }

    private void ForgetRoads()
    {
        roadTimer?.Stop();
        roadStep = null;
        road = null;
        withoutRoads = null;
        (profileOf, profiled) = (null, null);
        SelectedRoadPoint = -1;
        DropDrawing();
        RoadTool = RoadTool.Edit;
        RoadText = "";
        RoadsChanged?.Invoke();
    }

    // ---- Kinds ----

    public IReadOnlyDictionary<int, RoadType> RoadTypes => Terrain?.World.RoadTypes ?? StandardRoads.Types;

    public RoadType RoadTypeOf(int id) => RoadTypes.GetValueOrDefault(id) ?? new RoadType(id, RoadType.UnknownWidth) { Name = $"Type {id}" };

    /// <summary>The kind a new road gets: the one drawn last, or another when this terrain does not have it.</summary>
    public int NewRoadType => RoadTypes.ContainsKey(RoadDefaults.Type) ? RoadDefaults.Type : RoadTypes.Count > 0 ? RoadTypes.Keys.Min() : RoadDefaults.Type;

    /// <summary>Why the kinds of road cannot be changed here, or null.</summary>
    public string? RoadTypesProblem()
    {
        if (Terrain is not { } t) return "No terrain open";
        if (AddonFolder is not { } folder) return null;
        if (Path.Combine(folder, GameFiles.Config) is var config && File.Exists(config) && !Written.IsOurs(config)) return "The files of this terrain were written by hand. Change roadslib.cfg yourself; the editor reads it when the terrain is opened.";
        return RoadShapes.FileOf(t.World, t.Drive!) is { } shape && Path.Combine(Path.GetDirectoryName(shape)!, "roadslib.cfg") is var library && File.Exists(library) && !Written.IsOurs(library)
            ? "roadslib.cfg was not written by this editor. Change it by hand; the editor reads it when the terrain is opened." : null;
    }

    /// <summary>Adds a kind of road, or changes the one with its number.</summary>
    public void SetRoadType(RoadType type)
    {
        if (Terrain is null || RoadTypesProblem() is not null) return;
        bool known = RoadTypes.ContainsKey(type.Id);
        var types = new Dictionary<int, RoadType>(RoadTypes) { [type.Id] = type };
        RecordRoads(known ? "Change road type" : "Add road type", RoadList, types);
    }

    /// <summary>Asks for another kind of road, or what is to change about one.</summary>
    public async Task AskRoadTypeAsync(RoadType? edited)
    {
        if (Terrain is not { } t || Dialogs is null || RoadTypesProblem() is not null) return;
        var form = new RoadTypeFormViewModel(RoadTypes.Values, edited, t.Drive);
        await Dialogs.RoadTypeAsync(form);
        if (form.Result is not { } made || Terrain != t) return;
        SetRoadType(made);
        if (edited is null) RoadViewModel.SetType(this, made.Id);
    }

    // ---- Picking ----

    /// <summary>Works on another road; 0 = on none.</summary>
    public void SelectRoad(int id, int point = -1)
    {
        if ((road?.Id ?? 0) != id)
        {
            CommitRoad();
            TakeRoad(id);
            SelectedRoadPoint = -1;
            RoadText = "";
        }
        if (road is not null && point < road.Handles.Length) SelectedRoadPoint = point;
        RoadsChanged?.Invoke();
        RoadLineChanged?.Invoke();
    }

    private void TakeRoad(int id)
    {
        road = id == 0 ? null : RoadList.FirstOrDefault(r => r.Id == id);
        if (road is null) SelectedRoadPoint = -1;
        else if (!road.HasHandles)
        {
            // A long road of a shapefile: the points to take hold of are worked out meanwhile.
            var wanted = road;
            _ = Task.Run(() => wanted.Handles.Length).ContinueWith(_ => Dispatcher.UIThread.Post(() =>
            {
                if (road != wanted) return;
                RoadsChanged?.Invoke();
                RoadLineChanged?.Invoke();
            }), TaskScheduler.Default);
        }
        else if (SelectedRoadPoint >= road.Handles.Length) SelectedRoadPoint = -1;
    }

    /// <summary>An edit, undo or redo changed roads or the ground: what is shown follows.</summary>
    private void RoadsChangedBy(ObjectChange change)
    {
        if (change.Ground is not null) withoutRoads = null;
        if (change.Roads) TakeRoad(road?.Id ?? 0);
        if (!change.Roads && (change.Ground is null || !IsRoads)) return;
        RoadsChanged?.Invoke();
        RoadLineChanged?.Invoke();
    }

    /// <summary>The ground as it is without what the roads made of it.</summary>
    private HeightField? GroundWithoutRoads => Terrain is { } t ? withoutRoads ??= GroundLayers.WithoutRoads(t.World) : null;

    /// <summary>How the road worked on goes up and down, and the ground before it.</summary>
    public RoadProfile? RoadProfile()
    {
        if (Terrain is not { } t || road is not { } r || r.Line.Length < 2) return null;
        // Two panels ask for the same one.
        var of = (r, (object)t.World.RoadList, (object)t.World.RoadTypes, GroundWithoutRoads!);
        if (profiled is not null && profileOf == of) return profiled;
        profileOf = of;
        return profiled = RoadWork.Profile(t.World, of.Item4, r);
    }
    private (Road, object, object, HeightField)? profileOf;
    private RoadProfile? profiled;

    /// <summary>"953 m", "6.9 km".</summary>
    public static string RoadLength(float metres) => metres < 1000 ? metres.ToString("0", Inv) + " m" : (metres / 1000).ToString(metres < 10_000 ? "0.0" : "0", Inv) + " km";

    /// <summary>The road one end of a road lies on, or null when it ends in the open.</summary>
    public Road? RoadAtEnd(Road of, bool start)
    {
        var end = start ? of.Line[0] : of.Line[^1];
        return RoadList.Where(r => r.Id != of.Id && r.Line.Length > 1).Select(r => (Road: r, RoadLines.Nearest(r.Line, end).Distance)).Where(r => r.Distance < 1.5f).OrderBy(r => r.Distance).FirstOrDefault().Road;
    }

    /// <summary>The nearest road within so many metres of a place, and where on its middle line; its ends draw a little more than the rest.</summary>
    public (Road Road, Vector2 At)? RoadNear(Vector2 place, float reach, int except = 0)
    {
        (Road, Vector2)? found = null;
        float best = reach;
        foreach (var r in RoadList)
        {
            if (r.Id == except || r.Line.Length < 2) continue;
            var (at, distance, _) = RoadLines.Nearest(r.Line, place);
            if (distance > best) continue;
            (best, found) = (distance, (r, at));
        }
        if (found is not var (road, on)) return null;
        foreach (var end in (Vector2[])[road.Line[0], road.Line[^1]])
            if (Vector2.Distance(end, on) < reach * 0.6f) return (road, end);
        return found;
    }

    /// <summary>Where a click sets a point: on the road near it when roads are to join, else where it is.</summary>
    public Vector2 RoadPlace(Vector2 at, float reach, int except = 0) => RoadDefaults.Join && RoadNear(at, reach, except) is { } near ? near.At : at;

    // ---- Changing ----

    /// <summary>
    /// Changes the road worked on. It goes into the terrain after a short pause, so dragging a slider is one undo step and the
    /// ground is not fitted at every pixel.
    /// </summary>
    public void ChangeRoad(Func<Road, Road> change, string? step = null)
    {
        if (road is null || History is null) return;
        var changed = change(road);
        if (changed.SameAs(road)) return;
        road = changed;
        bool first = roadStep is null;
        roadStep = step ?? roadStep ?? "Change road " + road.Title;
        if (first) RaiseHistoryState();
        roadTimer ??= new DispatcherTimer(RoadPause, DispatcherPriority.Background, (_, _) => CommitRoad()) { IsEnabled = false };
        roadTimer.Stop();
        roadTimer.Start();
        RoadsChanged?.Invoke();
        RoadLineChanged?.Invoke();
    }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitRoad()
    {
        roadTimer?.Stop();
        if (roadStep is not { } step) return;
        roadStep = null;
        if (road is not { } r) return;
        var list = RoadList.ToArray();
        int at = Array.FindIndex(list, o => o.Id == r.Id);
        if (at < 0 || list[at].SameAs(r)) { RaiseHistoryState(); return; } // changed and changed back
        list[at] = r;
        Tell(r.Title, RecordRoads(step, list));
    }

    /// <summary>Other roads, or the same with other kinds, as one step with what follows them.</summary>
    private RoadWork? RecordRoads(string step, IReadOnlyList<Road> after, IReadOnlyDictionary<int, RoadType>? types = null, bool refit = false)
    {
        if (Terrain is not { } t || History is null) return null;
        FinishPending();
        var work = new RoadWork(t.World, Index);
        var (before, typesBefore) = (t.World.RoadList, t.World.RoadTypes);
        PrepareLines(LineList.Select(l => l.Recipe));
        Record(step, steps =>
        {
            work.Change(RoadWork.Follow(before, after), steps.Do, steps.Done, types, refit);
            LinesAfterRoads(steps, before, typesBefore);
        });
        return work;
    }

    private void Tell(string name, RoadWork? work)
    {
        if (work is null) return;
        var parts = new List<string>();
        if (work.Fitted) parts.Add("ground fitted");
        if (work.Cleared > 0) parts.Add($"{work.Cleared.ToString("N0", Inv)} {(work.Cleared == 1 ? "plant or rock" : "plants and rocks")} cleared");
        if (work.Kept > 0) parts.Add($"{work.Kept.ToString("N0", Inv)} stay in locked or hidden layers");
        if (work.FullTiles > 0) parts.Add(work.FullTiles == 1 ? "1 tile has no room for the surface beside it" : $"{work.FullTiles} tiles have no room for the surface beside it");
        RoadText = parts.Count == 0 ? "" : $"{name}: {string.Join(", ", parts)}";
    }

    /// <summary>Moves the point picked. An end holds on to a road within <paramref name="reach"/> metres.</summary>
    public void MoveRoadPoint(Vector2 to, float reach = 0)
    {
        if (road is null || Terrain is not { } t || (uint)SelectedRoadPoint >= (uint)road.Handles.Length) return;
        if (reach > 0 && (SelectedRoadPoint == 0 || SelectedRoadPoint == road.Handles.Length - 1)) to = RoadPlace(to, reach, road.Id);
        var points = road.Handles.ToArray();
        points[SelectedRoadPoint] = Inside(to, t.World.Heights);
        road = road.With(points);
        RoadLineChanged?.Invoke();
    }

    private static Vector2 Inside(Vector2 p, HeightField h) => new(Math.Clamp(p.X, 0, h.SizeX), Math.Clamp(p.Y, 0, h.SizeZ));

    /// <summary>A new point on the line of the road; it is picked, so it can be dragged on.</summary>
    public void InsertRoadPoint(Vector2 near)
    {
        if (road is null) return;
        var at = RoadLines.Nearest(road.Line, near).At;
        float along = RoadLines.Along(road.Line, at);
        var points = road.Handles;
        int k = 1;
        while (k < points.Length - 1 && RoadLines.Along(road.Line, points[k]) < along) k++;
        road = road.With([.. points[..k], at, .. points[k..]]);
        SelectedRoadPoint = k;
        RoadLineChanged?.Invoke();
    }

    /// <summary>The line was changed with the mouse; the button is up again.</summary>
    public void EndRoadLine(string step)
    {
        roadStep = step;
        CommitRoad();
        RoadsChanged?.Invoke();
    }

    /// <summary>Escape while dragging: the road as the terrain has it.</summary>
    public void CancelRoadLine()
    {
        TakeRoad(road?.Id ?? 0);
        RoadsChanged?.Invoke();
        RoadLineChanged?.Invoke();
    }

    public void RemoveRoadPoint()
    {
        if (road is null || SelectedRoadPoint < 0) return;
        if (road.Handles.Length <= 2) { RoadText = "A road keeps two points at least"; return; }
        int gone = SelectedRoadPoint;
        road = road.With([.. road.Handles[..gone], .. road.Handles[(gone + 1)..]]);
        SelectedRoadPoint = -1;
        EndRoadLine("Remove road point");
    }

    public void DeleteRoad(int id)
    {
        CommitRoad();
        if (RoadList.FirstOrDefault(r => r.Id == id) is not { } gone) return;
        RecordRoads("Delete road " + gone.Title, [.. RoadList.Where(r => r.Id != id)]);
        RoadText = gone.Title + " deleted";
    }

    public void RenameRoad(int id, string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        CommitRoad();
        RecordRoads("Rename road", [.. RoadList.Select(r => r.Id == id ? r with { Name = name } : r)]);
    }

    /// <summary>Another kind for a road; its place in roads.shp's ORDER goes with it where it went by the kind.</summary>
    public static Road OfType(Road r, int type) => r with { Type = type, Order = r.Order == r.Type || r.Order == 0 ? type : r.Order };

    /// <summary>Cuts a road in two at the place nearest to a point.</summary>
    public bool CutRoad(int id, Vector2 at)
    {
        CommitRoad();
        var list = RoadList.ToList();
        int k = list.FindIndex(r => r.Id == id);
        if (k < 0) return false;
        if (RoadLines.Cut(list[k], at, NewRoadId()) is not var (first, second)) { RoadText = "Too near the end of the road to cut it"; return false; }
        list[k] = first;
        list.Insert(k + 1, second with { Name = UniqueRoadName(first.Title) });
        RecordRoads("Cut road " + first.Title, list);
        RoadText = string.Create(Inv, $"{first.Title} is two roads now: {first.Length:0} m and {second.Length:0} m");
        return true;
    }

    /// <summary>Fits the ground anew to every road that is fitted, after the ground around them was changed.</summary>
    public void FitRoadsAgain()
    {
        int n = RoadList.Count(r => r.Fit);
        if (n == 0) { Warn("No road has the ground fitted to it."); return; }
        RecordRoads("Fit the ground to the roads", RoadList, refit: true);
        Info($"Fitted the ground to {n:N0} {(n == 1 ? "road" : "roads")}.");
    }

    private int NewRoadId() => RoadList.Select(r => r.Id).DefaultIfEmpty().Max() + 1;

    private string UniqueRoadName(string name)
    {
        var taken = RoadList.Select(r => r.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // "Hill road 2" goes on as "Hill road 3".
        int space = name.LastIndexOf(' ');
        if (taken.Contains(name) && space > 0 && int.TryParse(name.AsSpan(space + 1), out _)) name = name[..space];
        var unique = name;
        for (int i = 2; taken.Contains(unique); i++) unique = $"{name} {i}";
        return unique;
    }

    public void FocusRoad(Road on)
    {
        if (Terrain is not { } t || on.Line.Length == 0) return;
        var (low, high) = (on.Line.Aggregate(Vector2.Min), on.Line.Aggregate(Vector2.Max));
        var middle = RoadLines.Nearest(on.Line, (low + high) / 2).At;
        Focus(new Vector3(middle.X, t.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(60, Vector2.Distance(low, high) * 1.1f));
    }

    // ---- Drawing ----

    /// <summary>A click with the tool that draws: one more point, or the end of the road when it is on the last one.</summary>
    public void AddRoadPoint(Vector2 at, float reach = 0)
    {
        if (Terrain is not { } t || RoadTool != RoadTool.Draw) return;
        at = Inside(RoadPlace(at, reach), t.World.Heights);
        if (roadDrawing.Count > 0 && Vector2.Distance(roadDrawing[^1], at) < 0.5f) return; // a double click
        roadDrawing.Add(at);
        ShowRoadDrawing();
    }

    private void ShowRoadDrawing()
    {
        int n = roadDrawing.Count;
        RoadText = n switch
        {
            0 => "",
            1 => "1 point",
            _ => string.Create(Inv, $"{n} points, {LengthOf(RoadCurve.Through(roadDrawing)):#,0} m"),
        };
        RoadLineChanged?.Invoke();
    }

    private static float LengthOf(IReadOnlyList<Vector2> line) => line.Zip(line.Skip(1), Vector2.Distance).Sum();

    /// <summary>The points drawn become a road.</summary>
    public bool FinishRoad()
    {
        if (RoadTool != RoadTool.Draw || roadDrawing.Count == 0) return false;
        if (roadDrawing.Count < 2) { RoadText = "It takes two points at least"; return false; }
        AddRoad([.. roadDrawing]);
        return true;
    }

    /// <summary>A new road through points, with what new roads get. It is picked then.</summary>
    public Road? AddRoad(Vector2[] points)
    {
        if (Terrain is null || History is null || points.Length < 2) return null;
        var d = RoadDefaults;
        int type = NewRoadType;
        var added = new Road
        {
            Id = NewRoadId(), Name = UniqueRoadName(RoadTypeOf(type).Name), Type = type, Order = type, Points = points, Smooth = true,
            Fit = d.Fit, Bed = d.Bed, Clear = d.Clear,
        };
        RoadTool = RoadTool.Edit; // drops what was drawn
        var work = RecordRoads("Draw road", [.. RoadList, added]);
        SelectRoad(added.Id);
        Tell(added.Name, work);
        return SelectedRoad;
    }

    // ---- A gentle way ----

    /// <summary>A click with the tool that looks for a way: its start, then its end; later clicks set the end anew.</summary>
    public void SetWayPoint(Vector2 at, float reach = 0)
    {
        if (RoadTool != RoadTool.Way) return;
        SetWayEnd(WayFrom is null, at, reach);
        if (WayTo is null) RoadText = "Now click where the road is to go";
        else FindWay();
    }

    /// <summary>Moves one end of the way; <see cref="FindWay"/> looks again.</summary>
    public void SetWayEnd(bool start, Vector2 at, float reach = 0)
    {
        if (Terrain is not { } t) return;
        at = Inside(RoadPlace(at, reach), t.World.Heights);
        if (start) WayFrom = at;
        else WayTo = at;
        RoadLineChanged?.Invoke();
    }

    /// <summary>Looks for a way between the two ends that is no steeper than new roads may be.</summary>
    public void FindWay()
    {
        wayStop?.Cancel();
        if (Terrain is not { } t || WayFrom is not { } from || WayTo is not { } to) return;
        if (Vector2.Distance(from, to) < 20) { (Way, RoadText) = (null, "The two ends are too close together"); RoadLineChanged?.Invoke(); return; }
        var stop = (wayStop = new CancellationTokenSource()).Token;
        var h = GroundWithoutRoads!;
        float steepest = RoadDefaults.Steepest;
        var world = t.World;

        // Where buildings stand, as squares of 24 m. Taken now, for the objects may change while the search is on its way.
        const float Square = 24;
        var built = new HashSet<(int, int)>();
        var holds = new Dictionary<int, bool>();
        foreach (var o in world.Objects)
        {
            if (o.Deleted) continue;
            var model = world.Models[o.ModelIndex];
            if (holds.TryGetValue(o.ModelIndex, out bool ever) && !ever) continue;
            bool holding = HeightGuard.Holds(model, Footprint.Of(model, o.Transform).Radius);
            if (!holds.ContainsKey(o.ModelIndex)) holds[o.ModelIndex] = holding || model.Category is ObjectCategory.Building or ObjectCategory.Infrastructure or ObjectCategory.Military or ObjectCategory.Road;
            if (holding) built.Add(((int)MathF.Floor(o.Transform.M41 / Square), (int)MathF.Floor(o.Transform.M43 / Square)));
        }
        bool Blocked(Vector2 p)
        {
            // The square a point lies in, and those it is nearer to than half a square.
            int x = (int)MathF.Floor(p.X / Square - 0.5f), z = (int)MathF.Floor(p.Y / Square - 0.5f);
            return built.Contains((x, z)) || built.Contains((x + 1, z)) || built.Contains((x, z + 1)) || built.Contains((x + 1, z + 1));
        }

        RoadText = "Looking for a way…";
        WaySearch = Search();
        async Task Search()
        {
            Vector2[]? found;
            try { found = await Task.Run(() => RoadRoute.Find(h, from, to, steepest, Blocked, stop), stop); }
            catch (OperationCanceledException) { return; }
            if (stop.IsCancellationRequested || Terrain != t) return;
            Way = found;
            if (found is null) RoadText = string.Create(Inv, $"No way found up to {steepest:0.#} %. Allow more, or set the ends elsewhere");
            else
            {
                var straight = RoadBed.Profile(h, [from, to], new BedSettings(), fit: false);
                RoadText = string.Create(Inv, $"Found a way of {LengthOf(RoadCurve.Through(found)):#,0} m; straight on it would be {straight.Length:#,0} m at {straight.GroundSteepest:0} %");
            }
            RoadLineChanged?.Invoke();
        }
    }

    /// <summary>The way found becomes a road.</summary>
    public bool TakeWay()
    {
        if (Way is not { } way) return false;
        AddRoad(way);
        return true;
    }

    // ---- Keys ----

    /// <summary>Delete: the point picked, or the road. While drawing: the last point.</summary>
    public void RoadDelete()
    {
        if (RoadTool == RoadTool.Draw) { RoadBackspace(); return; }
        if (RoadTool != RoadTool.Edit || road is null) return;
        if (SelectedRoadPoint >= 0) RemoveRoadPoint();
        else DeleteRoad(road.Id);
    }

    public void RoadBackspace()
    {
        if (RoadTool == RoadTool.Draw && roadDrawing.Count > 0)
        {
            roadDrawing.RemoveAt(roadDrawing.Count - 1);
            ShowRoadDrawing();
        }
        else if (RoadTool == RoadTool.Way && WayFrom is not null)
        {
            wayStop?.Cancel();
            if (WayTo is not null) WayTo = null;
            else WayFrom = null;
            (Way, RoadText) = (null, "");
            RoadLineChanged?.Invoke();
        }
    }

    public void RoadEnter()
    {
        if (RoadTool == RoadTool.Draw) FinishRoad();
        else if (RoadTool == RoadTool.Way) TakeWay();
        else CommitRoad();
    }

    /// <summary>Escape: drops what is being drawn, then the tool, the point picked, the road picked, and the mode.</summary>
    public void RoadEscape()
    {
        if (roadDrawing.Count > 0 || WayFrom is not null)
        {
            DropDrawing();
            RoadText = "";
            RoadLineChanged?.Invoke();
        }
        else if (RoadTool != RoadTool.Edit) RoadTool = RoadTool.Edit;
        else if (SelectedRoadPoint >= 0) { SelectedRoadPoint = -1; SelectRoad(road?.Id ?? 0); }
        else if (road is not null) SelectRoad(0);
        else Tool = objectsTool;
    }

    // ---- Files ----

    /// <summary>The roads.shp the roads are written to when the terrain is packed; null without a place on the project drive.</summary>
    public string? RoadFile => Terrain is { Drive: { } drive } t ? RoadShapes.FileOf(t.World, drive) : null;

    private enum RoadsWritten { Nothing, Written, Left, Cancelled }

    /// <summary>
    /// Writes the roads that were changed here to roads.shp, when it does not hold them already. A file somebody else wrote is asked
    /// about, and copied first.
    /// </summary>
    private async Task<RoadsWritten> WriteRoadsAsync(LoadedTerrainRoads job, Action<string> say)
    {
        var (world, shape) = job;
        if (!world.RoadsAreOwn) return RoadsWritten.Nothing;
        var (list, frame) = (world.RoadList, world.Mapframe);
        if (await Task.Run(() => RoadShapes.IsSame(shape, list, frame.Easting, frame.Northing)))
        {
            world.RoadsPrint = RoadShapes.Print(shape);
            return RoadsWritten.Nothing;
        }
        if (File.Exists(shape) && !Written.IsOurs(shape))
        {
            var answer = Dialogs is { } d ? await d.ChooseAsync("Roads", $"{shape} was not written by this editor, but perhaps by Terrain Builder.\n\nWrite the roads as they are here over it? The files there are copied first.", "Write the roads", "Leave the file") : false;
            if (answer is null) return RoadsWritten.Cancelled;
            if (answer == false) return RoadsWritten.Left;
        }
        var kept = await Task.Run(() => RoadShapes.Write(shape, list, frame.Easting, frame.Northing, BackupFolder, Settings.BackupsKept));
        foreach (var end in (string[])[".shp", ".shx", ".dbf"]) Written.Note(Path.ChangeExtension(shape, end));
        world.RoadsPrint = RoadShapes.Print(shape);
        say($"Wrote {shape}: {list.Count:N0} roads");
        if (kept is not null) say("The files before are kept in " + kept);
        return RoadsWritten.Written;
    }

    private sealed record LoadedTerrainRoads(World.TerrainWorld World, string Shape);

    /// <summary>What a config.cpp written by hand lacks to have the roads in the game; null when nothing.</summary>
    private string? RoadsLackInConfig(World.TerrainWorld world, string folder)
    {
        var config = Path.Combine(folder, GameFiles.Config);
        if (world.RoadList.Count == 0 || !File.Exists(config) || Written.IsOurs(config) || RoadShapes.NamedIn(config) is { Length: > 0 }) return null;
        return $"newRoadsShape = \"{world.AddonPath!.Trim('\\')}\\data\\roads\\roads.shp\";";
    }

    /// <summary>Before a WRP is exported by itself: the roads go with it. False when that was cancelled.</summary>
    private async Task<bool> AskRoadsAsync()
    {
        if (Terrain is not { } t || !t.World.RoadsAreOwn || RoadFile is not { } shape) return true;
        try { return await WriteRoadsAsync(new(t.World, shape), Info) != RoadsWritten.Cancelled; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error("Could not write the roads: " + e.Message);
            return true;
        }
    }

    public async Task AskImportRoadsAsync()
    {
        if (Terrain is null || Dialogs is not { } d) return;
        if (await d.OpenFileAsync("Import roads", "Shapefile with lines", ["*.shp"]) is not { } path) return;
        bool? replace = false;
        if (RoadList.Count > 0)
            replace = await d.ChooseAsync("Import roads", $"The terrain has {RoadList.Count:N0} roads already.\n\nAdd those of {Path.GetFileName(path)} to them, or put them in their place?", "Replace them", "Add");
        if (replace is not null) await ImportRoadsAsync(path, replace.Value);
    }

    /// <summary>The lines of a shapefile become roads. The ground stays as it is until they are fitted.</summary>
    public async Task<bool> ImportRoadsAsync(string path, bool replace)
    {
        if (Terrain is not { } t || History is null) return false;
        var (world, name) = (t.World, Path.GetFileName(path));
        try
        {
            var frame = world.Mapframe;
            bool Inside(Vector2 p) => p.X >= -1 && p.Y >= -1 && p.X <= world.SizeMeters + 1 && p.Y <= world.SizeMeters + 1;
            var read = await Task.Run(() =>
            {
                // Terrain Builder adds 200,000 to the easting; a file drawn elsewhere may count from the corner.
                var (added, plain) = (RoadShapes.Read(path, frame.Easting, frame.Northing), RoadShapes.Read(path, 0, 0));
                int Count(RoadNetwork n) => n.Roads.Count(r => r.Points.Any(Inside));
                return Count(added) >= Count(plain) ? added : plain;
            });
            if (Terrain != t) return false;
            var lines = read.Roads.Where(r => r.Points.Length > 1 && r.Points.Any(Inside)).ToList();
            if (read.Roads.Count > lines.Count) Warn($"{read.Roads.Count - lines.Count:N0} lines of {name} lie outside the terrain and were left out.");
            if (lines.Count == 0) { Warn($"{name} holds no roads on this terrain."); return false; }
            CommitRoad();
            int id = NewRoadId();
            var made = lines.Select(r => new Road { Id = id++, Name = r.Name, Type = r.Type, Order = r.Order, Points = r.Points }).ToList();
            var unknown = made.Select(r => r.Type).Distinct().Where(k => !RoadTypes.ContainsKey(k)).ToList();
            Dictionary<int, RoadType>? types = null;
            if (unknown.Any(read.Library.ContainsKey) && RoadTypesProblem() is null)
            {
                types = new(RoadTypes);
                foreach (int k in unknown) if (read.Library.TryGetValue(k, out var kind)) types[k] = kind;
            }
            RecordRoads($"Import {made.Count:N0} roads", replace ? made : [.. RoadList, .. made], types);
            var strange = unknown.Where(k => !RoadTypes.ContainsKey(k)).Order().ToList();
            if (strange.Count > 0) Warn($"This terrain has no road type {string.Join(", ", strange)}: roadslib.cfg does not name it.");
            Info($"Imported {made.Count:N0} roads from {name}. The ground below them is as it was.");
            return true;
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            Error($"Could not read {name}: {e.Message}");
            return false;
        }
    }

    public async Task AskExportRoadsAsync()
    {
        if (Terrain is not { } t || Dialogs is not { } d) return;
        if (RoadList.Count == 0) { Warn("There are no roads to export."); return; }
        var folder = Path.GetDirectoryName(ProjectPath ?? DefaultProjectFile(t.World.Name))!;
        if (await d.SaveFileAsync("Export roads", Path.Combine(folder, "roads.shp"), "Shapefile", "*.shp") is { } path) await ExportRoadsAsync(path);
    }

    public async Task<bool> ExportRoadsAsync(string path)
    {
        if (Terrain is not { } t) return false;
        FinishPending();
        var (list, frame) = (RoadList, t.World.Mapframe);
        try
        {
            await Task.Run(() => RoadShapes.Write(path, list, frame.Easting, frame.Northing, BackupFolder, Settings.BackupsKept));
            Info($"Exported {list.Count:N0} roads to {path}.");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error($"Could not export the roads: {e.Message}");
            return false;
        }
    }
}
