using System.Globalization;
using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the left mouse button does with the zone tool.</summary>
public enum ZoneMode
{
    /// <summary>Picks zones, moves their corners and adds new ones.</summary>
    Edit,
    /// <summary>Sets the corners of a new zone, one click each.</summary>
    Draw,
    /// <summary>The same for a clearing: ground the zones leave empty.</summary>
    DrawClearing,
}

/// <summary>
/// Zones: which one is worked on, drawing and changing outlines, and filling. The panel and the scene change a copy
/// of the zone; once a change is finished it goes into the terrain as one undo step, together with what filling the
/// zone again placed.
/// </summary>
public sealed partial class EditorSession
{
    /// <summary>A zone this full or fuller is only filled when asked to, not after each change.</summary>
    public const int MostToRefill = 20_000;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly TimeSpan ZonePause = TimeSpan.FromMilliseconds(400);

    private readonly List<Vector2> zoneDrawing = new();
    private Zone? zone;
    private ZoneRecipe? lastRecipe;
    private string? zoneStep; // changes not in the terrain yet, and what their undo step is called
    private bool recordingZone;
    private DispatcherTimer? zoneTimer;

    public bool IsZone => Tool == EditTool.Zone;

    [ObservableProperty] private ZoneMode zoneMode;

    /// <summary>What the zone tool has to say: what filling placed, how large the outline drawn is, or why nothing happens.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string zoneText = "";

    /// <summary>The zone worked on, a copy that may be changed (then call <see cref="ZoneEdited"/>); null when none is picked.</summary>
    public Zone? SelectedZone => zone;

    /// <summary>The corner of <see cref="SelectedZone"/> picked last, or -1.</summary>
    public int SelectedCorner { get; private set; } = -1;

    /// <summary>The corners set so far of the outline being drawn.</summary>
    public IReadOnlyList<Vector2> ZoneDrawing => zoneDrawing;

    /// <summary>Another zone was picked, or zones, their settings or their objects changed.</summary>
    public event Action? ZoneChanged;

    /// <summary>Only what the scene shows changed: a corner moved or was picked, the outline drawn grew.</summary>
    public event Action? ZoneOutlineChanged;

    private bool HasZoneChanges => zoneStep is not null;

