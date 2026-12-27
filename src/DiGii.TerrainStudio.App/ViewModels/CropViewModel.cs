using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

public enum CropPicture { Satellite, Height, Slope }

/// <summary>What the crop window asks for, and where the new terrain is saved.</summary>
public sealed record CropRequest(CropSettings Settings, string ProjectFile);

/// <summary>A button with a size or a height grid.</summary>
public sealed partial class CropChoice(string label, double value, string? hint = null) : ObservableObject
{
    public string Label { get; } = label;
    public double Value { get; } = value;
    public string? Hint { get; } = hint;
    [ObservableProperty] private bool isOn;
}

/// <summary>
/// Cuts a smaller terrain out of the open one, or lays new ground around it. The frame on the map is the new terrain;
/// it is moved and resized with the mouse, and everything beside it follows.
/// </summary>
public sealed partial class CropViewModel : ObservableObject, IDisposable
{
    private const int Pixels = 1024;
    private const double Least = 640, Most = 61_440, SliderLeast = 1280;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly EditorSession session;
    private readonly byte[]?[] pictures = new byte[]?[3];
    private double wanted; // the size asked for; the frame has the nearest one that is possible
    private int finer;
    private string autoName = "", autoAddon = "";
    private bool closed;

    public CropViewModel(EditorSession session)
    {
        this.session = session;
        World = session.Terrain!.World.Snapshot();
        Satellite = session.Terrain.Satellite;
        picture = Satellite is null ? CropPicture.Height : CropPicture.Satellite;
        double own = World.SizeMeters;
        Sizes = [.. new[] { 5120, 7680, 10240, 12800, 20480, own }.Distinct().Where(s => s is >= Least and <= Most).Order()
            .Select(s => new CropChoice((s / 1000).ToString("0.###", Inv), s, s == own ? Tr("Kilometres. As large as it is now") : Tr("Kilometres")))];
        SetSize(Math.Max(Least, own / 2), null);
        Drawing = DrawAsync();
    }

    /// <summary>The open terrain as it is now; only read.</summary>
    public TerrainWorld World { get; }
    private SatelliteTextures? Satellite { get; }

    public event Action? Done;

    /// <summary>The frame or what is shown has changed: the map draws itself again.</summary>
    public event Action? Changed;

    /// <summary>What to make; null when the window was closed without.</summary>
    public CropRequest? Result { get; private set; }

    /// <summary>The picture under way, for tests.</summary>
    internal Task Drawing { get; private set; }

    // ---- The frame ----

    public Mapframe Frame { get; private set; } = new();
    public double West { get; private set; }
    public double South { get; private set; }
    public double Size => Frame.SizeMeters;

    public IReadOnlyList<CropChoice> Sizes { get; }
    public IReadOnlyList<CropChoice> Grids { get; private set; } = [];

    /// <summary>Another size. The frame stays where its middle is, inside the terrain if it fits and around its middle if not.</summary>
    private void SetSize(double size, (double X, double Z)? middle)
    {
        var (x, z) = middle ?? (World.SizeMeters / 2.0, World.SizeMeters / 2.0);
        wanted = Math.Clamp(size, Least, Most);
        Frame = TerrainCrop.FrameFor(World, wanted, finer);
        (West, South) = (Place(x), Place(z));
        Refresh();

        double Place(double at) => TerrainCrop.Snap(World, Size > World.SizeMeters ? (World.SizeMeters - Size) / 2 : Math.Clamp(at - Size / 2, 0, World.SizeMeters - Size));
    }

    private (double, double) Middle => (West + Size / 2, South + Size / 2);

    /// <summary>Moves the frame; it always holds a piece of the old terrain.</summary>
    public void MoveTo(double west, double south)
    {
        double Limit(double v) => TerrainCrop.Snap(World, Math.Clamp(v, -Size * 0.9, World.SizeMeters - Size * 0.1));
        (double w, double s) = (Limit(west), Limit(south));
        if (w == West && s == South) return;
        (West, South) = (w, s);
        Refresh();
    }

    /// <summary>Pulls a corner to a place while the opposite one stays.</summary>
    public void PullCorner(bool east, bool north, double x, double z)
    {
        double fixedX = east ? West : West + Size, fixedZ = north ? South : South + Size;
        double size = Math.Clamp(Math.Max(east ? x - fixedX : fixedX - x, north ? z - fixedZ : fixedZ - z), Least, Most);
        var frame = TerrainCrop.FrameFor(World, size, finer);
        if (frame == Frame) return;
        (wanted, Frame) = (size, frame);
        (West, South) = (TerrainCrop.Snap(World, east ? fixedX : fixedX - Size), TerrainCrop.Snap(World, north ? fixedZ : fixedZ - Size));
        Refresh();
    }

