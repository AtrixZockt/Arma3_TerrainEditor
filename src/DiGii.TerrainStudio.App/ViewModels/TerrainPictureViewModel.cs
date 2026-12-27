using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A ground to choose, with a small picture of it.</summary>
public sealed partial class PictureGroundItem(TerrainPictureViewModel owner, PictureGround ground, string title) : ObservableObject
{
    public PictureGround Ground { get; } = ground;
    public string Title { get; } = title;
    [ObservableProperty] private Bitmap? look;
    public bool IsOn => owner.Settings.Ground == Ground;
    internal void Refresh() => OnPropertyChanged(nameof(IsOn));

    [RelayCommand]
    private void Take() => owner.Change(s => s with { Ground = Ground });
}

/// <summary>The window that draws the terrain as a map and saves it. What it shows is a small copy of what is saved.</summary>
public sealed partial class TerrainPictureViewModel : ObservableObject, IDisposable
{
    private const int Preview = 1024, MostToCopy = 4096;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly int[] Suns = [315, 45, 135, 225];
    private readonly EditorSession session;
    private readonly TerrainWorld world;
    private readonly SatelliteTextures? satellite;
    private readonly List<(string Name, PicturePart Part)> parts;
    private CancellationTokenSource? drawing;
    private bool closed;
    private int part;

    public TerrainPictureViewModel(EditorSession session)
    {
        this.session = session;
        (world, satellite) = (session.Terrain!.World, session.Terrain.Satellite);
        Settings = session.Settings.TerrainPicture;
        if (satellite is null && Settings.Ground == PictureGround.Satellite) Settings = Settings with { Ground = PictureGround.Heights };
        parts = [(Tr("The whole terrain"), new(0, 0, world.SizeMeters, world.SizeMeters))];
        var map = session.Shared.MapCamera;
        if (!session.Shared.MapShowsAll && map.MapHeight > 0) Add(Tr("What the map shows"), map.Position.X - map.MapHeight / 2, map.Position.Z - map.MapHeight / 2, map.Position.X + map.MapHeight / 2, map.Position.Z + map.MapHeight / 2);
        if (session.SelectedZone is { } zone)
        {
            var o = new Outline(zone.Points);
            float room = Math.Max(20, Math.Max(o.Max.X - o.Min.X, o.Max.Y - o.Min.Y) * 0.1f);
            Add(Tr("Around the zone ") + zone.Name, o.Min.X - room, o.Min.Y - room, o.Max.X + room, o.Max.Y + room);
        }
        Grounds = [new(this, PictureGround.Heights, Tr("Heights in colour")), new(this, PictureGround.Grey, Tr("Heights in grey")), new(this, PictureGround.Shade, Tr("Only light and shade")), new(this, PictureGround.Slope, Tr("How steep it is"))];
        if (satellite is not null) Grounds = [.. Grounds, new(this, PictureGround.Satellite, Tr("Satellite picture"))];
        Looks = DrawLooksAsync();
        Drawing = DrawAsync();
    }

    private void Add(string name, float west, float south, float east, float north)
    {
        (west, south, east, north) = (Math.Max(0, west), Math.Max(0, south), Math.Min(world.SizeMeters, east), Math.Min(world.SizeMeters, north));
        if (east - west > 10 && north - south > 10) parts.Add((name, new(west, south, east - west, north - south)));
    }

    public TerrainPictureSettings Settings { get; private set; }
    public event Action? Done;
    public IReadOnlyList<PictureGroundItem> Grounds { get; }

    internal void Change(Func<TerrainPictureSettings, TerrainPictureSettings> change)
    {
        var made = change(Settings).Clamped();
        if (made == Settings) { OnPropertyChanged(string.Empty); return; }
        bool draws = made with { Pixels = 4096, Type = default } != Settings with { Pixels = 4096, Type = default };
        Settings = made;
        said = null;
        foreach (var g in Grounds) g.Refresh();
        OnPropertyChanged(string.Empty);
        if (draws) Drawing = DrawAsync();
    }

    // ---- On top ----

