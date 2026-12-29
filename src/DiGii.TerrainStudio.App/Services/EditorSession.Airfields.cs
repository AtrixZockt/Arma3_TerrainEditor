using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the left mouse button does with the airfields tool.</summary>
public enum AirfieldMode
{
    /// <summary>Picks airfields, moves the ends of a runway and the points of its taxiways.</summary>
    Edit,
    /// <summary>Draws a new runway from one end to the other.</summary>
    Draw,
    /// <summary>Draws the way after landing anew, point after point.</summary>
    TaxiOff,
    /// <summary>The same for the way before take-off.</summary>
    TaxiIn,
}

public enum AirfieldPart { None, Start, End, Runway, TaxiOff, TaxiIn }

/// <summary>What of an airfield is under the mouse or held.</summary>
/// <param name="Index">Of a taxiway: its point, or with <paramref name="IsLine"/> the one before that place.</param>
public readonly record struct AirfieldSpot(AirfieldPart Part, int Index = 0, bool IsLine = false)
{
    public static readonly AirfieldSpot None = new(AirfieldPart.None);
    public bool IsTaxiway => Part is AirfieldPart.TaxiOff or AirfieldPart.TaxiIn;
}

/// <summary>
/// Airfields: which one is worked on, drawing and changing it, and what is good and bad about it. As with place names a copy is changed,
/// and goes into the terrain as one undo step.
/// </summary>
public sealed partial class EditorSession
{
    private const float ShortestRunway = 100, LongestRunway = 6000;

    private Airfield? airfield;
    private string? airfieldStep; // changes not in the terrain yet, and what their undo step is called
    private Airfield? airfieldDragged; // as it was when the drag began
    private DispatcherTimer? airfieldTimer, airfieldLookTimer;
    private readonly List<Vector2> taxiDrawing = [];

    public bool IsAirfields => Tool == EditTool.Airfields;

    [ObservableProperty] private AirfieldMode airfieldMode;

    /// <summary>The airfields, the main one first, with what was changed just now.</summary>
    public IReadOnlyList<Airfield> AirfieldList
    {
        get
        {
            var all = Terrain?.World.Airfields ?? [];
            return airfield is null || airfieldStep is null ? all : [.. all.Select(f => f.Id == airfield.Id ? airfield : f)];
        }
    }

    /// <summary>The airfield worked on; null when none is picked.</summary>
    public Airfield? SelectedAirfield => airfield;

    /// <summary>The taxiway point picked last.</summary>
    public AirfieldSpot AirfieldPoint { get; private set; }

    /// <summary>The runway being drawn; null while none is.</summary>
    public (Vector2 From, Vector2 To)? RunwayDrawing { get; private set; }

    /// <summary>The points of the taxiway being drawn.</summary>
    public IReadOnlyList<Vector2> TaxiDrawing => taxiDrawing;

    /// <summary>What is good and what is not about <see cref="SelectedAirfield"/>.</summary>
    public AirfieldReport? AirfieldReport { get; private set; }

    /// <summary>The ground before, along and behind its runway.</summary>
    public FlightProfile? FlightProfile { get; private set; }

    /// <summary>What levelling it did; null while it was not levelled.</summary>
    public EarthMoved? AirfieldEarth { get; private set; }

    /// <summary>The airfields, the one picked or what is drawn changed.</summary>
    public event Action? AirfieldsChanged;

    /// <summary><see cref="AirfieldReport"/> and <see cref="FlightProfile"/> are new.</summary>
    public event Action? AirfieldLooked;

    /// <summary>Its config.cpp was written by hand: the airfields are read from it, and changes have to be copied into it.</summary>
    public bool AirfieldsAreInOwnConfig { get; private set; }

    private bool HasAirfieldChanges => airfieldStep is not null;

    public bool FlightPaths
    {
        get => Settings.FlightPaths;
        set { if (Settings.FlightPaths == value) return; Settings.FlightPaths = value; Settings.Save(); OnPropertyChanged(); AirfieldsChanged?.Invoke(); }
    }

    public bool Taxiways
    {
        get => Settings.Taxiways;
        set { if (Settings.Taxiways == value) return; Settings.Taxiways = value; Settings.Save(); OnPropertyChanged(); AirfieldsChanged?.Invoke(); }
    }