    [RelayCommand] private void TakeSize(CropChoice size) => SetSize(size.Value, Middle);

    [RelayCommand]
    private void TakeGrid(CropChoice grid)
    {
        finer = (int)grid.Value;
        var middle = Middle;
        Frame = TerrainCrop.FrameFor(World, wanted, finer);
        // The size may differ by a few metres: the frame grows or shrinks around its middle, but not off a terrain it fits exactly.
        if (Math.Abs(Size - World.SizeMeters) < 0.01 && Math.Abs(West) < Frame.CellSize && Math.Abs(South) < Frame.CellSize) (West, South) = (0, 0);
        else (West, South) = (TerrainCrop.Snap(World, middle.Item1 - Size / 2), TerrainCrop.Snap(World, middle.Item2 - Size / 2));
        Refresh();
    }

    [RelayCommand] private void ToMiddle() => MoveTo((World.SizeMeters - Size) / 2, (World.SizeMeters - Size) / 2);

    /// <summary>Puts the frame around all land; not offered where there is no sea to leave out.</summary>
    [RelayCommand(CanExecute = nameof(HasSeaAround))]
    private void AroundLand()
    {
        if (land is not { } l) return;
        SetSize(l.Size, (l.West + l.Size / 2, l.South + l.Size / 2));
    }

    private (double West, double South, double Size)? land;
    private bool landKnown;
    private bool HasSeaAround
    {
        get
        {
            if (!landKnown) (land, landKnown) = (TerrainCrop.AroundLand(World), true);
            return land is not null;
        }
    }

    public string SizeText { get => Text(Size); set => Typed(value, v => SetSize(v, Middle)); }
    public string WestText { get => Text(West); set => Typed(value, v => MoveTo(v, South)); }
    public string SouthText { get => Text(South); set => Typed(value, v => MoveTo(West, v)); }

    private double SliderMost => Math.Max(20_480, World.SizeMeters * 2);
    public double SizeSlider
    {
        get => 100 * Math.Clamp((Size - SliderLeast) / (SliderMost - SliderLeast), 0, 1);
        set
        {
            if (Math.Abs(value - SizeSlider) <= 0.3) return;
            SetSize(Math.Round((SliderLeast + (SliderMost - SliderLeast) * value / 100) / 128) * 128, Middle);
        }
    }

    private static string Text(double v) => v.ToString("0.###", Inv);

    private void Typed(string text, Action<double> set)
    {
        if (InspectorViewModel.TryParse(text, out double v) && double.IsFinite(v)) set(v);
        OnPropertyChanged(string.Empty); // a refused or rounded value shows as it is in force
    }

    // ---- New ground around it ----

