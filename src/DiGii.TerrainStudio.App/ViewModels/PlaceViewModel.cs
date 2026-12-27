using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Docking;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A button for a kind of place.</summary>
public sealed partial class PlaceKindItem(PlaceKind kind) : ObservableObject
{
    public string Type => kind.Type;
    public string Title => kind.Title;
    public MapSymbol Symbol { get; } = MapSymbol.OfPlace(kind.Type);
    [ObservableProperty] private bool isActive;
}

/// <summary>
/// The Place panel: the name picked in the scene or on the map, what kind of place it is, and the area it stands for. While none
/// is picked it holds the kind of the next one.
/// </summary>
public sealed partial class PlaceViewModel : Tool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private bool refreshing;

    public PlaceViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Place";
        Title = Tr("Place");
        session.PlacesChanged += Refresh;
        session.PlaceNameWanted += () =>
        {
            NameIsWanted = true;
            (Factory as StudioDockFactory)?.ShowPanel(Id);
            NameWanted?.Invoke();
        };
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Terrain)) Refresh(); };
        Refresh();
    }

    public EditorSession Session => session;
    private PlaceName? P => session.SelectedPlace;

    /// <summary>The field of the name takes the keyboard. The panel may only be made now: it looks at <see cref="NameIsWanted"/> then.</summary>
    public event Action? NameWanted;
    internal bool NameIsWanted { get; set; }

    public bool HasTerrain => session.Terrain is not null;
    public bool HasPlace => P is not null;
    public bool HasNone => P is null;
    public bool CanBeNamed => P is not null || session.SelectedSummit is not null;
    public bool HasNothing => !CanBeNamed;

    // ---- Name and kind ----

    public string Name
    {
        get => P?.Name ?? "";
        set { if (!refreshing && CanBeNamed && value is not null && value != Name) session.NamePlace(value); }
    }

    public string NameHint => session.SelectedSummit is not null ? Tr("Name it") : "";

    /// <summary>What is picked: its kind, or how high the summit is.</summary>
    public string About => P is { } p ? PlaceKind.Of(p.Type)?.Title ?? p.Type
        : session.SelectedSummit is { } s ? Tr($"Summit, {s.Height.ToString("0", Inv)} m") : Tr("Next name");

    public IReadOnlyList<PlaceKindItem> Kinds { get; } = [.. PlaceKind.All.Select(k => new PlaceKindItem(k))];

    [RelayCommand]
    private void PickKind(string type) => session.SetPlaceKind(type);

    // ---- About how the game writes it on its map ----

    private static readonly IImmutableBrush Ink = Brush("#111111"), LocalInk = Brush("#80000000"), WaterInk = Brush("#A60064C8"), AirportInk = Brush("#40662F"), ViewInk = Brush("#C70010");
    private static IImmutableBrush Brush(string colour) => new ImmutableSolidColorBrush(Color.Parse(colour));

    public string PreviewText => P is { } p ? p.Name : session.SelectedSummit is not null ? Tr("Name it above") : PlaceKind.Of(session.PlaceKindInUse)?.Title ?? "";
    public double PreviewSize => session.PlaceKindInUse switch { "NameCityCapital" => 21, "NameCity" => 18, "NameVillage" or "NameLocal" or "NameMarine" or "Airport" => 15, _ => 12 };
    public IBrush PreviewInk => session.PlaceKindInUse switch { "NameLocal" => LocalInk, "NameMarine" => WaterInk, "Airport" => AirportInk, "ViewPoint" => ViewInk, _ => Ink };
    public bool PreviewDot => !session.PlaceKindInUse.StartsWith("Name", StringComparison.OrdinalIgnoreCase) && session.PlaceKindInUse != "Airport";

    // ---- Where, and how large ----

    public string X { get => Text(P?.X); set => Number(value, v => session.ChangePlace(p => p with { X = v }, Tr("Move"))); }
    public string Y { get => Text(P?.Z); set => Number(value, v => session.ChangePlace(p => p with { Z = v }, Tr("Move"))); }
    public string Along { get => Text(P?.RadiusA); set => Number(value, v => session.ChangePlace(p => p with { RadiusA = v }, Resize)); }
    public string Across { get => Text(P?.RadiusB); set => Number(value, v => session.ChangePlace(p => p with { RadiusB = v }, Resize)); }
    public string Turned { get => Text(P?.Angle); set => Number(value, v => session.ChangePlace(p => p with { Angle = v }, Resize)); }
    private static readonly string Resize = Tr("Change area of");

    private const double Least = 25, Most = 1000;
    private static double SliderOf(float? radius) => Math.Clamp(((radius ?? 0) - Least) / (Most - Least) * 100, 0, 100);
    private static float RadiusOf(double slider) => (float)(Math.Round((Least + slider / 100 * (Most - Least)) / 5) * 5);

    public double AlongSlider { get => SliderOf(P?.RadiusA); set => Slide(value, AlongSlider, v => session.ChangePlace(p => p with { RadiusA = RadiusOf(v) }, Resize)); }
    public double AcrossSlider { get => SliderOf(P?.RadiusB); set => Slide(value, AcrossSlider, v => session.ChangePlace(p => p with { RadiusB = RadiusOf(v) }, Resize)); }
    /// <summary>An oval looks the same after half a turn.</summary>
    public double TurnedSlider { get => (P?.Angle ?? 0) % 180 / 1.8; set => Slide(value, TurnedSlider, v => session.ChangePlace(p => p with { Angle = (float)Math.Round(Math.Min(v * 1.8, 179)) }, Resize)); }

    private static string Text(float? value) => value is { } v ? v.ToString("0.##", Inv) : "";

    private void Number(string text, Action<float> set)
    {
        if (refreshing || P is null) return;
        if (float.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) && float.IsFinite(v))
        {
            set(v);
            session.CommitPlace();
        }
        Refresh();
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (!refreshing && P is not null && Math.Abs(value - was) > 0.3) set(value);
    }

    [RelayCommand]
    private void Show() => session.ShowPlaceInScene();
    [RelayCommand]
    private void Delete() { if (P is { } p) session.DeletePlace(p.Id); }

    // ---- The file ----

    public string FileTitle => session.NamesFile;
    public string CountText => session.PlaceList.Count is var n && n == 1 ? Tr("1 name") : Tr($"{n.ToString("N0", Inv)} names");
    public bool IsYours => session.NamesOwner == NamesOwner.User;
    public bool CanWrite => IsYours && session.UnwrittenPlaces > 0;
    public bool CanCopy => session.PlaceList.Count > 0;
    public string FileText => session.UnwrittenPlaces is var n && n == 0 ? Tr("nothing to write")
        : (n == 1 ? Tr("1 change not written yet") : Tr($"{n.ToString("N0", Inv)} changes not written yet")) + (IsYours ? "" : Tr("; packing does it"));
    public string FileTip => IsYours ? Tr("You wrote this file by hand. The editor writes into it only when you ask, and only the names that changed.") : Tr("The editor writes this file with the others for the game when the terrain is packed.");

    [RelayCommand]
    private Task Write() => session.WriteNamesAsync();
    [RelayCommand]
    private Task CopyText() => session.CopyNamesAsync();

    // ---- Keeping up ----

    private void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        foreach (var k in Kinds) k.IsActive = string.Equals(k.Type, session.PlaceKindInUse, StringComparison.OrdinalIgnoreCase);
        OnPropertyChanged(string.Empty);
        refreshing = false;
    }
}
