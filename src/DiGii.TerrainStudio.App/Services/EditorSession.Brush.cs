using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What a stroke of the object brush does.</summary>
public enum BrushMode
{
    Paint,
    /// <summary>Takes out what the mix holds, from every layer that is shown and not locked (Ctrl).</summary>
    EraseMix,
    /// <summary>Takes out everything of the layer the brush paints into (Shift).</summary>
    EraseLayer,
}

/// <summary>The object brush: its settings and mix, what it would place under the mouse, and its strokes as undo steps.</summary>
public sealed partial class EditorSession
{
    private sealed class Stroke
    {
        public required BrushMode Mode { get; init; }
        public required int Layer { get; init; }
        public required int First { get; init; }                 // the first object this stroke added
        public HashSet<(int, int)> Done { get; } = new();
        public List<int> Erased { get; } = new();
        public Vector2 Last { get; set; }
    }

    private readonly Dictionary<string, ModelInfo> brushModels = new(StringComparer.OrdinalIgnoreCase);
    private ObjectIndex? objectIndex;
    private Stroke? stroke;
    private ulong brushSeed = (ulong)Random.Shared.NextInt64();
    private bool brushUnsaved;

    /// <summary>What the next stroke scatters by; tests set it to get the same objects every time.</summary>
    internal ulong BrushSeed { get => brushSeed; set => brushSeed = value; }

    /// <summary>The brush in use; it is kept between starts. Call <see cref="BrushEdited"/> after changing it.</summary>
    public BrushSettings Brush => Settings.Brush;

    /// <summary>The brush's settings or mix changed.</summary>
    public event Action? BrushChanged;

    public bool IsBrush => Tool == EditTool.Brush;

    /// <summary>What the brush does under the mouse, or why it cannot paint; shown in the scene and in its panel.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string brushText = "";

    /// <summary>The brush takes its models out instead of placing them, without a key held.</summary>
    [ObservableProperty] private bool brushErases;

    public bool IsStroking => stroke is not null;

    public void BrushEdited()
    {
        Brush.Clamp();
        brushUnsaved = true;
        BrushChanged?.Invoke();
    }

    /// <summary>Writes the brush to the settings file if it changed since.</summary>
    public void SaveBrush()
    {
        if (!brushUnsaved) return;
        brushUnsaved = false;
        Settings.Save();
    }

    private void ForgetBrushTerrain()
    {
        stroke = null;
        objectIndex = null;
        brushModels.Clear();
    }

    // ---- The mix ----

    /// <summary>Puts a model or template into the brush's mix, with the average share of the others.</summary>
    public bool AddToBrush(string path, string name, ObjectTemplate? template)
    {
        if (!AddToMix(Brush, path, name, template)) return false;
        BrushEdited();
        return true;
    }

    internal bool AddToMix(BrushSettings mix, string path, string name, ObjectTemplate? template)
    {
        var item = template is not null ? BrushItem.From(template) : new BrushItem { Name = name, Path = ModelLibrary.Normalize(path) };
        if (Has(mix, item.Path, item.Name))
        {
            Info(Tr($"{item.Name} is in the mix already."));
            return false;
        }
        item.Share = mix.Items.Count > 0 ? mix.Items.Average(i => i.Share) : 50;
        mix.Items.Add(item);
        return true;
    }