    public bool IsBeyond => Settings.ReachesBeyond(World);
    public static IReadOnlyList<string> Grounds { get; } = [Tr("Sea"), Tr("Like the edge")];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSea))] private int groundIndex;
    partial void OnGroundIndexChanged(int value) { if (value >= 0) Refresh(); }
    public bool IsSea => GroundIndex != (int)NewGround.LikeEdge;

    private double depth = 60, blend = 200;
    public string DepthText { get => Text(depth); set => Typed(value, v => depth = Math.Clamp(v, 1, 1000)); }
    public double DepthSlider { get => Math.Clamp((depth - 5) / 195 * 100, 0, 100); set { if (Math.Abs(value - DepthSlider) > 0.3) { depth = Math.Round((5 + value / 100 * 195) / 5) * 5; OnPropertyChanged(string.Empty); } } }
    public string BlendText { get => Text(blend); set => Typed(value, v => blend = Math.Clamp(v, 10, 5000)); }
    public double BlendSlider { get => Math.Clamp((blend - 20) / 980 * 100, 0, 100); set { if (Math.Abs(value - BlendSlider) > 0.3) { blend = Math.Round((20 + value / 100 * 980) / 20) * 20; OnPropertyChanged(string.Empty); } } }

    // ---- What comes along ----

    private CropCounts counts = new(0, 0, 0, 0, 0, 0, []);
    private int allObjects = -1;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(LayersText))] private bool objects = true;
    [ObservableProperty] private bool roads = true;
    [ObservableProperty] private bool places = true;

    public string HeightsText => TerrainCrop.KeepsPoints(World, Settings) ? Tr("point for point") : Tr("fitted to the new grid");
    public string HeightsHint => TerrainCrop.KeepsPoints(World, Settings) ? Tr("Every height is taken over exactly") : Tr("The points lie elsewhere or closer together: small shapes can change a little");
    public string GroundText => Satellite is null ? Tr("surfaces") : Tr("surfaces and satellite picture");
    public string ObjectsText => Tr($"{counts.Objects:#,0} of {allObjects:#,0}");
    public string RoadsText => string.Create(Inv, $"{counts.RoadMetres / 1000:0.0} km") + (counts.CutRoads > 0 ? Tr($", {counts.CutRoads} cut at the edge") : "");
    public string PlacesText => Tr($"{counts.Places} of {World.Places.Count}");
    public string LayersText => Objects ? Tr("folders, zones, lines, templates") : Tr("folders, templates");
    public string LandText => counts.Land <= 0 ? Tr("none") : Tr($"{counts.Land / 1e6:0.0} km², up to {counts.Highest:0} m");
    public string TilesText => Frame.Tiles is { IsValid: true } t ? Tr($"{Size:#,0.##} m, {t.Count} × {t.Count} tiles") : string.Create(Inv, $"{Size:#,0.##} m");
    public string Note => Tr($"Makes a new terrain and opens it. {World.Name} stays as it is.");

    // ---- The new terrain ----

    [ObservableProperty] private string name = "";
    [ObservableProperty] private string addonPath = "";
    partial void OnNameChanged(string value)
    {
        FollowAddon();
        Check();
    }
    partial void OnAddonPathChanged(string value) => Check();

    private string ProjectFileOf => session.DefaultProjectFile(Name.Trim());
    public string NameHint => Tr($"The world's name in the game. Saved as {ProjectFileOf}");

    /// <summary>Follows the size until a name is typed.</summary>
    private void FollowName()
    {
        var made = World.Name + (Size < World.SizeMeters - 0.01 ? "_crop" : Size > World.SizeMeters + 0.01 ? "_large" : "_new");
        bool follows = Name == autoName;
        autoName = made;
        if (follows) Name = made;
    }

    private void FollowAddon()
    {
        var made = World.AddonPath is { Length: > 0 } old && Path.GetDirectoryName(old.Trim('\\')) is { Length: > 0 } above
            ? Path.Combine(above, Name.Trim()) : Path.Combine(session.Settings.AddonPrefix, Name.Trim().ToLowerInvariant());
        bool follows = AddonPath == autoAddon;
        autoAddon = made;
        if (follows) AddonPath = made;
    }

    [ObservableProperty] private string message = "";
    [ObservableProperty] private bool isRefused;
    [ObservableProperty, NotifyCanExecuteChangedFor(nameof(MakeCommand))] private bool canMake;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]*$")] private static partial Regex NamePattern();

    private void Check()
    {
        var drive = session.Terrain?.Drive;
        var addon = (AddonPath ?? "").Trim();
        string? error = null;
        var warnings = new List<string>();
        if (!NamePattern().IsMatch((Name ?? "").Trim())) error = Tr("The name must start with a letter and hold only letters, digits and _.");
        else if (addon.Length == 0 || Path.IsPathRooted(addon) || addon.Contains("..") || addon.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || addon.Contains(':'))
            error = Tr(@"The addon folder must be relative to the project drive, e.g. z\yourtag\addons\yourmap.");
        else if (Same(addon, World.AddonPath)) error = Tr($"That is the addon folder of {World.Name}. The new terrain needs its own.");
        else if (session.ProjectPath is { } open && string.Equals(Path.GetFullPath(open), Path.GetFullPath(ProjectFileOf), StringComparison.OrdinalIgnoreCase))
            error = Tr("The open terrain is saved under this name. Choose another one.");
        else if (Frame.Check().FirstOrDefault(p => p.IsError) is { IsError: true } p) error = p.Message;
        else
        {
            if (File.Exists(ProjectFileOf)) warnings.Add(Tr("A project with this name exists and will be replaced."));
            if (drive is not null && Directory.Exists(drive.Resolve(addon))) warnings.Add(Tr("The addon folder exists already."));
            if (counts.NearEdge.Count > 0) warnings.Add(Tr("The edge is close to ") + Listed(counts.NearEdge) + ".");
        }
        IsRefused = error is not null;
        Message = error ?? string.Join("  ", warnings);
        CanMake = error is null;
        OnPropertyChanged(nameof(NameHint));
    }

    private static bool Same(string a, string? b) => string.Equals(a.Replace('/', '\\').Trim('\\'), b?.Trim('\\'), StringComparison.OrdinalIgnoreCase);

    private static string Listed(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0],
        <= 3 => string.Join(", ", names.Take(names.Count - 1)) + Tr(" and ") + names[^1],
        _ => string.Join(", ", names.Take(3)) + Tr($" and {names.Count - 3} more"),
    };

    // ---- All of it ----

    public CropSettings Settings => new((Name ?? "").Trim(), (AddonPath ?? "").Trim().Replace('/', '\\').Trim('\\'), Frame, West, South)
    {
        Ground = GroundIndex == 1 ? NewGround.LikeEdge : NewGround.Sea, Depth = (float)depth, Blend = (float)blend, Objects = Objects, Roads = Roads, Places = Places,
    };

    private void Refresh()
    {
        if (allObjects < 0) allObjects = World.Objects.Count(o => !o.Deleted);
        counts = TerrainCrop.Count(World, West, South, Size);
        foreach (var s in Sizes) s.IsOn = Math.Abs(s.Value - Size) < 0.01;
        var labels = new[] { -1, 0, 1 }.Select(f => (Finer: f, Frame: TerrainCrop.FrameFor(World, wanted, f)))
            .DistinctBy(f => f.Frame.GridSize).Select(f => (f.Finer, Label: string.Create(Inv, $"{f.Frame.GridSize} × {f.Frame.CellSize:0.###} m"), On: f.Frame.GridSize == Frame.GridSize)).ToArray();
        if (!labels.Select(l => l.Label).SequenceEqual(Grids.Select(g => g.Label)))
            Grids = [.. labels.Select(l => new CropChoice(l.Label, l.Finer, Tr("Heights along each side × metres between them")))];
        for (int i = 0; i < Grids.Count; i++) Grids[i].IsOn = labels[i].On;
        FollowName();
        Check();
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
    }

    // ---- The map ----

    private CropPicture picture;
    public bool HasSatellite => Satellite is not null;
    public bool ShowsSatellite => picture == CropPicture.Satellite;
    public bool ShowsHeight => picture == CropPicture.Height;
    public bool ShowsSlope => picture == CropPicture.Slope;
    public Bitmap? Map { get; private set; }

    /// <summary>The colour of new sea in this picture.</summary>
    public Color SeaColour { get; private set; } = Color.FromRgb(0x12, 0x30, 0x3F);

    [RelayCommand]
    private void Show(CropPicture value)
    {
        if (value == picture) return;
        picture = value;
        foreach (var n in new[] { nameof(ShowsSatellite), nameof(ShowsHeight), nameof(ShowsSlope) }) OnPropertyChanged(n);
        Drawing = DrawAsync();
    }

    private async Task DrawAsync()
    {
        var asked = picture;
        try
        {
            var px = pictures[(int)asked] ??= await Task.Run(() => asked switch
            {
                CropPicture.Satellite => Turned(SatellitePicture.Render(Satellite!, World.SizeMeters, Pixels)),
                CropPicture.Height => TerrainThumbnail.Render(World.Heights, Pixels),
                _ => GeneratedPicture.Slope(World.Heights, Pixels),
            });
            if (closed || asked != picture) return;
            var old = Map;
            // In the satellite picture the new sea will look as the sea at the edge does; the other pictures have a colour of their own for it.
            var beside = asked == CropPicture.Satellite && IsSeaAtEdge() ? SatellitePicture.Edge(px, Pixels) : ((byte B, byte G, byte R)?)null;
            SeaColour = beside is { } c ? Color.FromRgb(c.R, c.G, c.B) : asked == CropPicture.Slope ? Color.FromRgb(38, 72, 96) : Color.FromRgb(0x24, 0x4C, 0x66);
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try { Map = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(Pixels, Pixels), new Vector(96, 96), Pixels * 4); }
            finally { pin.Free(); }
            OnPropertyChanged(nameof(Map));
            Changed?.Invoke();
            old?.Dispose();
        }
        catch (Exception e) when (!closed)
        {
            session.Error(Tr("The map could not be drawn: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
        }
    }

    private bool IsSeaAtEdge()
    {
        var h = World.Heights;
        int last = h.SamplesX - 1, wet = 0;
        for (int i = 0; i <= last; i++) wet += (h[i, 0] < 0 ? 1 : 0) + (h[i, last] < 0 ? 1 : 0) + (h[0, i] < 0 ? 1 : 0) + (h[last, i] < 0 ? 1 : 0);
        return wet > 3 * last;
    }

    internal static byte[] Turned(byte[] rgba)
    {
        for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
        return rgba;
    }

    // ---- The end ----

    [RelayCommand(CanExecute = nameof(CanMake))]
    private void Make()
    {
        Check();
        if (!CanMake) return;
        Result = new(Settings, ProjectFileOf);
        Done?.Invoke();
    }

    [RelayCommand] private void Cancel() => Done?.Invoke();

    public void Dispose() => closed = true;
}
