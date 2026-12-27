using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One model of a mix, with its share of the whole in percent.</summary>
public sealed partial class MixItemViewModel : ObservableObject
{
    private readonly ScatterViewModel owner;

    public MixItemViewModel(ScatterViewModel owner, BrushItem item, int index, bool missing)
    {
        this.owner = owner;
        Item = item;
        IsMissing = missing;
        Dot = new SolidColorBrush(BrushOverlay.ItemColors[index % BrushOverlay.ItemColors.Count]);
    }

    public BrushItem Item { get; }
    public string Name => Item.Name;
    public string Tip => IsMissing ? Tr($"{Item.Path}\nNot found on the project drive, so it is left out.") : Item.Path;
    public bool IsMissing { get; }

    /// <summary>The colour the model has in the brush's preview.</summary>
    public IBrush Dot { get; }

    [ObservableProperty] private Bitmap? thumbnail;

    /// <summary>Its share in percent of the whole mix; the others share the rest as they did before.</summary>
    public double Share
    {
        get => owner.PercentOf(this);
        set => owner.SetPercent(this, value);
    }

    public string Percent
    {
        get => IsMissing ? "–" : Share.ToString(Share is > 0 and < 0.95 ? "0.#" : "0", CultureInfo.InvariantCulture);
        set
        {
            if (InspectorViewModel.TryParse(value.TrimEnd('%', ' '), out double v)) owner.SetPercent(this, v);
            else Raise();
        }
    }

    /// <summary>Its share is not the one in the saved brush or recipe.</summary>
    public bool IsChanged => owner.ShareChangedOf(this);

    internal void Raise()
    {
        OnPropertyChanged(nameof(Share));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(IsChanged));
    }

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}