    private static bool Has(BrushSettings mix, string path, string? name) => mix.Items.Any(i =>
        string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase) && (name is null || string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// The models of the selected objects join a mix. An empty mix gets them in the shares they have among the
    /// selected objects; in another the new ones share an average place each, so what is there keeps its proportions.
    /// </summary>
    internal int AddSelectionTo(BrushSettings mix)
    {
        if (Terrain is not { } t || selection.Count == 0) { Warn(Tr("Select some objects in the scene first: their models then join the mix.")); return 0; }
        var groups = selection.GroupBy(k => t.World.Objects[k].ModelIndex).OrderByDescending(g => g.Count()).ToList();
        var fresh = groups.Where(g => !Has(mix, t.World.Models[g.Key].Path, null)).ToList();
        if (fresh.Count == 0) { Info(Tr("The models of the selected objects are in the mix already.")); return 0; }
        float average = mix.Items.Count > 0 ? mix.Items.Average(i => i.Share) : 0, count = fresh.Sum(g => g.Count());
        foreach (var g in fresh)
        {
            var m = t.World.Models[g.Key];
            mix.Items.Add(new BrushItem { Name = m.Name, Path = m.Path, Share = average > 0 ? average : MathF.Max(0.5f, 100 * g.Count() / count) });
        }
        Info(fresh.Count == 1 ? Tr($"Added {t.World.Models[fresh[0].Key].Name} to the mix.") : Tr($"Added {fresh.Count} models to the mix."));
        return fresh.Count;
    }

    /// <summary>The brush paints what is selected as well.</summary>
    public void BrushFromSelection()
    {
        if (AddSelectionTo(Brush) > 0) BrushEdited();
    }

    /// <summary>The saved brush the one in use came from, or null when it has not been saved.</summary>
    public BrushSettings? SavedBrush => Brush.Name.Length == 0 ? null : FindBrush(Brush.Name);

    /// <summary>
    /// The brush in use holds something that is saved nowhere: it differs from the saved one, or has a mix and no
    /// name. A saved brush only changes by saving it again.
    /// </summary>
    public bool BrushHasChanges => SavedBrush is { } saved ? !Brush.SameAs(saved) : Brush.Items.Count > 0;

    public BrushSettings? FindBrush(string name) => Settings.Brushes.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Starts an empty brush without a name, of the same size.</summary>
    public void NewBrush()
    {
        Settings.Brush = new BrushSettings { Radius = Brush.Radius };
        BrushEdited();
    }

    /// <summary>Keeps the brush under a name; one of the same name is replaced.</summary>
    public void SaveBrushAs(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return;
        Brush.Name = name;
        Settings.Brushes.RemoveAll(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
        Settings.Brushes.Add(Brush.Copy());
        Settings.Brushes.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        BrushEdited();
        SaveBrush();
    }

    public void LoadBrush(string name)
    {
        if (FindBrush(name) is not { } saved) return;
        Settings.Brush = saved.Copy();
        BrushEdited();
    }

    /// <summary>Deletes a saved brush; when it is the one in use, an empty one takes its place.</summary>
    public void DeleteBrush(string name)
    {
        if (Settings.Brushes.RemoveAll(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)) == 0) return;
        if (string.Equals(Brush.Name, name, StringComparison.OrdinalIgnoreCase)) NewBrush();
        else BrushEdited();
        SaveBrush();
    }

    /// <summary>What is known of an item's model; null when its file is missing or cannot be read (it is then left out).</summary>
    public ModelInfo? BrushModel(BrushItem item)
    {
        if (Terrain is not { } t) return null;
        ModelInfo? m;
        if (t.World.Models.TryGetIndex(item.Path, out int known))
        {
            m = t.World.Models[known];
        }
        else if (!brushModels.TryGetValue(item.Path, out m))
        {
            brushModels[item.Path] = m = new ModelInfo(item.Path);
            if (t.Drive is { } drive) ModelBoundsReader.Read(m, drive);
        }
        return m.Problem is null ? m : null;
    }

    private ModelInfo?[] BrushModels() => Brush.Items.Select(BrushModel).ToArray();

    // ---- Painting ----

    /// <summary>Why the brush cannot work now, or null.</summary>
    public string? BrushProblem(BrushMode mode = BrushMode.Paint)
    {
        if (Terrain is not { } t) return Tr("No terrain open");
        var layer = t.World.Layers[ActiveLayer];
        if (mode != BrushMode.EraseMix)
        {
            if (layer.Locked) return Tr($"Layer {layer.Name} is locked");
            if (!layer.Visible) return Tr($"Layer {layer.Name} is hidden");
        }
        if (mode == BrushMode.EraseLayer) return null;
        if (mode == BrushMode.Paint && !SurfacesKnown(Brush)) return Tr("Reading the surfaces of the ground…");
        if (mode == BrushMode.Paint && Brush.AsksForSurface && Mask is null) return Tr("The surfaces of the ground could not be read");
        if (mode == BrushMode.Paint && Brush.SurfaceProblem(t.World) is { } surfaces) return surfaces;
        if (Brush.Items.Count == 0) return Tr("The brush is empty: drag models from Assets into it");
        if (!Brush.Items.Any(i => i.Share > 0 && BrushModel(i) is not null)) return Tr("None of the brush's models can be placed");
        return null;
    }

    /// <summary>For a mix that only stands on some surfaces the mask has to be read, which begins here; false until it is.</summary>
    private bool SurfacesKnown(BrushSettings mix)
    {
        if (!mix.AsksForSurface || Mask is not null) return true;
        if (!maskFailed) _ = EnsureMaskAsync();
        return !IsGroundBusy;
    }

    private ObjectBrush BrushOn(World.TerrainWorld world) => new(world, objectIndex ??= new ObjectIndex(world));

    /// <summary>The objects a click at a place would add (exactly those), and <see cref="BrushText"/> to match.</summary>
    public IReadOnlyList<BrushPlacement> PreviewBrush(Vector3? ground, BrushMode mode)
    {
        if (Terrain is not { } t) { BrushText = ""; return []; }
        if (BrushProblem(mode) is { } problem) { BrushText = problem; return []; }
        string layer = t.World.Layers[ActiveLayer].Name;
        if (mode == BrushMode.EraseMix) { BrushText = Tr("Erases the brush's models from all open layers"); return []; }
        if (mode == BrushMode.EraseLayer) { BrushText = Tr($"Erases everything in {layer}"); return []; }
        if (ground is not { } g) { BrushText = Tr($"Paints into {layer}"); return []; }
        var at = new Vector2(g.X, g.Z);
        var placed = BrushOn(t.World).Fill(Brush, BrushModels(), at, at, brushSeed);
        BrushText = Tr($"{placed.Count:N0} object{(placed.Count == 1 ? "" : "s")} under the brush, into {layer}");
        return placed;
    }

    /// <summary>The mouse button went down: a stroke starts and fills the first circle.</summary>
    public bool BeginStroke(Vector3 ground, BrushMode mode)
    {
        if (Terrain is not { } t || History is null) return false;
        EndStroke();
        if (BrushProblem(mode) is { } problem) { Warn(problem + "."); return false; }
        stroke = new Stroke { Mode = mode, Layer = ActiveLayer, First = t.World.Objects.Count, Last = new Vector2(ground.X, ground.Z) };
        StrokeTo(ground);
        return true;
    }

    /// <summary>The brush moved on: the ground between the last place and this one is filled (or cleared).</summary>
    public void StrokeTo(Vector3 ground)
    {
        if (stroke is not { } s || Terrain is not { } t) return;
        var world = t.World;
        var to = new Vector2(ground.X, ground.Z);
        var brush = BrushOn(world);
        List<int> changed;
        if (s.Mode == BrushMode.Paint)
        {
            var models = BrushModels();
            var placed = brush.Fill(Brush, models, s.Last, to, brushSeed, s.Done);
            changed = new List<int>(placed.Count);
            foreach (var p in placed)
            {
                changed.Add(world.Objects.Count);
                world.Objects.Add(new WorldObject(world.NewObjectId(), world.Models.Adopt(models[p.Item]!), p.Transform, s.Layer));
            }
        }
        else
        {
            changed = brush.Covered(Brush.Radius, s.Last, to, EraseFilter(s));
            foreach (int k in changed)
            {
                var o = world.Objects[k];
                o.Deleted = true;
                world.Objects[k] = o;
            }
            s.Erased.AddRange(changed);
        }
        s.Last = to;
        if (changed.Count > 0) ObjectsChanged?.Invoke(new ObjectChange(changed, Structure: true));
        int n = s.Mode == BrushMode.Paint ? world.Objects.Count - s.First : s.Erased.Count;
        BrushText = Tr($"{(s.Mode == BrushMode.Paint ? Tr("Painted") : Tr("Erased"))} {n:N0} object{(n == 1 ? "" : "s")}, {(s.Mode == BrushMode.EraseMix ? Tr("all open layers") : world.Layers[s.Layer].Name)}");
    }

    private Func<WorldObject, bool> EraseFilter(Stroke s)
    {
        var world = Terrain!.World;
        if (s.Mode == BrushMode.EraseLayer) return o => o.Layer == s.Layer;
        var mix = new HashSet<int>();
        foreach (var i in Brush.Items) if (world.Models.TryGetIndex(i.Path, out int m)) mix.Add(m);
        var open = world.Layers.Select(l => l.Visible && !l.Locked).ToArray();
        return o => mix.Contains(o.ModelIndex) && ((uint)o.Layer >= (uint)open.Length || open[o.Layer]);
    }

    /// <summary>The mouse button was let go: the whole stroke is one undo step.</summary>
    public void EndStroke()
    {
        if (stroke is not { } s || Terrain is not { } t || History is null) { stroke = null; return; }
        stroke = null; // first: recording it tells listeners, who may ask
        int added = t.World.Objects.Count - s.First;
        if (s.Mode == BrushMode.Paint && added > 0)
        {
            brushSeed = brushSeed * 6364136223846793005 + 1442695040888963407; // the next stroke scatters anew
            History.Record(AddObjects.Added(added == 1 ? Tr("Paint object") : Tr($"Paint {added:N0} objects"), t.World, s.First), new ObjectChange(Enumerable.Range(s.First, added).ToArray(), Structure: true));
        }
        else if (s.Erased.Count > 0)
        {
            var erased = s.Erased.ToArray();
            IEdit erase = new DeleteObjects(erased, Tr("Erase"));
            var kept = KeptPlace.Of(t.World, erased);
            kept?.Apply(t.World);
            History.Record(kept is null ? erase : new CompositeEdit(erase.Name, kept, erase), new ObjectChange(erased, Structure: true, Zones: kept is not null));
        }
        SaveBrush();
    }

    /// <summary>Escape during a stroke: as if it had not begun.</summary>
    public void CancelStroke()
    {
        if (stroke is not { } s || Terrain is not { } t) { stroke = null; return; }
        stroke = null;
        IEdit? edit = s.Mode == BrushMode.Paint
            ? t.World.Objects.Count > s.First ? AddObjects.Added(Tr("Paint"), t.World, s.First) : null
            : s.Erased.Count > 0 ? new DeleteObjects(s.Erased.ToArray()) : null;
        if (edit is null) return;
        var change = edit.Revert(t.World);
        ObjectsChanged?.Invoke(change);
    }
}
