using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.ViewModels;

public enum GeneratorView { Map, Slope, Side }

/// <summary>A terrain chosen in the generator: what it is made from, its size, and its preview.</summary>
public sealed record GeneratorResult(GeneratorSettings Settings, Landscape Look, Mapframe Frame, GeneratedTerrain? Preview)
{
    /// <summary>"Island, hills, number 32".</summary>
    public string Text => Tr($"{Tr(Settings.Kind.ToString())}, {Texts.Lower(Tr(Look.ToString()))}, number {Settings.Seed.ToString(CultureInfo.InvariantCulture)}");
}

/// <summary>A number of the generator, typed or dragged.</summary>
public sealed partial class GeneratorValue(Func<float> get, Action<float> set, Func<float> first, float least, float most, float step = 1, float scale = 1, float typed = 0, float bend = 1) : ObservableObject
{
    private float Shown => get() * scale;

    public string Text
    {
        get => Shown.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            if (InspectorViewModel.TryParse(value, out double v)) Set(Math.Clamp((float)v, least, Math.Max(most, typed)));
            else Refresh();
        }
    }

    /// <summary>Where it lies, 0 to 100; with a bend small values get more of the way.</summary>
    public double Slider
    {
        get => 100 * Math.Pow(Math.Clamp((Shown - least) / (most - least), 0, 1), 1 / bend);
        set
        {
            if (Math.Abs(value - Slider) <= 0.3) return;
            Set(Math.Clamp((float)(least + (most - least) * Math.Pow(value / 100, bend)) is var v ? MathF.Round(v / step) * step : 0, least, most));
        }
    }

    public bool IsChanged => MathF.Abs(get() - first()) > 1e-4f;

    [RelayCommand] private void Reset() => Set(first() * scale);

    private void Set(float shown)
    {
        set(shown / scale);
        Refresh();
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>One of the six terrains to choose from.</summary>
public sealed partial class SuggestionItem : ObservableObject
{
    [ObservableProperty] private int seed;
    [ObservableProperty] private Bitmap? picture;
    [ObservableProperty] private bool isSelected;

    /// <summary>The picture shows other settings than those in force.</summary>
    [ObservableProperty] private bool isStale = true;

    /// <summary>What the picture was made from.</summary>
    internal (GeneratorSettings, float)? Made { get; set; }
}

/// <summary>
/// Makes heights from a few settings: six terrains to choose from, and the chosen one in large from above, by slope or from the side.
/// Everything is drawn in the background, coarse first; the terrain itself is only made in the end, by whoever opened the form.
/// </summary>
public sealed partial class GeneratorViewModel : ObservableObject, IDisposable
{
    /// <summary>Pixels per side of the large picture, twice what it shows at.</summary>
    private const int Pixels = 944;
    private const int SmallPixels = 212;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly EditorSession session;
    private readonly CancellationTokenSource stop = new();
    private CancellationTokenSource? drawing;
    private GeneratorSettings settings;
    private Landscape look;
    private Mapframe frame;
    private bool closed;
    private GeneratedTerrain? shown;
    private byte[]? map, slope;
    private Task sideDrawing = Task.CompletedTask;
    private bool sideStale;

    /// <param name="frame">The size to start with, or that of the open terrain.</param>
    /// <param name="fixedSize">The terrain exists already, and its size with it.</param>
    /// <param name="start">What was chosen before for the same terrain, to go on from.</param>
    public GeneratorViewModel(EditorSession session, Mapframe frame, bool fixedSize, GeneratorResult? start = null)
    {
        this.session = session;
        this.frame = frame;
        IsFixed = fixedSize;
        var last = session.Settings.Generator;
        look = start?.Look ?? last.Look;
        advanced = last.Advanced;
        settings = start?.Settings ?? (new GeneratorSettings
        {
            Kind = last.Kind, Land = FirstLand(last.Kind), Seed = NewSeed(),
            Beaches = last.Beaches, Cliffs = last.Cliffs, Islets = last.Islets, ValleyFloors = last.ValleyFloors, Airfield = last.Airfield,
        }).With(look, Size);

        GeneratorValue Percent(Func<GeneratorSettings, float> of, Func<float, GeneratorSettings> with, float least = 0, float most = 100) =>
            new(() => of(settings), v => Change(with(v)), () => of(First), least, most, scale: 100);
        Land = Percent(s => s.Land, v => settings with { Land = v }, 5, 90);
        Highest = new(() => settings.Highest, v => Change(settings with { Highest = MathF.Max(v, settings.Kind == LandKind.Inland ? settings.Lowest + 10 : 0) }), () => First.Highest, 20, 1200, 10, typed: 3000, bend: 2);
        Lowest = new(() => settings.Lowest, v => Change(settings with { Lowest = v, Highest = MathF.Max(settings.Highest, v + 10) }), () => First.Lowest, 2, 500, 5, typed: 2000, bend: 2);
        Mountains = Percent(s => s.Mountains, v => settings with { Mountains = v });
        Plains = Percent(s => s.Flat, v => settings with { Flat = v }, 0, 90);
        Valleys = Percent(s => s.Valleys, v => settings with { Valleys = v });
        Steepest = new(() => settings.Steepest, v => Change(settings with { Steepest = v }), () => First.Steepest, 10, 60);
        Bumps = Percent(s => s.Bumps, v => settings with { Bumps = v });
        Coast = Percent(s => s.Coast, v => settings with { Coast = v });
        BeachWidth = new(() => settings.Beach, v => Change(settings with { Beach = v }), () => First.Beach, 10, 300, 5);
        SeaDepth = new(() => settings.SeaDepth, v => Change(settings with { SeaDepth = v }), () => First.SeaDepth, 5, 200, 5);
        values = [Land, Highest, Lowest, Mountains, Plains, Valleys, Steepest, Bumps, Coast, BeachWidth, SeaDepth];

        Presets = SizePreset.All();
        Suggestions = [.. Enumerable.Range(0, 6).Select(_ => new SuggestionItem { Seed = NewSeed() })];
        Suggestions[0].Seed = settings.Seed;
        Suggestions[0].IsSelected = true;
        MarkPreset();
        Restart();
    }

    public event Action? Done;

    /// <summary>What was chosen; null when the form was cancelled.</summary>
    public GeneratorResult? Result { get; private set; }

    /// <summary>The settings in force, for tests.</summary>
    public GeneratorSettings Settings => settings;

    /// <summary>The drawing under way, for tests.</summary>
    internal Task Drawing { get; private set; } = Task.CompletedTask;

    private static int NewSeed() => Random.Shared.Next(1, 100_000);

    // ---- What kind of land ----

    private static float FirstLand(LandKind kind) => kind switch { LandKind.Islands => 0.25f, LandKind.Coast => 0.6f, _ => 0.4f };

    /// <summary>The numbers this shape, landscape and size start with.</summary>
    private GeneratorSettings First => new GeneratorSettings { Land = FirstLand(settings.Kind) }.With(look, Size);

    public bool IsIsland => settings.Kind == LandKind.Island;
    public bool IsIslands => settings.Kind == LandKind.Islands;
    public bool IsCoast => settings.Kind == LandKind.Coast;
    public bool IsInland => settings.Kind == LandKind.Inland;
    public bool HasSea => !IsInland;
    public bool IsFlat => look == Landscape.Flat;
    public bool IsHills => look == Landscape.Hills;
    public bool IsMountains => look == Landscape.Mountains;

    [RelayCommand]
    private void Shape(LandKind kind)
    {
        if (kind == settings.Kind) return;
        var next = settings with { Kind = kind };
        if (!Land.IsChanged) next = next with { Land = FirstLand(kind) };
        if (kind == LandKind.Inland) next = next with { Highest = MathF.Max(next.Highest, next.Lowest + 10) };
        Change(next);
    }

    [RelayCommand]
    private void Landscapes(Landscape value)
    {
        look = value;
        Change(settings.With(value, Size));
    }

    // ---- Its size ----

    public bool IsFixed { get; }
    public bool CanSize => !IsFixed;
    public IReadOnlyList<SizePreset> Presets { get; }
    private float Size => (float)frame.SizeMeters;
    public string SizeText { get => frame.SizeMeters.ToString("0.###", Inv); set { if (InspectorViewModel.TryParse(value, out double v) && v > 0) SetSize(v); else OnPropertyChanged(); } }
    public string SizeNote { get; private set; } = "";
    public bool HasSizeNote => SizeNote.Length > 0;
    public string FixedSizeText => string.Create(Inv, $"{frame.SizeMeters / 1000:0.###} km, {frame.GridSize} × {frame.CellSize:0.###} m");

    public sealed record GridChoice(int Grid, string Label) { public override string ToString() => Label; }
    public IReadOnlyList<GridChoice> Grids { get; private set; } = [];
    public GridChoice? Grid
    {
        get => Grids.FirstOrDefault(g => g.Grid == frame.GridSize);
        set
        {
            if (value is null || value.Grid == frame.GridSize) return;
            // The same ground with finer or coarser heights: the pictures stay as they are.
            double size = frame.SizeMeters;
            frame = frame with { GridSize = value.Grid, CellSize = size / value.Grid, LandRange = Mapframe.SuggestedLandRange(size, value.Grid) };
            OnPropertyChanged(nameof(Grid));
            OnPropertyChanged(nameof(CaptionText));
        }
    }

    private void SetSize(double meters)
    {
        var m = Mapframe.Suggest(meters);
        SetFrame(m, Math.Abs(m.SizeMeters - meters) < 0.01 ? "" : Tr($"Nearest possible to {meters:#,0.##} m"));
    }

    [RelayCommand] private void ApplyPreset(SizePreset preset) => SetFrame(preset.Frame, "");

    private void SetFrame(Mapframe m, string note)
    {
        bool usual = !Highest.IsChanged;
        frame = m with { Easting = frame.Easting, Northing = frame.Northing };
        SizeNote = note;
        MarkPreset();
        // Larger terrains get higher hills, unless the height was chosen by hand.
        Change(usual ? settings with { Highest = First.Highest } : settings);
    }

    private void MarkPreset()
    {
        foreach (var p in Presets) p.IsActive = Math.Abs(p.Meters - frame.SizeMeters) < 0.01;
        Grids = [.. Mapframe.GridSizes.Select(g => new GridChoice(g, Tr($"{g} × {g}, every {frame.SizeMeters / g:0.##} m")))];
    }

    // ---- The numbers ----

    private readonly GeneratorValue[] values;
    public GeneratorValue Land { get; }
    public GeneratorValue Highest { get; }
    public GeneratorValue Lowest { get; }
    public GeneratorValue Mountains { get; }
    public GeneratorValue Plains { get; }
    public GeneratorValue Valleys { get; }
    public GeneratorValue Steepest { get; }
    public GeneratorValue Bumps { get; }
    public GeneratorValue Coast { get; }
    public GeneratorValue BeachWidth { get; }
    public GeneratorValue SeaDepth { get; }

    public static IReadOnlyList<string> Directions { get; } = [Tr("North"), Tr("North-east"), Tr("East"), Tr("South-east"), Tr("South"), Tr("South-west"), Tr("West"), Tr("North-west")];
    public int SeaSide { get => (int)MathF.Round(settings.SeaSide / 45) % 8; set { if (value >= 0 && value != SeaSide) Change(settings with { SeaSide = value * 45 }); } }

    public bool Beaches { get => settings.Beaches; set { if (value != Beaches) Change(settings with { Beaches = value }); } }
    public bool Cliffs { get => settings.Cliffs; set { if (value != Cliffs) Change(settings with { Cliffs = value }); } }
    public bool Islets { get => settings.Islets; set { if (value != Islets) Change(settings with { Islets = value }); } }
    public bool ValleyFloors { get => settings.ValleyFloors; set { if (value != ValleyFloors) Change(settings with { ValleyFloors = value }); } }
    public bool Airfield { get => settings.Airfield; set { if (value != Airfield) Change(settings with { Airfield = value }); } }

    private bool advanced;
    public bool Advanced { get => advanced; set { advanced = value; OnPropertyChanged(); foreach (var n in new[] { nameof(ShowBeachWidth), nameof(ShowCoast), nameof(ShowSeaSide) }) OnPropertyChanged(n); } }
    public bool ShowCoast => advanced && HasSea;
    public bool ShowSeaSide => advanced && IsCoast;
    public bool ShowBeachWidth => advanced && HasSea && settings.Beaches;

    // ---- Which one of them ----

    public IReadOnlyList<SuggestionItem> Suggestions { get; }

    public string SeedText
    {
        get => settings.Seed.ToString(Inv);
        set
        {
            if (InspectorViewModel.TryParse(value, out double v) && v is >= 0 and <= int.MaxValue) TakeSeed((int)v);
            else OnPropertyChanged();
        }
    }

    [RelayCommand] private void Roll() => TakeSeed(NewSeed());

    /// <summary>Another number takes the place of the chosen terrain.</summary>
    private void TakeSeed(int seed)
    {
        Suggestions.First(s => s.IsSelected).Seed = seed;
        Change(settings with { Seed = seed });
    }

    [RelayCommand]
    private void Choose(SuggestionItem item)
    {
        if (item.IsSelected) return;
        foreach (var s in Suggestions) s.IsSelected = s == item;
        Change(settings with { Seed = item.Seed });
    }

    [RelayCommand]
    private void Others()
    {
        foreach (var s in Suggestions) s.Seed = NewSeed();
        Change(settings with { Seed = Suggestions.First(s => s.IsSelected).Seed });
    }

    private void Change(GeneratorSettings next)
    {
        settings = next;
        OnPropertyChanged(string.Empty);
        foreach (var v in values) v.Refresh();
        Restart();
    }

    // ---- The pictures ----

    [ObservableProperty] private Bitmap? picture;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private string problem = "";
    private GeneratorView view;
    private float turn = 28, tilt = 38, near = 1.06f;

    public bool IsMap => view == GeneratorView.Map;
    public bool IsSlope => view == GeneratorView.Slope;
    public bool IsSide => view == GeneratorView.Side;

    [RelayCommand]
    private void Show(GeneratorView value)
    {
        view = value;
        foreach (var n in new[] { nameof(IsMap), nameof(IsSlope), nameof(IsSide) }) OnPropertyChanged(n);
        Draw();
    }

    /// <summary>Turns the view from the side, in degrees.</summary>
    public void Turn(double sideways, double down)
    {
        turn = (float)(turn + sideways) % 360;
        tilt = Math.Clamp((float)(tilt + down), 12, 85);
        if (IsSide) Draw();
    }

    public void Zoom(double by)
    {
        near = Math.Clamp(near * MathF.Pow(1.12f, (float)by), 0.8f, 4);
        if (IsSide) Draw();
    }

    private void Restart()
    {
        drawing?.Cancel();
        if (closed) return;
        drawing = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        Drawing = DrawAllAsync(settings, Size, drawing.Token);
    }

    private async Task DrawAllAsync(GeneratorSettings s, float size, CancellationToken cancel)
    {
        IsWorking = true;
        foreach (var item in Suggestions) item.IsStale = item.Made != (s with { Seed = item.Seed }, size);
        try
        {
            await Task.Delay(90, cancel); // while a slider moves, only where it stops
            var chosen = Suggestions.First(i => i.IsSelected);
            var (rough, small) = await Task.Run(() => Small(s, size, cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            Take(chosen, s, size, small);
            await TakeAsync(rough, cancel);

            var fine = await Task.Run(() => TerrainGenerator.Make(s, 512, size / 512, GeneratorDetail.Preview, cancel: cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            await TakeAsync(fine, cancel);

            var rest = Suggestions.Where(i => i.IsStale).ToList();
            foreach (var pair in rest.Chunk(3))
            {
                var made = await Task.WhenAll(pair.Select(i => { var one = s with { Seed = i.Seed }; return Task.Run(() => Small(one, size, cancel).Picture, cancel); }));
                if (cancel.IsCancellationRequested) return;
                for (int k = 0; k < pair.Length; k++) Take(pair[k], s with { Seed = pair[k].Seed }, size, made[k]);
            }
            Problem = "";
            IsWorking = false;
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            if (cancel.IsCancellationRequested) return;
            IsWorking = false;
            Problem = Tr("This terrain could not be drawn: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message);
        }
    }

    private static (GeneratedTerrain Terrain, byte[] Picture) Small(GeneratorSettings s, float size, CancellationToken cancel)
    {
        var g = TerrainGenerator.Make(s, 256, size / 256, GeneratorDetail.Suggestion, cancel: cancel);
        return (g, TerrainThumbnail.Render(g.Heights, SmallPixels));
    }

    private static void Take(SuggestionItem item, GeneratorSettings s, float size, byte[] px)
    {
        var old = item.Picture;
        item.Picture = ToBitmap(px, SmallPixels);
        Later(old);
        item.Made = (s, size);
        item.IsStale = false;
    }

    private async Task TakeAsync(GeneratedTerrain made, CancellationToken cancel)
    {
        var (m, sl, facts) = await Task.Run(() =>
        {
            var m = TerrainThumbnail.Render(made.Heights, Pixels);
            var sl = GeneratedPicture.Slope(made.Heights, Pixels);
            if (made.Airfield is { } site)
                foreach (var px in new[] { m, sl }) GeneratedPicture.Mark(px, Pixels, made.Heights.SizeX, site);
            return (m, sl, GeneratedPicture.Facts(made.Heights));
        }, cancel);
        if (cancel.IsCancellationRequested) return;
        (shown, map, slope, Facts) = (made, m, sl, facts);
        foreach (var n in FactNames) OnPropertyChanged(n);
        Draw();
    }

    private void Draw()
    {
        if (closed || shown is null) return;
        if (!IsSide) { Put(ToBitmap(IsMap ? map! : slope!, Pixels)); return; }
        sideStale = true;
        if (sideDrawing.IsCompleted) sideDrawing = DrawSideAsync();
    }

    /// <summary>One picture at a time; what was turned meanwhile is in the next.</summary>
    private async Task DrawSideAsync()
    {
        while (sideStale && IsSide && !closed)
        {
            sideStale = false;
            var (h, ground, t, d, n) = (shown!.Heights, map!, turn, tilt, near);
            var px = await Task.Run(() => ReliefPicture.Render(h, ground, Pixels, Pixels / 2, Pixels / 2, t, d, n));
            if (IsSide && !closed) Put(ToBitmap(px, Pixels / 2));
        }
    }

    private void Put(Bitmap next)
    {
        var old = Picture;
        Picture = next;
        Later(old);
    }

    private static void Later(Bitmap? old)
    {
        if (old is not null) Dispatcher.UIThread.Post(old.Dispose, DispatcherPriority.Background);
    }

    private static Bitmap ToBitmap(byte[] bgra, int side)
    {
        var pin = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try { return new(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(side, side), new Vector(96, 96), side * 4); }
        finally { pin.Free(); }
    }

    // ---- What it is like ----

    private static readonly string[] FactNames = [nameof(Facts), nameof(LandText), nameof(HighestText), nameof(TownText), nameof(PlainText), nameof(SteepText), nameof(RunwayText), nameof(IsRunwayMissing)];

    public LandFacts? Facts { get; private set; }
    public string LandText => Facts is { } f ? string.Create(Inv, $"{f.SquareKm:0.#} km², {f.Land * 100:0} %") : "";
    public string HighestText => Facts is { } f ? string.Create(Inv, $"{f.Highest:0} m") : "";
    public string TownText => Facts is { } f ? string.Create(Inv, $"{f.Under6 * 100:0} %") : "";
    public string PlainText => Facts is { } f ? string.Create(Inv, $"{f.Under3 * 100:0} %") : "";
    public string SteepText => Facts is { } f ? string.Create(Inv, $"{f.Over30 * 100:0.#} %") : "";
    public bool IsRunwayMissing => shown is { Airfield: null };
    public string RunwayText => shown is null ? "" : shown.Airfield is { } a ? RunwayOf(a) : Tr("No place is large enough");

    internal static string RunwayOf(AirfieldSite a)
    {
        int one = (int)MathF.Round(((a.Heading % 180) + 180) % 180 / 10);
        if (one == 0) one = 18;
        int other = one > 18 ? one - 18 : one + 18;
        return string.Create(Inv, $"{a.Length:#,0} m, {Math.Min(one, other):00}/{Math.Max(one, other):00}");
    }

    public string CaptionText => Tr($"{frame.SizeMeters / 1000:0.###} × {frame.SizeMeters / 1000:0.###} km, a height every {frame.CellSize:0.##} m");

    // ---- The end ----

    public string Note => IsFixed
        ? Tr("Goes under your height layers. Ctrl+Z takes it back.")
        : Tr("You can still shape everything with the terrain brushes afterwards.");

    [RelayCommand]
    private void Use()
    {
        var c = session.Settings.Generator;
        (c.Kind, c.Look, c.Advanced) = (settings.Kind, look, advanced);
        (c.Beaches, c.Cliffs, c.Islets, c.ValleyFloors, c.Airfield) = (settings.Beaches, settings.Cliffs, settings.Islets, settings.ValleyFloors, settings.Airfield);
        session.Settings.Save();
        Result = new(settings, look, frame, Drawing.IsCompletedSuccessfully && !IsWorking ? shown : null);
        Done?.Invoke();
    }

    [RelayCommand] private void Cancel() => Done?.Invoke();

    public void Dispose()
    {
        closed = true;
        stop.Cancel();
    }
}
