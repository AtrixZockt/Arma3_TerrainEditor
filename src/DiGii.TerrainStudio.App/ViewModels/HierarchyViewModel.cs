using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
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

    /// <summary>Kept open when the tree is rebuilt after an edit.</summary>
    [ObservableProperty] private bool isExpanded;

    public bool IsModel => ModelIndex >= 0 && !IsLayer;
    public string LockText => Locked ? "Unlock" : "Lock";
    public string SelectAllText => IsLayer ? $"Select all {Count:N0} in this layer" : $"Select all {Count:N0} here";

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
public enum HierarchyKind { Section, Group, Layer, Model, Zone, Heights, Ground, RoadType, Road, Line, PlaceGroup, Place, Summit }

/// <summary>
/// A row as the hierarchy shows it. Layers whose names begin alike (City_chora, City_kalamia) stand under one
/// heading; the eye and the lock of a heading are those of all its layers.
/// </summary>
public sealed partial class HierarchyRow(string key, HierarchyKind kind, int depth) : ObservableObject
{
    /// <summary>The same row after a rebuild has the same key.</summary>
    public string Key { get; } = key;
    public HierarchyKind Kind { get; } = kind;
    public double Indent { get; } = depth * 12;
    public bool IsHeading => Kind == HierarchyKind.Section;

    /// <summary>The layer or model behind the row; null for headings.</summary>
    [ObservableProperty] private HierarchyNode? node;
    public IReadOnlyList<HierarchyNode> Layers { get; set; } = [];

    /// <summary>The zone or clearing the row stands for.</summary>
    public Zone? Zone { get; set; }

    /// <summary>The line of objects the row stands for.</summary>
    public ObjectLine? Line { get; set; }

    /// <summary>The place name the row stands for.</summary>
    public PlaceName? Place { get; set; }

    /// <summary>The summit without a name the row stands for.</summary>
    public Summit? Summit { get; set; }

    /// <summary>The road the row stands for.</summary>
    public Road? Road { get; set; }

    /// <summary>The height layer the row stands for; null for the imported heights below them all.</summary>
    public HeightLayer? Heights { get; set; }

    [ObservableProperty] private string name = "";
    [ObservableProperty] private string? tip;
    [ObservableProperty] private string countText = "";
    [ObservableProperty] private MapSymbol symbol = MapSymbol.Layer;
    [ObservableProperty] private bool hasCaret;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Caret))] private bool isOpen;

    /// <summary>The eye and lock columns are for layers and their headings.</summary>
    public bool HasSwitches => Kind is HierarchyKind.Group or HierarchyKind.Layer || Kind == HierarchyKind.Section && Key == "layers" || Kind == HierarchyKind.Heights && Key is not (ImportedKey or RoadsKey);
    internal const string ImportedKey = "heights imported", MaskKey = "ground mask", RoadsKey = "heights roads";

    /// <summary>What the roads made of the ground, the imported heights and the imported mask stay as they are: a lock that does not open.</summary>
    public bool ShowsLock => HasSwitches || Key is ImportedKey or MaskKey or RoadsKey;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Eye))] private bool isShown = true;
    [ObservableProperty] private bool isLocked;

    public Avalonia.Media.Geometry? Caret => IsOpen ? Icons.Down : Icons.Right;
    public Avalonia.Media.Geometry? Eye => IsShown ? Icons.Eye : Icons.EyeOff;
}

/// <summary>What is on the terrain: its zones, its object layers, and the models in each; while the ground is shaped also its height layers.</summary>
public sealed partial class HierarchyViewModel : Tool
{
    private readonly EditorSession session;

