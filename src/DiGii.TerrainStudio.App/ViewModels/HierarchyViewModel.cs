using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One row of the hierarchy: an object layer, or a model in it with how often it is placed.</summary>
public sealed partial class HierarchyNode : ObservableObject
{
    private readonly Action<int, bool>? setVisible;

    public HierarchyNode(string name, int count, int modelIndex = -1, string? path = null)
    {
        Name = name;
        Count = count;
        ModelIndex = modelIndex;
        Path = path;
    }

    /// <summary>A layer row, with a check box that shows or hides the layer.</summary>
    public HierarchyNode(string name, int count, int layerIndex, bool visible, bool locked, Action<int, bool> setVisible)
        : this(name, count)
    {
        LayerIndex = layerIndex;
        this.visible = visible;
        Locked = locked;
        this.setVisible = setVisible;
    }

    /// <summary>The panel, for the commands of the row's menu.</summary>
    public HierarchyViewModel? Owner { get; init; }

    /// <summary>For a model row: the layer it is listed under.</summary>
    public int ParentLayer { get; init; } = -1;

    /// <summary>For a layer row: the layer itself; its index changes when others are deleted.</summary>
    public ObjectLayer? Layer { get; init; }
    public ObjectCategory Category { get; init; }

    /// <summary>For a layer row: the folder it is listed in, "" for none.</summary>
    public string Folder { get; init; } = "";

    public bool IsModel => ModelIndex >= 0 && !IsLayer;
    public string LockText => Locked ? Tr("Unlock") : Tr("Lock");
    public string SelectAllText => IsLayer ? Tr($"Select all {Count:N0} in this layer") : Tr($"Select all {Count:N0} here");

    public string Name { get; }
    public int Count { get; }
    public string CountText => Count.ToString("N0");
    public int ModelIndex { get; }
    public string? Path { get; }
    public int LayerIndex { get; } = -1;
    public bool IsLayer => LayerIndex >= 0;
    public bool Locked { get; }
    public ObservableCollection<HierarchyNode> Children { get; } = new();

    /// <summary>For a model row: what kind of thing it is.</summary>
    public MapSymbol Symbol { get; init; } = MapSymbol.Layer;

    [ObservableProperty] private bool visible = true;

    partial void OnVisibleChanged(bool value) => setVisible?.Invoke(LayerIndex, value);
}

/// <summary>What a row of the hierarchy stands for.</summary>
public enum HierarchyKind { Section, Folder, Layer, Category, Model, Zone, Heights, Ground, RoadType, Road, Line, PlaceGroup, Place, Summit, Area, Airfield, Prefab, Placed, River }

/// <summary>
/// A row as the hierarchy shows it, or the heading of a section. The eye and the lock of a folder are those of all
/// its layers.
/// </summary>
public sealed partial class HierarchyRow(string key, HierarchyKind kind, int depth) : ObservableObject
{
    /// <summary>The same row after a rebuild has the same key.</summary>
    public string Key { get; } = key;
    public HierarchyKind Kind { get; } = kind;
    public double Indent { get; } = depth * 12;

    /// <summary>The section the row stands in.</summary>
    public HierarchySection? Section { get; internal set; }

    /// <summary>For a heading: what its + adds.</summary>
    public string? AddTip { get; init; }
    public System.Windows.Input.ICommand? Add { get; init; }

    /// <summary>For a heading: nothing of its kind is on the terrain.</summary>
    [ObservableProperty] private bool isEmpty;

    /// <summary>New objects go into this layer, or into one in this closed folder.</summary>
    [ObservableProperty] private bool isTarget;
    [ObservableProperty] private string? targetTip;

    /// <summary>For a kind of object in a layer: its models.</summary>
    public IReadOnlyList<HierarchyNode> Models { get; set; } = [];

    /// <summary>The layer or model behind the row; null for headings.</summary>
    [ObservableProperty] private HierarchyNode? node;
    public IReadOnlyList<HierarchyNode> Layers
    {
        get => layers;
        set
        {
            bool had = HasSwitches;
            layers = value;
            if (had == HasSwitches) return;
            OnPropertyChanged(nameof(HasSwitches));
            OnPropertyChanged(nameof(ShowsLock));
        }
    }
    private IReadOnlyList<HierarchyNode> layers = [];

    /// <summary>The zone or clearing the row stands for.</summary>
    public Zone? Zone { get; set; }

    /// <summary>The line of objects the row stands for.</summary>
    public ObjectLine? Line { get; set; }

    /// <summary>The place name the row stands for.</summary>
    public PlaceName? Place { get; set; }

    /// <summary>The airfield the row stands for.</summary>
    public Airfield? Airfield { get; set; }

    /// <summary>The summit without a name the row stands for.</summary>
    public Summit? Summit { get; set; }

    /// <summary>The road the row stands for.</summary>
    public Road? Road { get; set; }

    /// <summary>The height layer the row stands for; null for the imported heights below them all.</summary>
    public HeightLayer? Heights { get; set; }

    /// <summary>The placed prefab the row stands for; for the row of a prefab one of those placed with it.</summary>
    public Prefabs.PlacedPrefab? Placed { get; set; }

    /// <summary>The river of this row.</summary>
    public Rivers.River? River { get; set; }

    /// <summary>The filled area of this row.</summary>
    public Areas.FilledArea? Area { get; set; }

    [ObservableProperty] private string name = "";
    [ObservableProperty] private string? tip;
    [ObservableProperty] private string countText = "";
    [ObservableProperty] private MapSymbol symbol = MapSymbol.Layer;
    [ObservableProperty] private bool hasCaret;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Caret))] private bool isOpen;

    /// <summary>The eye and lock columns are for layers and their headings.</summary>
    public bool HasSwitches => Kind == HierarchyKind.Layer || Kind == HierarchyKind.Folder && layers.Count > 0 || Kind == HierarchyKind.Section && Key == "layers" || Kind == HierarchyKind.Heights && Key is not (ImportedKey or RoadsKey or RiversKey);
    internal const string ImportedKey = "heights imported", MaskKey = "ground mask", PictureKey = "picture imported", RoadsKey = "heights roads", RiversKey = "heights rivers";

    /// <summary>What the roads made of the ground, the imported heights and the imported mask stay as they are: a lock that does not open.</summary>
    public bool ShowsLock => HasSwitches || IsFixed;
    public bool IsFixed => Key is ImportedKey or MaskKey or PictureKey or RoadsKey or RiversKey;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Eye))] private bool isShown = true;
    [ObservableProperty] private bool isLocked;

    public Avalonia.Media.Geometry? Caret => IsOpen ? Icons.Down : Icons.Right;
    public Avalonia.Media.Geometry? Eye => IsShown ? Icons.Eye : Icons.EyeOff;
}

/// <summary>A part of the hierarchy that keeps its place: a heading, and below it its own list while it is open.</summary>
public sealed partial class HierarchySection(HierarchyViewModel owner, HierarchyRow head) : ObservableObject
{
    public const double HeadHeight = 25, RowHeight = 20;

    public HierarchyRow Head { get; } = head;
    public ObservableCollection<HierarchyRow> Rows { get; } = new();

    /// <summary>How high the section would be with every row in sight.</summary>
    [ObservableProperty] private double wantedHeight = HeadHeight;

    /// <summary>The marked row, if it stands in this section. A list that lost its row says null: that is not a choice.</summary>
    public HierarchyRow? SelectedRow
    {
        get => owner.SelectedRow is { } r && r.Section == this ? r : null;
        set { if (value is not null) owner.SelectedRow = value; }
    }

    internal void Refresh()
    {
        WantedHeight = HeadHeight + (Head.IsOpen ? Rows.Count * RowHeight + 4 : 0);
        ShowSelected();
    }

    internal void ShowSelected() => OnPropertyChanged(nameof(SelectedRow));
}

/// <summary>
/// What is on the terrain, in sections that keep their order: place names, roads, lines, zones, and the object
/// layers with the models in them; while the ground is worked on, that comes first.
/// </summary>
public sealed partial class HierarchyViewModel : Tool
{
    private readonly EditorSession session;