    /// <summary>A zone is filled again after each change.</summary>
    public bool RefillZones
    {
        get => Settings.RefillZones;
        set
        {
            if (Settings.RefillZones == value) return;
            Settings.RefillZones = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    partial void OnZoneModeChanged(ZoneMode value)
    {
        zoneDrawing.Clear();
        ZoneText = "";
        ZoneOutlineChanged?.Invoke();
    }

    partial void OnLastEntryChanged(LogEntry? value) => ZoneText = LineText = RoadText = PickText = ""; // a new message is what counts now

    private void LeaveZoneTool()
    {
        CommitZone();
        ZoneMode = ZoneMode.Edit;
    }

    private void ForgetZones()
    {
        zoneTimer?.Stop();
        zoneStep = null;
        zone = null;
        lastRecipe = null;
        SelectedCorner = -1;
        zoneDrawing.Clear();
        ZoneMode = ZoneMode.Edit;
        ZoneChanged?.Invoke();
    }

    // ---- Picking ----

    /// <summary>Works on another zone; 0 = on none.</summary>
    public void SelectZone(int id)
    {
        if ((zone?.Id ?? 0) == id) return;
        CommitZone();
        TakeZone(id);
        SelectedCorner = -1;
        ZoneText = "";
        ZoneChanged?.Invoke();
    }

    /// <summary>The zone at a place on the map; the smallest where several lie over each other (a clearing in a forest).</summary>
    public Zone? ZoneAt(Vector2 at) =>
        Terrain?.World.Zones.Where(z => new Outline(z.Points).Contains(at)).MinBy(z => z.Area);

    private void TakeZone(int id)
    {
        if (zone is { KeepClear: false }) lastRecipe = zone.Recipe;
        zone = Terrain?.World.Zones.FirstOrDefault(z => z.Id == id)?.Copy();
        if (zone is null || SelectedCorner >= zone.Points.Length) SelectedCorner = -1;
    }

    public void SelectCorner(int corner)
    {
        SelectedCorner = zone is not null && (uint)corner < (uint)zone.Points.Length ? corner : -1;
        ZoneOutlineChanged?.Invoke();
    }

    /// <summary>An edit, undo or redo changed zones or objects: what is shown follows.</summary>
    private void ZonesChangedBy(ObjectChange change)
    {
        if (change.Zones && !recordingZone) TakeZone(zone?.Id ?? 0);
        if (change.Zones || change.Structure && zone is not null) ZoneChanged?.Invoke();
    }

    /// <summary>How many objects each layer of a zone has on the ground, in the order of its recipe.</summary>
    public int[] ZoneCounts(Zone of)
    {
        var counts = new int[of.Recipe.Layers.Count];
        if (Terrain is not { } t || counts.Length == 0) return counts;
        var world = t.World;
        // An object belongs to the layer that has its model and goes where it stands; two that share both cannot be told apart.
        var layers = of.Recipe.Layers.Select(l => (Into: ZoneTarget(l), Models: l.Fill.Items.Select(i => world.Models.TryGetIndex(i.Path, out int m) ? m : -1).ToHashSet())).ToArray();
        foreach (var o in world.Objects)
        {
            if (o.Zone != of.Id || o.Deleted) continue;
            int at = Array.FindIndex(layers, l => l.Into == o.Layer && l.Models.Contains(o.ModelIndex));
            if (at < 0) at = Array.FindIndex(layers, l => l.Models.Contains(o.ModelIndex));
            if (at < 0) at = Array.FindIndex(layers, l => l.Into == o.Layer);
            if (at >= 0) counts[at]++;
        }
        return counts;
    }

    /// <summary>The index of the object layer a zone's layer goes into, or -1 while the terrain does not have it.</summary>
    public int ZoneTarget(ZoneLayer layer)
    {
        if (Terrain is not { } t) return -1;
        if (layer.Target is { } target && t.World.Layers.IndexOf(target) is >= 0 and var known) return known;
        string name = layer.Into ?? layer.Name;
        return t.World.Layers.FindIndex(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    // ---- Drawing ----

    /// <summary>One more corner of the outline being drawn.</summary>
    public void AddZonePoint(Vector2 at)
    {
        if (Terrain is null || ZoneMode == ZoneMode.Edit) return;
        if (zoneDrawing.Count > 0 && Vector2.Distance(zoneDrawing[^1], at) < 0.05f) return; // a double click
        zoneDrawing.Add(at);
        ShowDrawing();
    }

    public void RemoveLastZonePoint()
    {
        if (zoneDrawing.Count == 0) return;
        zoneDrawing.RemoveAt(zoneDrawing.Count - 1);
        ShowDrawing();
    }

    private void ShowDrawing()
    {
        int n = zoneDrawing.Count;
        ZoneText = n switch
        {
            0 => "",
            1 => "1 corner",
            2 => "2 corners",
            _ => $"{n} corners, {AreaText(new Zone { Id = 0, Points = zoneDrawing.ToArray() }.Area)}",
        };
        ZoneOutlineChanged?.Invoke();
    }

    public static string AreaText(double squareMetres) =>
        (squareMetres / 10_000) is var ha && ha >= 100 ? ha.ToString("#,0", Inv) + " ha" : ha.ToString(ha >= 1 ? "0.0" : "0.00", Inv) + " ha";

    /// <summary>Closes the outline being drawn: it becomes a zone with the recipe used last, or a clearing.</summary>
    public bool FinishZone()
    {
        if (Terrain is null || ZoneMode == ZoneMode.Edit) return false;
        if (zoneDrawing.Count < 3) { ZoneText = "It takes three corners at least"; return false; }
        var points = zoneDrawing.ToArray();
        bool clearing = ZoneMode == ZoneMode.DrawClearing;
        ZoneMode = ZoneMode.Edit;
        AddZone(points, clearing);
        return true;
    }

    public void AddZone(Vector2[] points, bool clearing)
    {
        if (Terrain is not { } t || History is null) return;
        CommitZone();
        var added = NewZone(t.World, points, clearing, t.World.NewZoneId());
        zone = added.Copy();
        SelectedCorner = -1;
        Record(clearing ? "Draw clearing" : "Draw zone", steps =>
        {
            steps.Do(ChangeZones.Set("", t.World, added));
            Refill(steps, added, null);
        });
    }

    private Zone NewZone(TerrainWorld world, Vector2[] points, bool clearing, int id)
    {
        var recipe = clearing ? new ZoneRecipe() : (zone is { KeepClear: false } ? zone.Recipe : lastRecipe ?? Settings.Recipes.FirstOrDefault() ?? new ZoneRecipe()).Copy();
        string name = clearing ? "Clearing" : recipe.Name.Split(',', '(')[0].Trim() is { Length: > 0 } n ? n : "Zone";
        var taken = world.Zones.Select(z => z.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string unique = name;
        for (int i = 2; taken.Contains(unique); i++) unique = $"{name} {i}";
        return new Zone { Id = id, Name = unique, Points = points, KeepClear = clearing, Seed = (ulong)Random.Shared.Next(1, 1000), Recipe = recipe };
    }

    // ---- Changing ----

    /// <summary>
    /// The zone's settings were changed. They go into the terrain after a short pause, so dragging a slider is one
    /// undo step and does not fill the zone at every pixel.
    /// </summary>
    public void ZoneEdited(string? step = null)
    {
        if (zone is null || History is null) return;
        zone.Recipe.Clamp();
        bool first = zoneStep is null;
        zoneStep = step ?? zoneStep ?? "Change zone " + zone.Name;
        if (first) RaiseHistoryState();
        zoneTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => CommitZone()) { IsEnabled = false };
        zoneTimer.Stop();
        zoneTimer.Start();
    }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitZone()
    {
        zoneTimer?.Stop();
        if (zoneStep is not { } step) return;
        zoneStep = null;
        if (Terrain is not { } t || zone is not { } z) return;
        var before = t.World.Zones.FirstOrDefault(o => o.Id == z.Id);
        bool filling = before is null || before.Seed != z.Seed || !before.Points.AsSpan().SequenceEqual(z.Points) || !before.Recipe.SameAs(z.Recipe);
        if (!filling && before!.Name == z.Name && before.Recipe.Name == z.Recipe.Name) { RaiseHistoryState(); return; } // changed and changed back
        var now = z.Copy();
        Record(step, steps =>
        {
            steps.Do(ChangeZones.Set("", t.World, now));
            if (filling) Refill(steps, now, before);
        });
    }

    public void MoveCorner(Vector2 to)
    {
        if (zone is null || SelectedCorner < 0) return;
        zone.Points[SelectedCorner] = to;
        ZoneOutlineChanged?.Invoke();
    }

    /// <summary>A new corner on the edge that starts at a corner; it is picked, so it can be dragged on.</summary>
    public void InsertCorner(int edge, Vector2 at)
    {
        if (zone is null || (uint)edge >= (uint)zone.Points.Length) return;
        zone.Points = [.. zone.Points[..(edge + 1)], at, .. zone.Points[(edge + 1)..]];
        SelectCorner(edge + 1);
    }

    /// <summary>The outline was changed with the mouse; the button is up again.</summary>
    public void EndOutline(string step)
    {
        ZoneEdited(step);
        CommitZone();
    }

    /// <summary>Escape while dragging: the zone as the terrain has it.</summary>
    public void CancelOutline()
    {
        TakeZone(zone?.Id ?? 0);
        ZoneOutlineChanged?.Invoke();
    }

    /// <summary>Delete with the zone tool: the last corner drawn, the corner picked, or the zone.</summary>
    public void ZoneDelete()
    {
        if (ZoneMode != ZoneMode.Edit) { RemoveLastZonePoint(); return; }
        if (zone is null) return;
        if (SelectedCorner < 0) { DeleteZone(zone.Id); return; }
        if (zone.Points.Length <= 3) { ZoneText = "A zone keeps three corners at least"; return; }
        int gone = SelectedCorner;
        zone.Points = [.. zone.Points[..gone], .. zone.Points[(gone + 1)..]];
        SelectedCorner = -1;
        EndOutline("Remove corner");
    }

    /// <summary>Enter: closes the outline being drawn, or fills the zone.</summary>
    public void ZoneEnter()
    {
        if (ZoneMode != ZoneMode.Edit) FinishZone();
        else if (zone is { KeepClear: false }) FillZone();
    }

    /// <summary>Escape: drops the outline being drawn, then the corner picked, then the tool.</summary>
    public void ZoneEscape()
    {
        if (zoneDrawing.Count > 0) { zoneDrawing.Clear(); ShowDrawing(); }
        else if (ZoneMode != ZoneMode.Edit) ZoneMode = ZoneMode.Edit;
        else if (SelectedCorner >= 0) SelectCorner(-1);
        else Tool = EditTool.Select;
    }

    /// <summary>Deletes a zone with the objects it placed.</summary>
    public void DeleteZone(int id)
    {
        if (Terrain is not { } t || History is null) return;
        CommitZone();
        if (t.World.Zones.FirstOrDefault(z => z.Id == id) is not { } gone) return;
        var own = ObjectZones.Of(t.World, id);
        if (LockedLayerOf(own) is { } locked) { Warn($"Layer {locked} is locked, and objects of {gone.Name} are in it."); return; }
        Record("Delete zone " + gone.Name, steps =>
        {
            steps.Do(ChangeZones.Remove(t.World, gone));
            if (own.Length > 0) steps.Do(new DeleteObjects(own));
            if (gone.KeepClear) Refill(steps, gone, gone);
        });
        if (zone?.Id == id) { TakeZone(0); ZoneChanged?.Invoke(); }
    }

    public void RenameZone(int id, string name)
    {
        if (Terrain is not { } t || string.IsNullOrWhiteSpace(name)) return;
        CommitZone();
        if (t.World.Zones.FirstOrDefault(z => z.Id == id)?.Copy() is not { } renamed) return;
        renamed.Name = name.Trim();
        if (zone?.Id == id) zone.Name = renamed.Name;
        Record("Rename zone", steps => steps.Do(ChangeZones.Set("", t.World, renamed)));
    }

    // ---- Filling ----

    private ZoneFiller Filler(TerrainWorld world) => new(world, objectIndex ??= new ObjectIndex(world), BrushModel);

    /// <summary>About how many objects a zone gets, if nothing keeps ground free in it.</summary>
    public static double ZoneEstimate(Zone of) => of.KeepClear ? 0 : of.Area / 10_000 * of.Recipe.Layers.Where(l => l.Enabled && l.Fill.Items.Count > 0).Sum(l => l.Fill.Density);

    /// <summary>Fills the zone worked on, replacing what it placed before.</summary>
    public bool FillZone() => zone is not null && FillZones([zone.Id]);

    /// <summary>Fills every zone of the terrain.</summary>
    public bool FillAllZones() => Terrain is { } t && FillZones(t.World.Zones.Where(z => !z.KeepClear).Select(z => z.Id).ToList());

    private bool FillZones(IReadOnlyList<int> ids)
    {
        if (Terrain is not { } t || History is null) return false;
        zoneTimer?.Stop();
        bool changed = zoneStep is not null;
        zoneStep = null;
        int filled = 0, placed = 0;
        string? said = null, problem = null;
        Record(ids.Count == 1 ? "Fill " + (t.World.Zones.FirstOrDefault(z => z.Id == ids[0])?.Name ?? "zone") : "Fill zones", steps =>
        {
            if (changed && zone is not null) steps.Do(ChangeZones.Set("", t.World, zone.Copy())); // with what was set just now
            foreach (var z in t.World.Zones.Where(z => ids.Contains(z.Id)).ToList())
            {
                var filler = Filler(t.World);
                foreach (var l in z.Recipe.Layers) SurfacesKnown(l.Fill);
                if (filler.Problem(z) is { } why) { problem ??= why; continue; }
                var fill = filler.Fill(z);
                steps.Add(fill);
                filled++;
                placed += fill.Placed;
                said = $"Filled {z.Name}: {PlacedText(z, fill.PlacedByLayer)}.";
            }
        });
        if (problem is not null) Warn(problem + ".");
        if (filled == 1) Info(said!);
        else if (filled > 1) Info($"Filled {filled} zones with {placed:N0} objects.");
        return filled > 0;
    }

    /// <summary>
    /// After a change: the zone itself is filled again; for a clearing those around it that have objects are, where it
    /// lies now and where it lay. Only when wanted, and not when that would take long.
    /// </summary>
    private void Refill(Steps steps, Zone now, Zone? before)
    {
        if (!RefillZones || Terrain is not { } t) return;
        List<Zone> zones = [now];
        if (now.KeepClear)
        {
            var places = new[] { now, before }.OfType<Zone>().Select(z => new Outline(z.Points)).ToList();
            var full = t.World.Objects.Where(o => o.Zone != 0 && !o.Deleted).Select(o => o.Zone).ToHashSet();
            zones = t.World.Zones.Where(z => !z.KeepClear && full.Contains(z.Id) && new Outline(z.Points) is var a &&
                places.Any(c => c.Min.X <= a.Max.X && c.Max.X >= a.Min.X && c.Min.Y <= a.Max.Y && c.Max.Y >= a.Min.Y)).ToList();
        }
        foreach (var z in zones)
        {
            if (ZoneEstimate(z) is > MostToRefill and var many) { steps.Say = $"{z.Name} gets about {many:N0} objects: press Enter to fill it"; continue; }
            var filler = Filler(t.World);
            foreach (var l in z.Recipe.Layers) SurfacesKnown(l.Fill);
            if (filler.Problem(z) is { } problem) { steps.Say = problem; continue; }
            var fill = filler.Fill(z);
            steps.Add(fill);
            steps.Say = $"{z.Name}: {PlacedText(z, fill.PlacedByLayer)}";
        }
    }

    private static string PlacedText(Zone of, IReadOnlyList<int> counts)
    {
        var parts = of.Recipe.Layers.Zip(counts).Where(p => p.First.Enabled && p.Second > 0).Select(p => $"{p.Second.ToString("N0", Inv)} {p.First.Name.ToLowerInvariant()}").ToList();
        return parts.Count > 0 ? string.Join(", ", parts) : "no room for an object";
    }

    /// <summary>Takes out what the zone placed; its outline and settings stay.</summary>
    public void EmptyZone()
    {
        if (Terrain is not { } t || History is null || zone is null) return;
        CommitZone();
        var own = ObjectZones.Of(t.World, zone.Id);
        if (own.Length == 0) return;
        if (LockedLayerOf(own) is { } locked) { Warn($"Layer {locked} is locked, and objects of {zone.Name} are in it."); return; }
        Record("Empty " + zone.Name, steps => steps.Do(new DeleteObjects(own)));
    }

    /// <summary>The zone's objects become ordinary ones: filling again leaves them alone.</summary>
    public void ReleaseZone()
    {
        if (Terrain is not { } t || History is null || zone is null) return;
        CommitZone();
        var own = ObjectZones.Of(t.World, zone.Id);
        if (own.Length == 0) return;
        Record($"Release {own.Length:N0} objects", steps => steps.Do(new ReleaseObjects("", own)));
        Info($"{own.Length:N0} objects no longer belong to {zone.Name}. Filling it again leaves them where they are.");
        ZoneChanged?.Invoke();
    }

    /// <summary>Selects a zone's objects, with a tool that can work on them.</summary>
    public void SelectZoneObjects(int id)
    {
        if (Terrain is not { } t) return;
        CommitZone();
        Tool = EditTool.Move;
        Select(ObjectZones.Of(t.World, id));
    }

    private string? LockedLayerOf(int[] objects)
    {
        var world = Terrain!.World;
        return objects.Select(k => world.Objects[k].Layer).Distinct().Where(l => (uint)l < (uint)world.Layers.Count).Select(l => world.Layers[l]).FirstOrDefault(l => l.Locked)?.Name;
    }

    public void FocusZone(Zone on)
    {
        if (Terrain is not { } t || on.Points.Length == 0) return;
        var outline = new Outline(on.Points);
        var middle = (outline.Min + outline.Max) / 2;
        Focus(new Vector3(middle.X, t.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(40, Vector2.Distance(outline.Min, outline.Max) * 1.1f));
    }

    // ---- Areas of a shapefile ----

    /// <summary>The areas of a shapefile become zones, the holes in them clearings. They are not filled yet.</summary>
    public async Task<bool> ImportZonesAsync(string path)
    {
        if (Terrain is not { } t || History is null) return false;
        var world = t.World;
        if (await ReadOutlinesAsync(path) is not { Count: > 0 } outlines || Terrain != t) return false;
        CommitZone();
        var added = new List<Zone>();
        int id = world.NewZoneId();
        string file = Path.GetFileNameWithoutExtension(path);
        foreach (var (points, hole) in outlines)
        {
            var z = NewZone(world, points, hole, id++);
            z.Name = $"{file} {(hole ? "clearing " : "")}{added.Count(a => a.KeepClear == hole) + 1}";
            added.Add(z);
        }
        Record($"Import {added.Count:N0} zones", steps => steps.Do(new ChangeZones("", world.Zones.ToArray(), [.. world.Zones, .. added])));
        Info($"Imported {added.Count(z => !z.KeepClear):N0} zones and {added.Count(z => z.KeepClear):N0} clearings from {Path.GetFileName(path)}. They are not filled yet: right-click Zones in the Hierarchy to fill them all.");
        return true;
    }

    /// <summary>The outlines in a shapefile that lie on the terrain, in its metres; null when it cannot be read or holds none.</summary>
    private async Task<List<(Vector2[] Points, bool Hole)>?> ReadOutlinesAsync(string path)
    {
        if (Terrain is not { } t) return null;
        var world = t.World;
        try
        {
            var rings = await Task.Run(() => ShapeFile.Areas(path));
            if (rings.Count == 0) { Warn($"{Path.GetFileName(path)} holds no areas."); return null; }
            // Terrain Builder adds 200,000 to the easting; a file drawn elsewhere may count from the corner.
            bool Inside(Vector2 p) => p.X >= -1 && p.Y >= -1 && p.X <= world.SizeMeters + 1 && p.Y <= world.SizeMeters + 1;
            int Count(double e, double n) => rings.Count(r => r.OnMap(e, n).Any(Inside));
            var frame = world.Mapframe;
            bool plain = Count(frame.Easting, frame.Northing) < Count(0, 0);
            var made = rings.Select(r => (Points: plain ? r.OnMap(0, 0) : r.OnMap(frame.Easting, frame.Northing), Hole: r.Clockwise < 0)).Where(r => r.Points.Any(Inside)).ToList();
            if (made.Count < rings.Count) Warn($"{rings.Count - made.Count:N0} areas lie outside the terrain and were left out.");
            return made;
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            Error($"Could not read {Path.GetFileName(path)}: {e.Message}");
            return null;
        }
    }

    // ---- Recipes ----

    /// <summary>The saved recipe the zone's came from, or null when it was not saved.</summary>
    public ZoneRecipe? SavedRecipe => zone is { Recipe.Name.Length: > 0 } ? FindRecipe(zone.Recipe.Name) : null;

    public ZoneRecipe? FindRecipe(string name) => Settings.Recipes.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    public void SaveRecipeAs(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || zone is null) return;
        zone.Recipe.Name = name;
        Settings.Recipes.RemoveAll(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));
        Settings.Recipes.Add(zone.Recipe.Copy());
        Settings.Recipes.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        Settings.Save();
        ZoneEdited();
        ZoneChanged?.Invoke();
    }

    /// <summary>The zone is filled by another recipe from now on (undo brings the one before back).</summary>
    public void UseRecipe(ZoneRecipe recipe, string step)
    {
        if (zone is null) return;
        CommitZone(); // what was changed just before is a step of its own
        zone.Recipe = recipe.Copy();
        ZoneEdited(step);
        CommitZone();
        ZoneChanged?.Invoke();
    }

    public void DeleteRecipe(string name)
    {
        if (Settings.Recipes.RemoveAll(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) == 0) return;
        Settings.Save();
        ZoneChanged?.Invoke();
    }

    // ---- One undo step of several edits ----

    private sealed class Steps(TerrainWorld world, Action<ObjectChange> done)
    {
        public List<IEdit> Edits { get; } = new();
        public List<ObjectChange> Changes { get; } = new();
        public string? Say { get; set; }

        public void Do(IEdit edit)
        {
            var change = edit.Apply(world);
            Edits.Add(edit);
            Changes.Add(change);
            done(change);
        }

        /// <summary>A zone that was just filled.</summary>
        public void Add(ZoneFill fill) => Done(fill.Edit, fill.Change);

        /// <summary>An edit that is in the terrain already.</summary>
        public void Done(IEdit edit, ObjectChange change)
        {
            Edits.Add(edit);
            Changes.Add(change);
            done(change);
        }
    }

    private void Record(string step, Action<Steps> make)
    {
        if (Terrain is not { } t || History is null) return;
        var steps = new Steps(t.World, change => objectIndex?.Update(change.Objects)); // the next fill keeps off what this one placed
        make(steps);
        if (steps.Edits.Count == 0) { RaiseHistoryState(); return; }
        recordingZone = true;
        try { History.Record(new CompositeEdit(step, steps.Edits.ToArray()), CompositeEdit.Merge(steps.Changes)); }
        finally { recordingZone = false; }
        // The layers a fill made are known to the zone in the terrain; the copy worked on learns them too.
        if (zone is not null && t.World.Zones.FirstOrDefault(z => z.Id == zone.Id) is { } kept)
            foreach (var l in zone.Recipe.Layers)
                if (kept.Recipe.Layers.FirstOrDefault(k => k.Id == l.Id)?.Target is { } target) l.Target = target;
        ZoneText = steps.Say ?? "";
    }
}
