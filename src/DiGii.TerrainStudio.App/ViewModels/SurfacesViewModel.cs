using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A surface in the Surfaces panel: its picture, its colour in the mask and how much of the terrain it covers.</summary>
public sealed partial class SurfaceItem(int index, GroundSurface surface, string name, Bitmap? picture) : ObservableObject
{
    public int Index { get; } = index;
    public GroundSurface Surface { get; } = surface;
    public string Name { get; } = name;
    public Bitmap? Picture { get; } = picture;
    public IBrush Colour { get; } = new ImmutableSolidColorBrush(Color.FromRgb(surface.Red, surface.Green, surface.Blue));
    public string Tip { get; } = Tr($"{surface.Name}\n{surface.Texture ?? Tr("no picture")}\nMask colour {surface.Red}, {surface.Green}, {surface.Blue}");
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Line))] private string share = "";

    /// <summary>What grows on it; empty when that is not asked for.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Line))] private string grows = "";
    public string Line => Grows.Length > 0 ? Grows : Share;
}

/// <summary>One of the lists: the surfaces, the tiles with too many, the full ones.</summary>
public sealed partial class SurfaceList(string name, Geometry icon, string? colour = null) : ObservableObject
{
    public string Name { get; } = name;
    public Geometry Icon { get; } = icon;

    /// <summary>Grey while there is nothing to see to.</summary>
    public IBrush Tint => colour is null || CountText == "0" ? Plain : new ImmutableSolidColorBrush(Color.Parse(colour));
    private static readonly IBrush Plain = new ImmutableSolidColorBrush(Color.Parse("#a8a8a8"));
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Tint))] private string countText = "0";
}

/// <summary>A tile that is full or holds too many surfaces.</summary>
public sealed record TileRow(int Column, int Row, int Surfaces, string GivesWay, string Position)
{
    public string Tile => $"{Column}, {Row}";
    public bool IsOver => Surfaces > SurfaceMask.MostPerTile;
    public bool IsFull => !IsOver;
}

/// <summary>The Surfaces panel: what the ground can be painted with, and the tiles in which the game has no room for more.</summary>
public sealed partial class SurfacesViewModel : Tool
{
    private readonly EditorSession session;
    private bool posted, refreshing;
    private SurfaceTextures? pictured;
    private int countRun;