/// <summary>
/// What is scattered, how, and only where: the settings a brush and a layer of a zone have in common. Each value
/// knows whether it differs from the saved one and can go back to it.
/// </summary>
public sealed partial class ScatterViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private readonly Func<BrushSettings> current;
    private readonly Func<BrushSettings?> saved;
    private readonly Action edited;

    /// <param name="settings">What is edited; it may be another object after loading a saved one.</param>
    /// <param name="saved">What it is compared with, or null when it was not saved.</param>
    /// <param name="edited">Called after each change made here.</param>
    public ScatterViewModel(EditorSession session, Func<BrushSettings> settings, Func<BrushSettings?> saved, Action edited)
    {
        this.session = session;
        current = settings;
        this.saved = saved;
        this.edited = edited;
        Refresh();
    }

    public BrushSettings Settings => current();
    private BrushSettings? Saved => saved();

    // ---- The mix ----

    public ObservableCollection<MixItemViewModel> Items { get; } = new();
    public bool HasNoItems => Items.Count == 0;
    public string MixNote => Items.Count switch { 0 => Tr("empty"), 1 => Tr("1 model"), _ => Tr($"{Items.Count} models") };

    private float Total => Items.Where(i => !i.IsMissing).Sum(i => i.Item.Share);

    internal double PercentOf(MixItemViewModel row) => !row.IsMissing && Total is > 0 and var t ? 100.0 * row.Item.Share / t : 0;

    internal void SetPercent(MixItemViewModel row, double percent)
    {
        var others = Items.Where(i => !i.IsMissing && i != row).ToList();
        if (row.IsMissing || others.Count == 0 || !double.IsFinite(percent)) { row.Raise(); return; }
        // Never quite all of it: the others keep their proportions for the way back.
        percent = Math.Clamp(percent, 0, 99);
        if (Math.Abs(percent - PercentOf(row)) < 0.05) return;
        double rest = others.Sum(i => (double)i.Item.Share);
        foreach (var o in others) o.Item.Share = (float)(rest > 0 ? o.Item.Share / rest * (100 - percent) : (100 - percent) / others.Count);
        row.Item.Share = (float)percent;
        Edited();
    }

    internal bool ShareChangedOf(MixItemViewModel row)
    {
        if (Saved is not { } s || s.Items.FirstOrDefault(i => i.Name == row.Item.Name && i.Path == row.Item.Path) is not { } was) return Saved is not null;
        return !BrushSettings.SameShare(row.Item.Share, Settings.Items.Sum(i => i.Share), was.Share, s.Items.Sum(i => i.Share));
    }

    internal void Remove(MixItemViewModel row)
    {
        Settings.Items.Remove(row.Item);
        Refresh();
        edited();
    }

    /// <summary>The selected objects' models join the mix; an empty one gets them in the shares they have there.</summary>
    [RelayCommand]
    private void AddFromSelection()
    {
        if (session.AddSelectionTo(Settings) == 0) return;
        Refresh();
        edited();
    }

    [RelayCommand]
    private void EvenShares()
    {
        if (Items.Count < 2) return;
        foreach (var i in Settings.Items) i.Share = 100f / Settings.Items.Count;
        Edited();
    }

    /// <summary>Is a model being dragged from the Assets panel?</summary>
    public bool HasDraggedAsset => session.DraggedAsset is not null;

    /// <summary>A model dropped from the Assets panel.</summary>
    public bool DropAsset()
    {
        if (session.DraggedAsset is not { } a) return false;
        if (!session.AddToMix(Settings, a.Path, a.Template?.Name ?? Path.GetFileNameWithoutExtension(a.Path), a.Template)) return false;
        Refresh();
        edited();
        return true;
    }

    // ---- How and where. The density's slider is on a log scale: 1 to 2,000 objects a hectare. ----

    public double DensitySlider
    {
        get => 100 * Math.Log(Settings.Density / BrushSettings.MinDensity) / Math.Log(BrushSettings.MaxDensity / BrushSettings.MinDensity);
        set => Set(b => b.Density = Nice(BrushSettings.MinDensity * Math.Pow(BrushSettings.MaxDensity / BrushSettings.MinDensity, value / 100)), Math.Abs(value - DensitySlider) > 0.3);
    }

    /// <summary>Two figures are enough for a slider: 23, 140, 1.5.</summary>
    internal static float Nice(double v)
    {
        double step = Math.Pow(10, Math.Floor(Math.Log10(v)) - 1);
        return (float)(Math.Round(v / step) * step);
    }

    private const double LeanRange = 20;
    public double LeanSlider { get => Math.Min(100, 100 * Settings.Lean / LeanRange); set => Set(b => b.Lean = (float)Math.Round(value / 100 * LeanRange), Math.Abs(value - LeanSlider) > 0.3); }

    public string Density { get => Text(Settings.Density); set => Number(value, (b, v) => b.Density = v); }

    /// <summary>What the density means on the ground.</summary>
    public string DensityHint => ObjectBrush.CellFor(Settings.Density) is var cell && cell < 9.95 ? Tr($"one every {cell:0.0} m") : Tr($"one every {cell:0} m");

    public bool RandomTurn { get => Settings.RandomTurn; set => Set(b => b.RandomTurn = value, value != Settings.RandomTurn); }
    public string ScaleMin { get => Settings.ScaleMin.ToString("0.00#", Inv); set => Number(value, (b, v) => b.ScaleMin = v); }
    public string ScaleMax { get => Settings.ScaleMax.ToString("0.00#", Inv); set => Number(value, (b, v) => b.ScaleMax = v); }
    public string Lean { get => Text(Settings.Lean); set => Number(value, (b, v) => b.Lean = v); }
    public string SlopeMin { get => Text(Settings.SlopeMin); set => Number(value, (b, v) => b.SlopeMin = v); }
    public string SlopeMax { get => Text(Settings.SlopeMax); set => Number(value, (b, v) => b.SlopeMax = v); }
    public bool AvoidRoads { get => Settings.AvoidRoads; set => Set(b => b.AvoidRoads = value, value != Settings.AvoidRoads); }
    public string RoadClearance { get => Text(Settings.RoadClearance); set => Number(value, (b, v) => b.RoadClearance = v); }
    public bool AvoidObjects { get => Settings.AvoidObjects; set => Set(b => b.AvoidObjects = value, value != Settings.AvoidObjects); }
    public string ObjectClearance { get => Text(Settings.ObjectClearance); set => Number(value, (b, v) => b.ObjectClearance = v); }
    public bool AvoidWater { get => Settings.AvoidWater; set => Set(b => b.AvoidWater = value, value != Settings.AvoidWater); }
    public string WaterClearance { get => Text(Settings.WaterClearance); set => Number(value, (b, v) => b.WaterClearance = v); }

    // Only on some surfaces. The list is known once the mask is read, which begins when it is asked for.
    public bool BySurface
    {
        get => Settings.BySurface;
        set
        {
            if (value) _ = session.EnsureMaskAsync();
            Set(b => b.BySurface = value, value != Settings.BySurface);
        }
    }

    public ObservableCollection<SurfaceChoice> Surfaces { get; } = [];
    public bool CanChooseSurfaces => Settings.BySurface && Surfaces.Count > 0;
    public string SurfacesText => Surfaces.Where(o => o.IsOn).Select(o => o.Name).ToList() is { Count: > 0 } on ? on[0] + string.Concat(on.Skip(1).Select(n => ", " + Texts.Lower(n)))
        : Settings.Surfaces.Count == 0 ? Tr("All") : Surfaces.Count > 0 ? Tr("None of this terrain") : string.Join(", ", Settings.Surfaces);

    private bool choosing;

    private void Choose(string id, bool on)
    {
        if (choosing) return;
        Set(b =>
        {
            b.Surfaces.RemoveAll(n => string.Equals(n, id, StringComparison.OrdinalIgnoreCase));
            if (on) b.Surfaces.Add(id);
        }, true);
    }

    private void ShowSurfaces()
    {
        choosing = true;
        var mask = session.Mask;
        if (!Surfaces.Select(o => o.Id).SequenceEqual(mask?.Surfaces.Select(s => s.Name) ?? []))
        {
            Surfaces.Clear();
            foreach (var s in mask?.Surfaces ?? []) Surfaces.Add(new SurfaceChoice(s.Name, EditorSession.Nice(s.Name, mask!), false, Choose));
        }
        foreach (var o in Surfaces) o.IsOn = Settings.Surfaces.Contains(o.Id, StringComparer.OrdinalIgnoreCase);
        choosing = false;
    }

    public bool HasRoads => session.Terrain?.World.Roads is { Roads.Count: > 0 };
    public string RoadsTip => session.Terrain?.World.Roads is { } r
        ? Tr($"Metres from the road's edge. {r.Roads.Count:N0} roads from {r.SourcePath}")
        : Tr("This terrain has no roads.shp, so its roads are not known.");

    /// <summary>The rules in one line, for where they are folded away: "Slope 0–35°, roads 3 m, 2 more".</summary>
    public string WhereText
    {
        get
        {
            var rules = new List<string>();
            if (Settings.SlopeMin > 0 || Settings.SlopeMax < 90) rules.Add(Tr($"Slope {Text(Settings.SlopeMin)}–{Text(Settings.SlopeMax)}°"));
            if (Settings.AsksForSurface) rules.Add(Texts.Lower(SurfacesText));
            if (Settings.AvoidRoads) rules.Add(Tr($"roads {Text(Settings.RoadClearance)} m"));
            if (Settings.AvoidObjects) rules.Add(Tr($"objects {Text(Settings.ObjectClearance)} m"));
            if (Settings.AvoidWater) rules.Add(Tr($"sea {Text(Settings.WaterClearance)} m"));
            if (rules.Count == 0) return Tr("Everywhere");
            string text = string.Join(", ", rules.Take(2)) + (rules.Count > 2 ? Tr($", {rules.Count - 2} more") : "");
            return char.ToUpperInvariant(text[0]) + text[1..];
        }
    }

    // ---- Changed against the saved one: bold, with an arrow back ----

    private bool Differs(Func<BrushSettings, object> value) => Saved is { } s && !Equals(value(s), value(Settings));
    public bool DensityChanged => Differs(b => b.Density);
    public bool SizeChanged => Differs(b => (b.ScaleMin, b.ScaleMax));
    public bool LeanChanged => Differs(b => b.Lean);
    public bool TurnChanged => Differs(b => b.RandomTurn);
    public bool SlopeChanged => Differs(b => (b.SlopeMin, b.SlopeMax));
    public bool RoadsChanged => Differs(b => (b.AvoidRoads, b.RoadClearance));
    public bool SolidChanged => Differs(b => (b.AvoidObjects, b.ObjectClearance));
    public bool SeaChanged => Differs(b => (b.AvoidWater, b.WaterClearance));
    public bool SurfaceChanged => Saved is { } s && (s.BySurface != Settings.BySurface || !s.Surfaces.Order().SequenceEqual(Settings.Surfaces.Order(), StringComparer.OrdinalIgnoreCase));
    public bool WhereChanged => SurfaceChanged || SlopeChanged || RoadsChanged || SolidChanged || SeaChanged;

    [RelayCommand]
    private void Reset(string what)
    {
        if (Saved is not { } s) return;
        var b = Settings;
        switch (what)
        {
            case "density": b.Density = s.Density; break;
            case "size": (b.ScaleMin, b.ScaleMax) = (s.ScaleMin, s.ScaleMax); break;
            case "lean": b.Lean = s.Lean; break;
            case "turn": b.RandomTurn = s.RandomTurn; break;
            case "slope" or "where": (b.SlopeMin, b.SlopeMax) = (s.SlopeMin, s.SlopeMax); if (what == "where") goto case "roads"; break;
            case "roads": (b.AvoidRoads, b.RoadClearance) = (s.AvoidRoads, s.RoadClearance); if (what == "where") goto case "solid"; break;
            case "solid": (b.AvoidObjects, b.ObjectClearance) = (s.AvoidObjects, s.ObjectClearance); if (what == "where") goto case "sea"; break;
            case "sea": (b.AvoidWater, b.WaterClearance) = (s.AvoidWater, s.WaterClearance); if (what == "where") goto case "surface"; break;
            case "surface": (b.BySurface, b.Surfaces) = (s.BySurface, [.. s.Surfaces]); break;
        }
        Edited();
    }

    // ---- Keeping up ----

    private Formats.LoadedTerrain? shownFor;

    /// <summary>Shows the settings as they are now; the rows of the mix stay the same ones while the mix does.</summary>
    public void Refresh()
    {
        if (!Items.Select(i => i.Item).SequenceEqual(Settings.Items, ReferenceEqualityComparer.Instance) || session.Terrain != shownFor)
        {
            shownFor = session.Terrain;
            Items.Clear();
            foreach (var item in Settings.Items)
            {
                var row = new MixItemViewModel(this, item, Items.Count, session.Terrain is not null && session.BrushModel(item) is null);
                if (session.Thumbnails.TryGet(item.Path, out var bitmap)) row.Thumbnail = bitmap;
                Items.Add(row);
            }
            if (session.Terrain?.Drive is { } drive)
                foreach (var row in Items.Where(i => i.Thumbnail is null).Reverse()) session.Thumbnails.RequestFirst(row.Item.Path, drive); // the asset browser's list stays
        }
        Raise();
    }

    internal void ShowThumbnail(string path, Bitmap? bitmap)
    {
        foreach (var row in Items) if (string.Equals(row.Item.Path, path, StringComparison.OrdinalIgnoreCase)) row.Thumbnail = bitmap;
    }

    private void Raise()
    {
        ShowSurfaces();
        OnPropertyChanged(string.Empty);
        foreach (var i in Items) i.Raise();
    }

    private void Edited()
    {
        edited(); // brings the values into range first
        Raise();
    }

    internal static string Text(float v) => v.ToString("0.##", Inv);

    private void Number(string text, Action<BrushSettings, float> set)
    {
        if (InspectorViewModel.TryParse(text, out double v)) Set(b => set(b, (float)v), true);
        else OnPropertyChanged(string.Empty); // not a number: the field shows the value in force
    }

    private void Set(Action<BrushSettings> change, bool changed)
    {
        if (!changed) return;
        change(Settings);
        Edited();
    }
}
