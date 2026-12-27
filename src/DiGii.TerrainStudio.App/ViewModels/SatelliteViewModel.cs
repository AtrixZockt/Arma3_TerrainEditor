using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>Where a picture from a file goes on the terrain.</summary>
public enum PicturePlacing { Whole, Coordinates, ByHand }

public sealed record PlacingChoice(PicturePlacing Placing, string Name)
{
    public override string ToString() => Name;
}

/// <summary>A surface and its colour in a satellite picture made from the ground.</summary>
public sealed class GroundColourRow(string name, Vector3 usual, SatelliteSettings settings, Action changed) : ObservableObject
{
    public string Name { get; } = name;
    public Vector3 Colour => settings.Surfaces.TryGetValue(Name, out var own) && SatelliteSettings.Read(own) is { } c ? c : usual;
    public string Text
    {
        get => SatelliteSettings.Text(Colour);
        set
        {
            if (SatelliteSettings.Read(value) is { } c)
            {
                if (SatelliteSettings.Text(c) is var text && text == SatelliteSettings.Text(usual)) settings.Surfaces.Remove(Name);
                else settings.Surfaces[Name] = text;
                changed();
            }
            OnPropertyChanged(string.Empty);
        }
    }

    public Color Pick { get => SatelliteViewModel.ColorOf(Colour); set { if (value != Pick) Text = SatelliteViewModel.TextOf(value); } }
    public bool IsChanged => settings.Surfaces.ContainsKey(Name);
    public IRelayCommand ResetCommand => new RelayCommand(() =>
    {
        settings.Surfaces.Remove(Name);
        OnPropertyChanged(string.Empty);
        changed();
    });
}

/// <summary>The window for the satellite picture: from a file or made from the ground, with the picture there is beside the new one.</summary>
public sealed partial class SatelliteViewModel : ObservableObject, IDisposable
{
    public const int PreviewPixels = 640;
    private const float FirstEdge = 60;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly EditorSession session;
    private readonly TerrainWorld world;
    private readonly SurfaceMask mask;
    private readonly SatelliteSettings ground;
    private readonly float size;
    private readonly CancellationTokenSource stop = new();
    private CancellationTokenSource? reading;
    private Task<Draft>? draft;
    private Task drawing = Task.CompletedTask, reader = Task.CompletedTask;
    private bool stale, closed;
    private PictureSpot hand; // set by hand
    private float edge = FirstEdge;
    private int brightness, contrast, saturation;
    private string? readError;

    public SatelliteViewModel(EditorSession session, string? file)
    {
        this.session = session;
        world = session.Terrain!.World.Snapshot();
        mask = session.Mask!.Copy();
        ground = session.Settings.Satellite;
        ground.Clamp();
        size = world.SizeMeters;
        hand = PictureSpot.Whole(size);
        var (colours, textures, drive) = (session.SatelliteColours, session.Terrain.Satellite, session.Terrain.Drive);
        // A terrain without a picture shows the plain colours of its surfaces.
        var plain = mask.Surfaces.Select((_, i) => (colours.ElementAtOrDefault(i) ?? new(0.4f)) * 255).ToArray();
        for (int i = 0; i < plain.Length; i++) Surfaces.Add(new(mask.Surfaces[i].Name, plain[i], ground, Redraw));
        draft = Task.Run(() =>
        {
            var now = textures is not null ? SatellitePicture.Render(textures, size, PreviewPixels) : Plain(mask, plain, PreviewPixels);
            return new Draft(world, mask, drive, now, PreviewPixels);
        }, stop.Token);
        fromGround = file is null && textures is null;
        if (file is not null) Open(file);
        else Redraw();
    }