    /// <summary>What the status bar says with the tool.</summary>
    private string AirfieldText => AirfieldMode switch
    {
        AirfieldMode.Draw => RunwayDrawing is { } d ? Tr($"Runway: {Vector2.Distance(d.From, d.To):0} m, {Airfield.HeadingOf(d.To - d.From):0}°") : Tr("Drawing a runway"),
        AirfieldMode.TaxiOff or AirfieldMode.TaxiIn => Tr("Drawing a taxiway"),
        _ when airfield is null || AirfieldReport is null => AirfieldList.Count == 1 ? Tr("1 airfield") : Tr($"{AirfieldList.Count} airfields"),
        _ => AirfieldReport.Warnings switch { 0 => Tr($"{airfield.Name}: all good"), 1 => Tr($"{airfield.Name}: 1 warning"), var n => Tr($"{airfield.Name}: {n} warnings") },
    };

    partial void OnAirfieldModeChanged(AirfieldMode value)
    {
        CommitAirfield();
        taxiDrawing.Clear();
        RunwayDrawing = null;
        AirfieldPoint = AirfieldSpot.None;
        if (value == AirfieldMode.Draw) airfield = null;
        LookAtAirfield();
        RaiseAirfields();
    }

    private void RaiseAirfields()
    {
        AirfieldsChanged?.Invoke();
        RaiseAirfieldText();
    }