    public bool IsGrey => Settings.Ground == PictureGround.Grey;
    public bool IsMap => !IsGrey;
    public string Shade { get => (Settings.Shade * 100).ToString("0", Inv); set { if (float.TryParse(value.Replace(',', '.'), NumberStyles.Float, Inv, out float v)) Change(s => s with { Shade = v / 100 }); else OnPropertyChanged(); } }
    public double ShadeSlider { get => Settings.Shade * 100; set { if (Math.Abs(value - ShadeSlider) > 0.01) Change(s => s with { Shade = (float)(Math.Round(value / 5) * 5) / 100 }); } }
    public bool HasLight => IsMap && Settings.Shade > 0;
    public static IReadOnlyList<string> Lights { get; } = [Tr("North-west"), Tr("North-east"), Tr("South-east"), Tr("South-west")];
    public int LightIndex { get => Array.IndexOf(Suns, Settings.Light); set { if (value >= 0) Change(s => s with { Light = Suns[value] }); } }
    public bool Contours { get => Settings.Contours; set => Change(s => s with { Contours = value }); }
    public bool Is10 => Settings.ContourStep == 10;
    public bool Is20 => Settings.ContourStep == 20;
    public bool Is50 => Settings.ContourStep == 50;

    [RelayCommand]
    private void Step(string metres) => Change(s => s with { ContourStep = int.Parse(metres, Inv), Contours = true });

    public bool HasSea => IsMap && Settings.Ground != PictureGround.Satellite && world.Heights.MinHeight < 0;
    public bool IsDeep => !Settings.PlainSea;
    public bool IsPlain => Settings.PlainSea;

    [RelayCommand]
    private void Sea(string how) => Change(s => s with { PlainSea = how == "plain" });

    public bool Roads { get => Settings.Roads; set => Change(s => s with { Roads = value }); }
    public bool Names { get => Settings.Names; set => Change(s => s with { Names = value }); }
    public bool Legend { get => Settings.Legend; set => Change(s => s with { Legend = value }); }

    // ---- For other programs ----