    private static byte[] Plain(SurfaceMask mask, Vector3[] colours, int pixels)
    {
        var made = new byte[pixels * pixels * 4];
        for (int y = 0; y < pixels; y++)
            for (int x = 0; x < pixels; x++)
            {
                var c = colours[Math.Min(colours.Length - 1, mask[(int)((x + 0.5) * mask.Size / pixels), (int)((y + 0.5) * mask.Size / pixels)])];
                int i = (x + y * pixels) * 4;
                (made[i], made[i + 1], made[i + 2], made[i + 3]) = ((byte)c.X, (byte)c.Y, (byte)c.Z, 255);
            }
        return made;
    }

    /// <summary>What to make; null when the window was closed without.</summary>
    public SatelliteSource? Result { get; private set; }

    /// <summary>The file chosen last.</summary>
    public string? FilePath { get; private set; }

    /// <summary>The window closes.</summary>
    public event Action? Done;

    /// <summary>Done once the file is read and the preview shows everything set so far.</summary>
    internal async Task Settled()
    {
        while (!reader.IsCompleted || !drawing.IsCompleted) await Task.WhenAll(reader, drawing);
    }

    // ---- From a file or from the ground ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFromFile))] private bool fromGround;
    public bool IsFromFile => !FromGround;
    partial void OnFromGroundChanged(bool value) => Changed();

    [RelayCommand] private void Take(string from) => FromGround = from == "ground";

    // ---- The file ----

    private PictureFile? picture;

    public string FileName => FilePath is null ? "" : Path.GetFileName(FilePath);

    [ObservableProperty] private string? readingText;

    public string FileText => ReadingText ?? readError ?? (picture is not { } p ? "" : string.Create(Inv, $"{p.Width:N0} × {p.Height:N0} px") + (Spot is not { } s ? "" : PixelText(s.Width / p.Width, s.Height / p.Height)));
    public bool HasFileText => FileText.Length > 0;
    public bool IsFileWrong => readError is not null && ReadingText is null;
    public string? FileTip => IsFileWrong ? readError : picture?.Note;
    partial void OnReadingTextChanged(string? value) => RaiseFile();

    private static string PixelText(double x, double y) => Math.Abs(x - y) <= 0.02 * Math.Max(x, y)
        ? Tr($", {x:0.##} m a pixel")
        : Tr($", stretched: {x:0.##} × {y:0.##} m a pixel");

