using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the left mouse button does with the place names tool.</summary>
public enum NameMode
{
    /// <summary>Picks names and moves them.</summary>
    Edit,
    /// <summary>Sets a new name where it is clicked.</summary>
    Add,
}

/// <summary>Who writes the file the names are in.</summary>
public enum NamesOwner
{
    /// <summary>There is none yet, and no folder for it.</summary>
    Nobody,
    /// <summary>The editor, with the other files for the game, whenever the terrain is packed.</summary>
    Editor,
    /// <summary>Somebody wrote it by hand: the editor changes it only when asked to, and only the names that changed.</summary>
    User,
}

public enum NamesWritten { Nothing, Written, Left, Cancelled, Failed }

/// <summary>
/// Place names. The panel and the scene change a copy of the name; once a change is finished it goes into the terrain as one undo step.
/// </summary>
public sealed partial class EditorSession
{
    public static string NewPlaceName { get; } = Tr("New name");

    private PlaceName? place;
    private string? placeStep; // changes not in the terrain yet, and what their undo step is called
    private PlaceName? placeDragged; // as it was when the drag began
    private DispatcherTimer? placeTimer;
    private IReadOnlyList<Summit>? summits;
    private bool findingSummits, summitsStale;

    public bool IsNames => Tool == EditTool.Names;

    [ObservableProperty] private NameMode nameMode;

    /// <summary>The names, with what was changed just now.</summary>
    public IReadOnlyList<PlaceName> PlaceList
    {
        get
        {
            var all = Terrain?.World.Places ?? [];
            if (place is null || placeStep is null) return all;
            return all.Any(p => p.Id == place.Id) ? all.Select(p => p.Id == place.Id ? place : p).ToList() : [.. all, place];
        }
    }

    /// <summary>The name worked on; null when none is picked.</summary>
    public PlaceName? SelectedPlace => place;

    /// <summary>The summit picked that has no name yet. Giving it one makes it a place.</summary>
    public Summit? SelectedSummit { get; private set; }

    /// <summary>The kind the next name gets; of a summit that is picked, the one it gets with its name.</summary>
    public string NextPlaceKind { get; private set; } = "NameLocal";
    private string summitKind = Tr("Hill");

    /// <summary>What the kind buttons show.</summary>
    public string PlaceKindInUse => place?.Type ?? (SelectedSummit is not null ? summitKind : NextPlaceKind);

    /// <summary>Clear summits that no name stands near.</summary>
    public IReadOnlyList<Summit> FreeSummits { get; private set; } = [];

    public NamesOwner NamesOwner { get; private set; }

    /// <summary>The file the names are in: names.hpp, unless somebody wrote them into the config itself.</summary>
    public string NamesFile { get; private set; } = GameFiles.Names;

    /// <summary>The names, the one picked or the summits changed.</summary>
    public event Action? PlacesChanged;

    /// <summary>The name picked wants to be typed: its field takes the keyboard.</summary>
    public event Action? PlaceNameWanted;

    private bool HasPlaceChanges => placeStep is not null;

    public bool NameAreas
    {
        get => Settings.NameAreas;
        set
        {
            if (Settings.NameAreas == value) return;
            Settings.NameAreas = value;
            Settings.Save();
            OnPropertyChanged();
            PlacesChanged?.Invoke();
        }
    }

    public bool NameSummits
    {
        get => Settings.NameSummits;
        set
        {
            if (Settings.NameSummits == value) return;
            Settings.NameSummits = value;
            Settings.Save();
            if (!value) SelectedSummit = null;
            OnPropertyChanged();
            FindSummits();
            RaisePlaces();
        }
    }

    /// <summary>What the status bar says with the tool.</summary>
    private string NamesText
    {
        get
        {
            int n = PlaceList.Count, free = NameSummits ? FreeSummits.Count : 0;
            return $"{n.ToString("N0", Inv)} {(n == 1 ? Tr("name") : Tr("names"))}" + (free > 0 ? Tr($", {free} {(free == 1 ? Tr("summit") : Tr("summits"))} without one") : "");
        }
    }

