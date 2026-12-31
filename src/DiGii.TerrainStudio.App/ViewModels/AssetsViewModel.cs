using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Objects;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A model or template in the asset browser; its picture arrives later from <see cref="ModelThumbnails"/>.</summary>
public sealed partial class AssetItem(int modelIndex, string name, string path, string category, int count, string size) : ObservableObject
{
    /// <summary>Index in the terrain's model list; -1 for a template whose model is not placed.</summary>
    public int ModelIndex { get; } = modelIndex;
    public string Name { get; } = name;
    public string Path { get; } = path;
    public string Category { get; } = category;
    /// <summary>The template this is, when a library is shown; another one after its settings were changed.</summary>
    public ObjectTemplate? Template { get; set; }

    /// <summary>The template's model is not on the project drive.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tip), nameof(ShowsSymbol))] private bool isMissing;

    /// <summary>The other libraries with a template of this name.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tip))] private string alsoIn = "";

    /// <summary>The prefab this is, among the prefabs; <see cref="Path"/> is then its file.</summary>
    public StoredPrefab? Prefab { get; init; }
    public bool IsPrefab => Prefab is not null;
    public bool IsModel => Prefab is null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText), nameof(Meta), nameof(Tip))] private int count = count;
    public string Size { get; } = size;
    public string CountText => IsPrefab ? "" : Count.ToString("N0");
    public string Meta => Prefab is { } p ? p.Prefab.Items.Count == 1 ? Tr("1 object") : Tr($"{p.Prefab.Items.Count:N0} objects") : Count > 0 ? Tr($"{Category}, {Count:N0} placed") : Tr($"{Category}, not placed");
    public string Tip => $"{Name}\n{Path}\n{(IsMissing ? Tr("Not on the project drive") : $"{Meta}, {Size}")}{(AlsoIn.Length > 0 ? Tr($"\nAlso in {AlsoIn}; the first library in the list counts") : "")}";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasThumbnail), nameof(ShowsSymbol))] private Bitmap? thumbnail;
    public bool HasThumbnail => Thumbnail is not null;
    public bool ShowsSymbol => !HasThumbnail && !IsMissing;

    /// <summary>The name as it fits under the tile: shortened in the middle, for models differ at the end ("i_hous…01_v2_f").</summary>
    [ObservableProperty] private string label = name;
    public MapSymbol Symbol { get; init; } = MapSymbol.Layer;

    internal void Fit(int characters)
    {
        if (Name.Length <= characters) { Label = Name; return; }
        int head = (characters - 1) / 2;
        Label = Name[..head] + "…" + Name[^(characters - 1 - head)..];
    }
}

/// <summary>An entry of the list on the left: the models in use, the prefabs, or a template library.</summary>
public sealed partial class AssetSource(string name, int count, Geometry icon, bool prefabs = false) : ObservableObject
{
    [ObservableProperty] private string name = name;
    public Geometry Icon { get; } = icon;

    /// <summary>The library as the terrain has it now.</summary>
    [ObservableProperty] private TemplateLibrary? library;
    [ObservableProperty] private string tip = name;

    /// <summary>The library differs from its .tml file, or has none yet.</summary>
    [ObservableProperty] private bool isChanged;
    public bool IsPrefabs { get; } = prefabs;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CountText))] private int count = count;
    public string CountText => Count.ToString("N0");
}

/// <summary>
/// The models the terrain uses, the prefabs, or the templates of one of its libraries; searchable. The Assets panel, and
/// as a picker (models only, several at once) the window that replaces objects.
/// </summary>
public sealed partial class AssetsViewModel : Tool, IDisposable
{
    private readonly EditorSession session;
    private List<AssetItem> all = new();

    public AssetsViewModel(EditorSession session, bool picker = false)
    {
        this.session = session;
        IsPicker = picker;
        Id = "Assets";
        Title = "Assets";
        session.PropertyChanged += OnSession;
        session.Thumbnails.Ready += OnThumbnail;
        session.ObjectsChanged += OnObjects;
        session.SelectionChanged += OnSelection;
        session.LibrariesChanged += OnLibraries;
        if (!picker)
        {
            session.LibraryShown += OnLibraryShown;
            session.TemplatesSelected += OnTemplatesSelected;
            session.PrefabSaved += OnPrefabSaved;
            session.PrefabsWanted += ShowPrefabs;
            session.ModelsArrived += Fill;
            session.Prefabs.Changed += OnPrefabs;
        }
        Rebuild();
    }