    public HierarchyViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Hierarchy";
        Title = Tr("Hierarchy");
        session.PropertyChanged += OnSession;
        session.LayersChanged += ScheduleRebuild;
        session.SelectionChanged += () => { if (!rebuildPosted) Reveal(); };
        session.ObjectsChanged += change =>
        {
            if (change.Structure || change.Layers || change.Zones || change.Lines) ScheduleRebuild();
        };
        session.HeightLayersChanged += () =>
        {
            byHeights = session.IsSculpt;
            if (session.IsSculpt && !rebuildPosted) BuildRows();
        };
        session.SurfacesChanged += () => { if (session.IsGround && !rebuildPosted) BuildRows(); };
        session.AreasChanged += () => { if ((session.IsSculpt || session.IsGround) && !rebuildPosted) BuildRows(); };
        session.RiversChanged += () => { if (!rebuildPosted && (session.IsRiver || shownRivers != session.Terrain?.World.Rivers)) BuildRows(); };
        session.PictureEdited += OnPicture;
        session.SatelliteChanged += OnPicture;
        void OnPicture() { if (session.IsPicture && !rebuildPosted) BuildRows(); }
        session.RoadsChanged += () =>
        {
            byRoad = session.IsRoads;
            if (byRoad && session.SelectedRoad is { } road) RevealOnly(RoadTypeKey(road.Type));
            if (!rebuildPosted) BuildRows();
        };
        session.LinesChanged += () =>
        {
            byLine = session.IsLine && session.SelectedLine is not null;
            if (!rebuildPosted) ShowSelectedRow();
        };
        session.PlacesChanged += () =>
        {
            byPlace = session.IsNames;
            if (!rebuildPosted) BuildRows();
        };
        session.AirfieldsChanged += () =>
        {
            byAirfield = session.IsAirfields;
            if (!rebuildPosted) BuildRows();
        };
        session.ZoneChanged += () =>
        {
            byZone = session.IsZone && session.SelectedZone is not null;
            if (!rebuildPosted) ShowSelectedRow();
        };
        session.LinkedChanged += ScheduleRebuild;
        Rebuild();
    }

    private bool rebuildPosted;

    /// <summary>Rebuilds once after a burst of changes (and not in the middle of a click on a check box).</summary>
    private void ScheduleRebuild()
    {
        if (rebuildPosted) return;
        rebuildPosted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            rebuildPosted = false;
            Rebuild();
            Reveal();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    // ---- The rows' menus ----

    public bool HasTerrain => session.Terrain is not null;

    [RelayCommand]
    private async Task NewLayer(HierarchyRow? folder)
    {
        if (session.Terrain is null) return;
        var suggested = session.UniqueLayerName(Tr("New layer"));
        var name = session.Dialogs is { } d ? await d.AskTextAsync(Tr("New layer"), Tr("Name of the layer"), suggested) : suggested;
        if (string.IsNullOrWhiteSpace(name) || session.Terrain is not { } t) return;
        if (folder is { Kind: HierarchyKind.Folder }) open.Add(folder.Key);
        session.AddLayer(name.Trim(), folder is { Kind: HierarchyKind.Folder } ? folder.Name : null);
        session.ActiveLayer = t.World.Layers.Count - 1; // whoever makes a layer wants to put something into it
    }

    [RelayCommand]
    private async Task RenameLayer(HierarchyNode? node)
    {
        if (node is not { IsLayer: true } || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename layer"), Tr("Name of the layer"), node.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != node.Name) session.RenameLayer(node.LayerIndex, name.Trim());
    }

    [RelayCommand]
    private void ToggleLock(HierarchyNode? node)
    {
        if (node is { IsLayer: true }) session.SetLayerLocked(node.LayerIndex, !node.Locked);
    }

    [RelayCommand]
    private async Task DeleteLayer(HierarchyNode? node)
    {
        if (node is not { IsLayer: true }) return;
        if (node.Count > 0 && session.Dialogs is { } d
            && !await d.ConfirmAsync(Tr("Delete layer"), Tr($"Delete the layer \u201c{node.Name}\u201d and its {node.Count:N0} objects? Undo (Ctrl+Z) brings them back."), Tr("Delete layer")))
            return;
        session.DeleteLayer(node.LayerIndex);
    }

    /// <summary>The layers this one could be merged into, by name.</summary>
    public IEnumerable<(int Index, string Name, bool Locked)> OtherLayers(HierarchyNode layer) =>
        (session.Terrain?.World.Layers ?? []).Select((l, i) => (i, l.Name, l.Locked)).Where(l => l.i != layer.LayerIndex).OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase);

    public void MergeInto(HierarchyNode layer, int into) => session.MergeLayer(layer.LayerIndex, into);

    /// <summary>New objects go into this layer from now on.</summary>
    [RelayCommand]
    private void MakeTarget(HierarchyNode? node) { if (node is { IsLayer: true }) session.ActiveLayer = node.LayerIndex; }

    [RelayCommand]
    private void ShowOnly(HierarchyRow? row)
    {
        if (row is not { Layers.Count: > 0 }) return;
        var these = row.Layers.Select(l => l.LayerIndex).ToHashSet();
        session.SetLayersVisible(these.Contains);
    }

    [RelayCommand]
    private void ShowAll() => session.SetLayersVisible(_ => true);

    [RelayCommand]
    private void Split(HierarchyNode? node) { if (node is { IsLayer: true }) session.SplitLayer(node.LayerIndex); }

    // ---- Folders ----

    /// <summary>The folders there are, from A to Z.</summary>
    public IReadOnlyList<string> Folders => [.. Nodes.Select(n => n.Folder).Concat(session.Terrain?.World.Folders ?? []).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    public void PutInFolder(HierarchyNode layer, string folder)
    {
        if (folder.Length > 0) open.Add(FolderKey(folder));
        session.PutInFolder([layer.LayerIndex], folder);
    }

    /// <summary>A new folder: empty, or with the layer whose menu asked for it.</summary>
    [RelayCommand]
    private async Task NewFolder(HierarchyNode? node)
    {
        if (session.Terrain is null || session.Dialogs is not { } d) return;
        var name = (await d.AskTextAsync(Tr("New folder"), Tr("Name of the folder"), Tr("New folder")))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (node is { IsLayer: true }) PutInFolder(node, name);
        else
        {
            open.Add(FolderKey(name));
            session.AddFolder(name);
        }
    }

    [RelayCommand]
    private async Task RenameFolder(HierarchyRow? row)
    {
        if (row is not { Kind: HierarchyKind.Folder } || session.Dialogs is not { } d) return;
        var name = (await d.AskTextAsync(Tr("Rename folder"), Tr("Name of the folder"), row.Name))?.Trim();
        if (string.IsNullOrEmpty(name) || name == row.Name) return;
        if (Unfolded(row.Key)) open.Add(FolderKey(name));
        session.RenameFolder(row.Name, name);
    }

    /// <summary>The folder goes, its layers stay.</summary>
    [RelayCommand]
    private void RemoveFolder(HierarchyRow? row)
    {
        if (row is { Kind: HierarchyKind.Folder }) session.RenameFolder(row.Name, "");
    }

    /// <summary>Where a layer dropped on a row goes: into that folder, or out of any beside them.</summary>
    public string FolderAt(HierarchyRow? row) => row?.Kind == HierarchyKind.Folder ? row.Name
        : row?.Node is { } n ? Nodes.FirstOrDefault(l => l.LayerIndex == (n.IsLayer ? n.LayerIndex : n.ParentLayer))?.Folder ?? ""
        : row is { Models: [var m, ..] } ? Nodes.FirstOrDefault(l => l.LayerIndex == m.ParentLayer)?.Folder ?? "" : "";

    /// <summary>The layer in no folder a dragged one is held over: letting go puts both into a new folder.</summary>
    public HierarchyNode? PartnerAt(HierarchyRow? row, HierarchyNode dragged) =>
        row is { Kind: HierarchyKind.Layer, Node: { Folder: "" } n } && n.LayerIndex != dragged.LayerIndex ? n : null;

    public bool TakesDrop(HierarchyRow? row, HierarchyNode dragged) => PartnerAt(row, dragged) is not null || FolderAt(row) != dragged.Folder;

    /// <summary>A layer was let go on a row: into that folder, into a new one with that layer, or out of its own.</summary>
    public async Task DropAsync(HierarchyNode dragged, HierarchyRow? row)
    {
        if (PartnerAt(row, dragged) is not { } other) { if (TakesDrop(row, dragged)) PutInFolder(dragged, FolderAt(row)); return; }
        if (session.Dialogs is not { } d) return;
        var name = (await d.AskTextAsync(Tr("New folder"), Tr($"Name of the folder for \u201c{other.Name}\u201d and \u201c{dragged.Name}\u201d"), Tr("New folder")))?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        open.Add(FolderKey(name));
        session.PutInFolder([other.LayerIndex, dragged.LayerIndex], name);
    }

    [RelayCommand]
    private void MoveSelectionHere(HierarchyNode? node)
    {
        if (node is { IsLayer: true }) session.MoveSelectionToLayer(node.LayerIndex);
    }

    [RelayCommand]
    private void SelectAllIn(HierarchyNode? node)
    {
        if (node is null) return;
        if (node.IsLayer) session.SelectLayer(node.LayerIndex);
        else if (node.ModelIndex >= 0) session.SelectAllOf(node.ModelIndex, node.ParentLayer);
    }

    [RelayCommand]
    private void SelectAllEverywhere(HierarchyNode? node)
    {
        if (node is { IsModel: true }) session.SelectAllOf(node.ModelIndex);
    }

    [RelayCommand]
    private Task ReplaceHere(HierarchyNode? node) => node is { IsModel: true } ? session.AskReplaceAllAsync(node.ModelIndex, node.ParentLayer) : Task.CompletedTask;

    [RelayCommand]
    private Task ReplaceEverywhere(HierarchyNode? node) => node is { IsModel: true } ? session.AskReplaceAllAsync(node.ModelIndex) : Task.CompletedTask;

    public ObservableCollection<HierarchyNode> Nodes { get; } = new();

    public string Summary { get; private set; } = Tr("No terrain open");

    private HierarchyNode? selected;
    public HierarchyNode? Selected
    {
        get => selected;
        set
        {
            if (!SetProperty(ref selected, value) || value is null) return;
            if (value.ModelIndex >= 0) session.SelectedModel = value.ModelIndex;
            ShowSelectedRow();
        }
    }

    // ---- The rows on screen ----

    /// <summary>The parts of the hierarchy, always in this order.</summary>
    public ObservableCollection<HierarchySection> Sections { get; } = new();

    /// <summary>Every row, headings too, as they stand one under the other; only what is unfolded.</summary>
    internal IReadOnlyList<HierarchyRow> Rows { get; private set; } = [];

    [ObservableProperty] private string search = "";
    partial void OnSearchChanged(string value) => BuildRows();

    private readonly HashSet<string> open = new(StringComparer.OrdinalIgnoreCase) { LayersKey }; // what was unfolded by hand
    private readonly HashSet<string> revealed = new(StringComparer.OrdinalIgnoreCase); // unfolded to show what was picked, until something else is
    private string? toolSection; // the tool in use keeps its section open
    private bool toolFolded;     // unless it was folded by hand
    private const string LayersKey = "layers", SummitsKey = "summits";
    private readonly Dictionary<string, HierarchySection> made = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ObjectLayer, string> layerKeys = new();
    private TerrainWorld? shownWorld;
    private HierarchyRow? selectedRow;
    private string? markedKey; // a folder, a kind or a group was picked: nothing behind it, only the mark
    private bool byZone; // the zone tool is in use: its zone is the row marked
    private bool byHeights; // the ground is being shaped: so is the height layer
    private bool byRoad; // roads are worked on: the one picked is the row marked
    private bool byPlace; // names are worked on: so is the one picked, or the summit
    private bool byLine; // so is the line of the line tool
    private bool byAirfield; // and the airfield
    private object? shownRivers; // the list the rows were made from

    private string? SectionOfTool => session.IsRiver ? "rivers" : session.IsSculpt ? "heights" : session.IsPicture ? "picture" : session.IsGround ? "ground" : session.IsRoads ? "roads" : session.IsLine ? "lines" : session.IsZone ? "zones" : session.IsNames ? "places" : session.IsAirfields ? "airfields" : null;
    private bool Unfolded(string key) => key == toolSection ? !toolFolded : open.Contains(key) || revealed.Contains(key);

    /// <summary>A key that stays with the layer when others come and go.</summary>
    private string LayerKey(ObjectLayer layer) => layerKeys.GetValue(layer, _ => $"layer {++lastLayerKey}");
    private int lastLayerKey;
    private static string PrefabKey(Prefabs.PlacedPrefab p) => "prefab " + p.Of.Id;
    private static string PlacedKey(Prefabs.PlacedPrefab p) => $"placed {p.Id}";
    private static string FolderKey(string folder) => "folder " + folder;
    private static string KindKey(string layer, ObjectCategory c) => $"{layer} {c}";
    private static string RoadTypeKey(int type) => Tr($"road type {type}");

    private void RevealOnly(params string[] keys)
    {
        revealed.Clear();
        revealed.UnionWith(keys);
    }
    private List<(Zone Zone, int Count)> zones = new();
    private List<(int Id, int Count)> lines = new();

    public HierarchyRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (!SetProperty(ref selectedRow, value) || value is null) return;
            foreach (var s in Sections) s.ShowSelected();
            markedKey = null;
            if (value.Section is { } section) open.Add(section.Head.Key); // it does not fold under the mouse when the tool changes
            if (value.Area is { } area)
            {
                session.OpenArea(area.Id);
                return;
            }
            if (value.River is { } river)
            {
                session.OpenRiver(river.Id);
                return;
            }
            if (value.Kind == HierarchyKind.Heights)
            {
                byHeights = true;
                if (session.IsFill) session.SelectArea(0);
                if (value.Heights is { } h) session.SelectHeightLayer(h.Id);
                return;
            }
            if (value.Road is { } road)
            {
                byRoad = true;
                open.UnionWith(revealed);
                session.SetRoadTool(RoadTool.Edit);
                session.SelectRoad(road.Id);
                return;
            }
            if (value.Place is { } place)
            {
                session.Tool = EditTool.Names;
                session.SelectPlace(place.Id);
                return;
            }
            if (value.Airfield is { } runway)
            {
                session.Tool = EditTool.Airfields;
                session.SelectAirfield(runway.Id);
                return;
            }
            if (value.Summit is { } summit)
            {
                session.SelectSummit(summit);
                return;
            }
            if (value.Line is { } line)
            {
                session.Tool = EditTool.Line;
                session.LineMode = LineMode.Edit;
                session.SelectLine(line.Id);
                return;
            }
            if (value.Zone is { } zone)
            {
                session.Tool = EditTool.Zone;
                session.ZoneMode = ZoneMode.Edit;
                session.SelectZone(zone.Id);
                return;
            }
            if (value is { Kind: HierarchyKind.Placed, Placed: { } placed })
            {
                markedKey = value.Key;
                session.SelectLinked(placed);
                return;
            }
            if (value.Node is not { } n) { markedKey = value.Key; return; }
            byZone = byHeights = byRoad = byLine = byPlace = byAirfield = false;
            open.UnionWith(revealed); // what is worked in stays open
            Selected = n;
        }
    }

    /// <summary>The scene selected something further down the list: the view scrolls there.</summary>
    public event Action<HierarchyRow>? BringIntoView;

    private void ShowSelectedRow()
    {
        var row = markedKey is { } key && Rows.FirstOrDefault(r => r.Key == key) is { } marked ? marked
            : session.IsFill && session.SelectedArea is { } area ? Rows.FirstOrDefault(r => r.Area?.Id == area.Id)
            : session.IsRiver ? session.SelectedRiver is { } river ? Rows.FirstOrDefault(r => r.River?.Id == river.Id) : null
            : byHeights && session.IsSculpt ? Rows.FirstOrDefault(r => r.Heights is { } h && h.Id == session.ActiveHeightLayer?.Id)
            : byRoad && session.IsRoads ? session.SelectedRoad is { } road ? Rows.FirstOrDefault(r => r.Road?.Id == road.Id) : null
            : byPlace && session.IsNames ? session.SelectedPlace is { } place ? Rows.FirstOrDefault(r => r.Place?.Id == place.Id)
                : session.SelectedSummit is { } summit ? Rows.FirstOrDefault(r => r.Summit == summit) : null
            : byAirfield && session.IsAirfields ? session.SelectedAirfield is { } field ? Rows.FirstOrDefault(r => r.Airfield?.Id == field.Id) : null
            : byLine && session.SelectedLine is { } line ? Rows.FirstOrDefault(r => r.Line?.Id == line.Id)
            : byZone && session.SelectedZone is { } zone ? Rows.FirstOrDefault(r => r.Zone?.Id == zone.Id)
            : selected is null ? null : Rows.FirstOrDefault(r => r.Node == selected);
        if (row == selectedRow) return;
        selectedRow = row;
        OnPropertyChanged(nameof(SelectedRow));
        foreach (var s in Sections) s.ShowSelected();
        if (row?.Road is not null || row?.Place is not null || row?.Summit is not null) BringIntoView?.Invoke(row);
    }

    /// <summary>An object picked in the scene is marked here too: its layer opens, what was opened for the one before closes.</summary>
    private void Reveal()
    {
        if (session.Terrain is not { } t) return;
        if ((session.SelectedLinked ?? session.EditedPrefab) is { } linked)
        {
            if (markedKey == PlacedKey(linked) && selectedRow?.Key == markedKey) return;
            RevealOnly("prefabs", PrefabKey(linked));
            markedKey = PlacedKey(linked);
            BuildRows();
            if (selectedRow is { } marked) BringIntoView?.Invoke(marked);
            return;
        }
        if (markedKey?.StartsWith("placed ") == true) { markedKey = null; ShowSelectedRow(); }
        if (session.Selection.Count != 1) return;
        var o = t.World.Objects[session.SelectedObject];
        if (Nodes.FirstOrDefault(n => n.LayerIndex == o.Layer) is not { } layer) return;
        var model = layer.Children.FirstOrDefault(c => c.ModelIndex == o.ModelIndex);
        if (model is null || model == selected) return;
        string key = LayerKey(layer.Layer!);
        RevealOnly(LayersKey, FolderKey(layer.Folder), key, KindKey(key, model.Category));
        markedKey = null;
        selected = model;
        OnPropertyChanged(nameof(Selected));
        BuildRows();
        if (selectedRow is { } row) BringIntoView?.Invoke(row);
    }

    [RelayCommand]
    private void ToggleOpen(HierarchyRow? row)
    {
        if (row is not { HasCaret: true }) return;
        if (row.Key == toolSection)
        {
            toolFolded = !toolFolded;
            if (toolFolded) open.Remove(row.Key);
        }
        else if (!(open.Remove(row.Key) | revealed.Remove(row.Key))) open.Add(row.Key);
        BuildRows();
    }

    /// <summary>The eye: shows or hides a layer, or every layer under a heading.</summary>
    [RelayCommand]
    private void ToggleShown(HierarchyRow? row)
    {
        if (row is null) return;
        bool show = !row.IsShown;
        if (row.Heights is { } h) { session.SetHeightLayerVisible(h.Id, show); return; }
        var these = row.Layers.ToDictionary(l => l.LayerIndex);
        if (session.Terrain is { } t) session.SetLayersVisible(l => these.ContainsKey(l) ? show : t.World.Layers[l].Visible);
    }

    [RelayCommand]
    private void ToggleRowLock(HierarchyRow? row)
    {
        if (row is null) return;
        bool locked = !row.IsLocked;
        if (row.Heights is { } h) { session.SetHeightLayerLocked(h.Id, locked); return; }
        foreach (var n in row.Layers) if (n.Locked != locked) session.SetLayerLocked(n.LayerIndex, locked);
    }

    /// <summary>Select all of a layer, a model in it, or every layer under a heading.</summary>
    [RelayCommand]
    private void SelectRow(HierarchyRow? row)
    {
        if (row?.Node is { } n) SelectAllIn(n);
        else if (row is { Models: [var first, ..] }) session.SelectModels(row.Models.Select(m => m.ModelIndex).ToHashSet(), first.ParentLayer);
        else if (row is not null) session.SelectLayers(row.Layers.Select(l => l.LayerIndex).ToHashSet());
    }

    // ---- The menu of height layers ----

    [RelayCommand]
    private Task NewHeightLayer() => session.AskNewHeightLayerAsync();
    [RelayCommand]
    private Task ImportHeights() => session.AskImportHeightsAsync();

    [RelayCommand]
    private async Task RenameHeights(HierarchyRow? row)
    {
        if (row?.Heights is not { } h || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename height layer"), Tr("Name of the layer"), h.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != h.Name) session.RenameHeightLayer(h.Id, name);
    }

    [RelayCommand]
    private void HeightsUp(HierarchyRow? row) { if (row?.Heights is { } h) session.MoveHeightLayer(h.Id, 1); }
    [RelayCommand]
    private void HeightsDown(HierarchyRow? row) { if (row?.Heights is { } h) session.MoveHeightLayer(h.Id, -1); }
    [RelayCommand(CanExecute = nameof(CanMergeHeights))]
    private void MergeHeights(HierarchyRow? row) { if (row?.Heights is { } h) session.MergeHeightLayer(h.Id); }
    private bool CanMergeHeights(HierarchyRow? row) => row?.Heights is { } h && session.MergeProblem(h) is null;
    [RelayCommand]
    private void DeleteHeights(HierarchyRow? row) { if (row?.Heights is { } h) session.DeleteHeightLayer(h.Id); }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> changed = new();

    /// <summary>How much ground a height layer changes, "1.1 ha"; counted once for each state of it.</summary>
    private string AreaOf(HeightLayer layer)
    {
        int samples = (int)changed.GetValue(layer.Tiles, _ => layer.CountSamples());
        float cell = session.Terrain!.World.Heights.CellSize;
        double hectares = samples * (double)cell * cell / 10_000;
        return samples == 0 ? "" : hectares < 0.1 ? "< 0.1 ha" : hectares < 1000 ? hectares.ToString("0.0", Inv) + " ha" : (hectares / 100).ToString("0.0", Inv) + " km²";
    }

    // ---- The menu of the ground ----

    [RelayCommand]
    private Task ImportMask() => session.AskImportMaskAsync();
    [RelayCommand]
    private Task ExportMask() => session.AskExportMaskAsync();
    [RelayCommand]
    private Task MakePicture() => session.AskSatelliteAsync();
    [RelayCommand]
    private Task ExportPicture() => session.AskExportSatelliteAsync();
    [RelayCommand]
    private Task AddSurface() => session.AskSurfaceAsync(edit: false);

    // ---- The menu of roads ----

    [RelayCommand]
    private void FrameRoad(HierarchyRow? row) { if (row?.Road is { } r) session.FocusRoad(r); }
    [RelayCommand]
    private void DeleteRoad(HierarchyRow? row) { if (row?.Road is { } r) session.DeleteRoad(r.Id); }
    [RelayCommand]
    private async Task RenameRoad(HierarchyRow? row)
    {
        if (row?.Road is not { } r || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename road"), Tr("Name of the road"), r.Title);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != r.Title) session.RenameRoad(r.Id, name);
    }
    [RelayCommand]
    private void DrawRoad() => session.SetRoadTool(RoadTool.Draw);
    [RelayCommand]
    private void FitRoads() => session.FitRoadsAgain();
    [RelayCommand]
    private Task ImportRoads() => session.AskShapesAsync(ShapeUse.Roads);
    [RelayCommand]
    private Task ExportRoads() => session.AskShapesAsync(output: ShapeOutput.Roads);

    // ---- The menu of place names ----

    [RelayCommand]
    private void ShowPlace(HierarchyRow? row)
    {
        if (row is null) return;
        SelectedRow = row;
        session.FocusPlace();
    }
    [RelayCommand]
    private void ShowPlaceInScene(HierarchyRow? row)
    {
        if (row is null) return;
        SelectedRow = row;
        session.ShowPlaceInScene();
    }
    [RelayCommand]
    private void NamePlace(HierarchyRow? row)
    {
        if (row is null) return;
        SelectedRow = row;
        session.WantPlaceName();
    }
    [RelayCommand]
    private void DeletePlace(HierarchyRow? row) { if (row?.Place is { } p) session.DeletePlace(p.Id); }
    [RelayCommand]
    private void AddName()
    {
        session.Tool = EditTool.Names;
        session.NameMode = NameMode.Add;
    }

    // ---- The menu of airfields ----

    [RelayCommand]
    private void ShowAirfield(HierarchyRow? row)
    {
        if (row is null) return;
        SelectedRow = row;
        session.FocusAirfield();
    }
    [RelayCommand]
    private void ShowAirfieldInScene(HierarchyRow? row)
    {
        if (row is null) return;
        SelectedRow = row;
        session.ShowAirfieldInScene();
    }
    [RelayCommand]
    private void MakeMainAirfield(HierarchyRow? row) { if (row?.Airfield is { } f) session.MakeMainAirfield(f.Id); }
    [RelayCommand]
    private void DeleteAirfield(HierarchyRow? row) { if (row?.Airfield is { } f) session.DeleteAirfield(f.Id); }
    [RelayCommand]
    private void DrawRunway()
    {
        session.Tool = EditTool.Airfields;
        session.AirfieldMode = AirfieldMode.Draw;
    }

    // ---- The menu of lines ----

    [RelayCommand]
    private void FrameLine(HierarchyRow? row) { if (row?.Line is { } l) session.FocusLine(l); }
    [RelayCommand]
    private void SetLineAgain(HierarchyRow? row)
    {
        if (row?.Line is not { } l) return;
        session.SelectLine(l.Id);
        session.SetLineAgain();
    }
    [RelayCommand]
    private void SelectLineObjects(HierarchyRow? row) { if (row?.Line is { } l) session.SelectLineObjects(l.Id); }
    [RelayCommand]
    private void ReleaseLine(HierarchyRow? row) { if (row?.Line is { } l) session.ReleaseLine(l.Id); }
    [RelayCommand]
    private void DeleteLine(HierarchyRow? row) { if (row?.Line is { } l) session.DeleteLine(l.Id); }
    [RelayCommand]
    private async Task RenameLine(HierarchyRow? row)
    {
        if (row?.Line is not { } l || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename line"), Tr("Name of the line"), l.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != l.Name) session.RenameLine(l.Id, name);
    }
    [RelayCommand]
    private void DrawLine()
    {
        session.Tool = EditTool.Line;
        session.LineMode = LineMode.Draw;
    }

    // ---- The menu of rivers ----

    [RelayCommand]
    private void FrameRiver(HierarchyRow? row) { if (row?.River is { } r) session.FocusRiver(r); }
    [RelayCommand]
    private void TurnRiver(HierarchyRow? row)
    {
        if (row?.River is not { } r) return;
        session.OpenRiver(r.Id);
        if (r.Dug) session.TakeBackRiver();
        else session.DigRiver();
    }
    [RelayCommand]
    private void ReleaseRiver(HierarchyRow? row) { if (row?.River is { } r) session.ReleaseRiver(r.Id); }
    [RelayCommand]
    private void DeleteRiver(HierarchyRow? row) { if (row?.River is { } r) session.DeleteRiver(r.Id); }
    [RelayCommand]
    private async Task RenameRiver(HierarchyRow? row)
    {
        if (row?.River is not { } r || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename river"), Tr("Name of the river"), r.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != r.Name) session.RenameRiver(r.Id, name);
    }
    [RelayCommand]
    private void DrawRiver()
    {
        session.SetHeightTool(HeightTool.River);
        session.DrawsRiver = true;
    }

    // ---- The menu of filled areas ----

    [RelayCommand]
    private void FrameArea(HierarchyRow? row) { if (row?.Area is { } a) session.FocusArea(a); }
    [RelayCommand]
    private void TurnArea(HierarchyRow? row)
    {
        if (row?.Area is not { } a) return;
        session.OpenArea(a.Id);
        if (session.SelectedArea is { IsFilled: true, Stale: false }) session.EmptyArea();
        else session.FillArea();
    }
    [RelayCommand]
    private Task DeleteArea(HierarchyRow? row) => row?.Area is { } a ? session.DeleteAreaAsync(a.Id) : Task.CompletedTask;
    [RelayCommand]
    private async Task RenameArea(HierarchyRow? row)
    {
        if (row?.Area is not { } a || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename area"), Tr("Name of the area"), a.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != a.Name) session.RenameArea(a.Id, name);
    }

    // ---- The menu of linked prefabs ----

    public bool IsEditingPrefab => session.IsEditingPrefab;
    public bool HasOlder(HierarchyRow row) => OlderOf(row).Count > 0;

    /// <summary>The older ones "Update" is for; of all of a prefab without those changed on their own.</summary>
    private List<PlacedPrefab> OlderOf(HierarchyRow? row) => row?.Placed is not { } p ? []
        : [.. (row.Kind == HierarchyKind.Prefab ? session.SameLinked(p).Where(o => !session.IsOnItsOwn(o)) : [p]).Where(session.IsOlder)];

    [RelayCommand] private void ShowPrefabs() => session.ShowPrefabs();
    [RelayCommand] private void EditPlaced(HierarchyRow? row) { if (row?.Placed is { } p) session.EditPrefab(p); }
    [RelayCommand] private void SelectPlaced(HierarchyRow? row) { if (row?.Placed is { } p) session.SelectLinked(p, all: row.Kind == HierarchyKind.Prefab); }
    [RelayCommand]
    private void FramePlaced(HierarchyRow? row)
    {
        if (row?.Placed is not { } p) return;
        session.SelectLinked(p);
        session.FocusSelected();
    }
    [RelayCommand]
    private void UpdatePlaced(HierarchyRow? row) => session.UpdateLinked(OlderOf(row));
    [RelayCommand] private void ReleasePlaced(HierarchyRow? row) { if (row?.Placed is { } p) session.ReleaseLinked(row.Kind == HierarchyKind.Prefab ? session.SameLinked(p) : [p]); }
    [RelayCommand]
    private void DeletePlaced(HierarchyRow? row)
    {
        if (row?.Placed is not { } p || session.IsEditingPrefab) return;
        session.SelectLinked(p);
        session.DeleteSelection();
    }

    // ---- The menu of zones ----

    [RelayCommand]
    private void FrameZone(HierarchyRow? row) { if (row?.Zone is { } z) session.FocusZone(z); }

    [RelayCommand]
    private void FillZone(HierarchyRow? row)
    {
        if (row?.Zone is not { } z) return;
        session.SelectZone(z.Id);
        session.FillZone();
    }

    [RelayCommand]
    private async Task FillAllZones()
    {
        if (session.Terrain is not { } t) return;
        session.CommitZone();
        double many = t.World.Zones.Sum(EditorSession.ZoneEstimate);
        if (many > EditorSession.MostToRefill && session.Dialogs is { } d
            && !await d.ConfirmAsync(Tr("Fill all zones"), Tr($"The zones get about {many.ToString("N0", Inv)} objects together. That takes a while and makes the terrain heavier."), Tr("Fill"))) return;
        session.FillAllZones();
    }

    [RelayCommand]
    private void DrawZone()
    {
        session.Tool = EditTool.Zone;
        session.ZoneMode = ZoneMode.Draw;
    }

    [RelayCommand]
    private void SelectZoneObjects(HierarchyRow? row) { if (row?.Zone is { } z) session.SelectZoneObjects(z.Id); }

    [RelayCommand]
    private void DeleteZone(HierarchyRow? row) { if (row?.Zone is { } z) session.DeleteZone(z.Id); }

    [RelayCommand]
    private async Task RenameZone(HierarchyRow? row)
    {
        if (row?.Zone is not { } z || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync(Tr("Rename zone"), Tr("Name of the zone"), z.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != z.Name) session.RenameZone(z.Id, name);
    }

    /// <summary>The section with this key: always the same one, so its list keeps its place on screen.</summary>
    private HierarchySection Section(string key, string name, MapSymbol symbol, string add, System.Windows.Input.ICommand? command)
    {
        if (made.TryGetValue(key, out var there)) return there;
        var head = new HierarchyRow(key, HierarchyKind.Section, 0) { Name = name, Symbol = symbol, AddTip = add, Add = command };
        return made[key] = head.Section = new HierarchySection(this, head);
    }

    private void BuildRows()
    {
        if (SectionOfTool != toolSection) (toolSection, toolFolded) = (SectionOfTool, false);
        var old = Rows.ToDictionary(r => r.Key, StringComparer.Ordinal);
        HierarchyRow Row(string key, HierarchyKind kind, int depth) => old.TryGetValue(key, out var r) && r.Kind == kind && r.Indent == depth * 12 ? r : new HierarchyRow(key, kind, depth);
        bool searching = Search.Trim().Length > 0;
        bool Hit(string name) => name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase);
        static string N(int count) => count.ToString("N0", Inv);
        var sections = new List<HierarchySection>();

        // Fills a section; what it holds is only made when it is open, or to see whether the search finds something in it.
        void Fill(HierarchySection s, string count, bool empty, Func<List<HierarchyRow>> make)
        {
            var rows = !empty && (searching || Unfolded(s.Head.Key)) ? make() : [];
            (s.Head.CountText, s.Head.IsEmpty, s.Head.HasCaret, s.Head.IsOpen) = (count, empty, !empty, !empty && (searching ? rows.Count > 0 : Unfolded(s.Head.Key)));
            foreach (var r in rows) r.Section = s;
            // Only what differs is changed, so the list keeps its place on screen.
            int first = 0;
            while (first < rows.Count && first < s.Rows.Count && rows[first] == s.Rows[first]) first++;
            int tail = 0;
            while (tail < rows.Count - first && tail < s.Rows.Count - first && rows[^(tail + 1)] == s.Rows[^(tail + 1)]) tail++;
            for (int i = s.Rows.Count - tail - 1; i >= first; i--) s.Rows.RemoveAt(i);
            for (int i = first; i < rows.Count - tail; i++) s.Rows.Insert(i, rows[i]);
            sections.Add(s);
        }

        if (session.Terrain is { World: var world })
        {
            if (session.IsSculpt)
            {
                var layers = session.HeightLayers;
                Fill(Section("heights", Tr("Height layers"), MapSymbol.Stack, Tr("New height layer"), NewHeightLayerCommand), N(layers.Count), false, () =>
                {
                    var list = new List<HierarchyRow>();
                    foreach (var l in layers.Reverse().Where(l => !searching || Hit(l.Name)))
                    {
                        var r = Row("heights " + l.Id, HierarchyKind.Heights, 0);
                        (r.Heights, r.Name, r.CountText, r.Symbol, r.IsShown, r.IsLocked) = (l, l.Name, AreaOf(l), MapSymbol.Heights, l.Visible, l.Locked);
                        list.Add(r);
                        if (session.IsFill) list.AddRange(AreaRows(a => a.Layer == l.Id));
                    }
                    if (searching) return list;
                    if (world.HeightLayers.Find(l => l.OfRoads) is { } fitted)
                    {
                        var r = Row(HierarchyRow.RoadsKey, HierarchyKind.Heights, 0);
                        (r.Name, r.CountText, r.Symbol, r.IsLocked, r.Tip) = (Tr("Fitted to roads"), AreaOf(fitted), MapSymbol.Road, true, Tr("Follows the roads by itself. Switch it off for a road in the Roads mode (R)."));
                        list.Add(r);
                    }
                    if (world.HeightLayers.Find(l => l.OfRivers) is { } dug)
                    {
                        var r = Row(HierarchyRow.RiversKey, HierarchyKind.Heights, 0);
                        (r.Name, r.CountText, r.Symbol, r.IsLocked, r.Tip) = (Tr("Dug by the rivers"), AreaOf(dug), MapSymbol.Stream, true, Tr("Follows the rivers by itself"));
                        list.Add(r);
                    }
                    var below = Row(HierarchyRow.ImportedKey, HierarchyKind.Heights, 0);
                    (below.Name, below.Symbol, below.IsLocked, below.Tip) = (Tr("Imported heights"), MapSymbol.Stack, true, world.HeightSource);
                    list.Add(below);
                    return list;
                });
            }

            shownRivers = world.Rivers;
            Fill(Section("rivers", Tr("Water"), MapSymbol.Water, Tr("Draw a river"), DrawRiverCommand), N(world.Rivers.Count), world.Rivers.Count == 0, () => world.Rivers.Where(r => !searching || Hit(r.Name)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(river =>
            {
                var r = Row("river " + river.Id, HierarchyKind.River, 0);
                (r.River, r.Name, r.CountText, r.Symbol) = (river, river.Name, river.Dug ? EditorSession.RoadLength(river.Length) : Tr("not dug"), MapSymbol.Stream);
                return r;
            }).ToList());

            if (session is { IsPicture: true, Mask: { } sheet, Terrain.Satellite: var tiles })
                Fill(Section("picture", Tr("Satellite picture"), MapSymbol.Photo, Tr("Import or make a picture…"), MakePictureCommand), tiles is null ? Tr("none||picture") : Tr($"{sheet.Resolution:0.##} m a pixel"), tiles is null, () =>
                {
                    if (searching || tiles is null) return [];
                    long painted = world.NewSatellite?.Painted.Values.Sum(n => (long)n) ?? 0;
                    var hand = Row("picture painted", HierarchyKind.Ground, 0);
                    (hand.Name, hand.CountText, hand.Symbol) = (Tr("Painted by hand"), painted == 0 ? "" : EditorSession.PatchText(painted * (double)sheet.Resolution * sheet.Resolution), MapSymbol.Paint);
                    var below = Row(HierarchyRow.PictureKey, HierarchyKind.Ground, 0);
                    (below.Name, below.Symbol, below.IsLocked, below.Tip) = (Tr("Imported picture"), MapSymbol.Photo, true, Tr("What Restore brings back"));
                    return [hand, below];
                });

            if (session is { IsGround: true, Mask: { } mask })
                Fill(Section("ground", Tr("Ground"), MapSymbol.Mask, Tr("Add surface…"), AddSurfaceCommand), Tr($"{mask.Surfaces.Count} surfaces"), false, () =>
                {
                    if (searching) return [];
                    long painted = mask.Painted();
                    var hand = Row("ground painted", HierarchyKind.Ground, 0);
                    (hand.Name, hand.CountText, hand.Symbol) = (Tr("Painted by hand"), painted == 0 ? "" : EditorSession.PatchText(painted * (double)mask.Resolution * mask.Resolution), MapSymbol.Paint);
                    var below = Row(HierarchyRow.MaskKey, HierarchyKind.Ground, 0);
                    (below.Name, below.Symbol, below.IsLocked, below.Tip) = (Tr("Imported mask"), MapSymbol.Mask, true, mask.Source);
                    return [hand, .. session.IsFill ? AreaRows(_ => true) : [], below];
                });

            var summits = session.IsNames ? session.FreeSummits : [];
            Fill(Section("places", Tr("Place names"), MapSymbol.Names, Tr("Add a place name"), AddNameCommand), N(session.PlaceList.Count), session.PlaceList.Count + summits.Count == 0, () =>
            {
                var list = new List<HierarchyRow>();
                foreach (var p in session.PlaceList.Where(p => !searching || Hit(p.Name)).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var r = Row("place " + p.Id, HierarchyKind.Place, 0);
                    (r.Place, r.Name, r.Symbol, r.Tip) = (p, p.Name.Length > 0 ? p.Name : "…", MapSymbol.OfPlace(p.Type), PlaceKind.Of(p.Type)?.Title ?? p.Type);
                    list.Add(r);
                }
                if (searching || summits.Count == 0) return list;
                var g = Row(SummitsKey, HierarchyKind.PlaceGroup, 0);
                (g.Name, g.CountText, g.Symbol, g.HasCaret, g.IsOpen) = (Tr("Summits without a name"), N(summits.Count), MapSymbol.Heights, true, !Unfolded(SummitsKey)); // the one group that starts open
                list.Add(g);
                if (g.IsOpen)
                    foreach (var s in summits.OrderByDescending(s => s.Height))
                    {
                        var r = Row(Tr($"summit {s.X} {s.Z}"), HierarchyKind.Summit, 1);
                        (r.Summit, r.Name, r.Symbol) = (s, $"{s.Height.ToString("0", Inv)} m", MapSymbol.Heights);
                        list.Add(r);
                    }
                return list;
            });

            Fill(Section("airfields", Tr("Airfields"), MapSymbol.Plane, Tr("Draw a runway"), DrawRunwayCommand), N(session.AirfieldList.Count), session.AirfieldList.Count == 0, () => session.AirfieldList.Select((f, i) => (Field: f, IsMain: i == 0)).Where(f => !searching || Hit(f.Field.Name)).Select(f =>
            {
                var r = Row("airfield " + f.Field.Id, HierarchyKind.Airfield, 0);
                (r.Airfield, r.Name, r.CountText, r.Symbol, r.Tip) = (f.Field, f.Field.Name, f.IsMain ? Tr("main") : "", MapSymbol.Plane, Tr($"Runway {f.Field.StartNumber} / {f.Field.EndNumber}, {f.Field.Length:0} m"));
                return r;
            }).ToList());

            Fill(Section("roads", Tr("Roads"), MapSymbol.Road, Tr("Draw a road"), DrawRoadCommand), N(session.RoadList.Count), session.RoadList.Count == 0, () =>
            {
                var list = new List<HierarchyRow>();
                var roads = session.RoadList.Select(r => r.Id == session.SelectedRoad?.Id ? session.SelectedRoad : r).Where(r => !searching || Hit(r.Title) || Hit(session.RoadTypeOf(r.Type).Name));
                foreach (var kind in roads.GroupBy(r => r.Type).OrderBy(g => g.Key))
                {
                    var g = Row(RoadTypeKey(kind.Key), HierarchyKind.RoadType, 0);
                    (g.Name, g.CountText, g.Symbol, g.HasCaret, g.IsOpen) = (session.RoadTypeOf(kind.Key).Name, N(kind.Count()), MapSymbol.Road, true, searching || Unfolded(g.Key));
                    list.Add(g);
                    if (!g.IsOpen) continue;
                    foreach (var road in kind)
                    {
                        var r = Row("road " + road.Id, HierarchyKind.Road, 1);
                        (r.Road, r.Name, r.CountText, r.Symbol) = (road, road.Title, EditorSession.RoadLength(road.Length), MapSymbol.Road);
                        list.Add(r);
                    }
                }
                return list;
            });

            var drawn = lines.Select(n => (Line: session.LineList.FirstOrDefault(l => l.Id == n.Id), n.Count)).Where(l => l.Line is not null).ToList();
            Fill(Section("lines", Tr("Lines"), MapSymbol.Line, Tr("Draw a line"), DrawLineCommand), N(drawn.Count), drawn.Count == 0, () => drawn.Where(l => !searching || Hit(l.Line!.Name)).Select(l =>
            {
                var r = Row("line " + l.Line!.Id, HierarchyKind.Line, 0);
                (r.Line, r.Name, r.CountText, r.Symbol) = (l.Line, l.Line.Name, N(l.Count), LineViewModel.SymbolOf(l.Line.Recipe));
                return r;
            }).ToList());

            var linked = session.LinkedList;
            Fill(Section("prefabs", Tr("Prefabs"), MapSymbol.Prefab, Tr("Drag one from the Assets panel into the scene"), ShowPrefabsCommand), N(linked.Count), linked.Count == 0, () =>
            {
                var list = new List<HierarchyRow>();
                foreach (var (name, all) in linked.GroupBy(p => p.Of.Id).Select(g => (Name: session.NameOf(g.Last()), All: g.ToList())).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    if (searching && !Hit(name)) continue;
                    var r = Row(PrefabKey(all[0]), HierarchyKind.Prefab, 0);
                    (r.Placed, r.Name, r.CountText, r.Symbol, r.HasCaret, r.IsOpen) = (all[0], name, N(all.Count), MapSymbol.Prefab, true, Unfolded(r.Key));
                    list.Add(r);
                    if (!r.IsOpen) continue;
                    foreach (var p in all)
                    {
                        var one = Row(PlacedKey(p), HierarchyKind.Placed, 1);
                        (one.Placed, one.Name, one.CountText, one.Symbol) = (p, session.PlaceOf(p), session.IsOnItsOwn(p) ? Tr("changed") : session.IsOlder(p) ? Tr("older") : N(session.ObjectsOfLinked(p).Count), MapSymbol.Prefab);
                        list.Add(one);
                    }
                }
                return list;
            });

            Fill(Section("zones", Tr("Zones"), MapSymbol.Zone, Tr("Draw a zone"), DrawZoneCommand), N(zones.Count), zones.Count == 0, () => zones.Where(z => !searching || Hit(z.Zone.Name)).Select(z =>
            {
                var r = Row("zone " + z.Zone.Id, HierarchyKind.Zone, 0);
                (r.Zone, r.Name, r.CountText, r.Symbol) = (z.Zone, z.Zone.Name, z.Zone.KeepClear ? "" : N(z.Count), z.Zone.KeepClear ? MapSymbol.Glade : MapSymbol.Zone);
                return r;
            }).ToList());

            var layersHead = Section(LayersKey, Tr("Layers"), MapSymbol.Layer, Tr("New layer or folder"), null); // two things to add: the view shows a menu
            Switches(layersHead.Head, Nodes);
            Fill(layersHead, N(Nodes.Sum(n => n.Count)), Nodes.Count == 0, LayerRows);
        }

        for (int i = 0; i < sections.Count; i++)
        {
            int at = Sections.IndexOf(sections[i]);
            if (at < 0) Sections.Insert(i, sections[i]);
            else if (at != i) Sections.Move(at, i);
        }
        while (Sections.Count > sections.Count) Sections.RemoveAt(Sections.Count - 1);
        Rows = [.. Sections.SelectMany(s => s.Rows.Prepend(s.Head))];
        ShowSelectedRow();
        foreach (var s in Sections) s.Refresh();

        // The filled areas of the mode, the one filled last on top as the layers are.
        List<HierarchyRow> AreaRows(Func<Areas.FilledArea, bool> which) => [.. session.AreaList.Where(which).Reverse().Select(a =>
        {
            var r = Row("area " + a.Id, HierarchyKind.Area, 1);
            (r.Area, r.Name, r.CountText, r.Symbol) = (a, a.Name, a.IsFilled ? EditorSession.AreaText(a.Size) : Tr("not filled"), MapSymbol.Zone);
            return r;
        })];

        // Folders and layers in one order from A to Z; in a layer the kinds of objects, in those the models.
        List<HierarchyRow> LayerRows()
        {
            var list = new List<HierarchyRow>();
            bool Shown(HierarchyNode n) => !searching || Hit(n.Name) || Hit(n.Folder) || n.Children.Any(c => Hit(c.Name));
            var tops = Nodes.Where(n => n.Folder.Length == 0).Select(n => (n.Name, Layers: (IReadOnlyList<HierarchyNode>)[n], IsFolder: false))
                .Concat(Nodes.Where(n => n.Folder.Length > 0).GroupBy(n => n.Folder).Select(g => (Name: g.Key, Layers: (IReadOnlyList<HierarchyNode>)g.ToList(), IsFolder: true)))
                .Concat(Folders.Where(f => !Nodes.Any(n => n.Folder == f)).Select(f => (Name: f, Layers: (IReadOnlyList<HierarchyNode>)[], IsFolder: true)));
            foreach (var (name, layers, isFolder) in tops.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!layers.Any(Shown) && !(layers.Count == 0 && (!searching || Hit(name)))) continue;
                if (!isFolder) { AddLayer(list, layers[0], 0); continue; }
                var g = Row(FolderKey(name), HierarchyKind.Folder, 0);
                (g.Name, g.CountText, g.Symbol, g.HasCaret, g.IsOpen) = (name, N(layers.Sum(l => l.Count)), MapSymbol.Folder, layers.Count > 0, layers.Count > 0 && (searching || Unfolded(g.Key)));
                g.Tip = Tr("A folder: it keeps layers together in this list and changes nothing on the terrain. Drag layers onto it, or out of it onto the heading Layers.");
                Switches(g, layers);
                var target = g.IsOpen ? null : layers.FirstOrDefault(l => l.LayerIndex == session.ActiveLayer);
                (g.IsTarget, g.TargetTip) = (target is not null, target is null ? null : Tr($"New objects go into {target.Name}"));
                list.Add(g);
                if (g.IsOpen) foreach (var l in layers.Where(Shown).OrderBy(l => LayerFolders.NameIn(l.Folder, l.Name), StringComparer.CurrentCultureIgnoreCase)) AddLayer(list, l, 1);
            }
            return list;
        }

        void AddLayer(List<HierarchyRow> list, HierarchyNode n, int depth)
        {
            string key = LayerKey(n.Layer!);
            bool byModel = searching && !Hit(n.Name) && !Hit(n.Folder);
            var r = Row(key, HierarchyKind.Layer, depth);
            (r.Node, r.Name, r.Tip, r.CountText, r.Symbol, r.HasCaret, r.IsOpen) = (n, LayerFolders.NameIn(n.Folder, n.Name), n.Name, N(n.Count), SymbolOf(n), n.Children.Count > 0, n.Children.Count > 0 && (byModel || Unfolded(key)));
            (r.IsTarget, r.TargetTip) = (n.LayerIndex == session.ActiveLayer, Tr("New objects go into this layer"));
            Switches(r, [n]);
            list.Add(r);
            if (!r.IsOpen) return;
            var kinds = n.Children.Where(c => !byModel || Hit(c.Name)).GroupBy(c => c.Category).OrderBy(g => Array.IndexOf(KindOrder, g.Key)).ToList();
            bool one = n.Children.All(c => c.Category == n.Children[0].Category); // a single kind needs no row of its own
            foreach (var kind in kinds)
            {
                if (!one)
                {
                    var k = Row(KindKey(key, kind.Key), HierarchyKind.Category, depth + 1);
                    k.Models = kind.ToArray();
                    (k.Name, k.CountText, k.Symbol, k.HasCaret, k.IsOpen) = (CategoryName(kind.Key), N(kind.Sum(c => c.Count)), SymbolOf(kind.Key), true, byModel || Unfolded(k.Key));
                    list.Add(k);
                    if (!k.IsOpen) continue;
                }
                foreach (var c in kind)
                {
                    var m = Row($"{key} model {c.ModelIndex}", HierarchyKind.Model, depth + (one ? 1 : 2));
                    (m.Node, m.Name, m.Tip, m.CountText, m.Symbol) = (c, c.Name, c.Path, N(c.Count), c.Symbol);
                    list.Add(m);
                }
            }
        }

        static void Switches(HierarchyRow r, IReadOnlyList<HierarchyNode> layers)
        {
            r.Layers = layers.ToArray();
            r.IsShown = layers.Count == 0 || layers.Any(l => l.Visible);
            r.IsLocked = layers.Count > 0 && layers.All(l => l.Locked);
        }
    }

    private static readonly ObjectCategory[] KindOrder =
        [ObjectCategory.Tree, ObjectCategory.Bush, ObjectCategory.Rock, ObjectCategory.Building, ObjectCategory.Wall, ObjectCategory.Road, ObjectCategory.Infrastructure, ObjectCategory.Military, ObjectCategory.Other];

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The map symbol of a layer: by a word in its name, else by what it holds most of.</summary>
    internal static MapSymbol SymbolOf(HierarchyNode layer)
    {
        foreach (var (words, symbol) in Words)
            if (words.Any(w => layer.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) return symbol;
        var kinds = layer.Children.GroupBy(c => c.Symbol).ToList();
        return kinds.Count is 0 or > 4 ? MapSymbol.Layer : kinds.MaxBy(g => g.Sum(c => c.Count))!.Key; // of everything something is no kind
    }

    private static readonly (string[] Words, MapSymbol Symbol)[] Words =
    [
        (["graveyard", "cemetery"], MapSymbol.Cross), (["fuel"], MapSymbol.Fuel), (["powerline", "power_line"], MapSymbol.Pole),
        (["airport", "airfield", "runway"], MapSymbol.Plane), (["pier", "harbour", "harbor"], MapSymbol.Pier), (["military", "camp"], MapSymbol.Tent),
        (["tree", "forest"], MapSymbol.Conifer), (["bush"], MapSymbol.Bush), (["rock", "stone"], MapSymbol.Rock), (["city", "town", "village"], MapSymbol.House),
    ];

    internal static MapSymbol SymbolOf(ObjectCategory c) => c switch
    {
        ObjectCategory.Tree => MapSymbol.Conifer,
        ObjectCategory.Bush => MapSymbol.Bush,
        ObjectCategory.Rock => MapSymbol.Rock,
        ObjectCategory.Building => MapSymbol.House,
        ObjectCategory.Wall => MapSymbol.Wall,
        ObjectCategory.Road => MapSymbol.Road,
        ObjectCategory.Infrastructure => MapSymbol.Pole,
        ObjectCategory.Military => MapSymbol.Tent,
        _ => MapSymbol.Layer,
    };

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSession.Terrain)) Rebuild();
        else if (e.PropertyName is nameof(EditorSession.IsSculpt) or nameof(EditorSession.IsRiver) or nameof(EditorSession.IsGround) or nameof(EditorSession.IsPicture) or nameof(EditorSession.IsRoads) or nameof(EditorSession.IsNames) or nameof(EditorSession.IsAirfields)
            or nameof(EditorSession.IsLine) or nameof(EditorSession.IsZone))
        {
            byHeights = session.IsSculpt;
            byRoad = session.IsRoads;
            byLine = session.IsLine && session.SelectedLine is not null;
            byZone = session.IsZone && session.SelectedZone is not null;
            if (toolSection != SectionOfTool) markedKey = null;
            if (!rebuildPosted) BuildRows();
        }
        else if (e.PropertyName == nameof(EditorSession.ActiveLayer) && !rebuildPosted) BuildRows();
    }

    private void Rebuild()
    {
        var selectedLayer = Nodes.FirstOrDefault(n => n == selected || n.Children.Contains(selected!))?.Layer;
        int selectedModel = selected?.IsModel == true ? selected.ModelIndex : -1;
        HierarchyNode? reselect = null;
        Nodes.Clear();
        var world = session.Terrain?.World;
        zones.Clear();
        lines.Clear();
        if (world != shownWorld)
        {
            shownWorld = world;
            open.Clear();
            revealed.Clear();
            open.Add(LayersKey);
            if (world?.Layers.Count == 1) open.Add(LayerKey(world.Layers[0])); // opened from a WRP: what is in it, by kind
        }
        if (world is null)
        {
            Summary = Tr("No terrain open");
            OnPropertyChanged(nameof(Summary));
            BuildRows();
            return;
        }
        // Objects per layer and model in one pass.
        var perLayer = new Dictionary<int, int>[world.Layers.Count];
        for (int l = 0; l < perLayer.Length; l++) perLayer[l] = new Dictionary<int, int>();
        var perZone = new Dictionary<int, int>();
        foreach (var o in world.Objects)
        {
            if (o.Deleted) continue;
            if ((uint)o.Layer < (uint)perLayer.Length) perLayer[o.Layer][o.ModelIndex] = perLayer[o.Layer].GetValueOrDefault(o.ModelIndex) + 1;
            if (o.Zone != 0) perZone[o.Zone] = perZone.GetValueOrDefault(o.Zone) + 1;
        }
        lines = world.Lines.Select(l => (l.Id, perZone.GetValueOrDefault(l.Id))).ToList();
        zones = world.Zones.Select(z => (z, perZone.GetValueOrDefault(z.Id))).ToList();
        var folders = LayerFolders.Of(world.Layers, world.Folders);
        for (int l = 0; l < world.Layers.Count; l++)
        {
            var layer = world.Layers[l];
            var node = new HierarchyNode(layer.Name, perLayer[l].Values.Sum(), l, layer.Visible, layer.Locked, session.SetLayerVisible)
            {
                Owner = this,
                Layer = layer,
                Folder = folders[l],
            };
            foreach (var (model, count) in perLayer[l].OrderByDescending(p => p.Value))
            {
                var child = new HierarchyNode(world.Models[model].Name, count, model, world.Models[model].Path) { Owner = this, ParentLayer = l, Category = world.Models[model].Category, Symbol = SymbolOf(world.Models[model].Category) };
                node.Children.Add(child);
                if (layer == selectedLayer && model == selectedModel) reselect = child;
            }
            if (layer == selectedLayer && selectedModel < 0) reselect = node;
            Nodes.Add(node);
        }
        selected = reselect;
        OnPropertyChanged(nameof(Selected));
        BuildRows();
        Summary = Tr($"{world.LiveObjectCount:N0} objects, {world.Layers.Count} layers, {world.Models.Count:N0} models");
        OnPropertyChanged(nameof(Summary));
    }

    public static string CategoryName(ObjectCategory c) => c switch
    {
        ObjectCategory.Tree => Tr("Trees"),
        ObjectCategory.Bush => Tr("Bushes"),
        ObjectCategory.Rock => Tr("Rocks"),
        ObjectCategory.Building => Tr("Buildings"),
        ObjectCategory.Wall => Tr("Walls and fences"),
        ObjectCategory.Road => Tr("Road and runway parts"),
        ObjectCategory.Infrastructure => Tr("Infrastructure"),
        ObjectCategory.Military => Tr("Military"),
        _ => Tr("Other"),
    };
}