    private void RaiseFile()
    {
        foreach (var name in new[] { nameof(FileName), nameof(FileText), nameof(HasFileText), nameof(IsFileWrong), nameof(FileTip), nameof(Note), nameof(HasProblem) }) OnPropertyChanged(name);
        UseCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task Browse()
    {
        if (session.Dialogs is { } d && await d.OpenFileAsync(Tr("Satellite picture"), Tr("Pictures (PNG, TIFF, JPG, BMP)"), PictureFile.Patterns) is { } file && !closed) Open(file);
    }

    internal void Open(string file)
    {
        reading?.Cancel();
        reading = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        FilePath = file;
        reader = ReadAsync(file, reading.Token);
    }

    private async Task ReadAsync(string file, CancellationToken cancel)
    {
        (picture, readError, ReadingText) = (null, null, Tr("Reading the picture"));
        RaiseFile();
        Changed();
        try
        {
            var progress = new Progress<string>(m => { if (!cancel.IsCancellationRequested && ReadingText is not null) ReadingText = m; });
            var read = await Task.Run(() => PictureFile.Read(file, progress, cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            picture = read;
            // Coordinates that meet the terrain are meant.
            Placings = read.Place is null ? [Choices[0], Choices[2]] : Choices;
            OnPropertyChanged(nameof(Placings));
            placing = FromFile() is { } spot && spot.Meets(size) ? PicturePlacing.Coordinates : PicturePlacing.Whole;
            // By hand it starts out where it is now, not stretched.
            double scale = size / (double)Math.Max(read.Width, read.Height);
            hand = placing == PicturePlacing.Coordinates ? FromFile()! : new(0, 0, read.Width * scale, read.Height * scale);
        }
        catch (Exception e)
        {
            if (cancel.IsCancellationRequested) return;
            readError = e is AggregateException a ? a.InnerExceptions[0].Message : e.Message;
        }
        ReadingText = null;
        Changed();
    }

    // ---- Where it lies ----

    private static readonly PlacingChoice[] Choices = [new(PicturePlacing.Whole, Tr("Over the whole terrain")), new(PicturePlacing.Coordinates, Tr("Where its coordinates say")), new(PicturePlacing.ByHand, Tr("By hand"))];
    private PicturePlacing placing;

    public IReadOnlyList<PlacingChoice> Placings { get; private set; } = [Choices[0], Choices[2]];
    public PlacingChoice? Placing
    {
        get => Placings.FirstOrDefault(p => p.Placing == placing);
        set
        {
            if (value is null || value.Placing == placing) return;
            placing = value.Placing;
            Changed();
        }
    }

    /// <summary>The file counts as Terrain Builder does, from the easting and northing of the mapframe.</summary>
    private PictureSpot? FromFile() => picture?.Place is { } p ? new(p.West - world.Mapframe.Easting, p.South - world.Mapframe.Northing, p.Width, p.Height) : null;

    private PictureSpot? Spot => picture is null ? null : placing switch
    {
        PicturePlacing.Coordinates => FromFile() ?? PictureSpot.Whole(size),
        PicturePlacing.ByHand => hand,
        _ => PictureSpot.Whole(size),
    };

    private PictureSpot Used => (Spot ?? PictureSpot.Whole(size)) is var s && s.IsWhole(size) ? s : s with { Edge = edge };

    public bool IsPlaced => IsFromFile && placing != PicturePlacing.Whole && picture is not null;
    public bool IsPart => IsPlaced && !Used.IsWhole(size);
    public bool IsFixed => placing != PicturePlacing.ByHand;
    public string WestText { get => Meters(Used.X); set => Hand(value, v => hand with { X = v }); }
    public string SouthText { get => Meters(Used.Y); set => Hand(value, v => hand with { Y = v }); }
    public string WidthText { get => Meters(Used.Width); set => Hand(value, v => v >= 1 ? hand with { Width = v } : hand); }
    public string HeightText { get => Meters(Used.Height); set => Hand(value, v => v >= 1 ? hand with { Height = v } : hand); }
    private static string Meters(double v) => v.ToString("0.##", Inv);

    private void Hand(string text, Func<double, PictureSpot> set)
    {
        if (!IsFixed && InspectorViewModel.TryParse(text, out double v) && Math.Abs(v) < 1e6) hand = set(v);
        Changed();
    }

    public string EdgeText { get => Text(edge); set => Number(value, 0, 5000, v => edge = v); }
    public double EdgeSlider { get => edge / 4; set => Slide(value, EdgeSlider, v => edge = MathF.Round((float)v * 4 / 5) * 5); }
    public bool EdgeChanged => edge != FirstEdge;

    // ---- Its colours ----

    public IReadOnlyList<string> Likes { get; } = [Tr("As in the picture"), .. ColourModel.All.Select(m => m.Name)];
    private int like;
    public int LikeIndex { get => like; set { if (value >= 0 && value != like) { like = value; Changed(); } } }

    public string BrightnessText { get => brightness.ToString(Inv); set => Number(value, -60, 60, v => brightness = (int)MathF.Round(v)); }
    public double BrightnessSlider { get => (brightness + 60) / 1.2; set => Slide(value, BrightnessSlider, v => brightness = Percent(v)); }
    public bool BrightnessChanged => brightness != 0;
    public string ContrastText { get => contrast.ToString(Inv); set => Number(value, -60, 60, v => contrast = (int)MathF.Round(v)); }
    public double ContrastSlider { get => (contrast + 60) / 1.2; set => Slide(value, ContrastSlider, v => contrast = Percent(v)); }
    public bool ContrastChanged => contrast != 0;
    public string SaturationText { get => saturation.ToString(Inv); set => Number(value, -60, 60, v => saturation = (int)MathF.Round(v)); }
    public double SaturationSlider { get => (saturation + 60) / 1.2; set => Slide(value, SaturationSlider, v => saturation = Percent(v)); }
    public bool SaturationChanged => saturation != 0;
    private static int Percent(double slider) => (int)Math.Round(slider * 1.2 - 60);

    private float landNow;
    public string LandText => landNow <= 0 ? "" : string.Create(Inv, $"{landNow:0}") + (landNow > 92 ? Tr(", too bright for Arma") : landNow < 50 ? Tr(", very dark") : "");
    public bool IsLandOff => landNow is > 92 or (> 0 and < 50);
    public bool HasLand => landNow > 0;

    // ---- From the ground ----

    public ObservableCollection<GroundColourRow> Surfaces { get; } = [];
    public string SurfacesText => Surfaces.Count(s => s.IsChanged) is > 0 and var n ? Tr($"of the surfaces, {n} changed") : Tr("of the surfaces");
    public bool SurfacesChanged => Surfaces.Any(s => s.IsChanged);

    public string VariationText { get => Text(ground.Variation); set => Number(value, 0, 100, v => ground.Variation = v); }
    public double VariationSlider { get => ground.Variation; set => Slide(value, VariationSlider, v => ground.Variation = MathF.Round((float)v)); }
    public bool VariationChanged => ground.Variation != SatelliteSettings.First.Variation;
    public string LightText { get => Text(ground.Light); set => Number(value, 0, 100, v => ground.Light = v); }
    public double LightSlider { get => ground.Light; set => Slide(value, LightSlider, v => ground.Light = MathF.Round((float)v)); }
    public bool LightChanged => ground.Light != SatelliteSettings.First.Light;
    public bool Roads { get => ground.Roads; set { if (value != ground.Roads) { ground.Roads = value; Changed(); } } }
    public bool RoadsChanged => ground.Roads != SatelliteSettings.First.Roads;

    public string ShallowText { get => ground.Shallow; set { if (SatelliteSettings.Read(value) is { } c) ground.Shallow = SatelliteSettings.Text(c); Changed(); } }
    public string DeepText { get => ground.Deep; set { if (SatelliteSettings.Read(value) is { } c) ground.Deep = SatelliteSettings.Text(c); Changed(); } }
    public Color ShallowPick { get => ColorOf(SatelliteSettings.Read(ground.Shallow) ?? default); set { if (value != ShallowPick) ShallowText = TextOf(value); } }
    public Color DeepPick { get => ColorOf(SatelliteSettings.Read(ground.Deep) ?? default); set { if (value != DeepPick) DeepText = TextOf(value); } }
    public bool ShallowChanged => ground.Shallow != SatelliteSettings.First.Shallow;
    public bool DeepChanged => ground.Deep != SatelliteSettings.First.Deep;
    public string DeepFromText { get => Text(ground.DeepFrom); set => Number(value, 0.5f, 500, v => ground.DeepFrom = v); }
    public double DeepFromSlider { get => (ground.DeepFrom - 2) / 0.58; set => Slide(value, DeepFromSlider, v => ground.DeepFrom = MathF.Round((float)(2 + v * 0.58))); }
    public bool DeepFromChanged => ground.DeepFrom != SatelliteSettings.First.DeepFrom;

    internal static Color ColorOf(Vector3 c) => Color.FromRgb((byte)Math.Round(c.X), (byte)Math.Round(c.Y), (byte)Math.Round(c.Z));
    internal static string TextOf(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---- Changing values ----

    private static string Text(float v) => v.ToString("0.##", Inv);

    private void Number(string text, float least, float most, Action<float> set)
    {
        if (InspectorViewModel.TryParse(text, out double v)) set(Math.Clamp((float)v, least, most));
        Changed(); // not a number: the field shows the value in force
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (Math.Abs(value - was) <= 0.3) return;
        set(value);
        Changed();
    }

    [RelayCommand]
    private void Reset(string what)
    {
        var first = SatelliteSettings.First;
        switch (what)
        {
            case "edge": edge = FirstEdge; break;
            case "brightness": brightness = 0; break;
            case "contrast": contrast = 0; break;
            case "saturation": saturation = 0; break;
            case "variation": ground.Variation = first.Variation; break;
            case "light": ground.Light = first.Light; break;
            case "roads": ground.Roads = first.Roads; break;
            case "shallow": ground.Shallow = first.Shallow; break;
            case "deep": ground.Deep = first.Deep; break;
            case "deepfrom": ground.DeepFrom = first.DeepFrom; break;
            case "surfaces": foreach (var s in Surfaces.Where(s => s.IsChanged).ToList()) s.ResetCommand.Execute(null); break;
        }
        Changed();
    }

    private void Changed()
    {
        OnPropertyChanged(string.Empty);
        UseCommand.NotifyCanExecuteChanged();
        Redraw();
    }

    // ---- The preview ----

    [ObservableProperty] private Bitmap? before;
    [ObservableProperty] private Bitmap? after;

    /// <summary>Where the line between the two pictures is, 0 to 1.</summary>
    [ObservableProperty] private double split = 0.5;

    private SatelliteSource? Source => FromGround
        ? new GroundSource(Surfaces.Select(s => s.Colour).ToArray(), ground.Variation / 100, ground.Light / 100, ground.Roads,
            SatelliteSettings.Read(ground.Shallow) ?? default, SatelliteSettings.Read(ground.Deep) ?? default, ground.DeepFrom)
        : picture is null ? null : new FileSource(picture, Used, like == 0 ? null : ColourModel.All[like - 1], brightness / 100f, contrast / 100f, saturation / 100f);

    /// <summary>One picture at a time; what changed meanwhile is in the next.</summary>
    private void Redraw()
    {
        OnPropertyChanged(nameof(SurfacesText));
        OnPropertyChanged(nameof(SurfacesChanged));
        stale = true;
        if (drawing.IsCompleted && !closed) drawing = DrawAsync();
    }

    private async Task DrawAsync()
    {
        try
        {
            var d = await draft!;
            if (Before is null && !closed) Before = Picture(d.Now!);
            while (stale && !closed)
            {
                stale = false;
                var source = Source;
                var pixels = source is null ? d.Now! : await Task.Run(() => d.Render(source));
                if (closed) return;
                var old = After;
                After = Picture(pixels);
                if (old is not null) Avalonia.Threading.Dispatcher.UIThread.Post(old.Dispose, Avalonia.Threading.DispatcherPriority.Background);
                landNow = source is FileSource ? d.LandNow : 0;
                foreach (var name in new[] { nameof(LandText), nameof(IsLandOff), nameof(HasLand) }) OnPropertyChanged(name);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            session.Error(Tr("The preview of the satellite picture could not be drawn: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
        }
    }

    private static Bitmap Picture(byte[] rgba)
    {
        var pin = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try { return new(PixelFormat.Rgba8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(PreviewPixels, PreviewPixels), new Avalonia.Vector(96, 96), PreviewPixels * 4); }
        finally { pin.Free(); }
    }

    // ---- The end ----

    private bool IsBeside => IsFromFile && picture is not null && !Used.Meets(size);
    public bool HasProblem => IsBeside;
    public string Note => IsBeside ? Tr("The picture lies beside the terrain.")
        : Tr($"{mask.Tiles.Count * mask.Tiles.Count:N0} tiles, written when you pack or export. Ctrl+Z takes it back.");

    private bool CanUse => Source is not null && !IsBeside;

    [RelayCommand(CanExecute = nameof(CanUse))]
    private void Use()
    {
        Result = Source;
        Done?.Invoke();
    }

    [RelayCommand] private void Cancel() => Done?.Invoke();

    public void Dispose()
    {
        closed = true;
        stop.Cancel();
    }
}
