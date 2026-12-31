using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// Prefabs that stay linked where they are placed: they are selected, moved and deleted as a whole. One of them can be opened to change it,
/// and what was changed applies to all of them or to this one only.
/// </summary>
public sealed partial class EditorSession
{
    private Dictionary<int, int[]>? groupObjects;
    private readonly Dictionary<int, PrefabFrame> frames = [];

    /// <summary>The placed prefabs changed, or the prefabs they were made with, or which one is being edited.</summary>
    public event Action? LinkedChanged;

    /// <summary>Prefabs dragged into the scene stay linked.</summary>
    public bool PlaceLinked
    {
        get => Settings.PlaceLinked;
        set
        {
            if (Settings.PlaceLinked == value) return;
            Settings.PlaceLinked = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }

    /// <summary>The Assets panel is to show the prefabs.</summary>
    public event Action? PrefabsWanted;
    public void ShowPrefabs()
    {
        PanelWanted?.Invoke("Assets");
        PrefabsWanted?.Invoke();
    }

    // ---- Which there are ----

    private bool HasLinked => Terrain?.World.PlacedPrefabs.Count > 0;

    /// <summary>The objects of each placed prefab, looked up once after a change.</summary>
    private Dictionary<int, int[]> GroupObjects
    {
        get
        {
            if (groupObjects is not null) return groupObjects;
            var found = new Dictionary<int, List<int>>();
            if (Terrain is { } t && HasLinked)
                for (int k = 0; k < t.World.Objects.Count; k++)
                {
                    var o = t.World.Objects[k];
                    if (o.Group == 0 || o.Deleted) continue;
                    if (!found.TryGetValue(o.Group, out var list)) found[o.Group] = list = [];
                    list.Add(k);
                }
            return groupObjects = found.ToDictionary(p => p.Key, p => p.Value.ToArray());
        }
    }

    /// <summary>Drops what is known of the placed prefabs that these changes touch.</summary>
    private void ForgetGroups(ObjectChange change)
    {
        if (change.Structure || change.Prefabs || change.Ground is not null) { groupObjects = null; frames.Clear(); footprints.Clear(); return; }
        if (frames.Count + footprints.Count == 0 || Terrain is not { } t) return;
        foreach (int k in change.Objects)
            if (t.World.Objects[k].Group is not 0 and var g) { frames.Remove(g); footprints.Remove(g); }
    }

    /// <summary>The placed prefabs that are there.</summary>
    public IReadOnlyList<PlacedPrefab> LinkedList => HasLinked ? [.. Terrain!.World.PlacedPrefabs.Where(p => GroupObjects.ContainsKey(p.Id))] : [];

    public PlacedPrefab? LinkedOf(int group) => group == 0 ? null : Terrain?.World.PlacedPrefabs.FirstOrDefault(p => p.Id == group);

    public IReadOnlyList<int> ObjectsOfLinked(PlacedPrefab p) => GroupObjects.GetValueOrDefault(p.Id) ?? [];

    /// <summary>Where it stands; null when nothing of it is left.</summary>
    public PrefabFrame? FrameOf(PlacedPrefab p)
    {
        if (work?.Id == p.Id) return work.Frame; // its objects are being moved about in it
        if (frames.TryGetValue(p.Id, out var known)) return known;
        if (Terrain is not { } t || PrefabFrame.Of(t.World, p, ObjectsOfLinked(p)) is not { } f) return null;
        return frames[p.Id] = f;
    }

    private readonly Dictionary<int, Vector2[]> footprints = [];

    /// <summary>The corners of the ground it covers, turned as it is.</summary>
    public Vector2[] FootprintOf(PlacedPrefab p)
    {
        if (footprints.TryGetValue(p.Id, out var known)) return known;
        if (Terrain is not { } t || FrameOf(p) is not { } f) return [];
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (int k in ObjectsOfLinked(p))
        {
            var o = t.World.Objects[k];
            var m = t.World.Models[o.ModelIndex];
            var (min, max) = (m.BoundsMin ?? new Vector3(-0.5f), m.BoundsMax ?? new Vector3(0.5f));
            for (int c = 0; c < 8; c++)
            {
                var at = Vector3.Transform(new Vector3((c & 1) == 0 ? min.X : max.X, (c & 2) == 0 ? min.Y : max.Y, (c & 4) == 0 ? min.Z : max.Z), o.Transform);
                var q = f.FromMap(new(at.X, at.Z));
                (lo, hi) = (Vector2.Min(lo, q), Vector2.Max(hi, q));
            }
        }
        return lo.X > hi.X ? [] : footprints[p.Id] = [f.ToMap(lo), f.ToMap(new(hi.X, lo.Y)), f.ToMap(hi), f.ToMap(new(lo.X, hi.Y))];
    }

    /// <summary>All of it in view.</summary>
    private void FocusLinked(PlacedPrefab p)
    {
        if (Terrain is not { } t || FootprintOf(p) is not { Length: 4 } c) return;
        var middle = (c[0] + c[2]) / 2;
        Focus(new Vector3(middle.X, t.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(25f, Vector2.Distance(c[0], c[2]) * 0.9f + 10));
    }

    /// <summary>What the prefab is called now, on this computer or else in the terrain.</summary>
    public string NameOf(PlacedPrefab p) => Prefabs.FindId(p.Of.Id)?.Name ?? p.Of.Name;

    /// <summary>"3233, 4802": what tells one of them from the others.</summary>
    public string PlaceOf(PlacedPrefab p) => FrameOf(p) is { } f ? string.Create(Inv, $"{f.At.X:0}, {f.At.Y:0}") : "";

    /// <summary>All placed with the same prefab, this one included.</summary>
    public IReadOnlyList<PlacedPrefab> SameLinked(PlacedPrefab p) => [.. LinkedList.Where(o => o.Of.Id == p.Of.Id)];

    /// <summary>The placed prefab that is selected, if it is one and nothing else.</summary>
    public PlacedPrefab? SelectedLinked
    {
        get
        {
            if (work is not null || selection.Count == 0 || Terrain is not { } t || !HasLinked) return null;
            int g = t.World.Objects[selection[0]].Group;
            return g != 0 && selection.All(k => t.World.Objects[k].Group == g) ? LinkedOf(g) : null;
        }
    }

    /// <summary>Those with an object in the selection.</summary>
    public IEnumerable<int> SelectedGroups => Terrain is not { } t || work is not null || !HasLinked ? [] : selection.Select(k => t.World.Objects[k].Group).Where(g => g != 0).Distinct();

    /// <summary>The object belongs to a linked prefab that is not open for changes, so it is not changed on its own.</summary>
    public bool IsLinked(int k) => Terrain is { } t && t.World.Objects[k].Group is not 0 and var g && work?.Id != g;

    /// <summary>With the other objects of the placed prefabs among them. While one is edited: only those of it.</summary>
    private List<int> Whole(List<int> objects)
    {
        if (Terrain is not { } t || !HasLinked) return objects;
        var all = t.World.Objects;
        if (work is not null) return objects.Where(k => all[k].Group == work.Id).ToList();
        if (!objects.Any(k => all[k].Group != 0)) return objects;
        var there = new HashSet<int>(objects);
        var made = new List<int>(objects.Count);
        var done = new HashSet<int>();
        foreach (int k in objects)
        {
            if (all[k].Group is not 0 and var g && done.Add(g) && GroupObjects.TryGetValue(g, out var rest)) made.AddRange(rest.Where(r => there.Add(r))); // before the one picked, which stays the last
            made.Add(k);
        }
        return made;
    }

    /// <summary>After objects came to a placed prefab that is selected, or left it.</summary>
    private bool CompleteSelection()
    {
        if (work is not null || !HasLinked) return false;
        var whole = Whole([.. selection]);
        if (whole.Count == selection.Count) return false;
        selection.Clear();
        selection.AddRange(whole);
        return true;
    }

    /// <summary>Without placed prefabs of which a part is in a locked layer: they would come apart.</summary>
    private int[] OnlyWhole(int[] objects)
    {
        if (work is not null || !HasLinked || Terrain is not { } t) return objects;
        var held = objects.Select(k => t.World.Objects[k].Group).Where(g => g != 0).Distinct().Where(g => !GroupObjects.GetValueOrDefault(g, []).All(CanEdit)).ToHashSet();
        return held.Count == 0 ? objects : [.. objects.Where(k => !held.Contains(t.World.Objects[k].Group))];
    }

    /// <summary>Without the objects of linked prefabs, which keep their shape; says so when that leaves some out.</summary>
    private int[] NotLinked(int[] objects)
    {
        if (!HasLinked) return objects;
        int[] free = [.. objects.Where(k => !IsLinked(k))];
        if (free.Length < objects.Length) Warn(Tr("A linked prefab stays as it is made. Double-click it to change it, or release it first."));
        return free;
    }

    /// <summary>
    /// Single objects of linked prefabs that something else moves (a check that puts them on the ground) are own changes of those prefabs.
    /// Comes before they move.
    /// </summary>
    private IEdit KeepingOwn(IEdit edit, int[] objects, Matrix4x4[] after)
    {
        if (work is not null || !HasLinked || Terrain is not { } t) return edit;
        var world = t.World;
        var changed = new List<PlacedPrefab>();
        foreach (var g in Enumerable.Range(0, objects.Length).Where(i => world.Objects[objects[i]].Group != 0).GroupBy(i => world.Objects[objects[i]].Group))
        {
            if (LinkedOf(g.Key) is not { } p || g.Count() == ObjectsOfLinked(p).Count || FrameOf(p) is not { } frame) continue;
            var own = p.Own.ToDictionary(i => i.Part);
            foreach (int i in g)
            {
                int part = world.Objects[objects[i]].Part;
                own[part] = frame.Read(world, objects[i], part, p.Parts.Values, after[i]);
            }
            changed.Add(p with { Own = [.. own.Values] });
        }
        return changed.Count == 0 ? edit : new CompositeEdit(edit.Name, ChangePlacedPrefabs.Set("", world, changed), edit);
    }

    /// <summary>New objects made from others: whole placed prefabs among them become others of the same prefab; while one is edited, all join it.</summary>
    /// <param name="made">The copies, still with the group and part of what they were copied from.</param>
    private PlacedPrefab[] Join(WorldObject[] made, Func<int, PlacedPrefab?> from)
    {
        if (Terrain is not { } t) return [];
        if (work is not null)
        {
            for (int i = 0; i < made.Length; i++) (made[i].Group, made[i].Part) = (work.Id, Prefab.NewPart());
            return [];
        }
        var placed = new Dictionary<int, PlacedPrefab?>();
        int next = 0;
        for (int i = 0; i < made.Length; i++)
        {
            int g = made[i].Group;
            if (g == 0) continue;
            if (!placed.TryGetValue(g, out var p))
            {
                if (next == 0) next = t.World.NewPlacedId();
                placed[g] = p = from(g) is { } old ? old with { Id = next++ } : null;
            }
            (made[i].Group, made[i].Part) = p is null ? (0, 0) : (p.Id, made[i].Part);
        }
        return [.. placed.Values.OfType<PlacedPrefab>()];
    }

    // ---- One that is selected ----

    /// <summary>Selects one of them, or all placed with its prefab.</summary>
    public void SelectLinked(PlacedPrefab p, bool all = false)
    {
        if (work is not null) return;
        if (!IsTransformTool) Tool = EditTool.Select;
        Select((all ? SameLinked(p) : [p]).SelectMany(ObjectsOfLinked).ToArray());
    }

    /// <summary>Metres its objects stand higher than on the ground.</summary>
    public float HeightOf(PrefabFrame f) => f.OnGround || Terrain is not { } t ? f.Level : f.Level - t.World.Heights.SurfaceHeight(f.At.X, f.At.Y);

    /// <summary>Puts one somewhere else, turned otherwise or higher, as the inspector's fields say.</summary>
    public void PlaceLinkedAt(string name, PlacedPrefab p, Vector2? at = null, float? heading = null, float? height = null)
    {
        if (Terrain is not { } t || FrameOf(p) is not { } f) return;
        int[] objects = [.. ObjectsOfLinked(p)];
        if (!objects.All(CanEdit)) return;
        var world = t.World;
        var way = (at ?? f.At) - f.At;
        float turn = (heading ?? f.Heading) - f.Heading, up = height is { } h ? h - HeightOf(f) : 0;
        var pivot = new Vector3(f.At.X, 0, f.At.Y);
        SetTransforms(name, objects, [.. objects.Select(k =>
        {
            var (was, center) = (world.Objects[k].Transform, CenterOf(k));
            var m = turn == 0 ? was : Placement.TurnAbout(was, pivot, turn);
            m.Translation += new Vector3(way.X, 0, way.Y);
            if (StandOnGround && (turn != 0 || way != Vector2.Zero)) m = Placement.SetHeightAboveGround(m, center, Placement.HeightAboveGround(was, center, world.Heights), world.Heights);
            m.Translation += new Vector3(0, up, 0);
            return m;
        })]);
    }

    /// <summary>Makes ordinary objects of it; they no longer follow the prefab.</summary>
    public void ReleaseLinked(IReadOnlyList<PlacedPrefab> which)
    {
        if (Terrain is not { } t || History is null || work is not null) return;
        int[] objects = [.. which.SelectMany(ObjectsOfLinked)];
        if (objects.Length == 0) return;
        string what = which.Count == 1 ? NameOf(which[0]) : Tr($"{which.Count:N0} prefabs");
        History.Do(new ReleasePrefabs(Tr($"Release {what}"), objects));
        Select(objects);
        Info(Tr($"Released {what}: {Count(objects.Length)} on their own now."));
    }

    // ---- Following the prefab ----

    /// <summary>The prefab on this computer holds other objects than the one it was placed with.</summary>
    public bool IsOlder(PlacedPrefab p) => Prefabs.FindId(p.Of.Id) is { } s && !s.Prefab.SameItems(p.Of);

    /// <summary>Changed on its own: from then on it stays as it is when the prefab changes, until it is reset or updated by hand.</summary>
    public bool IsOnItsOwn(PlacedPrefab p) => Terrain is { } t && p.Differences(t.World, ObjectsOfLinked(p)) > 0;

    /// <summary>Those that are older than their prefab and were not left so on purpose, nor changed on their own.</summary>
    public IReadOnlyList<PlacedPrefab> OlderToAsk { get; private set; } = [];

    /// <summary>What the bar over the scene says about them; empty for nothing.</summary>
    public string OlderText
    {
        get
        {
            if (OlderToAsk.Count == 0 || work is not null) return "";
            var names = OlderToAsk.Select(NameOf).Distinct().ToList();
            string changed = names.Count == 1
                ? olderAtOpen ? Tr($"{names[0]} was changed since this terrain was last open.") : Tr($"{names[0]} was changed.")
                : olderAtOpen ? Tr($"{string.Join(", ", names)} were changed since this terrain was last open.") : Tr($"{string.Join(", ", names)} were changed.");
            return changed + " " + (OlderToAsk.Count == 1 ? Tr("1 is placed here as it was before.") : Tr($"{OlderToAsk.Count:N0} are placed here as they were before."));
        }
    }
    public bool AsksOlder => OlderText.Length > 0;

    private bool olderAtOpen;

    private void LookForOlder()
    {
        OlderToAsk = HasLinked ? [.. LinkedList.Where(p => IsOlder(p) && p.Left != Prefabs.FindId(p.Of.Id)!.Prefab.Print && !IsOnItsOwn(p))] : [];
        OnPropertyChanged(nameof(OlderText));
        OnPropertyChanged(nameof(AsksOlder));
    }

    /// <summary>The answer to the bar: they follow their prefabs.</summary>
    public void UpdateOlder() => UpdateLinked(OlderToAsk);

    /// <summary>The other answer: they stay as they are, and nothing is asked until the prefab changes again.</summary>
    public void LeaveOlder()
    {
        if (Terrain is not { } t || History is null || OlderToAsk.Count == 0) return;
        History.Do(ChangePlacedPrefabs.Set(Tr("Leave the older prefabs as they are"), t.World, OlderToAsk.Select(p => p with { Left = Prefabs.FindId(p.Of.Id)!.Prefab.Print }).ToList()));
    }

    /// <summary>Makes placed prefabs as the prefab on this computer is now; what was changed in one of them only stays.</summary>
    public void UpdateLinked(IReadOnlyList<PlacedPrefab> which)
    {
        if (which.Count == 0) return;
        string what = which.Select(NameOf).Distinct().ToList() is { Count: 1 } one ? one[0] : Tr($"{which.Count:N0} prefabs");
        int done = Follow(Tr($"Update {what}"), which.Select(p => (p, Prefabs.FindId(p.Of.Id)?.Prefab ?? p.Of)).ToList());
        if (done > 0) Info(done == 1 ? Tr($"Updated {what}.") : Tr($"Updated {what} in {done:N0} places."));
    }

    /// <summary>Takes back what was changed in one of them only: it is as the prefab is now, and follows it again.</summary>
    public void ResetLinked(PlacedPrefab p) => Follow(Tr($"Reset {NameOf(p)}"), [(p, Prefabs.FindId(p.Of.Id)?.Prefab ?? p.Of)], anew: true);

    /// <summary>Another prefab in the place of this one, turned as it is.</summary>
    public void SwapLinked(PlacedPrefab p, StoredPrefab other)
    {
        if (Follow(Tr($"Replace {NameOf(p)} with {other.Name}"), [(p, other.Prefab)], anew: true) > 0) Info(Tr($"Replaced {NameOf(p)} with {other.Name}."));
    }

    private int Follow(string name, IReadOnlyList<(PlacedPrefab Placed, Prefab To)> which, bool anew = false)
    {
        if (Terrain is not { } t || History is null || work is not null) return 0;
        FinishPending();
        var update = new PrefabUpdate(t.World, ModelFor);
        AddFollowing(update, which, anew);
        if (update.Count == 0) return 0;
        History.Do(new CompositeEdit(name, [.. update.Edits()]));
        return update.Count;
    }

    private void AddFollowing(PrefabUpdate update, IReadOnlyList<(PlacedPrefab Placed, Prefab To)> which, bool anew = false)
    {
        int held = 0;
        foreach (var (p, to) in which)
            if (!ObjectsOfLinked(p).All(CanChange)) held++;
            else update.Add(p, ObjectsOfLinked(p), to, anew);
        if (held > 0) Warn(held == 1 ? Tr("One of them is in a locked layer and stays as it is.") : Tr($"{held:N0} of them are in locked layers and stay as they are."));
    }

    /// <summary>In no locked layer, whatever is being edited.</summary>
    private bool CanChange(int k) => Terrain is { } t && !((uint)t.World.Objects[k].Layer < (uint)t.World.Layers.Count && t.World.Layers[t.World.Objects[k].Layer].Locked);

    // ---- One open for changes ----

    /// <param name="Start">Its objects as they were, to know which were changed.</param>
    private sealed record PrefabWork(PlacedPrefab Placed, PrefabFrame Frame, Dictionary<int, (int Model, Matrix4x4 At)> Start)
    {
        public int Id => Placed.Id;
    }
    private PrefabWork? work;

    /// <summary>The placed prefab that is open; its objects can be changed one by one, and nothing else can.</summary>
    public PlacedPrefab? EditedPrefab => work?.Placed;
    public bool IsEditingPrefab => work is not null;
    public string EditedName => work is { } w ? Tr("Editing ") + NameOf(w.Placed) : "";

    /// <summary>How many the change would reach.</summary>
    public string EditedNote
    {
        get
        {
            if (work is not { } w) return "";
            if (IsOlder(w.Placed)) return Tr("this one is older than the prefab");
            var same = SameLinked(w.Placed);
            if (same.Count == 1) return Tr("the only one placed");
            int alone = same.Count(p => p.Id != w.Id && IsOnItsOwn(p));
            return alone == 0 ? Tr($"{same.Count:N0} are placed") : Tr($"{same.Count:N0} are placed, {alone:N0} changed alone");
        }
    }

    /// <summary>One that is older would take back what was changed in the prefab since.</summary>
    public bool CanApplyToAll => work is { } w && !IsOlder(w.Placed);
    public string ApplyTip => work is null || CanApplyToAll ? Tr("Changes the prefab, and with it every placed one that was not changed on its own (Enter)") : Tr("This one is older than the prefab. Update it first, then change it for all.");

    /// <summary>"15, 1 added".</summary>
    public string EditedObjects
    {
        get
        {
            if (work is not { } w || Terrain is not { } t) return "";
            var now = ObjectsOfLinked(w.Placed);
            int added = now.Count(k => !w.Start.ContainsKey(k)), gone = w.Start.Count - (now.Count - added);
            int changed = now.Count(k => w.Start.TryGetValue(k, out var s) && !(s.Model == t.World.Objects[k].ModelIndex && s.At == t.World.Objects[k].Transform));
            return string.Join(", ", new[] { now.Count.ToString("N0", Inv), changed > 0 ? Tr($"{changed:N0} changed") : "", added > 0 ? Tr($"{added:N0} added") : "", gone > 0 ? Tr($"{gone:N0} taken out") : "" }.Where(s => s.Length > 0));
        }
    }

    /// <summary>Opens one: from now on its objects are picked one by one.</summary>
    public bool EditPrefab(PlacedPrefab p)
    {
        if (Terrain is not { } t || History is null || work is not null || FrameOf(p) is not { } frame) return false;
        var objects = ObjectsOfLinked(p);
        if (!objects.All(CanEdit)) { Warn(Tr("The prefab is in a locked layer.")); return false; }
        if (!IsTransformTool) Tool = EditTool.Select;
        History.Begin();
        work = new(p, frame, objects.ToDictionary(k => k, k => (t.World.Objects[k].ModelIndex, t.World.Objects[k].Transform)));
        ClearSelection();
        WorkChanged();
        return true;
    }

    private void WorkChanged()
    {
        View.Dim = work is null ? 0 : 1;
        foreach (var name in new[] { nameof(EditedPrefab), nameof(IsEditingPrefab), nameof(EditedName), nameof(EditedNote), nameof(EditedObjects), nameof(CanApplyToAll), nameof(ApplyTip), nameof(OlderText), nameof(AsksOlder) }) OnPropertyChanged(name);
        SelectionChanged?.Invoke(); // what is lit is something else now
        LinkedChanged?.Invoke();
        RaiseHistoryState();
        ViewChanged?.Invoke();
    }

    /// <summary>Leaves the prefab; its objects are selected as a whole again.</summary>
    private void CloseWork(PrefabWork w)
    {
        work = null;
        groupObjects = null;
        frames.Clear();
        footprints.Clear();
        if (IsTransformTool) Select(ObjectsOfLinked(w.Placed)); else ClearSelection();
        WorkChanged();
    }

    /// <summary>The one that is open with what was changed in it, as changes of its own.</summary>
    private PlacedPrefab Captured(PrefabWork w)
    {
        var world = Terrain!.World;
        var of = w.Placed.Of.Items.ToDictionary(i => i.Part);
        var own = w.Placed.Own.ToDictionary(i => i.Part);
        var there = new HashSet<int>();
        foreach (int k in ObjectsOfLinked(w.Placed))
        {
            var o = world.Objects[k];
            there.Add(o.Part);
            if (w.Placed.Parts.ContainsKey(o.Part) && w.Start.TryGetValue(k, out var was) && was.Model == o.ModelIndex && was.At == o.Transform) continue;
            own[o.Part] = w.Frame.Read(world, k, o.Part, w.Placed.Parts.Values);
        }
        return w.Placed with { Own = [.. own.Values.Where(i => there.Contains(i.Part) && !(of.TryGetValue(i.Part, out var same) && same == i))] };
    }

    /// <summary>The prefab with the objects of one of them, in the order they had.</summary>
    private Prefab MadeFrom(PlacedPrefab p)
    {
        var there = ObjectsOfLinked(p).Select(k => Terrain!.World.Objects[k].Part).ToHashSet();
        return p.Of.With(p.Of.Items.Select(i => p.Parts[i.Part]).Concat(p.Own.Where(i => !p.Of.Items.Exists(o => o.Part == i.Part))).Where(i => there.Contains(i.Part)));
    }

    private bool NothingLeft(PrefabWork w)
    {
        if (ObjectsOfLinked(w.Placed).Count > 0) return false;
        Warn(Tr("Nothing is left of the prefab. Undo, or cancel."));
        return true;
    }

    /// <summary>Done: the prefab becomes what this one is now, and all of them follow, except those changed on their own.</summary>
    public void ApplyToAll()
    {
        if (work is not { } w || Terrain is not { } t || History is null || !CanApplyToAll) return;
        FinishPending();
        if (NothingLeft(w)) return;
        var name = NameOf(w.Placed);
        var made = MadeFrom(Captured(w));
        if (made.SameItems(w.Placed.Of) && w.Placed.Own.Count == 0) { CancelPrefabEdit(); return; }
        var update = new PrefabUpdate(t.World, ModelFor);
        update.Take(new PlacedPrefab(w.Id, made));
        var others = SameLinked(w.Placed).Where(p => p.Id != w.Id).ToList();
        int alone = others.RemoveAll(IsOnItsOwn);
        work = null; // the others may be changed now
        AddFollowing(update, [.. others.Select(p => (p, made))]);
        IEdit[] steps = [.. update.Edits()];
        if (Prefabs.FindId(made.Id) is { } stored) steps = [.. steps, new KeepPrefab(this, stored.Prefab, made)];
        History.Fold(Tr($"Change the prefab {name}"), steps);
        CloseWork(w);
        Info((update.Count == 1 ? Tr($"Changed the prefab {name}.") : Tr($"Changed the prefab {name}: {update.Count:N0} placed ones follow it."))
            + (alone == 0 ? "" : " " + (alone == 1 ? Tr("1 was changed on its own and stays as it is.") : Tr($"{alone:N0} were changed on their own and stay as they are."))));
    }

    /// <summary>Done: what was changed stays in this one, which no longer follows the prefab (<see cref="IsOnItsOwn"/>).</summary>
    public void KeepForThisOne()
    {
        if (work is not { } w || Terrain is not { } t || History is null) return;
        FinishPending();
        if (History.Gathered == 0) { CancelPrefabEdit(); return; }
        var own = Captured(w);
        var name = NameOf(w.Placed);
        History.Fold(Tr($"Change this {name}"), ChangePlacedPrefabs.Set("", t.World, [own]));
        CloseWork(w);
        Info(Tr($"Changed only this {name}. It stays like this when the prefab changes."));
    }

    /// <summary>As it was before it was opened.</summary>
    public void CancelPrefabEdit()
    {
        if (work is not { } w || History is null) return;
        History.RollBack();
        CloseWork(w);
    }

    /// <summary>Escape: with changes made it asks first, for they cannot be brought back.</summary>
    public async Task LeavePrefabEditAsync()
    {
        if (work is not { } w || History is null) return;
        FinishPending();
        if (History.Gathered > 0 && Dialogs is { } d && !await d.ConfirmAsync(Tr("Cancel"), Tr($"Take back what you changed in {NameOf(w.Placed)}?"), Tr("Take back"))) return;
        if (work == w) CancelPrefabEdit();
    }

    /// <summary>What was changed becomes a prefab of its own, and this one is the first placed with it.</summary>
    public async Task SaveEditedAsNewAsync()
    {
        if (work is not { } w || Terrain is not { } t || History is null || Dialogs is not { } d) return;
        FinishPending();
        if (NothingLeft(w)) return;
        string of = NameOf(w.Placed), suggested = of + " 2";
        for (int i = 3; Prefabs.Find(suggested) is not null; i++) suggested = $"{of} {i}";
        var name = (await d.AskTextAsync(Tr("Save as a new prefab"), Tr("Name of the prefab"), suggested))?.Trim();
        if (string.IsNullOrEmpty(name) || work != w) return;
        if (Prefabs.Find(name) is { } other) { Warn(Tr($"There is a prefab {other.Name} already.")); return; }
        try
        {
            var stored = Prefabs.Save(MadeFrom(Captured(w)).Named(name, Guid.NewGuid().ToString("N")));
            History.Fold(Tr($"Make {name} of {of}"), ChangePlacedPrefabs.Set("", t.World, [new PlacedPrefab(w.Id, stored.Prefab)]));
            CloseWork(w);
            Info(Tr($"Saved the prefab {name}. This one is linked to it now."));
            PrefabSaved?.Invoke(stored);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Error(Tr($"Could not save the prefab {name}: {e.Message}")); }
    }

    /// <summary>Another tool, or saving: what was changed so far stays in this one. It can be opened again and applied to all.</summary>
    private void FinishPrefabEdit()
    {
        if (work is null) return;
        if (History is null || ObjectsOfLinked(work.Placed).Count == 0) CancelPrefabEdit(); else KeepForThisOne();
    }

    /// <summary>The file of the prefab goes with the step, so undo brings back both.</summary>
    private sealed class KeepPrefab(EditorSession session, Prefab before, Prefab after) : IEdit
    {
        public string Name => "";
        public ObjectChange Apply(World.TerrainWorld world) => Write(before, after);
        public ObjectChange Revert(World.TerrainWorld world) => Write(after, before);

        private ObjectChange Write(Prefab from, Prefab to)
        {
            try
            {
                if (session.Prefabs.FindId(to.Id) is { } now && now.Prefab.SameItems(from)) session.Prefabs.Change(to); // changed since: that is kept
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { session.Error(Tr($"Could not save the prefab {to.Name}: {e.Message}")); }
            return ObjectChange.None;
        }
    }

    // ---- Told of changes ----

    private void ForgetLinked()
    {
        work = null;
        View.Dim = 0;
        groupObjects = null;
        frames.Clear();
        footprints.Clear();
        olderAtOpen = true;
        foreach (var name in new[] { nameof(EditedPrefab), nameof(IsEditingPrefab) }) OnPropertyChanged(name);
        LookForOlder();
        LinkedChanged?.Invoke();
    }

    private void LinkedChangedBy(ObjectChange change)
    {
        if (work is not null) { OnPropertyChanged(nameof(EditedObjects)); OnPropertyChanged(nameof(EditedNote)); }
        if (!change.Structure && !change.Prefabs) return;
        LookForOlder();
        LinkedChanged?.Invoke();
    }

    private void OnPrefabsStored()
    {
        olderAtOpen = false;
        if (!HasLinked) return;
        LookForOlder();
        if (work is not null) foreach (var name in new[] { nameof(EditedName), nameof(EditedNote), nameof(CanApplyToAll), nameof(ApplyTip) }) OnPropertyChanged(name);
        LinkedChanged?.Invoke();
    }
}