    public SurfacesViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Surfaces";
        Title = Tr("Surfaces");
        session.SurfacesChanged += Queue;
        session.SurfacesLoaded += Queue;
        session.PaintChanged += ShowActive;
        session.PlantsChanged += SayWhatGrows;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsGroundBusy)) Queue(); else if (e.PropertyName == nameof(EditorSession.ShowsPlantPanel)) SayWhatGrows(); };
        Refresh();
    }

    public EditorSession Session => session;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public IReadOnlyList<SurfaceList> Lists { get; } = [new(Tr("Surfaces"), Icons.Drop), new(Tr("Tiles with too many"), Icons.Tiles, "#e5534b"), new(Tr("Full tiles"), Icons.Tiles, "#e0a63a")];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSurfaces), nameof(ShowTiles), nameof(NothingText))] private int listIndex;
    partial void OnListIndexChanged(int value) { if (value >= 0) Refresh(); }
    public bool ShowSurfaces => ListIndex <= 0;
    public bool ShowTiles => !ShowSurfaces;

    // ---- The surfaces ----

    public ObservableCollection<SurfaceItem> Items { get; } = [];

    public SurfaceItem? Selected
    {
        get => Items.FirstOrDefault(i => i.Index == session.ActiveSurface);
        set { if (!refreshing && value is not null) session.SetActiveSurface(value.Index); }
    }

    public string About => Selected is { } s ? s.Surface.Name + (s.Surface.Texture is { } t ? ", " + Path.GetFileName(t) : "") : session.Terrain is not null && session.Mask is null ? session.IsGroundBusy ? Tr("Reading the ground…") : "" : "";
    public bool HasMask => session.Mask is not null;

    [RelayCommand]
    private Task Add() => session.AskSurfaceAsync(edit: false);
    [RelayCommand]
    private Task AddMaterial() => session.AskMaterialAsync(edit: false);
    [RelayCommand]
    private Task Edit() => session.AskSurfaceAsync(edit: true);

    // ---- The tiles ----

    public ObservableCollection<TileRow> Tiles { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanFixTile))] private TileRow? selectedTile;

    /// <summary>A tile picked in the list: the view goes there.</summary>
    partial void OnSelectedTileChanged(TileRow? value)
    {
        if (refreshing || value is null || session.Mask is not { } mask || session.Terrain is not { } t) return;
        var (x, z) = Middle(mask, value.Column, value.Row);
        session.Focus(new Vector3(x, t.World.Heights.SurfaceHeight(x, z), z), mask.Tiles.StepPx * mask.Resolution * 1.2f);
    }

    public string LimitText => session.Mask is { } m ? Tr($"The game draws at most {SurfaceMask.MostPerTile} surfaces in a tile of {m.Tiles.StepPx * m.Resolution:0.#} m") : "";
    public string NothingText => ShowSurfaces || !HasMask || Tiles.Count > 0 ? "" : ListIndex == 1 ? Tr("No tile holds more than 6 surfaces.") : Tr("No tile is full.");
    public bool CanFixTile => SelectedTile is { IsOver: true };
    public bool CanFixAll => Over > 0;
    private int Over { get; set; }

    [RelayCommand]
    private void FixTile() { if (SelectedTile is { } t) session.FitTiles((t.Column, t.Row)); }
    [RelayCommand]
    private void FixAll() => session.FitTiles();

    private static (float X, float Z) Middle(SurfaceMask mask, int column, int row)
    {
        var (x, z) = mask.WorldAt(Math.Min(mask.Size - 1, column * mask.Tiles.StepPx + mask.Tiles.StepPx / 2), Math.Min(mask.Size - 1, row * mask.Tiles.StepPx + mask.Tiles.StepPx / 2));
        return (x, z);
    }

    // ---- Keeping up ----

    /// <summary>While the Plants panel is in view, the surfaces say what grows on them instead of how much they cover.</summary>
    private void SayWhatGrows()
    {
        foreach (var i in Items)
            i.Grows = !session.ShowsPlantPanel || session.Plants.IsEmpty ? "" : session.GrownOn(i.Surface) switch
            {
                { Source: World.PlantSource.Own } => Tr("own mix"),
                { Plants.Count: 0 } => Tr("nothing"),
                _ => session.PlantsAreInOwnConfig && session.CanGrow(i.Surface) ? Tr("as in config.cpp") : Tr("as in game"),
            };
    }

    private void ShowActive()
    {
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(About));
    }

    private void Queue()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; Refresh(); }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        var mask = session.Mask;
        refreshing = true;
        try
        {
            if (mask is null) Items.Clear();
            else if (pictured != session.SurfaceTextures || !mask.Surfaces.SequenceEqual(Items.Select(i => i.Surface)))
            {
                pictured = session.SurfaceTextures;
                var shares = Items.ToDictionary(i => i.Index, i => i.Share);
                Items.Clear();
                for (int s = 0; s < mask.Surfaces.Count; s++)
                    Items.Add(new SurfaceItem(s, mask.Surfaces[s], EditorSession.Nice(mask.Surfaces[s].Name, mask), SurfacePictures.Of(pictured, s)) { Share = shares.GetValueOrDefault(s, "") });
            }
            SayWhatGrows();
            Lists[0].CountText = Items.Count.ToString(Inv);

            var rows = new List<TileRow>();
            int over = 0, full = 0, count = mask?.Tiles.Count ?? 0;
            for (int t = 0; t < count * count; t++)
            {
                int c = t % count, r = t / count, n = mask!.SurfacesIn(c, r);
                if (n < SurfaceMask.MostPerTile) continue;
                bool much = n > SurfaceMask.MostPerTile;
                if (much) over++; else full++;
                if (much ? ListIndex != 1 : ListIndex != 2) continue;
                var rare = mask.CountsOf(c, r).ToArray().Select((pixels, s) => (pixels, s)).Where(p => p.pixels > 0 && p.s < mask.Surfaces.Count).OrderBy(p => p.pixels).Take(Math.Max(1, n - SurfaceMask.MostPerTile));
                var (x, z) = Middle(mask, c, r);
                rows.Add(new TileRow(c, r, n, string.Join(", ", rare.Select(p => $"{EditorSession.Nice(mask.Surfaces[p.s].Name, mask)} {EditorSession.PatchText(p.pixels * mask.Resolution * mask.Resolution)}")), $"{x:0}, {z:0}"));
            }
            (Lists[1].CountText, Lists[2].CountText, Over) = (over.ToString("N0", Inv), full.ToString("N0", Inv), over);
            if (!rows.SequenceEqual(Tiles))
            {
                var was = SelectedTile;
                Tiles.Clear();
                foreach (var r in rows) Tiles.Add(r);
                SelectedTile = was is null ? null : rows.FirstOrDefault(r => r.Column == was.Column && r.Row == was.Row);
            }
        }
        finally { refreshing = false; }
        foreach (var name in new[] { nameof(Selected), nameof(About), nameof(HasMask), nameof(LimitText), nameof(NothingText), nameof(CanFixTile), nameof(CanFixAll) }) OnPropertyChanged(name);
        if (mask is not null) _ = CountAsync(mask);
    }

    /// <summary>How much of the terrain each surface covers: a look at every pixel, so beside the window's work.</summary>
    private async Task CountAsync(SurfaceMask mask)
    {
        int run = ++countRun;
        var totals = await Task.Run(mask.Totals);
        if (run != countRun || session.Mask != mask) return;
        foreach (var i in Items) i.Share = Percent(totals[i.Index], mask.Pixels.LongLength);
    }

    private static string Percent(long n, long of) => n == 0 ? Tr("not used") : (100.0 * n / of) is var p && p < 0.1 ? "< 0.1 %" : p.ToString("0.0", Inv) + " %";
}
