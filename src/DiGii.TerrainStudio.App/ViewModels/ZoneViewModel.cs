using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Zones;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The zone panel: what the zone picked in the scene is filled with, layer by layer.</summary>
public sealed partial class ZoneViewModel : Tool
{
    private const int MostWithoutAsking = 50_000;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private bool editing; // the change comes from this panel: its rows stay as they are
    private int shownZone;

    public ZoneViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Zone";
        Title = "Zone";
        Recipe = new SavedListViewModel(session, new Recipes(session));
        session.ZoneChanged += () => { if (!editing) Refresh(); };
        session.SurfacesLoaded += Refresh;
        session.ZoneOutlineChanged += () => OnPropertyChanged(nameof(Facts));
        session.LayersChanged += () => { if (!editing) Refresh(); };
        session.Thumbnails.Ready += (path, picture) => { foreach (var l in Layers) l.Scatter.ShowThumbnail(path, picture); };
        Refresh();
    }

    public EditorSession Session => session;
    internal Zone? Zone => session.SelectedZone;

    public bool HasZone => Zone is not null;
    public bool HasNoZone => Zone is null;
    public bool HasTerrain => session.Terrain is not null;

    /// <summary>A zone that is filled, not a clearing.</summary>
    public bool IsFilled => Zone is { KeepClear: false };
    public bool IsClearing => Zone is { KeepClear: true };

    public string Name
    {
        get => Zone?.Name ?? "";
        set
        {
            if (Zone is not { } z || value.Trim() is not { Length: > 0 } name || name == z.Name) { OnPropertyChanged(); return; }
            z.Name = name;
            session.ZoneEdited(Tr("Rename zone"));
            session.CommitZone();
        }
    }

    private int objects;
    public bool HasObjects => objects > 0;
    public string Facts => Zone is not { } z ? "" : EditorSession.AreaText(z.Area) + (z.KeepClear ? "" : Tr($", {objects.ToString("N0", Inv)} objects"));
    public string FillText => HasObjects ? Tr("Fill again") : Tr("Fill");

    /// <summary>The recipe in use and the saved ones.</summary>
    public SavedListViewModel Recipe { get; }

    public ObservableCollection<ZoneLayerViewModel> Layers { get; } = new();

    // ---- The outline ----

    private const double UnevenRange = 40;
    public string Uneven
    {
        get => ScatterViewModel.Text(Zone?.Recipe.UnevenEdge ?? 0);
        set { if (InspectorViewModel.TryParse(value, out double v)) SetRecipe(r => r.UnevenEdge = (float)v); else OnPropertyChanged(); }
    }
    public double UnevenSlider
    {
        get => Math.Min(100, 100 * (Zone?.Recipe.UnevenEdge ?? 0) / UnevenRange);
        set { if (Math.Abs(value - UnevenSlider) > 0.3) SetRecipe(r => r.UnevenEdge = (float)Math.Round(value / 100 * UnevenRange)); }
    }
    public bool UnevenChanged => session.SavedRecipe is { } s && Zone is { } z && s.UnevenEdge != z.Recipe.UnevenEdge;

    [RelayCommand]
    private void ResetUneven() { if (session.SavedRecipe is { } s) SetRecipe(r => r.UnevenEdge = s.UnevenEdge); }

    public string Seed
    {
        get => (Zone?.Seed ?? 0).ToString(Inv);
        set
        {
            if (Zone is not { } z || !ulong.TryParse(value.Trim(), NumberStyles.None, Inv, out ulong seed) || seed == z.Seed) { OnPropertyChanged(); return; }
            z.Seed = seed;
            Edited();
        }
    }

    /// <summary>The same mix scattered in another way.</summary>
    [RelayCommand]
    private void Shuffle()
    {
        if (Zone is not { } z) return;
        ulong seed;
        do seed = (ulong)Random.Shared.Next(1, 1000); while (seed == z.Seed);
        z.Seed = seed;
        Edited();
        session.CommitZone();
    }

    // ---- Places kept free ----

    public bool HasKept => Zone is { KeepClear: false, Kept.Length: > 0 };
    public string KeptNote => (Zone?.Kept.Length ?? 0).ToString("N0", Inv);
    public string KeptText => Zone?.Kept.Length == 1 ? Tr("1 object by hand") : Tr($"{KeptNote} objects by hand");

    [RelayCommand]
    private void LetGrow() => session.LetGrowAgain();

    // ---- Layers ----

    [RelayCommand]
    private void AddLayer()
    {
        if (Zone is not { } z) return;
        int id = z.Recipe.NewLayerId();
        foreach (var l in Layers) l.IsOpen = false;
        z.Recipe.Layers.Add(new ZoneLayer { Id = id, Name = FreeName(Tr("Layer ") + id) });
        LayersEdited(id);
    }

    /// <summary>A strip of its own along the outline, before all other layers.</summary>
    [RelayCommand]
    private void AddEdge()
    {
        if (Zone is not { } z || !CanAddEdge) return;
        var edge = ZoneRecipe.NewEdge(z.Recipe.NewLayerId());
        edge.Name = FreeName(edge.Name);
        foreach (var l in Layers) l.IsOpen = false;
        z.Recipe.Layers.Insert(0, edge);
        LayersEdited(edge.Id);
    }

    /// <summary>A zone has one edge at most.</summary>
    public bool CanAddEdge => Zone is { KeepClear: false } z && z.Recipe.Layers.All(l => l.Edge is null);

    private string FreeName(string name)
    {
        var taken = Zone!.Recipe.Layers.Select(l => l.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string free = name;
        for (int i = 2; taken.Contains(free); i++) free = $"{name} {i}";
        return free;
    }

    internal async Task RenameLayer(ZoneLayerViewModel row)
    {
        if (session.Dialogs is null) return;
        var name = (await session.Dialogs.AskTextAsync(Tr("Rename layer"), Tr("Name, for example \"Trees\""), row.Name))?.Trim();
        if (string.IsNullOrEmpty(name) || name == row.Name || Zone?.Recipe.Layers.FirstOrDefault(l => l.Id == row.Id) is not { } layer) return;
        layer.Into ??= session.ZoneTarget(layer) >= 0 ? layer.Name : null; // its objects stay in the layer they are in
        layer.Name = name;
        Edited();
        Refresh();
    }

    internal void CopyLayer(ZoneLayerViewModel row)
    {
        if (Zone is not { } z || z.Recipe.Layers.FindIndex(l => l.Id == row.Id) is not (>= 0 and var at)) return;
        var copy = z.Recipe.Layers[at].Copy();
        copy.Into ??= copy.Name;
        copy.Id = z.Recipe.NewLayerId();
        copy.Name = FreeName(copy.Name);
        z.Recipe.Layers.Insert(at + 1, copy);
        LayersEdited(copy.Id);
    }

    internal void MoveLayer(ZoneLayerViewModel row, int by)
    {
        if (Zone is not { } z || z.Recipe.Layers.FindIndex(l => l.Id == row.Id) is not (>= 0 and var at)) return;
        int to = at + by;
        if (to < 0 || to >= z.Recipe.Layers.Count || z.Recipe.Layers[to].Edge is not null) return; // the edge comes first
        (z.Recipe.Layers[at], z.Recipe.Layers[to]) = (z.Recipe.Layers[to], z.Recipe.Layers[at]);
        LayersEdited(0);
    }

    internal void RemoveLayer(ZoneLayerViewModel row)
    {
        if (Zone is not { } z || z.Recipe.Layers.RemoveAll(l => l.Id == row.Id) == 0) return;
        LayersEdited(0);
    }

    private void LayersEdited(int open)
    {
        Edited();
        Refresh();
        if (Layers.FirstOrDefault(l => l.Id == open) is { } row) row.IsOpen = true;
    }

    // ---- Filling ----

    [RelayCommand]
    private async Task Fill()
    {
        if (Zone is not { } z) return;
        if (EditorSession.ZoneEstimate(z) is > MostWithoutAsking and var many && session.Dialogs is { } dialogs &&
            !await dialogs.ConfirmAsync(Tr("Fill zone"), Tr($"{z.Name} gets about {many.ToString("N0", Inv)} objects. That takes a while and makes the terrain heavier."), Tr("Fill"))) return;
        session.FillZone();
    }

    [RelayCommand]
    private void Empty() => session.EmptyZone();

    [RelayCommand]
    private void Release() => session.ReleaseZone();

    /// <summary>Starts drawing, from the empty panel.</summary>
    [RelayCommand]
    private void Draw()
    {
        session.Tool = EditTool.Zone;
        session.ZoneMode = ZoneMode.Draw;
    }

    // ---- Keeping up ----

    private void SetRecipe(Action<ZoneRecipe> change)
    {
        if (Zone is not { } z) return;
        change(z.Recipe);
        Edited();
    }

    /// <summary>A value was changed here: it goes to the session, and everything shown is read anew.</summary>
    internal void Edited()
    {
        editing = true;
        try { session.ZoneEdited(); }
        finally { editing = false; }
        Recipe.RefreshState();
        OnPropertyChanged(string.Empty);
        foreach (var l in Layers) l.Raise();
    }

    private void Refresh()
    {
        var z = Zone;
        if (z?.Id != shownZone) Layers.Clear();
        bool first = z?.Id != shownZone;
        shownZone = z?.Id ?? 0;
        var ids = z?.Recipe.Layers.Select(l => l.Id).ToList() ?? [];
        if (!ids.SequenceEqual(Layers.Select(l => l.Id)))
        {
            var old = Layers.ToDictionary(l => l.Id);
            Layers.Clear();
            foreach (int id in ids) Layers.Add(old.GetValueOrDefault(id) ?? new ZoneLayerViewModel(this, session, id));
            if (first && Layers.Count > 0) Layers[0].IsOpen = true;
        }
        var counts = z is null ? [] : session.ZoneCounts(z);
        objects = counts.Sum();
        for (int i = 0; i < Layers.Count; i++) Layers[i].Refresh(counts[i]);
        Recipe.Refresh();
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The saved recipes as the list above the layers uses them.</summary>
    private sealed class Recipes(EditorSession session) : ISavedSettings
    {
        public string Kind => Tr("recipe");
        public string Example => Tr("Pine forest");
        public IEnumerable<string> Names => session.Settings.Recipes.Select(r => r.Name);
        public string Current => session.SelectedZone?.Recipe.Name ?? "";
        public bool HasChanges => session.SelectedZone is { } z && (session.SavedRecipe is { } saved ? !z.Recipe.SameAs(saved) : HasContent);
        public bool HasContent => session.SelectedZone?.Recipe.Layers.Any(l => l.Fill.Items.Count > 0) == true;
        public bool CanUndo => true;
        public void Load(string name) { if (session.FindRecipe(name) is { } saved) session.UseRecipe(saved, Tr("Use recipe ") + name); }
        public void SaveAs(string name) => session.SaveRecipeAs(name);
        public void New() => session.UseRecipe(new ZoneRecipe { Layers = [new ZoneLayer { Id = 1, Name = Tr("Trees") }] }, Tr("New recipe"));
        public void Delete(string name) => session.DeleteRecipe(name);
    }
}

/// <summary>One layer of the zone: its mix, how dense and in what groups it stands, and only where.</summary>
public sealed partial class ZoneLayerViewModel : ObservableObject
{
    private readonly ZoneViewModel owner;
    private readonly EditorSession session;
    private ZoneLayer last;
    private int count;

    public ZoneLayerViewModel(ZoneViewModel owner, EditorSession session, int id)
    {
        this.owner = owner;
        this.session = session;
        Id = id;
        last = owner.Zone!.Recipe.Layers.First(l => l.Id == id);
        Scatter = new ScatterViewModel(session, () => Layer.Fill, () => Saved?.Fill, owner.Edited);
        RefreshInto();
    }

    public int Id { get; }

    /// <summary>The layer as it is now; undo puts another object in its place.</summary>
    private ZoneLayer Layer => last = owner.Zone?.Recipe.Layers.FirstOrDefault(l => l.Id == Id) ?? last;
    private ZoneLayer? Saved => session.SavedRecipe?.Layers.FirstOrDefault(l => l.Id == Id);

    /// <summary>What it is filled with: the mix, density and rules it has in common with a brush.</summary>
    public ScatterViewModel Scatter { get; }

    [ObservableProperty] private bool isOpen;
    [ObservableProperty] private bool whereOpen;

    public string Name => Layer.Name;
    public bool Enabled { get => Layer.Enabled; set { if (value != Layer.Enabled) Set(l => l.Enabled = value); } }
    public string Note => !Enabled ? Tr("off") : count.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The map symbol of what it holds most of.</summary>
    public MapSymbol Symbol => Layer.Fill.Items.GroupBy(i => HierarchyViewModel.SymbolOf(ModelLibrary.Classify(i.Path))).MaxBy(g => g.Sum(i => i.Share))?.Key ?? MapSymbol.Layer;

    // ---- The zone's edge ----

    /// <summary>The layer is the zone's edge: it has a width, and no density or size of its own towards the edge.</summary>
    public bool IsEdge => Layer.Edge is not null;
    public bool IsInside => !IsEdge;
    private ZoneEdge Strip => Layer.Edge ?? new();
    private void SetEdge(Func<ZoneEdge, ZoneEdge> change) => Set(l => l.Edge = change(l.Edge ?? new()));

    public string StripWidth { get => ScatterViewModel.Text(Strip.Width); set => Number(value, (l, v) => l.Edge = Strip with { Width = v }); }
    public string StripOverlap { get => ScatterViewModel.Text(Strip.Overlap); set => Number(value, (l, v) => l.Edge = Strip with { Overlap = v }); }
    public string BlendOver { get => ScatterViewModel.Text(Strip.BlendOver); set => Number(value, (l, v) => l.Edge = Strip with { BlendOver = v }); }
    public bool AlongClearings { get => Strip.Clearings; set { if (value != Strip.Clearings) SetEdge(e => e with { Clearings = value }); } }
    public bool AlongRoads { get => Strip.Roads; set { if (value != Strip.Roads) SetEdge(e => e with { Roads = value }); } }
    public bool BesideNone => Strip.Beside == BesideForest.NoEdge;
    public bool BesideBlend => Strip.Beside == BesideForest.Blend;
    public bool BesideEdge => Strip.Beside == BesideForest.Edge;
    public bool Blends => IsEdge && BesideBlend;

    [RelayCommand]
    private void SetBeside(BesideForest beside) { if (beside != Strip.Beside) SetEdge(e => e with { Beside = beside }); }

    public bool StripWidthChanged => Differs(l => l.Edge?.Width);
    public bool StripOverlapChanged => Differs(l => l.Edge?.Overlap);
    public bool BesideChanged => Differs(l => l.Edge?.Beside);
    public bool BlendOverChanged => Differs(l => l.Edge?.BlendOver);
    public bool AlongChanged => Differs(l => (l.Edge?.Clearings, l.Edge?.Roads));

    // ---- Towards the edge ----

    private const double WidthRange = 60;
    public string EdgeDensity { get => Percent(Layer.EdgeDensity); set => Number(value, (l, v) => l.EdgeDensity = v / 100); }
    public double EdgeDensitySlider { get => 100 * Layer.EdgeDensity; set => Slide(value, EdgeDensitySlider, l => l.EdgeDensity = (float)Math.Round(value) / 100); }
    public string EdgeSize { get => Percent(Layer.EdgeSize); set => Number(value, (l, v) => l.EdgeSize = v / 100); }
    public double EdgeSizeSlider { get => 100 * Layer.EdgeSize; set => Slide(value, EdgeSizeSlider, l => l.EdgeSize = (float)Math.Round(value) / 100); }
    public string EdgeWidth { get => ScatterViewModel.Text(Layer.EdgeWidth); set => Number(value, (l, v) => l.EdgeWidth = v); }
    public double EdgeWidthSlider { get => Math.Min(100, 100 * Layer.EdgeWidth / WidthRange); set => Slide(value, EdgeWidthSlider, l => l.EdgeWidth = (float)Math.Round(value / 100 * WidthRange)); }

    /// <summary>The width means something: size or density differ at the edge.</summary>
    public bool HasEdge => Layer.EdgeDensity < 1 || Layer.EdgeSize < 1;

    private static string Percent(float part) => (part * 100).ToString("0.#", CultureInfo.InvariantCulture);

    // ---- Groups ----

    public string GroupMin { get => Layer.GroupMin.ToString(CultureInfo.InvariantCulture); set => Number(value, (l, v) => { l.GroupMin = (int)v; l.GroupMax = Math.Max(l.GroupMax, l.GroupMin); }); }
    public string GroupMax { get => Layer.GroupMax.ToString(CultureInfo.InvariantCulture); set => Number(value, (l, v) => { l.GroupMax = (int)v; l.GroupMin = Math.Min(l.GroupMin, Math.Max(1, l.GroupMax)); }); }
    public string GroupRadius { get => ScatterViewModel.Text(Layer.GroupRadius); set => Number(value, (l, v) => l.GroupRadius = v); }
    public bool HasGroups => Layer.GroupMax > 1;
    public bool GroupOneKind { get => Layer.GroupOneKind; set { if (value != Layer.GroupOneKind) Set(l => l.GroupOneKind = value); } }

    // ---- Where ----

    public string EdgeFrom { get => ScatterViewModel.Text(Layer.EdgeFrom); set => Number(value, (l, v) => { l.EdgeFrom = v; if (l.EdgeTo > 0) l.EdgeTo = Math.Max(l.EdgeTo, v); }); }
    /// <summary>Empty: it goes on to the middle.</summary>
    public string EdgeTo
    {
        get => Layer.EdgeTo > 0 ? ScatterViewModel.Text(Layer.EdgeTo) : "";
        set { if (string.IsNullOrWhiteSpace(value)) { if (Layer.EdgeTo > 0) Set(l => l.EdgeTo = 0); } else Number(value, (l, v) => l.EdgeTo = v); }
    }
    public string FromTrees { get => ScatterViewModel.Text(Layer.FromTrees); set => Number(value, (l, v) => l.FromTrees = v); }

    /// <summary>The rules in one line; the arrow beside it opens them.</summary>
    public string WhereText
    {
        get
        {
            string text = Scatter.WhereText;
            if (Layer.EdgeFrom <= 0 && Layer.EdgeTo <= 0) return text;
            string edge = Layer.EdgeTo > 0 ? Tr($"{EdgeFrom} to {EdgeTo} m from the edge") : Tr($"{EdgeFrom} m from the edge");
            return text == Tr("Everywhere") ? char.ToUpperInvariant(edge[0]) + edge[1..] : $"{edge}, {Texts.LowerFirst(text)}";
        }
    }

    public Avalonia.Media.Geometry WhereCaret => WhereOpen ? Icons.Down : Icons.Right;
    partial void OnWhereOpenChanged(bool value) => OnPropertyChanged(nameof(WhereCaret));

    // ---- The object layer it goes into ----

    public ObservableCollection<string> IntoLayers { get; } = new();
    private bool fillingInto, intoIsNew;

    public int IntoIndex
    {
        get => session.ZoneTarget(Layer) is >= 0 and var at ? at + (intoIsNew ? 1 : 0) : intoIsNew ? 0 : -1;
        set
        {
            if (fillingInto || value < 0 || value == IntoIndex || session.Terrain is not { } t) return;
            int at = value - (intoIsNew ? 1 : 0);
            if ((uint)at >= (uint)t.World.Layers.Count) return;
            var target = t.World.Layers[at];
            Set(l => { l.Into = target.Name; l.Target = target; });
            RefreshInto();
        }
    }

    private void RefreshInto()
    {
        var names = session.Terrain?.World.Layers.Select(l => l.Name + (l.Locked ? Tr("  (locked)") : l.Visible ? "" : Tr("  (hidden)"))).ToList() ?? [];
        intoIsNew = session.ZoneTarget(Layer) < 0;
        if (intoIsNew) names.Insert(0, Tr($"{Layer.Into ?? Layer.Name}  (new)"));
        if (!names.SequenceEqual(IntoLayers))
        {
            fillingInto = true;
            try
            {
                IntoLayers.Clear();
                foreach (var n in names) IntoLayers.Add(n);
            }
            finally { fillingInto = false; }
        }
        OnPropertyChanged(nameof(IntoIndex));
    }

    // ---- Changed against the saved recipe ----

    private bool Differs(Func<ZoneLayer, object?> value) => Saved is { } s && !Equals(value(s), value(Layer));
    public bool EdgeDensityChanged => Differs(l => l.EdgeDensity);
    public bool EdgeSizeChanged => Differs(l => l.EdgeSize);
    public bool EdgeWidthChanged => HasEdge && Differs(l => l.EdgeWidth);
    public bool GroupsChanged => Differs(l => (l.GroupMin, l.GroupMax, l.GroupRadius));
    public bool OneKindChanged => Differs(l => l.GroupOneKind);
    public bool IntoChanged => Differs(l => (l.Into ?? l.Name).ToUpperInvariant());
    public bool EdgeRangeChanged => Differs(l => (l.EdgeFrom, l.EdgeTo));
    public bool FromTreesChanged => Differs(l => l.FromTrees);
    public bool WhereChanged => Scatter.WhereChanged || EdgeRangeChanged || FromTreesChanged;

    [RelayCommand]
    private void Reset(string what)
    {
        if (Saved is not { } s) return;
        Set(l =>
        {
            switch (what)
            {
                case "edge density": l.EdgeDensity = s.EdgeDensity; break;
                case "edge size": l.EdgeSize = s.EdgeSize; break;
                case "edge width": l.EdgeWidth = s.EdgeWidth; break;
                case "groups": (l.GroupMin, l.GroupMax, l.GroupRadius) = (s.GroupMin, s.GroupMax, s.GroupRadius); break;
                case "one kind": l.GroupOneKind = s.GroupOneKind; break;
                case "into": l.Into = s.Into; break;
                case "edge range": (l.EdgeFrom, l.EdgeTo) = (s.EdgeFrom, s.EdgeTo); break;
                case "strip width": l.Edge = Strip with { Width = Of(s).Width }; break;
                case "strip overlap": l.Edge = Strip with { Overlap = Of(s).Overlap }; break;
                case "beside": l.Edge = Strip with { Beside = Of(s).Beside }; break;
                case "blend over": l.Edge = Strip with { BlendOver = Of(s).BlendOver }; break;
                case "along": l.Edge = Strip with { Clearings = Of(s).Clearings, Roads = Of(s).Roads }; break;
                case "trees": l.FromTrees = s.FromTrees; break;
                case "where": (l.EdgeFrom, l.EdgeTo, l.FromTrees) = (s.EdgeFrom, s.EdgeTo, s.FromTrees); break;
            }
        });
        if (what == "where") Scatter.ResetCommand.Execute("where");
        if (what == "into") RefreshInto();

        static ZoneEdge Of(ZoneLayer saved) => saved.Edge ?? new();
    }

    // ---- The layer's menu ----

    [RelayCommand] private Task Rename() => owner.RenameLayer(this);
    [RelayCommand] private void Duplicate() => owner.CopyLayer(this);
    [RelayCommand] private void MoveUp() => owner.MoveLayer(this, -1);
    [RelayCommand] private void MoveDown() => owner.MoveLayer(this, 1);
    [RelayCommand] private void Remove() => owner.RemoveLayer(this);
    [RelayCommand] private void ToggleWhere() => WhereOpen = !WhereOpen;

    // ---- Keeping up ----

    internal void Refresh(int objects)
    {
        count = objects;
        RefreshInto();
        Scatter.Refresh();
        Raise();
    }

    internal void Raise() => OnPropertyChanged(string.Empty);

    private void Set(Action<ZoneLayer> change)
    {
        change(Layer);
        owner.Edited();
    }

    private void Slide(double value, double now, Action<ZoneLayer> change)
    {
        if (Math.Abs(value - now) > 0.3) Set(change);
    }

    private void Number(string text, Action<ZoneLayer, float> change)
    {
        if (InspectorViewModel.TryParse(text, out double v)) Set(l => change(l, (float)v));
        else Raise(); // not a number: the field shows the value in force
    }
}
