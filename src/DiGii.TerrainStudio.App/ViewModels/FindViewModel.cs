using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Objects;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>
/// The Find panel: what to look for, and the models of what was found. It looks again with every change; what was found is lit
/// in the scene and on the map until its buttons select it.
/// </summary>
public sealed partial class FindViewModel : Tool
{
    private static readonly ObjectQuery Any = new();
    private readonly EditorSession session;
    private bool refreshing;

    public FindViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Find";
        Title = Tr("Find");
        Saved = new SavedListViewModel(session, new Searches(session));
        Models = new ModelListViewModel(Tr("Click: only these"));
        Models.PickedChanged += () => session.FoundModel = Models.Picked;
        session.FoundChanged += Refresh;
        session.SurfacesChanged += Refresh;
        session.LayersChanged += Refresh;
        session.ZoneChanged += Refresh;
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Terrain)) Refresh(); };
        session.FindWanted += () => { NameIsWanted = true; NameWanted?.Invoke(); };
        Refresh();
    }

    public EditorSession Session => session;
    public SavedListViewModel Saved { get; }
    public ModelListViewModel Models { get; }

    /// <summary>The field of the name takes the keyboard. The panel may only be made now: it looks at <see cref="NameIsWanted"/> then.</summary>
    public event Action? NameWanted;
    internal bool NameIsWanted { get; set; }

    private ObjectQuery Q => session.Query;
    public bool HasTerrain => session.Terrain is not null;

    private void Set(ObjectQuery query, [CallerMemberName] string? changed = null)
    {
        if (refreshing) return;
        if (query == Q) { OnPropertyChanged(changed); return; }
        session.SetQuery(query);
    }

    // ---- Which objects ----

    public string Name { get => Q.Model; set => Set(Q with { Model = value ?? "" }); }
    public bool NameChanged => Q.Model.Length > 0;

    private static readonly ObjectCategory[] Kinds = [ObjectCategory.Tree, ObjectCategory.Bush, ObjectCategory.Rock, ObjectCategory.Building, ObjectCategory.Wall, ObjectCategory.Road, ObjectCategory.Infrastructure, ObjectCategory.Military, ObjectCategory.Other];
    internal static ObjectCategory? KindAt(int index) => index > 0 ? Kinds[index - 1] : null;
    internal static int IndexOf(ObjectCategory? kind) => kind is { } k ? Array.IndexOf(Kinds, k) + 1 : 0;

    public static IReadOnlyList<string> KindNames { get; } = [.. Kinds.Select(HierarchyViewModel.CategoryName).Prepend(Tr("Any"))];
    public int KindIndex { get => IndexOf(Q.Kind); set { if (value >= 0) Set(Q with { Kind = KindAt(value) }); } }
    public bool KindChanged => Q.Kind is not null;

    public ObservableCollection<string> Layers { get; } = [];
    public int LayerIndex { get => IndexIn(Layers, Q.Layer); set => Choose(Layers, value, n => Q with { Layer = n }); }
    public bool LayerChanged => Q.Layer is not null;

    public static IReadOnlyList<string> ByNames { get; } = [Tr("Hand or tool"), Tr("Hand"), Tr("Zone or line")];
    public int ByIndex { get => (int)Q.By; set { if (value >= 0) Set(Q with { By = (PlacedBy)value }); } }
    public bool ByChanged => Q.By != PlacedBy.Any;

    // ---- Where they stand ----

    public ObservableCollection<string> Areas { get; } = [];
    public int AreaIndex { get => IndexIn(Areas, Q.Zone); set => Choose(Areas, value, n => Q with { Zone = n }); }
    public bool AreaChanged => Q.Zone is not null;

    public ObservableCollection<string> Surfaces { get; } = [];
    private List<string> surfaceIds = [];
    public int SurfaceIndex
    {
        get => Q.Surface is { } s ? surfaceIds.FindIndex(i => string.Equals(i, s, StringComparison.OrdinalIgnoreCase)) + 1 : 0;
        set { if (value >= 0) Set(Q with { Surface = value == 0 || value > surfaceIds.Count ? null : surfaceIds[value - 1] }); }
    }
    public bool SurfaceChanged => Q.Surface is not null;

    /// <summary>The list of surfaces is opened: it is known once the mask is read.</summary>
    internal void WantSurfaces() => _ = session.EnsureMaskAsync();

    public bool HasRoads => session.Terrain?.World.Roads is { Roads.Count: > 0 };
    public bool ByRoad { get => Q.Road == RoadRule.Near; set => Set(Q with { Road = value ? RoadRule.Near : RoadRule.Any }); }
    public string RoadDistance { get => ScatterViewModel.Text(Q.RoadDistance); set => Number(value, v => Q with { RoadDistance = Math.Clamp(v, 0, 1000) }); }
    public double RoadSlider { get => Math.Sqrt(Math.Min(Q.RoadDistance, MostRoad) / MostRoad) * 100; set => Slide(value, RoadSlider, v => Q with { RoadDistance = Half(v / 100 * v / 100 * MostRoad) }); }
    private const double MostRoad = 50;
    public bool RoadChanged => Q.Road != RoadRule.Any;

    private float slope = 30, slopeUsed; // what the switch puts back
    public bool BySlope { get => Q.SlopeMin > 0; set => Set(Q with { SlopeMin = value ? slope : 0 }); }
    public string Slope { get => ScatterViewModel.Text(BySlope ? Q.SlopeMin : slope); set => Number(value, v => Q with { SlopeMin = Math.Clamp(v, 0, 89) }); }
    public double SlopeSlider { get => (BySlope ? Q.SlopeMin : slope) / 60 * 100; set => Slide(value, SlopeSlider, v => Q with { SlopeMin = Math.Max(1, (float)Math.Round(v * 0.6)) }); }
    public bool SlopeChanged => Q.SlopeMin > 0 || Q.SlopeMax < 90;

    public bool ByGround { get => Q.GroundMin is not null || Q.GroundMax is not null; set => Set(Q with { GroundMin = value ? 0 : null, GroundMax = null }); }
    public string GroundMin { get => Open(Q.GroundMin); set => Limit(value, v => Q with { GroundMin = v }); }
    public string GroundMax { get => Open(Q.GroundMax); set => Limit(value, v => Q with { GroundMax = v }); }

    // ---- How they stand ----

    public bool BySize { get => Q.ScaleMin is not null || Q.ScaleMax is not null; set => Set(Q with { ScaleMin = value ? 1.2f : null, ScaleMax = null }); }
    public string ScaleMin { get => Open(Q.ScaleMin); set => Limit(value, v => Q with { ScaleMin = v }); }
    public string ScaleMax { get => Open(Q.ScaleMax); set => Limit(value, v => Q with { ScaleMax = v }); }

    public bool ByAbove { get => Q.AboveMin is not null || Q.AboveMax is not null; set => Set(Q with { AboveMin = value ? 0.5f : null, AboveMax = null }); }
    public string AboveMin { get => Open(Q.AboveMin); set => Limit(value, v => Q with { AboveMin = v }); }
    public string AboveMax { get => Open(Q.AboveMax); set => Limit(value, v => Q with { AboveMax = v }); }

    /// <summary>What the folded section asks for.</summary>
    public string HowNote => BySize && ByAbove ? Tr("size, above ground") : BySize ? Tr("size") : ByAbove ? Tr("above ground") : "";

    /// <summary>How they stand is folded away at first.</summary>
    [ObservableProperty] private bool howIsOpen;

    // ---- What was found ----

    public string CountText => Q.AsksNothing || session.FindWaitsForSurfaces ? "" : $"{session.Found.Count:N0}";
    public string? Nothing => Q.AsksNothing ? Tr("Choose what to look for") : session.FindWaitsForSurfaces ? Tr("Reading the surfaces of the ground…") : session.Found.Count == 0 ? Tr("Nothing fits") : null;
    public bool HasNone => Nothing is not null;
    public bool HasFound => session.FoundTaken.Count > 0;
    public string SelectText => HasFound ? Tr($"Select {session.FoundTaken.Count:N0}") : Tr("Select");

    [RelayCommand] private void Take() => session.TakeFound(SelectMode.Replace);
    [RelayCommand] private void Add() => session.TakeFound(SelectMode.Add);
    [RelayCommand] private void TakeOut() => session.TakeFound(SelectMode.Remove);

    /// <summary>No longer asks for this.</summary>
    [RelayCommand]
    private void Reset(string what) => session.SetQuery(what switch
    {
        "name" => Q with { Model = "" },
        "kind" => Q with { Kind = null },
        "layer" => Q with { Layer = null },
        "by" => Q with { By = PlacedBy.Any },
        "area" => Q with { Zone = null },
        "surface" => Q with { Surface = null },
        "road" => Q with { Road = RoadRule.Any },
        "slope" => Q with { SlopeMin = Any.SlopeMin, SlopeMax = Any.SlopeMax },
        "ground" => Q with { GroundMin = null, GroundMax = null },
        "size" => Q with { ScaleMin = null, ScaleMax = null },
        _ => Q with { AboveMin = null, AboveMax = null },
    });

    // ---- Values ----

    private static string Open(float? v) => v is { } some ? ScatterViewModel.Text(some) : "";
    private static float Half(double v) => (float)(Math.Round(v * 2) / 2);

    private void Number(string text, Func<float, ObjectQuery> with, [CallerMemberName] string? changed = null)
    {
        if (InspectorViewModel.TryParse(text, out double v)) Set(with((float)v), changed);
        else OnPropertyChanged(changed); // not a number: the field shows the value in force
    }

    /// <summary>A limit left empty is none.</summary>
    private void Limit(string text, Func<float?, ObjectQuery> with, [CallerMemberName] string? changed = null)
    {
        if (string.IsNullOrWhiteSpace(text)) Set(with(null), changed);
        else Number(text, v => with(v), changed);
    }

    private void Slide(double value, double now, Func<double, ObjectQuery> with, [CallerMemberName] string? changed = null)
    {
        if (Math.Abs(value - now) > 0.3) Set(with(value), changed);
    }

    private static int IndexIn(IList<string> names, string? name)
    {
        if (name is null) return 0;
        for (int i = 1; i < names.Count; i++) if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private void Choose(IList<string> names, int index, Func<string?, ObjectQuery> with, [CallerMemberName] string? changed = null)
    {
        if (index >= 0 && index < names.Count) Set(with(index == 0 ? null : names[index]), changed);
    }

    /// <summary>The names of this terrain, and the one looked for when it has none of that name: a saved search serves every terrain.</summary>
    private static void List(ObservableCollection<string> into, string any, IEnumerable<string> names, string? wanted)
    {
        var list = names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).Prepend(any).ToList();
        if (wanted is not null && !list.Skip(1).Contains(wanted, StringComparer.OrdinalIgnoreCase)) list.Add(wanted);
        if (list.SequenceEqual(into)) return;
        into.Clear();
        foreach (var n in list) into.Add(n);
    }

    private void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            var world = session.Terrain?.World;
            if (Q.SlopeMin > 0 && Q.SlopeMin != slopeUsed) slope = slopeUsed = Q.SlopeMin;
            List(Layers, Tr("All layers"), world?.Layers.Select(l => l.Name) ?? [], Q.Layer);
            List(Areas, Tr("Whole terrain"), world?.Zones.Select(z => z.Name) ?? [], Q.Zone);
            var ids = world?.Mask?.Surfaces.Select(s => s.Name).ToList() ?? [];
            if (Q.Surface is { } wanted && !ids.Contains(wanted, StringComparer.OrdinalIgnoreCase)) ids.Add(wanted);
            var names = ids.Select(i => world?.Mask is { } mask ? EditorSession.Nice(i, mask) : i).Prepend(Tr("Any")).ToList();
            surfaceIds = ids;
            if (!names.SequenceEqual(Surfaces))
            {
                Surfaces.Clear();
                foreach (var n in names) Surfaces.Add(n);
            }
            if (BySize || ByAbove) HowIsOpen = true;
            Models.Show(world, session.Found, session.FoundModel);
            Saved.Refresh();
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
    }

    private sealed class Searches(EditorSession session) : ISavedSettings
    {
        public string Kind => Tr("search");
        public string Example => Tr("Lamps by the harbour");
        public IEnumerable<string> Names => session.Settings.Searches.Select(s => s.Name);
        public string Current => session.Settings.Search.Name;
        public bool HasChanges => session.FindSearch(Current) is { } saved ? saved.Query != session.Query : HasContent;
        public bool HasContent => !session.Query.AsksNothing;
        public bool CanUndo => true; // a few clicks, nothing to ask about
        public void Load(string name) => session.LoadSearch(name);
        public void SaveAs(string name) => session.SaveSearchAs(name);
        public void New() => session.NewSearch();
        public void Delete(string name) => session.DeleteSearch(name);
    }
}