    private void RaiseAirfieldText()
    {
        if (!IsAirfields) return;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIsWarning));
        OnPropertyChanged(nameof(StatusIsError));
    }

    private void EnterAirfields()
    {
        _ = SyncAirfieldsAsync();
        // The panel lists the airfields there are; without any the first can be drawn at once.
        if (AirfieldList.Count == 0) AirfieldMode = AirfieldMode.Draw;
        LookAtAirfield();
        RaiseAirfields();
    }

    private void LeaveAirfields()
    {
        CommitAirfield();
        airfieldLookTimer?.Stop();
        AirfieldMode = AirfieldMode.Edit;
        AirfieldPoint = AirfieldSpot.None;
        if (airfield is null) return;
        airfield = null;
        RaiseAirfields();
    }

    private void ForgetAirfields()
    {
        airfieldTimer?.Stop();
        airfieldLookTimer?.Stop();
        taxiDrawing.Clear();
        (airfield, airfieldStep, airfieldDragged, RunwayDrawing, AirfieldPoint) = (null, null, null, null, AirfieldSpot.None);
        (AirfieldReport, FlightProfile, AirfieldEarth, AirfieldsAreInOwnConfig) = (null, null, null, false);
        AirfieldMode = AirfieldMode.Edit;
        RaiseAirfields();
        if (IsAirfields && Terrain is not null) EnterAirfields();
    }

    /// <summary>
    /// Looks who writes the config, and takes over what somebody changed in it since it was last read: the lines copied for it, for
    /// example. What was changed here stays.
    /// </summary>
    public async Task SyncAirfieldsAsync()
    {
        if (Terrain is not { } t) return;
        var config = NamesConfig;
        var (own, theirs) = await Task.Run(() =>
        {
            IReadOnlyList<Airfield>? read = null;
            try { if (t.Drive is { } drive) read = AirfieldConfig.Find(t.World, drive); }
            catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException or ArgumentException) { } // said when the terrain was opened
            try { return (config is not null && (File.Exists(config) ? !Written.IsOurs(config) : File.Exists(config + ".ignore")), read); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (true, read); } // in use: better not written
        });
        if (Terrain != t || History is null) return;
        if (theirs is not null && !AirfieldConfig.SayTheSame(t.World.FileAirfields ?? [], theirs))
        {
            CommitAirfield();
            var made = AirfieldConfig.Merge(t.World.FileAirfields ?? [], t.World.Airfields, theirs, out bool both);
            t.World.FileAirfields = theirs;
            if (!ReferenceEquals(made, t.World.Airfields))
            {
                History.Do(new ChangeAirfields(Tr("Take over airfields from the config"), t.World.Airfields, made));
                Info(Tr("Took over airfields that were changed in the terrain's config."));
            }
            if (both) Warn(Tr("The airfields were changed here and in the terrain's config too, kept as they are here"));
        }
        AirfieldsAreInOwnConfig = own;
        AirfieldsChanged?.Invoke();
    }

    private void AirfieldsChangedBy(ObjectChange change)
    {
        if (change.Airfields)
        {
            var was = airfield;
            airfield = was is null ? null : Terrain?.World.Airfields.FirstOrDefault(f => f.Id == was.Id);
            // The point picked stays picked, so that Del after moving it takes the point and not the airfield.
            if (airfield is null || was is null || airfield.TaxiOff.Count != was.TaxiOff.Count || airfield.TaxiIn.Count != was.TaxiIn.Count) AirfieldPoint = AirfieldSpot.None;
        }
        if (IsAirfields && (change.Airfields || change.Ground is not null)) LookAtAirfield();
        else if (IsAirfields && change.Objects.Count > 0) LookSoon();
        if (change.Airfields) RaiseAirfields();
    }

    // ---- What is good and what is not ----

    /// <summary>Looks at the airfield again shortly: while its runway is dragged that need not happen with every movement.</summary>
    private void LookSoon()
    {
        airfieldLookTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(90), DispatcherPriority.Background, (_, _) => LookAtAirfield()) { IsEnabled = false };
        if (!airfieldLookTimer.IsEnabled) airfieldLookTimer.Start();
    }

    private void LookAtAirfield()
    {
        airfieldLookTimer?.Stop();
        if (airfield is not { } f || Terrain is not { } t) (AirfieldReport, FlightProfile, AirfieldEarth) = (null, null, null);
        else
        {
            AirfieldReport = AirfieldCheck.Look(t.World, Index, f);
            // A kilometre before and behind it, or as far as what is in the way.
            const float Usual = 1000;
            var (a, b) = (AirfieldReport.WayIn.Along, AirfieldReport.WayInIsTight ? 150f : 0);
            FlightProfile = AirfieldCheck.Profile(t.World, Index, f, b > 0 ? MathF.Max(Usual, b - a) : Usual, b > 0 ? MathF.Max(Usual, a + b - f.Length) : Usual);
            AirfieldEarth = AirfieldGround.Moved(t.World, f);
        }
        AirfieldLooked?.Invoke();
        RaiseAirfieldText();
    }

    // ---- Picking ----

    /// <summary>Works on another airfield; 0 = on none.</summary>
    public void SelectAirfield(int id)
    {
        if ((airfield?.Id ?? 0) == id) return;
        CommitAirfield();
        AirfieldMode = AirfieldMode.Edit;
        AirfieldPoint = AirfieldSpot.None;
        airfield = id == 0 ? null : AirfieldList.FirstOrDefault(f => f.Id == id);
        LookAtAirfield();
        RaiseAirfields();
    }

    public void PickAirfieldPoint(AirfieldSpot spot)
    {
        if (AirfieldPoint == spot) return;
        AirfieldPoint = spot;
        AirfieldsChanged?.Invoke();
    }

    // ---- Changing ----

    /// <summary>
    /// Changes the airfield worked on. It goes into the terrain after a short pause. Taxiways nobody touched are suggested anew when
    /// the runway or the directions change, others stay as they lie to the runway.
    /// </summary>
    public void ChangeAirfield(Func<Airfield, Airfield> change, string step)
    {
        if (airfield is not { } was || History is null || Terrain is null) return;
        var now = change(was);
        now = now with
        {
            Length = Math.Clamp(now.Length, ShortestRunway, LongestRunway), Width = Math.Clamp(now.Width, 5, 200), Heading = (now.Heading % 360 + 360) % 360,
            Glide = Math.Clamp(now.Glide, 0.03f, 0.2f), Touch = Math.Clamp(now.Touch, 0, Math.Clamp(now.Length, ShortestRunway, LongestRunway) / 2), TurnRadius = Math.Clamp(now.TurnRadius, 2, 100), Border = Math.Clamp(now.Border, 0, 300),
        };
        if (now == was) return;
        bool runway = (was.X, was.Z, was.Heading, was.Length, was.Width) != (now.X, now.Z, now.Heading, now.Length, now.Width);
        bool ways = !ReferenceEquals(was.TaxiOff, now.TaxiOff) || !ReferenceEquals(was.TaxiIn, now.TaxiIn);
        if (!ways && !now.OwnTaxiways && (runway || (was.LandsBack, was.LeavesBack, was.TurnRadius, was.Touch) != (now.LandsBack, now.LeavesBack, now.TurnRadius, now.Touch))) now = now.WithSuggestedTaxiways();
        else if (!ways && runway) now = now.WithTaxiwaysOf(was);
        if (airfieldStep is not null && airfieldStep != step) CommitAirfield(); // another kind of change is a step of its own
        airfield = now;
        bool first = airfieldStep is null;
        airfieldStep = step;
        if (first) RaiseHistoryState();
        airfieldTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => { if (airfieldDragged is null && !IsTypingAirfield) CommitAirfield(); }) { IsEnabled = false };
        airfieldTimer.Stop();
        airfieldTimer.Start();
        LookSoon();
        RaiseAirfields();
    }

    /// <summary>Its name is being typed: it waits until that is done.</summary>
    public bool IsTypingAirfield { get; set; }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitAirfield()
    {
        airfieldTimer?.Stop();
        if (airfieldStep is not { } step) return;
        airfieldStep = null;
        if (airfield is not { } f || Terrain is not { } t || History is null) return;
        var before = t.World.Airfields.FirstOrDefault(o => o.Id == f.Id);
        airfield = f = f with { Name = f.Name.Trim().Length > 0 ? f.Name.Trim() : before?.Name ?? NameForAirfield() };
        if (before == f) { RaiseHistoryState(); RaiseAirfields(); return; }
        History.Do(ChangeAirfields.Set(Tr($"{step} {f.Name}||airfield"), t.World, f));
    }

    /// <summary>The place in that direction which is a whole number of metres away.</summary>
    private static Vector2 WholeMetres(Vector2 from, Vector2 to)
    {
        float far = Vector2.Distance(from, to);
        return far < 1 ? to : from + (to - from) * (MathF.Round(far) / far);
    }

    private string NameForAirfield()
    {
        var used = AirfieldList.Select(f => f.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!used.Contains(Tr("Airfield"))) return Tr("Airfield");
        int n = 2;
        while (used.Contains(Tr("Airfield ") + n)) n++;
        return Tr("Airfield ") + n;
    }

    /// <summary>A new runway between two places on the map. The directions with the most room and the taxiways are suggested.</summary>
    public void AddAirfield(Vector2 from, Vector2 to)
    {
        if (Terrain is not { } t || History is null || Vector2.Distance(from, to) < ShortestRunway) return;
        CommitAirfield();
        to = WholeMetres(from, to);
        float length = Vector2.Distance(from, to);
        // The first end is the western one, as when it is read from a config.
        if (to.X < from.X - 0.01f || Math.Abs(to.X - from.X) <= 0.01f && to.Y < from.Y) (from, to) = (to, from);
        var made = new Airfield { Id = t.World.Airfields.Select(f => f.Id).DefaultIfEmpty(0).Max() + 1, Name = NameForAirfield(), Width = length < 1000 ? 30 : 40, Touch = MathF.Round(Math.Min(90, length / 8)) }.Between(from, to);
        made = AirfieldCheck.Suggest(t.World, Index, made);
        History.Do(ChangeAirfields.Set(Tr("Add ") + made.Name, t.World, made));
        AirfieldMode = AirfieldMode.Edit;
        SelectAirfield(made.Id);
    }

    public void DeleteAirfield(int id)
    {
        CommitAirfield();
        if (Terrain is not { } t || History is null || t.World.Airfields.FirstOrDefault(f => f.Id == id) is not { } gone) return;
        History.Do(ChangeAirfields.Remove(Tr($"Delete {gone.Name}||airfield"), t.World, id));
    }

    /// <summary>Del: the taxiway point picked, else the airfield.</summary>
    public void AirfieldDelete()
    {
        if (AirfieldMode != AirfieldMode.Edit || airfield is not { } f) return;
        if (!AirfieldPoint.IsTaxiway || AirfieldPoint.IsLine) { DeleteAirfield(f.Id); return; }
        var (part, k) = (AirfieldPoint.Part, AirfieldPoint.Index);
        var way = part == AirfieldPart.TaxiOff ? f.TaxiOff : f.TaxiIn;
        AirfieldPoint = AirfieldSpot.None;
        if (way.Count <= 2 || k >= way.Count) return;
        ChangeAirfield(a => WithWay(a, part, [.. way.Where((_, i) => i != k)]), Tr("Change taxiway of"));
        CommitAirfield();
    }

    /// <summary>The first of the list is the terrain's main airfield, which scripts call 0.</summary>
    public void MakeMainAirfield(int id)
    {
        CommitAirfield();
        if (Terrain is not { } t || History is null || t.World.Airfields.Count < 2 || t.World.Airfields[0].Id == id) return;
        if (t.World.Airfields.FirstOrDefault(f => f.Id == id) is { } f) History.Do(ChangeAirfields.MakeMain(Tr($"Main airfield: {f.Name}"), t.World, id));
    }

    /// <summary>Taxiways as the game's airports have them. Asked for again they go to the other side of the runway.</summary>
    public void SuggestTaxiways()
    {
        if (airfield is not { } f || Terrain is not { } t) return;
        ChangeAirfield(_ => f.OwnTaxiways || f.TaxiOff.Count == 0 ? AirfieldCheck.SuggestTaxiways(t.World, Index, f) : (f with { TaxiRight = !f.TaxiRight }).WithSuggestedTaxiways(), Tr("Suggest taxiways of"));
        CommitAirfield();
    }

    private static Airfield WithWay(Airfield f, AirfieldPart part, IReadOnlyList<Vector2> way) => part == AirfieldPart.TaxiOff ? f with { TaxiOff = way, OwnTaxiways = true } : f with { TaxiIn = way, OwnTaxiways = true };

    // ---- The ground and what stands on it ----

    /// <summary>Levels the ground under the runway, in a height layer of its own.</summary>
    public void LevelAirfield()
    {
        CommitAirfield();
        if (airfield is not { } f || Terrain is not { } t || History is null) return;
        if (t.World.HeightLayers.FirstOrDefault(l => l.Id == f.GroundLayer) is { Locked: true } locked) { Warn(Tr($"Height layer {locked.Name} is locked.")); return; }
        EarthMoved moved = default;
        Record(Tr($"Level {f.Name}||airfield"), steps =>
        {
            var (edit, now, by) = AirfieldGround.Level(t.World, f, Tr($"Ground of {f.Name}"), Sculpt.ObjectsFollow);
            moved = by;
            steps.Do(edit);
            if (now != f) steps.Do(ChangeAirfields.Set("", t.World, now));
        });
        Info(Tr($"Levelled {f.Name}: {EarthText(moved)}"));
    }

    /// <summary>"11.9 ha, up to 3.9 m cut, 4.7 m filled"</summary>
    public static string EarthText(EarthMoved m) => Tr($"{(m.Area / 10000).ToString("0.0", Inv)} ha, up to {m.Cut.ToString("0.0", Inv)} m cut, {m.Fill.ToString("0.0", Inv)} m filled");

    /// <summary>Takes the plants and stones off the runway and the taxiways. What was built there stays.</summary>
    public void ClearAirfield()
    {
        CommitAirfield();
        LookAtAirfield();
        if (airfield is not { } f || Terrain is not { } t || History is null || AirfieldReport is not { ToClear: { Count: > 0 } all }) return;
        var free = all.Where(k => t.World.Objects[k].Layer is var l && ((uint)l >= (uint)t.World.Layers.Count || !t.World.Layers[l].Locked)).ToArray();
        if (free.Length > 0) Record(Tr($"Clear {f.Name}||airfield"), steps => steps.Do(KeepingFree(new DeleteObjects(free), free)));
        int stay = all.Count - free.Length;
        if (stay > 0) Warn(Tr($"{stay:N0} plants and stones on {f.Name} are in locked layers and stay."));
        if (free.Length > 0) Info(Tr($"Cleared {free.Length:N0} plants and stones on {f.Name}."));
        // The report counts what is left, whoever listens first.
        LookAtAirfield();
        AirfieldsChanged?.Invoke();
    }

    // ---- Drawing ----

    public void DrawRunwayTo(Vector2 from, Vector2 to)
    {
        RunwayDrawing = (from, to);
        RaiseAirfields();
    }

    /// <summary>The mouse was let go: a runway if it is long enough to be meant as one.</summary>
    public void EndRunway(bool cancel)
    {
        if (RunwayDrawing is not { } d) return;
        RunwayDrawing = null;
        if (!cancel && Vector2.Distance(d.From, d.To) >= ShortestRunway) AddAirfield(d.From, d.To);
        else
        {
            if (!cancel && Vector2.Distance(d.From, d.To) > 20) Warn(Tr($"A runway needs {ShortestRunway:0} m at least."));
            RaiseAirfields();
        }
    }

    public void AddTaxiPoint(Vector2 at)
    {
        if (AirfieldMode is not (AirfieldMode.TaxiOff or AirfieldMode.TaxiIn)) return;
        if (taxiDrawing.Count > 0 && Vector2.Distance(taxiDrawing[^1], at) < 1) return;
        taxiDrawing.Add(at);
        RaiseAirfields();
    }

    public void TaxiBackspace()
    {
        if (taxiDrawing.Count == 0) return;
        taxiDrawing.RemoveAt(taxiDrawing.Count - 1);
        RaiseAirfields();
    }

    /// <summary>Takes the taxiway drawn, with turns at its corners. The way before take-off begins where the one after landing ends, if both nearly meet.</summary>
    public void FinishTaxiway()
    {
        if (AirfieldMode is not (AirfieldMode.TaxiOff or AirfieldMode.TaxiIn) || airfield is not { } f) return;
        if (taxiDrawing.Count < 2) { AirfieldMode = AirfieldMode.Edit; return; }
        var way = taxiDrawing.ToList();
        bool off = AirfieldMode == AirfieldMode.TaxiOff;
        // Planes keep to the middle line of the runway.
        for (int i = 0; i < way.Count; i++) if (f.Local(way[i]) is var q && q.X >= 0 && q.X <= f.Length && MathF.Abs(q.Y) <= f.Width / 2 + 5) way[i] = f.At(q.X);
        if (!off && f.TaxiOff.Count > 0 && Vector2.Distance(way[0], f.TaxiOff[^1]) < 25) way[0] = f.TaxiOff[^1];
        if (off && f.TaxiIn.Count > 0 && Vector2.Distance(way[^1], f.TaxiIn[0]) < 25) way[^1] = f.TaxiIn[0];
        var made = Airfield.Rounded(way, f.TurnRadius);
        AirfieldMode = AirfieldMode.Edit;
        ChangeAirfield(a => WithWay(a, off ? AirfieldPart.TaxiOff : AirfieldPart.TaxiIn, made), Tr("Draw taxiway of"));
        CommitAirfield();
    }

    // ---- Dragging ----

    public void BeginAirfieldDrag()
    {
        CommitAirfield();
        airfieldDragged = airfield;
    }

    /// <summary>Moves what is held to a place on the map.</summary>
    /// <param name="by">How far the mouse went since the drag began, for the runway as a whole.</param>
    public void DragAirfield(AirfieldSpot spot, Vector2 to, Vector2 by)
    {
        if (airfieldDragged is not { } was) return;
        switch (spot.Part)
        {
            case AirfieldPart.Start: ChangeAirfield(a => a.Between(WholeMetres(was.End, to), was.End), Tr("Change runway of")); break;
            case AirfieldPart.End: ChangeAirfield(a => a.Between(was.Start, WholeMetres(was.Start, to)), Tr("Change runway of")); break;
            case AirfieldPart.Runway: ChangeAirfield(_ => was.MovedBy(by), Tr("Move")); break;
            case AirfieldPart.TaxiOff or AirfieldPart.TaxiIn:
                ChangeAirfield(a =>
                {
                    bool off = spot.Part == AirfieldPart.TaxiOff;
                    var way = (off ? a.TaxiOff : a.TaxiIn).ToArray();
                    if (spot.Index >= way.Length) return a;
                    // Both ways meet at the parking place: it moves for both.
                    bool shared = a.TaxiOff.Count > 0 && a.TaxiIn.Count > 0 && Vector2.Distance(a.TaxiOff[^1], a.TaxiIn[0]) < 0.5f && spot.Index == (off ? way.Length - 1 : 0);
                    way[spot.Index] = to;
                    a = WithWay(a, spot.Part, way);
                    if (!shared) return a;
                    var other = (off ? a.TaxiIn : a.TaxiOff).ToArray();
                    other[off ? 0 : ^1] = to;
                    return WithWay(a, off ? AirfieldPart.TaxiIn : AirfieldPart.TaxiOff, other);
                }, Tr("Change taxiway of"));
                break;
        }
    }

    /// <summary>A click on a taxiway: another point there, held from now on.</summary>
    public AirfieldSpot InsertTaxiPoint(AirfieldSpot line, Vector2 at)
    {
        if (airfield is not { } f || !line.IsTaxiway) return AirfieldSpot.None;
        var way = (line.Part == AirfieldPart.TaxiOff ? f.TaxiOff : f.TaxiIn).ToList();
        if (line.Index + 1 > way.Count) return AirfieldSpot.None;
        way.Insert(line.Index + 1, at);
        ChangeAirfield(a => WithWay(a, line.Part, way), Tr("Change taxiway of"));
        var spot = new AirfieldSpot(line.Part, line.Index + 1);
        PickAirfieldPoint(spot);
        return spot;
    }

    public void EndAirfieldDrag(bool cancel)
    {
        if (airfieldDragged is not { } was) return;
        airfieldDragged = null;
        if (cancel && airfieldStep is not null)
        {
            airfieldTimer?.Stop();
            (airfield, airfieldStep) = (was, null);
            RaiseHistoryState();
            RaiseAirfields();
        }
        else CommitAirfield();
        LookAtAirfield();
    }

    // ---- Around the tool ----

    /// <summary>Escape: from drawing to picking, then nothing picked, then the tool is put down.</summary>
    public void AirfieldEscape()
    {
        if (taxiDrawing.Count > 0) { taxiDrawing.Clear(); RaiseAirfields(); }
        else if (AirfieldMode == AirfieldMode.Draw && AirfieldList.Count == 0) Tool = EditTool.Select;
        else if (AirfieldMode != AirfieldMode.Edit) AirfieldMode = AirfieldMode.Edit;
        else if (AirfieldPoint != AirfieldSpot.None) PickAirfieldPoint(AirfieldSpot.None);
        else if (airfield is not null) SelectAirfield(0);
        else Tool = EditTool.Select;
    }

    public void FocusAirfield()
    {
        if (airfield is not { } f || Terrain is not { World.Heights: { } h }) return;
        Focus(new(f.Middle.X, h.SurfaceHeight(f.Middle.X, f.Middle.Y), f.Middle.Y), Math.Clamp(f.Length * 1.1f, 300, 4000));
    }

    public void ShowAirfieldInScene()
    {
        if (airfield is not { } f || Terrain is not { World.Heights: { } h }) return;
        Shared.LookAtInScene(new(f.Middle.X, h.SurfaceHeight(f.Middle.X, f.Middle.Y), f.Middle.Y));
    }

    /// <summary>The airfields as a config has them, to paste into one the editor does not write.</summary>
    public string AirfieldLines() => AirfieldConfig.Text(AirfieldList, "");

    /// <summary>The config does not have the airfields as they are here.</summary>
    public bool AirfieldsDifferFromConfig => Terrain is { } t && !AirfieldConfig.SayTheSame(t.World.FileAirfields ?? [], AirfieldList);

    public async Task CopyAirfieldLinesAsync()
    {
        CommitAirfield();
        if (Dialogs is null) return;
        await Dialogs.CopyTextAsync((Tr("// Into the class of the terrain in CfgWorlds, in place of the lines with the same names:") + "\n" + AirfieldLines()).ReplaceLineEndings("\r\n"));
        Info(AirfieldList.Count == 1 ? Tr("Copied the lines of 1 airfield.") : Tr($"Copied the lines of {AirfieldList.Count} airfields."));
    }
}