    /// <summary>Lets go of the session: a picker lives only as long as its window.</summary>
    public void Dispose()
    {
        session.PropertyChanged -= OnSession;
        session.Thumbnails.Ready -= OnThumbnail;
        session.ObjectsChanged -= OnObjects;
        session.SelectionChanged -= OnSelection;
        session.LibrariesChanged -= OnLibraries;
        if (IsPicker) return;
        session.LibraryShown -= OnLibraryShown;
        session.TemplatesSelected -= OnTemplatesSelected;
        session.PrefabSaved -= OnPrefabSaved;
        session.PrefabsWanted -= ShowPrefabs;
        session.ModelsArrived -= Fill;
        session.Prefabs.Changed -= OnPrefabs;
    }

    private void OnSession(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(EditorSession.Terrain)) Rebuild(); }
    private void OnObjects(Editing.ObjectChange change) { if (change.Structure) ScheduleCounts(); }
    private void OnSelection() => OnPropertyChanged(nameof(CanReplaceSelection));

    // ---- As a picker ----

    public bool IsPicker { get; }
    public bool IsPanel => !IsPicker;

    /// <summary>What is picked, in the order it was picked.</summary>
    public IReadOnlyList<AssetItem> Picked { get; private set; } = [];
    public event Action? PickedChanged;

    /// <summary>Double-clicked: this one, now.</summary>
    public event Action? PickedTwice;

    public void Pick(IEnumerable<AssetItem> items)
    {
        var list = items.ToList();
        if (list.SequenceEqual(Picked)) return;
        Picked = list;
        if (!IsPicker) ShowPicked();
        PickedChanged?.Invoke();
    }

    public void PickTwice() => PickedTwice?.Invoke();

    /// <summary>Shows only one type to begin with, when there are models of it.</summary>
    public void ShowType(string category) => TypeIndex = Math.Max(0, Types.IndexOf(category));

    // ---- Prefabs ----

    private void OnPrefabs()
    {
        if (Sources.FirstOrDefault(s => s.IsPrefabs) is not { } source) return;
        source.Count = session.Prefabs.All.Count;
        if (IsSource(source)) Fill();
    }

    private void ShowPrefabs()
    {
        int k = Sources.ToList().FindIndex(s => s.IsPrefabs);
        if (k >= 0) SourceIndex = k;
    }

    private void OnPrefabSaved(StoredPrefab prefab)
    {
        Search = "";
        int k = Sources.ToList().FindIndex(s => s.IsPrefabs);
        if (k < 0) return;
        SourceIndex = k;
        Selected = Items.FirstOrDefault(i => i.Prefab?.File == prefab.File);
    }

    [RelayCommand] private Task RenamePrefab(AssetItem? item) => item?.Prefab is { } p ? session.RenamePrefabAsync(p) : Task.CompletedTask;
    [RelayCommand] private Task ImportCompositions() => session.AskCompositionsAsync();

    public EditorSession Session => session;

    /// <summary>The prefabs are shown: compositions can be added to them.</summary>
    public bool IsPrefabs => Source is { IsPrefabs: true };
    [RelayCommand] private Task DeletePrefab(AssetItem? item) => item?.Prefab is { } p ? session.DeletePrefabAsync(p) : Task.CompletedTask;
    [RelayCommand] private void ShowPrefabFile(AssetItem? item) { if (item?.Prefab is { } p) session.Dialogs?.ShowFolder(p.File); }

    // ---- Replacing ----

    public bool CanReplaceSelection => session.Selection.Count > 0;

    /// <summary>The selected objects get this model.</summary>
    [RelayCommand] private void ReplaceSelection(AssetItem? item) { if (item is { IsModel: true }) session.Replace(session.Selection.ToArray(), [new Replacement(item.Path, item.Template)]); }

    /// <summary>Every object of this model gets another one.</summary>
    [RelayCommand] private Task ReplaceAll(AssetItem? item) => item is { ModelIndex: >= 0, Count: > 0 } ? session.AskReplaceAllAsync(item.ModelIndex) : Task.CompletedTask;

    private bool IsSource(AssetSource source) => SourceIndex >= 0 && SourceIndex < Sources.Count && Sources[SourceIndex] == source;
    private AssetSource? Source => SourceIndex >= 0 && SourceIndex < Sources.Count ? Sources[SourceIndex] : null;

    private bool countsPosted;
    private int modelsShown;

    /// <summary>Objects came or went: new counts on the tiles; the list is made anew only for new models.</summary>
    private void ScheduleCounts()
    {
        if (countsPosted) return;
        countsPosted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            countsPosted = false;
            if (session.Terrain?.World is not { } world) return;
            if (Source is { IsPrefabs: true }) return;
            if (Source?.Library is null && world.Models.Count != modelsShown) { Fill(); return; }
            var counts = CountModels(world);
            foreach (var a in all) a.Count = world.Models.TryGetIndex(a.Path, out int m) ? counts[m] : 0;
            if (StateIndex is 1 or 2) Filter();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private static int[] CountModels(World.TerrainWorld world)
    {
        var counts = new int[world.Models.Count];
        foreach (var o in world.Objects) if (!o.Deleted) counts[o.ModelIndex]++;
        return counts;
    }

    /// <summary>An item is being dragged out of the panel (null: the drag ended).</summary>
    public void Drag(AssetItem? item)
    {
        if (item is null) session.CancelPlacing(); // nothing to cancel after a drop
        session.DraggedAsset = item is null or { IsPrefab: true } ? null : (item.Path, item.Template);
        session.DraggedPrefab = item?.Prefab?.Prefab;
    }

    [RelayCommand] private void AddToBrush(AssetItem? item) { foreach (var i in With(item)) if (i.IsModel) session.AddToBrush(i.Path, i.Name, i.Template); }

    /// <summary>The slider: 0 is the list, from there the tiles grow.</summary>
    public double Zoom
    {
        get => ShowTiles ? zoom : 0;
        set
        {
            bool tiles = value >= 8;
            if (tiles) zoom = value;
            ShowTiles = tiles;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PictureSize));
            OnPropertyChanged(nameof(TileWidth));
            FitLabels();
        }
    }
    private double zoom = 50;
    public double PictureSize => Math.Round(zoom < 50 ? 41 + zoom / 2 : 66 + (zoom - 50) * 1.24); // 45 to 128 px
    public double TileWidth => Math.Max(PictureSize + 12, 72);

    private void FitLabels()
    {
        int characters = (int)((TileWidth + 2) / 5.7);
        foreach (var a in all) a.Fit(characters);
    }

    /// <summary>Tiles with pictures (true) or the table with path and size (false).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowList), nameof(Zoom))] private bool showTiles = true;
    public bool ShowList
    {
        get => !ShowTiles;
        set => ShowTiles = !value;
    }

    private void OnThumbnail(string path, Bitmap? bitmap)
    {
        if (bitmap is null) return;
        foreach (var item in all)
            if (string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase)) item.Thumbnail = bitmap;
    }

    public ObservableCollection<AssetItem> Items { get; } = new();

    /// <summary>"In use", the prefabs, then one entry per template library.</summary>
    public ObservableCollection<AssetSource> Sources { get; } = new();

    /// <summary>"All types", then the types the shown source has.</summary>
    public ObservableCollection<string> Types { get; } = new();
    [ObservableProperty] private int typeIndex;
    /// <summary>There is more than one type to choose from.</summary>
    public bool HasTypes => Types.Count > 2;

    partial void OnTypeIndexChanged(int value) { if (!filling) Filter(); }
    private bool filling;

    public string SearchHint => Source is { IsPrefabs: true } ? Tr("Search prefabs") : Source?.Library is { } l ? Tr("Search ") + l.Name : Tr("Search models");

    /// <summary>Why the list is empty.</summary>
    public string NothingText => Source is { IsPrefabs: true, Count: 0 } ? Tr("No prefabs yet. Select objects in the scene, then Objects \u203a Save as prefab, or import compositions.") : Source is { IsPrefabs: true } ? Tr("No prefab matches.")
        : Source?.Library is { Templates.Count: 0 } ? Tr("No templates yet. Drag models from \u201cIn use\u201d or another library onto it, or right-click it to add a folder of models.") : StateIndex switch
        {
            1 => Tr("None of its templates is placed."), 2 => Tr("All of its templates are placed."), 3 => Tr("All of its models are on the project drive."), 4 => Tr("No other library has templates of these names."),
            _ => Tr("No model matches."),
        };

    [ObservableProperty] private int sourceIndex;
    [ObservableProperty] private string search = "";
    [ObservableProperty] private AssetItem? selected;
    [ObservableProperty] private string summary = "";
    [ObservableProperty] private bool isNothingFound;

    partial void OnSearchChanged(string value) => Filter();
    partial void OnSourceIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SearchHint));
        OnPropertyChanged(nameof(IsPrefabs));
        OnPropertyChanged(nameof(IsLibrary));
        OnPropertyChanged(nameof(CanSaveLibrary));
        if (value < 0 || syncing) return; // while the list is made anew
        StateIndex = 0;
        if (Source is { IsPrefabs: true }) session.Prefabs.Reload(); // files put there by hand; the list fills with that
        else Fill();
    }
    partial void OnSelectedChanged(AssetItem? value)
    {
        Pick(value is null ? [] : Picked.Contains(value) ? Picked : [value]);
        if (!IsPicker && value is { ModelIndex: >= 0, Template: null }) session.SelectedModel = value.ModelIndex;
    }

    private void Rebuild()
    {
        Sources.Clear();
        var world = session.Terrain?.World;
        if (world is not null)
        {
            Sources.Add(new(Tr("In use"), world.Models.Count, Icons.Star));
            if (!IsPicker) Sources.Add(new("Prefabs", session.Prefabs.All.Count, Icons.Prefab, prefabs: true));
            SyncLibraries();
        }
        if (SourceIndex != 0) SourceIndex = 0; // fills
        else Fill();
    }

    internal static string SizeText(System.Numerics.Vector3 min, System.Numerics.Vector3 max)
    {
        var d = max - min;
        return $"{d.X:0.0} × {d.Z:0.0} × {d.Y:0.0} m";
    }

    private TemplateLibrary.Identity? filledFrom;

    private void Fill()
    {
        var world = session.Terrain?.World;
        var old = all;
        all = new();
        if (world is not null)
        {
            var counts = CountModels(world);
            modelsShown = world.Models.Count;
            if (Source is { IsPrefabs: true })
            {
                foreach (var p in session.Prefabs.All)
                    all.Add(new AssetItem(-1, p.Name, p.File, "Prefab", 0, $"{p.Prefab.Extent.X:0} × {p.Prefab.Extent.Y:0} m") { Prefab = p, Symbol = MapSymbol.Layer });
            }
            else if (Source?.Library is not { } library)
            {
                for (int i = 0; i < world.Models.Count; i++)
                {
                    var m = world.Models[i];
                    all.Add(new AssetItem(i, m.Name, m.Path, HierarchyViewModel.CategoryName(m.Category), counts[i], m.HasBounds ? SizeText(m.BoundsMin!.Value, m.BoundsMax!.Value) : "—") { Symbol = HierarchyViewModel.SymbolOf(m.Category) });
                }
                all = all.OrderByDescending(a => a.Count).ToList();
            }
            else
            {
                // A template that only got other settings keeps its item, and with it its place and picture.
                var before = new Dictionary<string, AssetItem>(StringComparer.OrdinalIgnoreCase);
                if (filledFrom == library.Key) foreach (var a in old) if (a.Template is not null) before.TryAdd(a.Name + "|" + a.Path, a);
                foreach (var t in library.Templates)
                {
                    var path = t.ModelPath;
                    bool placed = world.Models.TryGetIndex(path, out int model);
                    if (before.Remove(t.Name + "|" + path, out var known) && known.ModelIndex == (placed ? model : -1))
                    {
                        known.Template = t;
                        known.Count = placed ? counts[model] : 0;
                        all.Add(known);
                        continue;
                    }
                    string size = placed && world.Models[model].HasBounds ? SizeText(world.Models[model].BoundsMin!.Value, world.Models[model].BoundsMax!.Value)
                        : t.BoundingMin is { } lo && t.BoundingMax is { } hi && t.KnownCenter is not null ? SizeText(lo, hi) : "—";
                    all.Add(new AssetItem(placed ? model : -1, t.Name, path, HierarchyViewModel.CategoryName(ModelLibrary.Classify(path)), placed ? counts[model] : 0, size) { Template = t, Symbol = HierarchyViewModel.SymbolOf(ModelLibrary.Classify(path)) });
                }
                var twice = Editing.TemplateUse.SameNameElsewhere(world, library);
                foreach (var a in all) a.AlsoIn = twice.TryGetValue(a.Name, out var others) ? string.Join(", ", others.Select(l => l.Name)) : "";
                FindMissing(library);
            }
        }
        filledFrom = Source?.Library?.Key;
        FitLabels();
        filling = true;
        string? type = TypeIndex > 0 && TypeIndex < Types.Count ? Types[TypeIndex] : null;
        Types.Clear();
        Types.Add(Tr("All types"));
        foreach (var c in all.GroupBy(a => a.Category).OrderByDescending(g => g.Count())) Types.Add(c.Key);
        TypeIndex = Math.Max(0, type is null ? 0 : Types.IndexOf(type));
        filling = false;
        OnPropertyChanged(nameof(HasTypes));
        Filter();
    }

    /// <summary>Only what differs is taken out or put in, so the list keeps its selection and where it is scrolled to.</summary>
    private void ShowInPlace(List<AssetItem> shown)
    {
        var stay = shown.ToHashSet();
        if (Items.Count(stay.Contains) is var kept && (kept == 0 || Items.Count - kept > 300)) Items.Clear();
        for (int i = Items.Count - 1; i >= 0; i--) if (!stay.Contains(Items[i])) Items.RemoveAt(i);
        for (int i = 0; i < shown.Count; i++)
        {
            if (i < Items.Count && Items[i] == shown[i]) continue;
            int at = i < Items.Count ? Items.IndexOf(shown[i]) : -1;
            if (at >= 0) Items.Move(at, i);
            else Items.Insert(i, shown[i]);
        }
    }

    private void Filter()
    {
        string? type = TypeIndex > 0 && TypeIndex < Types.Count ? Types[TypeIndex] : null;
        int state = IsLibrary ? StateIndex : 0;
        ShowInPlace(all.Where(a => type is null || a.Category == type)
            .Where(a => state switch { 1 => a.Count > 0, 2 => a.Count == 0, 3 => a.IsMissing, 4 => a.AlsoIn.Length > 0, _ => true })
            .Where(a => Search.Length == 0 || a.Path.Contains(Search, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(Search, StringComparison.OrdinalIgnoreCase)).ToList());
        Summary = session.Terrain is null ? "" : Items.Count == all.Count ? "" : Tr($"{Items.Count:N0} of {all.Count:N0}");
        IsNothingFound = session.Terrain is not null && Items.Count == 0;
        OnPropertyChanged(nameof(NothingText));

        // Pictures: those made already at once, the rest in the order shown.
        var thumbs = session.Thumbnails;
        foreach (var item in all)
            if (item.Thumbnail is null && thumbs.TryGet(item.Path, out var bitmap)) item.Thumbnail = bitmap;
        var wanted = Items.Where(i => i.Thumbnail is null).Select(i => i.Path).Distinct(StringComparer.OrdinalIgnoreCase);
        if (!IsPicker) thumbs.Request(wanted, session.Terrain?.Drive);
        else foreach (var path in wanted.Reverse()) thumbs.RequestFirst(path, session.Terrain?.Drive); // what the panel waits for still comes
    }
}
