using System.Globalization;
using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Prefabs;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The inspector's rows for a linked prefab: the one selected, or the one that is open for changes.</summary>
public sealed partial class LinkedViewModel(EditorSession session) : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private PlacedPrefab? shown;

    public EditorSession Session => session;

    /// <summary>One is selected as a whole.</summary>
    public bool IsOne => shown is not null;
    public bool IsEditing => session.IsEditingPrefab;

    public string Name => shown is { } p ? session.NameOf(p) : session.EditedPrefab is { } e ? session.NameOf(e) : "";

    /// <summary>Its file on this computer, for the picture; null when it is only in the terrain.</summary>
    public string? File => (shown ?? session.EditedPrefab) is { } p ? session.Prefabs.FindId(p.Of.Id)?.File : null;
    public string Summary { get; private set; } = "";
    public string SizeText { get; private set; } = "";
    public string CountText { get; private set; } = "";
    public ModelListViewModel Models { get; } = new("");

    public bool CanEdit { get; private set; }
    public bool IsReadOnly => !CanEdit;

    public bool IsOlder { get; private set; }

    /// <summary>"2 objects differ": what was changed in this one only.</summary>
    public string OwnText { get; private set; } = "";
    public bool HasOwn => OwnText.Length > 0;
    public string UpdateTip => HasOwn ? Tr("The rest of it becomes as the prefab is now. What was changed in this one stays.") : Tr("It becomes as the prefab is now");
    public string PlacedText { get; private set; } = "";
    public string SelectText { get; private set; } = "";
    public bool HasMore { get; private set; }

    public string KeptText => File is null ? Tr("This terrain only") : Tr("Prefabs of this computer");

    internal void Refresh()
    {
        shown = session.SelectedLinked;
        var world = session.Terrain?.World;
        if (world is not null && (shown ?? session.EditedPrefab) is { } p)
        {
            var objects = session.ObjectsOfLinked(p);
            int same = session.SameLinked(p).Count, own = shown is null ? 0 : p.Differences(world, objects);
            CountText = objects.Count == 1 ? Tr("1 object") : Tr($"{objects.Count:N0} objects");
            Summary = Tr("Linked prefab, ") + CountText;
            CanEdit = shown is not null && objects.All(session.CanEdit);
            IsOlder = session.IsOlder(p);
            OwnText = own == 0 ? "" : own == 1 ? Tr("1 object differs") : Tr($"{own:N0} objects differ");
            PlacedText = same == 1 ? Tr("the only one") : Tr($"{same:N0} on this terrain");
            SelectText = Tr($"Select all {same:N0}");
            HasMore = same > 1;
            Models.Show(world, shown is null ? [] : objects, -1);
            var corners = session.FootprintOf(p);
            SizeText = corners.Length == 0 ? "" : $"{Vector2.Distance(corners[0], corners[1]):0} × {Vector2.Distance(corners[1], corners[2]):0} m";
        }
        else (CanEdit, OwnText) = (false, "");
        OnPropertyChanged("");
    }

    // ---- Where it stands ----

    private PrefabFrame? Frame => shown is { } p ? session.FrameOf(p) : null;
    private static string Text(double v, string format) => (Math.Abs(v) < 0.005 ? 0 : v).ToString(format, Inv);

    public string PosX { get => Frame is { } f ? Text(f.At.X, "0.00") : ""; set => Set(value, (p, f, v) => session.PlaceLinkedAt(Tr($"Move {Name}"), p, at: f.At with { X = v })); }
    public string PosY { get => Frame is { } f ? Text(f.At.Y, "0.00") : ""; set => Set(value, (p, f, v) => session.PlaceLinkedAt(Tr($"Move {Name}"), p, at: f.At with { Y = v })); }
    public string PosZ { get => Frame is { } f ? Text(session.HeightOf(f), "0.00") : ""; set => Set(value, (p, _, v) => session.PlaceLinkedAt(Tr($"Set height of {Name}"), p, height: v)); }
    public string HeadingValue { get => Frame is { } f ? Text(Math.Round(f.Heading, 2), "0.##") : ""; set => Set(value, (p, _, v) => session.PlaceLinkedAt(Tr($"Rotate {Name}"), p, heading: (v % 360 + 360) % 360)); }

    private void Set(string text, Action<PlacedPrefab, PrefabFrame, float> set)
    {
        if (CanEdit && shown is { } p && Frame is { } f && InspectorViewModel.TryParse(text, out double v)) set(p, f, (float)v);
        RefreshPlace();
    }

    internal void RefreshPlace()
    {
        foreach (var name in new[] { nameof(PosX), nameof(PosY), nameof(PosZ), nameof(HeadingValue) }) OnPropertyChanged(name);
    }

    // ---- What can be done with it ----

    [RelayCommand] private void Update() { if (shown is { } p) session.UpdateLinked([p]); }
    [RelayCommand] private void Reset() { if (shown is { } p) session.ResetLinked(p); }
    [RelayCommand] private void SelectAll() { if (shown is { } p) session.SelectLinked(p, all: true); }
    [RelayCommand] private void Edit() { if (shown is { } p) session.EditPrefab(p); }
    [RelayCommand] private void Release() { if (shown is { } p) session.ReleaseLinked([p]); }
    [RelayCommand] private Task SaveAsNew() => session.SaveEditedAsNewAsync();

    /// <summary>The prefabs that can take its place.</summary>
    public IReadOnlyList<StoredPrefab> Others => [.. session.Prefabs.All.Where(s => s.Prefab.Id != shown?.Of.Id)];
    public void Swap(StoredPrefab with) { if (shown is { } p) session.SwapLinked(p, with); }
}