    partial void OnNameModeChanged(NameMode value)
    {
        CommitPlace();
        if (value == NameMode.Add) (place, SelectedSummit) = (null, null);
        RaisePlaces();
    }

    private void RaisePlaces()
    {
        FreeSummits = NameSummits && summits is not null ? Summits.Unnamed(summits, PlaceList) : [];
        PlacesChanged?.Invoke();
        if (!IsNames) return;
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusIsWarning));
        OnPropertyChanged(nameof(StatusIsError));
    }

    private void EnterNames()
    {
        FindSummits();
        RaisePlaces();
        _ = SyncNamesAsync();
    }

    private void LeaveNames()
    {
        CommitPlace();
        NameMode = NameMode.Edit;
        if (place is null && SelectedSummit is null) return;
        (place, SelectedSummit) = (null, null);
        RaisePlaces();
    }

    private void ForgetNames()
    {
        placeTimer?.Stop();
        (place, placeStep, placeDragged, SelectedSummit) = (null, null, null, null);
        (summits, summitsStale) = (null, false);
        NamesOwner = NamesOwner.Nobody;
        NameMode = NameMode.Edit;
        RaisePlaces();
        if (IsNames && Terrain is not null) EnterNames();
    }

    // ---- Picking ----

    /// <summary>Works on another name; 0 = on none.</summary>
    public void SelectPlace(int id)
    {
        if ((place?.Id ?? 0) == id && SelectedSummit is null) return;
        CommitPlace();
        SelectedSummit = null;
        place = id == 0 ? null : PlaceList.FirstOrDefault(p => p.Id == id);
        if (place is not null) NameMode = NameMode.Edit;
        RaisePlaces();
    }

    public void SelectSummit(Summit summit)
    {
        CommitPlace();
        NameMode = NameMode.Edit;
        place = null;
        SelectedSummit = summit;
        summitKind = Tr("Hill");
        RaisePlaces();
    }

    private void PlacesChangedBy(ObjectChange change)
    {
        if (change.Places)
        {
            place = place is null ? null : Terrain?.World.Places.FirstOrDefault(p => p.Id == place.Id);
            RaisePlaces();
        }
        if (change.Ground is null) return;
        summitsStale = true;
        FindSummits();
    }

    // ---- Changing ----

    /// <summary>Changes the name worked on. It goes into the terrain after a short pause, so typing a word is one undo step.</summary>
    public void ChangePlace(Func<PlaceName, PlaceName> change, string step)
    {
        if (place is null || History is null || Terrain is not { } t) return;
        var changed = change(place);
        float size = t.World.SizeMeters;
        changed = changed with
        {
            X = Math.Clamp(changed.X, 0, size), Z = Math.Clamp(changed.Z, 0, size),
            RadiusA = Math.Clamp(changed.RadiusA, 1, 20000), RadiusB = Math.Clamp(changed.RadiusB, 1, 20000), Angle = (changed.Angle % 360 + 360) % 360,
        };
        if (changed == place) return;
        if (placeStep is not null && placeStep != step) CommitPlace(); // another kind of change is a step of its own
        // As long as no file has it, its class goes by its name.
        if (changed.Name != place.Name && changed.Name.Trim().Length > 0 && !(t.World.FilePlaces ?? []).Any(p => p.Class.Equals(changed.Class, StringComparison.OrdinalIgnoreCase)))
            changed = changed with { Class = PlaceName.ClassFor(changed.Name.Trim(), t.World.Places.Where(p => p.Id != changed.Id).Concat(t.World.FilePlaces ?? []).Select(p => p.Class)) };
        place = changed;
        PlaceTouched(step);
    }

    /// <summary>The name is being typed: it waits until that is done, as the space before the next word must not be cut off.</summary>
    public bool IsTypingPlace { get; set; }

    /// <summary>Takes back what is not in the terrain yet.</summary>
    public void RevertPlace()
    {
        placeTimer?.Stop();
        if (placeStep is null || place is not { } p) return;
        placeStep = null;
        place = Terrain?.World.Places.FirstOrDefault(o => o.Id == p.Id);
        RaiseHistoryState();
        RaisePlaces();
    }

    private void PlaceTouched(string step)
    {
        bool first = placeStep is null;
        placeStep = step;
        if (first) RaiseHistoryState();
        placeTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => { if (placeDragged is null && !IsTypingPlace) CommitPlace(); }) { IsEnabled = false };
        placeTimer.Stop();
        placeTimer.Start();
        RaisePlaces();
    }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitPlace()
    {
        placeTimer?.Stop();
        if (placeStep is not { } step) return;
        placeStep = null;
        if (place is not { } p || Terrain is not { } t || History is null) return;
        var before = t.World.Places.FirstOrDefault(o => o.Id == p.Id);
        // A name that was cleared to type another one comes back when none was typed.
        p = p with { Name = p.Name.Trim().Length > 0 ? p.Name.Trim() : before?.Name ?? NewPlaceName };
        place = p;
        if (before == p) { RaiseHistoryState(); RaisePlaces(); return; }
        History.Do(ChangePlaces.Set(Tr($"{step} {p.Name}||place"), t.World, p));
    }

    /// <summary>A new name at a place on the map; it is picked, and its field waits for it to be typed.</summary>
    public void AddPlace(Vector2 at)
    {
        if (Terrain is not { } t || History is null) return;
        CommitPlace();
        var added = NewPlace(t.World, NewPlaceName, NextPlaceKind, new(MathF.Round(at.X), MathF.Round(at.Y)));
        History.Do(ChangePlaces.Set(Tr("Add name"), t.World, added));
        NameMode = NameMode.Edit;
        SelectPlace(added.Id);
        PlaceNameWanted?.Invoke();
    }

    private static PlaceName NewPlace(TerrainWorld world, string name, string type, Vector2 at)
    {
        var kind = PlaceKind.Of(type);
        return new PlaceName(name, type, Math.Clamp(at.X, 0, world.SizeMeters), Math.Clamp(at.Y, 0, world.SizeMeters))
        {
            Id = world.Places.Select(p => p.Id).DefaultIfEmpty(0).Max() + 1,
            Class = PlaceName.ClassFor(name, world.Places.Concat(world.FilePlaces ?? []).Select(p => p.Class)),
            RadiusA = kind?.RadiusA ?? 100, RadiusB = kind?.RadiusB ?? 100,
        };
    }

    /// <summary>Names the place picked, or the summit, which becomes a place with its first letter.</summary>
    public void NamePlace(string name)
    {
        if (place is not null) { ChangePlace(p => p with { Name = name }, placeStep == NameSummit ? NameSummit : Tr("Rename")); return; } // the letters after a summit's first belong to the same step
        if (SelectedSummit is not { } s || name.Trim().Length == 0 || Terrain is not { } t || History is null) return;
        CommitPlace();
        place = NewPlace(t.World, name, summitKind, new(s.X, s.Z));
        SelectedSummit = null;
        PlaceTouched(NameSummit);
    }

    private static readonly string NameSummit = Tr("Name summit");

    /// <summary>Another kind for the name picked, or for the next one. An area that has the usual size of its kind gets that of the new one.</summary>
    public void SetPlaceKind(string type)
    {
        if (place is null)
        {
            if (SelectedSummit is not null) summitKind = type;
            else NextPlaceKind = type;
            RaisePlaces();
            return;
        }
        ChangePlace(p =>
        {
            var changed = p with { Type = type };
            return PlaceKind.Of(p.Type) is { } was && PlaceKind.Of(type) is { } now && p.RadiusA == was.RadiusA && p.RadiusB == was.RadiusB
                ? changed with { RadiusA = now.RadiusA, RadiusB = now.RadiusB } : changed;
        }, Tr("Change kind of"));
        CommitPlace();
    }

    public void DeletePlace(int id)
    {
        CommitPlace();
        if (Terrain is not { } t || History is null || t.World.Places.FirstOrDefault(p => p.Id == id) is not { } gone) return;
        History.Do(ChangePlaces.Remove(Tr($"Delete name {gone.Name}"), t.World, id));
    }

    // ---- Dragging ----

    public void BeginPlaceDrag()
    {
        CommitPlace();
        placeDragged = place;
    }

    public void MovePlace(Vector2 to) => ChangePlace(p => p with { X = MathF.Round(to.X), Z = MathF.Round(to.Y) }, Tr("Move"));

    public void EndPlaceDrag(bool cancel)
    {
        if (placeDragged is not { } was) return;
        placeDragged = null;
        if (cancel && placeStep is not null)
        {
            placeTimer?.Stop();
            (place, placeStep) = (was, null);
            RaiseHistoryState();
            RaisePlaces();
        }
        else CommitPlace();
    }

    // ---- Around the tool ----

    /// <summary>Escape: from adding to picking, then nothing picked, then the tool is put down.</summary>
    public void NamesEscape()
    {
        if (NameMode != NameMode.Edit) NameMode = NameMode.Edit;
        else if (place is not null || SelectedSummit is not null) SelectPlace(0);
        else Tool = EditTool.Select;
    }

    private Vector3? PlaceGround() => Terrain is not { World.Heights: { } h } ? null
        : place is { } p ? new(p.X, h.SurfaceHeight(p.X, p.Z), p.Z)
        : SelectedSummit is { } s ? new(s.X, s.Height, s.Z) : null;

    public void FocusPlace()
    {
        if (PlaceGround() is { } at) Focus(at, Math.Clamp(place is { } p ? Math.Max(p.RadiusA, p.RadiusB) * 2.2f : 500, 150, 1500));
    }

    public void ShowPlaceInScene()
    {
        if (PlaceGround() is { } at) Shared.LookAtInScene(at);
    }

    public void WantPlaceName() => PlaceNameWanted?.Invoke();

    /// <summary>Looks for summits away from the window, again when the ground changed meanwhile.</summary>
    private async void FindSummits()
    {
        if (!IsNames || !NameSummits || findingSummits || Terrain is not { } t || summits is not null && !summitsStale) return;
        findingSummits = true;
        try
        {
            do
            {
                summitsStale = false;
                var heights = t.World.Heights;
                var found = await Task.Run(() => Summits.Find(heights, Summits.ProminenceFor(heights)));
                if (Terrain == t) summits = found;
            } while (summitsStale && Terrain == t);
        }
        finally { findingSummits = false; }
        if (Terrain != t) { FindSummits(); return; }
        RaisePlaces();
    }

    // ---- The file ----

    private string? NamesConfig => AddonFolder is { } f ? Path.Combine(f, GameFiles.Config) : null;

    private NamesOwner OwnerOf(string? config)
    {
        if (config is null) return NamesOwner.Nobody;
        bool yours = File.Exists(config) ? !Written.IsOurs(config) : File.Exists(config + ".ignore"); // pboProject renames it while it packs
        var names = Path.Combine(Path.GetDirectoryName(config)!, GameFiles.Names);
        return yours || File.Exists(names) && !Written.IsOurs(names) ? NamesOwner.User : NamesOwner.Editor;
    }

    /// <summary>How many names the file does not have as they are here.</summary>
    public int UnwrittenPlaces
    {
        get
        {
            if (Terrain is not { } t) return 0;
            var (added, changed, removed) = PlaceMerge.Differences(t.World.FilePlaces ?? [], PlaceList);
            return added + changed + removed;
        }
    }

    /// <summary>
    /// Looks who writes the file, and takes over what somebody changed in it since it was last read. What was changed here stays.
    /// </summary>
    /// <returns>Why the file could not be read, or null.</returns>
    public async Task<string?> SyncNamesAsync()
    {
        if (Terrain is not { } t) return null;
        var config = NamesConfig;
        IReadOnlyList<PlaceName>? theirs = null;
        string? problem = null;
        var owner = await Task.Run(() =>
        {
            try { if (config is not null && File.Exists(config)) theirs = PlaceNames.Read(config, t.Drive); }
            catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException or ArgumentException) { problem = e.Message; }
            try { return OwnerOf(config); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return NamesOwner.User; } // in use: better not written
        });
        if (Terrain != t || History is null) return null;
        NamesOwner = owner;
        NamesFile = owner == NamesOwner.User && !File.Exists(Path.Combine(Path.GetDirectoryName(config)!, GameFiles.Names)) ? GameFiles.Config : GameFiles.Names;
        if (theirs is { Count: > 0 } && PlaceMerge.Differences(t.World.FilePlaces ?? [], theirs) != (0, 0, 0))
        {
            CommitPlace();
            var made = PlaceMerge.Merge(t.World.FilePlaces ?? [], t.World.Places, theirs, out var both);
            t.World.FilePlaces = theirs;
            if (PlaceMerge.Differences(t.World.Places, made) != (0, 0, 0))
            {
                History.Do(new ChangePlaces(Tr("Take over names from the config"), t.World.Places, made));
                Info(Tr("Took over place names that were changed in the terrain's config."));
            }
            if (both.Count > 0) Warn(Tr($"Place names changed here and in the terrain's config too, kept as they are here: {string.Join(", ", both)}"));
        }
        else if (theirs is not null) t.World.FilePlaces = theirs;
        RaisePlaces();
        return problem;
    }

    /// <summary>
    /// Writes the names that changed into the file somebody else wrote, after asking and with a copy of it kept. A file the editor
    /// writes itself follows with the others when the terrain is packed.
    /// </summary>
    /// <param name="packing">Asked while packing: the terrain can also be packed without them.</param>
    public async Task<NamesWritten> WriteNamesAsync(bool packing = false, Action<string>? say = null)
    {
        CommitPlace();
        var problem = await SyncNamesAsync();
        if (Terrain is not { } t || NamesConfig is not { } config || NamesOwner != NamesOwner.User) return NamesWritten.Nothing;
        if (UnwrittenPlaces == 0) return NamesWritten.Nothing;
        var (places, world) = (t.World.Places, t.World);
        try
        {
            if (problem is not null) throw new FormatException(problem);
            if (!File.Exists(config)) throw new FormatException(Tr("config.cpp is not there; another program may be packing it."));
            var plan = await Task.Run(() => PlaceNames.Plan(config, places, t.Drive));
            if (plan.Files.Count == 0) { world.FilePlaces = places; RaisePlaces(); return NamesWritten.Nothing; }
            var files = string.Join(Tr(" and "), plan.Files.Select(f => Path.GetFileName(f.Path)));
            var what = string.Join(", ", new[] { (plan.Added, Tr("new")), (plan.Changed, Tr("changed")), (plan.Removed, Tr("removed")) }.Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}"));
            var text = Tr($"{files} was written by you, not by this editor.\n\nWrite the names into it ({what})? Everything else in it stays as it is, and the file is copied first.");
            bool? answer = Dialogs is not { } d ? null : packing ? await d.ChooseAsync(Tr("Place names"), text, Tr("Write them"), Tr("Pack without them")) : await d.ConfirmAsync(Tr("Place names"), text, Tr("Write them")) ? true : null;
            if (answer is null) return NamesWritten.Cancelled;
            if (answer == false) return NamesWritten.Left;
            var kept = await Task.Run(() => plan.Write(BackupFolder, world.Name, Settings.BackupsKept));
            world.FilePlaces = places;
            Info(Tr($"Wrote the place names into {files} ({what}). The file before is kept in {kept}"));
            say?.Invoke(Tr($"Wrote the place names into {files} ({what})"));
            if (Terrain == t) RaisePlaces();
            return NamesWritten.Written;
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            namesProblem = e.Message;
            Warn(Tr($"The place names were not written: {e.Message} “Copy as text” gives them to paste."));
            return NamesWritten.Failed;
        }
    }

    private string? namesProblem;

    public async Task CopyNamesAsync()
    {
        CommitPlace();
        if (Dialogs is null || PlaceList.Count == 0) return;
        await Dialogs.CopyTextAsync(PlaceNames.Text(PlaceList));
        Info(PlaceList.Count == 1 ? Tr("Copied 1 name as text.") : Tr($"Copied {PlaceList.Count} names as text."));
    }
}