    private static string Metres(float h) => (h < 0 ? "−" : "") + MathF.Abs(h).ToString("0.0##", Inv) + " m";
    public string BlackText => Metres(world.Heights.MinHeight);
    public string WhiteText => Metres(world.Heights.MaxHeight);
    public string DepthText => Tr($"16 bit, steps of {((world.Heights.MaxHeight - world.Heights.MinHeight) / 65.535f).ToString("0.#", Inv)} mm");

    // ---- The picture ----

    public IReadOnlyList<string> Parts => names ??= [.. parts.Select(p => p.Name)];
    private string[]? names; // one list for good: a new one would undo the choice
    public int PartIndex { get => part; set { if (value < 0 || value == part) return; part = value; said = null; OnPropertyChanged(string.Empty); Drawing = DrawAsync(); } }
    private PicturePart Part => parts[part].Part;

    public bool Is2048 => Settings.Pixels == 2048;
    public bool Is4096 => Settings.Pixels == 4096;
    public bool Is8192 => Settings.Pixels == 8192;
    public string PixelText => Tr($"{Part.At(Settings.Pixels).Metres.ToString("0.##", Inv)} m a pixel");

    [RelayCommand]
    private void Size(string pixels) => Change(s => s with { Pixels = int.Parse(pixels, Inv) });

    private PictureType Type => IsGrey && Settings.Type == PictureType.Jpg ? PictureType.Png : Settings.Type; // a JPG has no 16 bits
    public bool IsPng => Type == PictureType.Png;
    public bool IsJpg => Type == PictureType.Jpg;
    public bool IsTif => Type == PictureType.Tif;
    public string? TypeText => IsTif ? Tr("says where it lies, for QGIS and others") : null;

    [RelayCommand]
    private void SaveAs(PictureType type) => Change(s => s with { Type = type });

    private string? said;
    public bool Failed { get; private set; }
    public string Summary
    {
        get
        {
            if (said is not null) return said;
            var (w, h, _) = Part.At(Settings.Pixels);
            return $"{w.ToString("N0", Inv)} × {h.ToString("N0", Inv)} px, {Type.ToString().ToUpperInvariant()}";
        }
    }

    [ObservableProperty] private Bitmap? map;

    /// <summary>The picture being drawn; a test waits for it.</summary>
    internal Task Drawing { get; private set; }
    internal Task Looks { get; }

    private async Task DrawAsync()
    {
        drawing?.Cancel();
        var mine = drawing = new CancellationTokenSource();
        var (settings, shown) = (Settings, Part);
        try
        {
            var made = await Task.Run(() => TerrainPicture.Draw(world, satellite, settings, shown, Preview, mine.Token), mine.Token);
            if (closed || mine != drawing) return;
            var old = Map;
            Map = Bitmap(made);
            old?.Dispose();
        }
        catch (OperationCanceledException) { } // another one is wanted by now
        catch (Exception e) when (!closed) { session.Error(Tr("The picture could not be drawn: ") + Reason(e)); }
    }

    /// <summary>A piece of the terrain in each ground, for its button.</summary>
    private async Task DrawLooksAsync()
    {
        float wide = world.SizeMeters * 0.31f, high = wide * 28 / 40;
        var piece = new PicturePart(world.SizeMeters * 0.262f, world.SizeMeters * 0.4f, wide, high);
        var plain = new TerrainPictureSettings { Contours = false, Legend = false };
        foreach (var g in Grounds)
        {
            var made = await Task.Run(() => TerrainPicture.Draw(world, satellite, plain with { Ground = g.Ground }, piece, 80));
            if (closed) return;
            g.Look = Bitmap(made);
        }
    }

    private static string Reason(Exception e) => e is AggregateException a ? a.InnerExceptions[0].Message : e.Message;

    private static Bitmap Bitmap(DrawnPicture p)
    {
        var pin = GCHandle.Alloc(p.Pixels, GCHandleType.Pinned);
        try { return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(p.Width, p.Height), new Vector(96, 96), p.Width * 4); }
        finally { pin.Free(); }
    }

    // ---- Out ----

    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CopyCommand))] private bool isBusy;
    private bool CanGo => !IsBusy;

    private string FileName => world.Name.ToLowerInvariant() + Settings.Ground switch
    {
        PictureGround.Heights => "_heights", PictureGround.Grey => "_heights_grey", PictureGround.Shade => "_relief", PictureGround.Slope => "_slope", _ => "_map",
    } + TerrainPicture.Extension(Type);

    private void Say(string text, bool failed = false)
    {
        (said, Failed) = (text, failed);
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Failed));
    }

    [RelayCommand(CanExecute = nameof(CanGo))]
    private async Task Save()
    {
        if (session.Dialogs is not { } d) return;
        var settings = Settings with { Type = Type };
        var ending = TerrainPicture.Extension(Type);
        if (await d.SaveFileAsync(Tr("Save picture"), Path.Combine(session.PicturesFolder, FileName), Tr($"{Type.ToString().ToUpperInvariant()} picture"), "*" + ending) is not { } path) return;
        if (!path.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) path += ending;
        IsBusy = true;
        Say(Tr("Saving the picture…"));
        try
        {
            var shown = Part;
            await Task.Run(() => TerrainPicture.Save(path, world, satellite, settings, shown));
            session.PicturesFolder = Path.GetDirectoryName(path)!;
            session.Info(Tr($"Saved the picture {path}.") + (IsGrey ? Tr($" Black is {BlackText}, white {WhiteText}.") : ""));
            Say(Tr($"Saved {Path.GetFileName(path)}, {(new FileInfo(path).Length / 1048576.0).ToString("0.0", Inv)} MB"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or AggregateException or OutOfMemoryException or NotSupportedException)
        {
            session.Error(Tr("Could not save the picture: ") + Reason(e));
            Say(Tr("Could not save the picture: ") + Reason(e), failed: true);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand(CanExecute = nameof(CanGo))]
    private async Task Copy()
    {
        if (session.Dialogs is not { } d) return;
        IsBusy = true;
        Say(Tr("Copying the picture…"));
        try
        {
            var (settings, shown) = (Settings, Part);
            var made = await Task.Run(() => TerrainPicture.Draw(world, satellite, settings, shown, Math.Min(MostToCopy, settings.Pixels)));
            await d.CopyPictureAsync(Bitmap(made)); // the clipboard asks for it later, so it is not given back here
            Say(Tr($"Copied, {made.Width.ToString("N0", Inv)} × {made.Height.ToString("N0", Inv)} px"));
        }
        catch (Exception e) when (e is IOException or AggregateException or OutOfMemoryException or COMException or InvalidOperationException)
        {
            Say(Tr("Could not copy the picture: ") + Reason(e), failed: true);
        }
        finally { IsBusy = false; }
    }

    [RelayCommand]
    private void Close() => Done?.Invoke();

    public void Dispose()
    {
        closed = true;
        drawing?.Cancel();
    }
}