    public HierarchyViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Hierarchy";
        Title = "Hierarchy";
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
        session.RoadsChanged += () =>
        {
            byRoad = session.IsRoads;
            if (session.IsRoads && !rebuildPosted) BuildRows();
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
        session.ZoneChanged += () =>
        {
            byZone = session.IsZone && session.SelectedZone is not null;
            if (!rebuildPosted) ShowSelectedRow();
        };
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
    private async Task NewLayer()
    {
        if (session.Terrain is null) return;
        var suggested = session.UniqueLayerName("New layer");
        var name = session.Dialogs is { } d ? await d.AskTextAsync("New layer", "Name of the layer", suggested) : suggested;
        if (!string.IsNullOrWhiteSpace(name)) session.AddLayer(name.Trim());
    }

    [RelayCommand]
    private async Task RenameLayer(HierarchyNode? node)
    {
        if (node is not { IsLayer: true } || session.Dialogs is not { } d) return;
        var name = await d.AskTextAsync("Rename layer", "Name of the layer", node.Name);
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
            && !await d.ConfirmAsync("Delete layer", $"Delete the layer \u201c{node.Name}\u201d and its {node.Count:N0} objects? Undo (Ctrl+Z) brings them back.", "Delete layer"))
            return;
        session.DeleteLayer(node.LayerIndex);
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

    public string Summary { get; private set; } = "No terrain open";

    private HierarchyNode? selected;
    public HierarchyNode? Selected
    {
        get => selected;
        set
        {
            if (!SetProperty(ref selected, value) || value is null) return;
            session.ActiveLayer = value.IsLayer ? value.LayerIndex : value.ParentLayer;
            if (value.ModelIndex >= 0) session.SelectedModel = value.ModelIndex;
            ShowSelectedRow();
        }
    }

    // ---- The rows on screen ----

    /// <summary>Headings, layers and models one under the other, only what is unfolded (long lists stay fast).</summary>
    public ObservableCollection<HierarchyRow> Rows { get; } = new();

    [ObservableProperty] private string search = "";
    partial void OnSearchChanged(string value) => BuildRows();

    private readonly HashSet<string> closed = new(StringComparer.OrdinalIgnoreCase); // headings are open until folded
    private HierarchyNode? openedForSelection;
    private HierarchyRow? selectedRow;
    private bool byZone; // the zone tool is in use: its zone is the row marked
    private bool byHeights; // the ground is being shaped: so is the height layer
    private bool byRoad; // roads are worked on: the one picked is the row marked
    private bool byPlace; // names are worked on: so is the one picked, or the summit
    private bool byLine; // so is the line of the line tool
    private readonly HashSet<string> openInMode = []; // zones and lines are folded in the modes that are not for objects until opened there
    private bool FoldsInMode(string key) => key is "zones" or "lines" && !session.IsObjects || key == "places" && !session.IsNames;
    private bool IsClosed(string key) => FoldsInMode(key) ? !openInMode.Contains(key) : closed.Contains(key);
    private List<(Zone Zone, int Count)> zones = new();
    private List<(int Id, int Count)> lines = new();

    public HierarchyRow? SelectedRow
    {
        get => selectedRow;
        set
        {
            if (!SetProperty(ref selectedRow, value) || value is null) return;
            if (value.Kind == HierarchyKind.Heights)
            {
                byHeights = true;
                if (value.Heights is { } h) session.SelectHeightLayer(h.Id);
                return;
            }
            if (value.Road is { } road)
            {
                byRoad = true;
                session.RoadTool = RoadTool.Edit;
                session.SelectRoad(road.Id);
                return;
            }
            if (value.Place is { } place)
            {
                session.Tool = EditTool.Names;
                session.SelectPlace(place.Id);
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
            if (value.Node is not { } n) return;
            byZone = byHeights = byRoad = byLine = byPlace = false;
            if (n.IsLayer) openedForSelection = null;
            Selected = n;
        }
    }

    /// <summary>The scene selected something further down the list: the view scrolls there.</summary>
    public event Action<HierarchyRow>? BringIntoView;

    private void ShowSelectedRow()
    {
        var row = byHeights && session.IsSculpt ? Rows.FirstOrDefault(r => r.Heights is { } h && h.Id == session.ActiveHeightLayer?.Id)
            : byRoad && session.IsRoads ? session.SelectedRoad is { } road ? Rows.FirstOrDefault(r => r.Road?.Id == road.Id) : null
            : byPlace && session.IsNames ? session.SelectedPlace is { } place ? Rows.FirstOrDefault(r => r.Place?.Id == place.Id)
                : session.SelectedSummit is { } summit ? Rows.FirstOrDefault(r => r.Summit == summit) : null
            : byLine && session.SelectedLine is { } line ? Rows.FirstOrDefault(r => r.Line?.Id == line.Id)
            : byZone && session.SelectedZone is { } zone ? Rows.FirstOrDefault(r => r.Zone?.Id == zone.Id)
            : selected is null ? null : Rows.FirstOrDefault(r => r.Node == selected);
        if (row == selectedRow) return;
        selectedRow = row;
        OnPropertyChanged(nameof(SelectedRow));
        if (row?.Road is not null || row?.Place is not null || row?.Summit is not null) BringIntoView?.Invoke(row);
    }

    /// <summary>An object picked in the scene is marked here too: its layer opens, the one opened before for this closes.</summary>
    private void Reveal()
    {
        if (session.Terrain is not { } t || session.Selection.Count != 1) return;
        var o = t.World.Objects[session.SelectedObject];
        if (Nodes.FirstOrDefault(n => n.LayerIndex == o.Layer) is not { } layer) return;
        var model = layer.Children.FirstOrDefault(c => c.ModelIndex == o.ModelIndex);
        if (model is null || model == selected) return;
        if (openedForSelection is { } before && before != layer) before.IsExpanded = false;
        if (!layer.IsExpanded)
        {
            layer.IsExpanded = true;
            openedForSelection = layer;
        }
        closed.Remove(GroupKey(Prefix(layer.Name)));
        closed.Remove("layers");
        selected = model;
        OnPropertyChanged(nameof(Selected));
        BuildRows();
        if (selectedRow is { } row) BringIntoView?.Invoke(row);
    }

    [RelayCommand]
    private void ToggleOpen(HierarchyRow? row)
    {
        if (row is not { HasCaret: true }) return;
        if (row.Node is { } n)
        {
            n.IsExpanded = !n.IsExpanded;
            if (openedForSelection == n) openedForSelection = null;
        }
        else if (FoldsInMode(row.Key)) { if (!openInMode.Remove(row.Key)) openInMode.Add(row.Key); }
        else if (!closed.Remove(row.Key)) closed.Add(row.Key);
        BuildRows();
    }

    /// <summary>The eye: shows or hides a layer, or every layer under a heading.</summary>
    [RelayCommand]
    private void ToggleShown(HierarchyRow? row)
    {
        if (row is null) return;
        bool show = !row.IsShown;
        if (row.Heights is { } h) { session.SetHeightLayerVisible(h.Id, show); return; }
        foreach (var n in row.Layers) n.Visible = show;
        BuildRows();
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
        var name = await d.AskTextAsync("Rename height layer", "Name of the layer", h.Name);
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
        var name = await d.AskTextAsync("Rename road", "Name of the road", r.Title);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != r.Title) session.RenameRoad(r.Id, name);
    }
    [RelayCommand]
    private void DrawRoad() => session.SetRoadTool(RoadTool.Draw);
    [RelayCommand]
    private void FitRoads() => session.FitRoadsAgain();
    [RelayCommand]
    private Task ImportRoads() => session.AskImportRoadsAsync();
    [RelayCommand]
    private Task ExportRoads() => session.AskExportRoadsAsync();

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
        var name = await d.AskTextAsync("Rename line", "Name of the line", l.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != l.Name) session.RenameLine(l.Id, name);
    }
    [RelayCommand]
    private void DrawLine()
    {
        session.Tool = EditTool.Line;
        session.LineMode = LineMode.Draw;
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
            && !await d.ConfirmAsync("Fill all zones", $"The zones get about {many.ToString("N0", Inv)} objects together. That takes a while and makes the terrain heavier.", "Fill")) return;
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
        var name = await d.AskTextAsync("Rename zone", "Name of the zone", z.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != z.Name) session.RenameZone(z.Id, name);
    }

    private static string Prefix(string name) => name.IndexOf('_') is > 0 and var i ? name[..i] : "";
    private static string GroupKey(string prefix) => "group " + prefix;

    private void BuildRows()
    {
        var old = Rows.ToDictionary(r => r.Key);
        var list = new List<HierarchyRow>();
        HierarchyRow Row(string key, HierarchyKind kind, int depth) => old.TryGetValue(key, out var r) && r.Kind == kind && r.Indent == depth * 12 ? r : new HierarchyRow(key, kind, depth);
        bool searching = Search.Trim().Length > 0;
        bool Hit(string name) => name.Contains(Search.Trim(), StringComparison.OrdinalIgnoreCase);

        if (session.IsSculpt && session.Terrain is not null)
        {
            var layers = session.HeightLayers;
            var head = Row("heights", HierarchyKind.Section, 0);
            (head.Name, head.CountText, head.Symbol, head.HasCaret, head.IsOpen) = ("Height layers", layers.Count == 0 ? "" : layers.Count.ToString(Inv), MapSymbol.Stack, true, searching || !IsClosed("heights"));
            list.Add(head);
            if (head.IsOpen)
            {
                foreach (var l in layers.Reverse().Where(l => !searching || Hit(l.Name)))
                {
                    var r = Row("heights " + l.Id, HierarchyKind.Heights, 1);
                    (r.Heights, r.Name, r.CountText, r.Symbol, r.IsShown, r.IsLocked) = (l, l.Name, AreaOf(l), MapSymbol.Heights, l.Visible, l.Locked);
                    list.Add(r);
                }
                if (!searching && session.Terrain.World.HeightLayers.Find(l => l.OfRoads) is { } fitted)
                {
                    var r = Row(HierarchyRow.RoadsKey, HierarchyKind.Heights, 1);
                    (r.Name, r.CountText, r.Symbol, r.IsLocked, r.Tip) = ("Fitted to roads", AreaOf(fitted), MapSymbol.Road, true, "Follows the roads by itself. Switch it off for a road in the Roads mode (R).");
                    list.Add(r);
                }
                if (!searching)
                {
                    var r = Row(HierarchyRow.ImportedKey, HierarchyKind.Heights, 1);
                    (r.Name, r.Symbol, r.IsLocked, r.Tip) = ("Imported heights", MapSymbol.Stack, true, session.Terrain.World.HeightSource);
                    list.Add(r);
                }
            }
        }

        if (session is { IsGround: true, Mask: { } mask } && !searching)
        {
            var head = Row("ground", HierarchyKind.Section, 0);
            (head.Name, head.CountText, head.Symbol, head.HasCaret, head.IsOpen) = ("Ground", $"{mask.Surfaces.Count} surfaces", MapSymbol.Mask, true, !IsClosed("ground"));
            list.Add(head);
            if (head.IsOpen)
            {
                long painted = mask.Painted();
                var hand = Row("ground painted", HierarchyKind.Ground, 1);
                (hand.Name, hand.CountText, hand.Symbol) = ("Painted by hand", painted == 0 ? "" : EditorSession.PatchText(painted * (double)mask.Resolution * mask.Resolution), MapSymbol.Paint);
                var below = Row(HierarchyRow.MaskKey, HierarchyKind.Ground, 1);
                (below.Name, below.Symbol, below.IsLocked, below.Tip) = ("Imported mask", MapSymbol.Mask, true, mask.Source);
                list.AddRange([hand, below]);
            }
        }

        if (session.IsRoads && session.Terrain is not null)
        {
            var roads = session.RoadList.Select(r => r.Id == session.SelectedRoad?.Id ? session.SelectedRoad : r).Where(r => !searching || Hit(r.Title) || Hit(session.RoadTypeOf(r.Type).Name)).ToList();
            var head = Row("roads", HierarchyKind.Section, 0);
            (head.Name, head.CountText, head.Symbol, head.HasCaret, head.IsOpen) = ("Roads", session.RoadList.Count == 0 ? "" : session.RoadList.Count.ToString("N0", Inv), MapSymbol.Road, session.RoadList.Count > 0, searching || !IsClosed("roads"));
            list.Add(head);
            if (head.IsOpen)
                foreach (var kind in roads.GroupBy(r => r.Type).OrderBy(g => g.Key))
                {
                    var g = Row($"road type {kind.Key}", HierarchyKind.RoadType, 1);
                    (g.Name, g.CountText, g.Symbol, g.HasCaret, g.IsOpen) = (session.RoadTypeOf(kind.Key).Name, kind.Count().ToString("N0", Inv), MapSymbol.Road, true, searching || !IsClosed(g.Key));
                    list.Add(g);
                    if (!g.IsOpen) continue;
                    foreach (var road in kind)
                    {
                        var r = Row("road " + road.Id, HierarchyKind.Road, 2);
                        (r.Road, r.Name, r.CountText, r.Symbol) = (road, road.Title, EditorSession.RoadLength(road.Length), MapSymbol.Road);
                        list.Add(r);
                    }
                }
        }

        var places = session.PlaceList.Where(p => !searching || Hit(p.Name)).ToList();
        if (session.Terrain is not null && (session.IsNames || places.Count > 0))
        {
            var head = Row("places", HierarchyKind.Section, 0);
            bool open = searching || !IsClosed("places");
            (head.Name, head.CountText, head.Symbol, head.HasCaret, head.IsOpen) = ("Place names", session.PlaceList.Count == 0 ? "" : session.PlaceList.Count.ToString("N0", Inv), MapSymbol.Names, true, open);
            list.Add(head);
            if (open)
            {
                foreach (var kind in places.GroupBy(GroupOf).OrderBy(g => g.Key))
                {
                    var g = Row($"places {kind.Key}", HierarchyKind.PlaceGroup, 1);
                    var (title, symbol) = kind.Key switch { 0 => ("Towns and villages", MapSymbol.City), 1 => ("Land", MapSymbol.Pin), _ => ("Water", MapSymbol.Sea) };
                    (g.Name, g.CountText, g.Symbol, g.HasCaret, g.IsOpen) = (title, kind.Count().ToString("N0", Inv), symbol, true, searching || !IsClosed(g.Key));
                    list.Add(g);
                    if (!g.IsOpen) continue;
                    foreach (var p in kind.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        var r = Row("place " + p.Id, HierarchyKind.Place, 2);
                        (r.Place, r.Name, r.Symbol, r.Tip) = (p, p.Name.Length > 0 ? p.Name : "…", MapSymbol.OfPlace(p.Type), PlaceKind.Of(p.Type)?.Title ?? p.Type);
                        list.Add(r);
                    }
                }
                if (session.IsNames && !searching && session.FreeSummits.Count > 0)
                {
                    var g = Row("summits", HierarchyKind.PlaceGroup, 1);
                    (g.Name, g.CountText, g.Symbol, g.HasCaret, g.IsOpen) = ("Summits without a name", session.FreeSummits.Count.ToString("N0", Inv), MapSymbol.Heights, true, !IsClosed("summits"));
                    list.Add(g);
                    if (g.IsOpen)
                        foreach (var s in session.FreeSummits.OrderByDescending(s => s.Height))
                        {
                            var r = Row(string.Create(Inv, $"summit {s.X} {s.Z}"), HierarchyKind.Summit, 2);
                            (r.Summit, r.Name, r.Symbol) = (s, $"{s.Height.ToString("0", Inv)} m", MapSymbol.Heights);
                            list.Add(r);
                        }
                }
            }
        }

        static int GroupOf(PlaceName p) => p.Type.ToLowerInvariant() switch { "namecitycapital" or "namecity" or "namevillage" or "airport" => 0, "namemarine" => 2, _ => 1 };

        var drawn = lines.Select(n => (Line: session.LineList.FirstOrDefault(l => l.Id == n.Id), n.Count)).Where(l => l.Line is not null && (!searching || Hit(l.Line.Name))).ToList();
        if (drawn.Count > 0)
        {
            var head = Row("lines", HierarchyKind.Section, 0);
            (head.Name, head.CountText, head.Symbol, head.HasCaret, head.IsOpen) = ("Lines", lines.Count.ToString("N0", Inv), MapSymbol.Line, true, searching || !IsClosed("lines"));
            list.Add(head);
            if (head.IsOpen)
                foreach (var (l, count) in drawn)
                {
                    var r = Row("line " + l!.Id, HierarchyKind.Line, 1);
                    (r.Line, r.Name, r.CountText, r.Symbol) = (l, l.Name, count.ToString("N0", Inv), LineViewModel.SymbolOf(l.Recipe));
                    list.Add(r);
                }
        }

        var listed = zones.Where(z => !searching || Hit(z.Zone.Name)).ToList();
        if (listed.Count > 0)
        {
            var head = Row("zones", HierarchyKind.Section, 0);
            (head.Name, head.CountText, head.Symbol, head.HasCaret, head.IsOpen) = ("Zones", zones.Count.ToString("N0", Inv), MapSymbol.Zone, true, searching || !IsClosed("zones"));
            list.Add(head);
            if (head.IsOpen)
                foreach (var (z, count) in listed)
                {
                    var r = Row("zone " + z.Id, HierarchyKind.Zone, 1);
                    (r.Zone, r.Name, r.CountText, r.Symbol) = (z, z.Name, z.KeepClear ? "" : count.ToString("N0", Inv), z.KeepClear ? MapSymbol.Glade : MapSymbol.Zone);
                    list.Add(r);
                }
        }

        if (Nodes.Count > 0)
        {
            var shown = searching ? Nodes.Where(n => Hit(n.Name) || n.Children.Any(c => Hit(c.Name))).ToList() : Nodes.ToList();
            var head = Row("layers", HierarchyKind.Section, 0);
            Fill(head, "Layers", Nodes, MapSymbol.Layer, searching || !closed.Contains("layers"));
            list.Add(head);
            if (head.IsOpen)
            {
                var groups = Nodes.GroupBy(n => Prefix(n.Name), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0 && g.Count() > 1).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
                var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var n in shown)
                {
                    if (!groups.TryGetValue(Prefix(n.Name), out var group)) { AddLayer(n, n.Name, 1); continue; }
                    if (!done.Add(Prefix(n.Name))) continue;
                    var g = Row(GroupKey(Prefix(n.Name)), HierarchyKind.Group, 1);
                    Fill(g, Prefix(n.Name), group, SymbolOf(group.MaxBy(l => l.Count)!), searching || !closed.Contains(g.Key));
                    list.Add(g);
                    if (g.IsOpen) foreach (var l in group.Where(shown.Contains)) AddLayer(l, l.Name[(Prefix(l.Name).Length + 1)..], 2);
                }
            }
        }

        // Only what differs is changed, so the list keeps its place on screen.
        int first = 0;
        while (first < list.Count && first < Rows.Count && list[first] == Rows[first]) first++;
        int tail = 0;
        while (tail < list.Count - first && tail < Rows.Count - first && list[^(tail + 1)] == Rows[^(tail + 1)]) tail++;
        for (int i = Rows.Count - tail - 1; i >= first; i--) Rows.RemoveAt(i);
        for (int i = first; i < list.Count - tail; i++) Rows.Insert(i, list[i]);
        ShowSelectedRow();

        void AddLayer(HierarchyNode n, string name, int depth)
        {
            var r = Row("layer " + n.LayerIndex, HierarchyKind.Layer, depth);
            bool byModel = searching && !Hit(n.Name);
            r.Node = n;
            Fill(r, name, [n], SymbolOf(n), n.IsExpanded || byModel);
            r.Tip = n.Name;
            r.HasCaret = n.Children.Count > 0;
            list.Add(r);
            if (!r.IsOpen) return;
            foreach (var c in byModel ? n.Children.Where(c => Hit(c.Name)) : n.Children)
            {
                var m = Row($"model {n.LayerIndex} {c.ModelIndex}", HierarchyKind.Model, depth + 1);
                m.Node = c;
                m.Name = c.Name;
                m.Tip = c.Path;
                m.CountText = c.Count.ToString("N0", Inv);
                m.Symbol = c.Symbol;
                list.Add(m);
            }
        }

        static void Fill(HierarchyRow r, string name, IReadOnlyList<HierarchyNode> layers, MapSymbol symbol, bool open)
        {
            r.Layers = layers.ToArray();
            r.Name = name;
            r.CountText = layers.Sum(l => l.Count).ToString("N0", Inv);
            r.Symbol = symbol;
            r.HasCaret = true;
            r.IsOpen = open;
            r.IsShown = layers.Any(l => l.Visible);
            r.IsLocked = layers.Count > 0 && layers.All(l => l.Locked);
        }
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The map symbol of a layer: by a word in its name, else by what it holds most of.</summary>
    internal static MapSymbol SymbolOf(HierarchyNode layer)
    {
        foreach (var (words, symbol) in Words)
            if (words.Any(w => layer.Name.Contains(w, StringComparison.OrdinalIgnoreCase))) return symbol;
        return layer.Children.GroupBy(c => c.Symbol).MaxBy(g => g.Sum(c => c.Count))?.Key ?? MapSymbol.Layer;
    }

    private static readonly (string[] Words, MapSymbol Symbol)[] Words =
    [
        (["graveyard", "cemetery"], MapSymbol.Cross), (["fuel"], MapSymbol.Fuel), (["powerline", "power_line"], MapSymbol.Pole),
        (["airport", "airfield", "runway"], MapSymbol.Plane), (["pier", "harbour", "harbor"], MapSymbol.Pier), (["military", "camp"], MapSymbol.Tent),
        (["tree", "forest"], MapSymbol.Conifer), (["bush"], MapSymbol.Bush), (["rock", "stone"], MapSymbol.Rock),
    ];

    internal static MapSymbol SymbolOf(ObjectCategory c) => c switch
    {
        ObjectCategory.Tree => MapSymbol.Conifer,
        ObjectCategory.Bush => MapSymbol.Bush,
        ObjectCategory.Rock => MapSymbol.Rock,
        ObjectCategory.Building or ObjectCategory.Wall => MapSymbol.House,
        ObjectCategory.Infrastructure => MapSymbol.Pole,
        ObjectCategory.Military => MapSymbol.Tent,
        _ => MapSymbol.Layer,
    };

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorSession.Terrain)) Rebuild();
        else if (e.PropertyName == nameof(EditorSession.IsSculpt))
        {
            byHeights = session.IsSculpt;
            openInMode.Clear();
            BuildRows();
        }
        else if (e.PropertyName == nameof(EditorSession.IsNames)) BuildRows();
        else if (e.PropertyName is nameof(EditorSession.IsGround) or nameof(EditorSession.IsRoads))
        {
            byRoad = session.IsRoads;
            openInMode.Clear();
            BuildRows();
        }
        else if (e.PropertyName == nameof(EditorSession.IsLine))
        {
            byLine = session.IsLine && session.SelectedLine is not null;
            ShowSelectedRow();
        }
        else if (e.PropertyName == nameof(EditorSession.IsZone))
        {
            byZone = session.IsZone && session.SelectedZone is not null;
            ShowSelectedRow();
        }
    }

    private void Rebuild()
    {
        // Keep open what was open (layers by index, models by layer and model).
        var open = new HashSet<int>(Nodes.Where(n => n.IsExpanded).Select(n => n.LayerIndex));
        int selectedLayer = selected?.IsLayer == true ? selected.LayerIndex : selected?.ParentLayer ?? -1;
        int selectedModel = selected?.IsModel == true ? selected.ModelIndex : -1;
        int opened = openedForSelection?.LayerIndex ?? -1;
        openedForSelection = null;
        HierarchyNode? reselect = null;
        Nodes.Clear();
        var world = session.Terrain?.World;
        zones.Clear();
        lines.Clear();
        if (world is null)
        {
            Summary = "No terrain open";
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
        for (int l = 0; l < world.Layers.Count; l++)
        {
            var layer = world.Layers[l];
            var node = new HierarchyNode(layer.Name, perLayer[l].Values.Sum(), l, layer.Visible, layer.Locked, session.SetLayerVisible)
            {
                Owner = this,
                IsExpanded = open.Contains(l),
            };
            foreach (var (model, count) in perLayer[l].OrderByDescending(p => p.Value))
            {
                var child = new HierarchyNode(world.Models[model].Name, count, model, world.Models[model].Path) { Owner = this, ParentLayer = l, Symbol = SymbolOf(world.Models[model].Category) };
                node.Children.Add(child);
                if (l == selectedLayer && model == selectedModel) reselect = child;
            }
            if (l == selectedLayer && selectedModel < 0) reselect = node;
            Nodes.Add(node);
            if (l == opened) openedForSelection = node;
        }
        selected = reselect;
        OnPropertyChanged(nameof(Selected));
        BuildRows();
        Summary = $"{world.LiveObjectCount:N0} objects, {world.Layers.Count} layers, {world.Models.Count:N0} models";
        OnPropertyChanged(nameof(Summary));
    }

    public static string CategoryName(ObjectCategory c) => c switch
    {
        ObjectCategory.Tree => "Trees",
        ObjectCategory.Bush => "Bushes",
        ObjectCategory.Rock => "Rocks",
        ObjectCategory.Building => "Buildings",
        ObjectCategory.Wall => "Walls and fences",
        ObjectCategory.Road => "Roads and runways",
        ObjectCategory.Infrastructure => "Infrastructure",
        ObjectCategory.Military => "Military",
        _ => "Other",
    };
}
