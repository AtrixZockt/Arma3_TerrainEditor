using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.ViewModels;

public enum HeightSourceKind { Flat, File, Wrp, Generated }

/// <summary>
/// A size button of the form. Sizes of Arma's own maps take that map's grid and texture layer, as read
/// from its WRP; the others follow GameRealisticMap's rule.
/// </summary>
public sealed partial class SizePreset(string label, double meters, string hint, int grid = 0, int landRange = 0) : ObservableObject
{
    public string Label { get; } = label;
    public double Meters { get; } = meters;
    public string Hint { get; } = hint;

    /// <summary>The mapframe this button sets (satellite and tiles by the usual rule).</summary>
    public Mapframe Frame
    {
        get
        {
            var m = Mapframe.Suggest(Meters);
            return grid == 0 ? m : m with { GridSize = grid, CellSize = Meters / grid, LandRange = landRange };
        }
    }

    [ObservableProperty] private bool isActive;

    /// <summary>The common sizes, for a form of its own.</summary>
    public static IReadOnlyList<SizePreset> All() =>
    [
        new("5.12", 5120, Tr("1024 × 5 m, texture layer 40 m")),
        new("8.192", 8192, Tr("As Stratis and VR: 2048 × 4 m, texture layer 32 m"), 2048, 256),
        new("10.24", 10240, Tr("2048 × 5 m, texture layer 40 m (as Meravos)")),
        new("12.8", 12800, Tr("As Livonia: 2048 × 6.25 m, texture layer 50 m (Malden: 1024 × 12.5 m, 25 m)"), 2048, 256),
        new("15.36", 15360, Tr("As Tanoa: 4096 × 3.75 m, texture layer 30 m"), 4096, 512),
        new("20.48", 20480, Tr("4096 × 5 m, texture layer 40 m")),
        new("30.72", 30720, Tr("As Altis: 4096 × 7.5 m, texture layer 30 m"), 4096, 1024),
    ];
}

/// <summary>A choice of texture layer: cells per side and the cell size that gives.</summary>
public sealed record LandRangeOption(int Cells, string Label);

/// <summary>A line under the form: an error (stops Create) or a warning.</summary>
public sealed record FormProblem(bool IsError, string Message)
{
    public bool IsWarning => !IsError;
}

/// <summary>
/// The new-terrain form of the start screen: a mapframe as Terrain Builder has it, with the tile
/// layout worked out and every impossible combination explained, then where the heights come from.
/// </summary>
public sealed partial class NewTerrainViewModel : ObservableObject
{
    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]*$");
    private readonly EditorSession session;
    private readonly IFileDialogs? dialogs;
    private bool updating;
    private string autoAddon = "", autoProject = "";
    private HeightRaster? raster;
    private int readVersion;

    public NewTerrainViewModel(EditorSession session, IFileDialogs? dialogs)
    {
        this.session = session;
        this.dialogs = dialogs;
        Presets = SizePreset.All();
        ApplyFrame(Mapframe.Suggest(10240));
        UpdateAutoPaths();
        PropertyChanged += OnAnyChanged;
        Recompute();
    }

    public IReadOnlyList<SizePreset> Presets { get; }
    public IReadOnlyList<int> GridSizes { get; } = Mapframe.GridSizes;
    public IReadOnlyList<int> TileSizes { get; } = Mapframe.TileSizes;
    public ObservableCollection<LandRangeOption> LandRanges { get; } = new();
    public ObservableCollection<FormProblem> Problems { get; } = new();

    [ObservableProperty] private string name = "NewTerrain";
    [ObservableProperty] private string addonPath = "";
    [ObservableProperty] private string projectFile = "";

    /// <summary>Any size in metres; Arma needs grid × cell, so the nearest such size is used.</summary>
    [ObservableProperty] private double terrainSize;
    [ObservableProperty] private string sizeNote = "";
    [ObservableProperty] private int gridSize;
    [ObservableProperty] private double cellSize;
    [ObservableProperty] private LandRangeOption? landRange;
    [ObservableProperty] private double satelliteResolution;
    [ObservableProperty] private int tileSize;
    [ObservableProperty] private double easting = 200_000;
    [ObservableProperty] private double northing;

    [ObservableProperty] private HeightSourceKind source = HeightSourceKind.Flat;
    [ObservableProperty] private double flatHeight = 10;
    [ObservableProperty] private string? heightFile;
    [ObservableProperty] private string heightFileInfo = "";
    [ObservableProperty] private bool isReading;
    [ObservableProperty] private double lowest;
    [ObservableProperty] private double highest = 500;

    [ObservableProperty] private string imageText = "";
    [ObservableProperty] private string tilesText = "";
    [ObservableProperty] private string folderText = "";
    [ObservableProperty] private bool canCreate;
    [ObservableProperty] private bool allFine;

    public bool IsFlat { get => Source == HeightSourceKind.Flat; set { if (value) Source = HeightSourceKind.Flat; } }
    public bool IsFile { get => Source == HeightSourceKind.File; set { if (value) Source = HeightSourceKind.File; } }
    public bool IsWrp { get => Source == HeightSourceKind.Wrp; set { if (value) Source = HeightSourceKind.Wrp; } }

    public static IReadOnlyList<string> Sources { get; } = [Tr("Flat ground"), Tr("Heightmap file"), Tr("Another WRP"), Tr("Generated terrain")];
    public int SourceIndex { get => (int)Source; set
        {
            if (value < 0) return;
            Source = (HeightSourceKind)value;
            if (IsGenerated && generated is null) GenerateCommand.Execute(null); // nothing to show before
        }
    }
    public bool HasFileSource => Source is HeightSourceKind.File or HeightSourceKind.Wrp;
    public bool IsGenerated => Source == HeightSourceKind.Generated;
    public string HeightFileName => HeightFile is null ? "" : Path.GetFileName(HeightFile);
    public bool HasFileInfo => HasFileSource && HeightFileInfo.Length > 0;
    partial void OnHeightFileInfoChanged(string value) => OnPropertyChanged(nameof(HasFileInfo));
    partial void OnHeightFileChanged(string? value) => OnPropertyChanged(nameof(HeightFileName));

    // ---- The number fields as text, read and written the same way whatever the language of Windows ----

    public string SizeInput { get => Text(TerrainSize); set => Number(value, v => TerrainSize = v); }
    public string CellInput { get => Text(CellSize); set => Number(value, v => CellSize = v); }
    public string ResolutionInput { get => Text(SatelliteResolution); set => Number(value, v => SatelliteResolution = v); }
    public string EastingInput { get => Text(Easting); set => Number(value, v => Easting = v); }
    public string NorthingInput { get => Text(Northing); set => Number(value, v => Northing = v); }
    public string FlatInput { get => Text(FlatHeight); set => Number(value, v => FlatHeight = v); }
    public string LowestInput { get => Text(Lowest); set => Number(value, v => Lowest = v); }
    public string HighestInput { get => Text(Highest); set => Number(value, v => Highest = v); }
    public string PositionNote => Tr($"{Text(Easting)} east, {Text(Northing)} north");

    private static string Text(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private void Number(string text, Action<double> set)
    {
        if (InspectorViewModel.TryParse(text, out double v)) set(v);
        RaiseInputs(); // a refused or rounded value shows as it is in force
    }

    private void RaiseInputs()
    {
        foreach (var name in new[] { nameof(SizeInput), nameof(CellInput), nameof(ResolutionInput), nameof(EastingInput), nameof(NorthingInput),
                     nameof(FlatInput), nameof(LowestInput), nameof(HighestInput), nameof(PositionNote) })
            OnPropertyChanged(name);
    }

    // ---- Generated heights ----

    private GeneratorResult? generated;
    private (GeneratorSettings, double, GeneratedTerrain)? generatedPreview;
    private CancellationTokenSource? generating;
    public string GeneratedText => generated?.Text ?? Tr("none yet");

    /// <summary>What is said beside the buttons while the terrain is made.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsMaking), nameof(IsFine), nameof(ShowProblems))] private string? making;
    public bool IsMaking => Making is not null;
    public bool IsFine => AllFine && !IsMaking;
    public bool ShowProblems => !IsMaking;
    partial void OnAllFineChanged(bool value) => OnPropertyChanged(nameof(IsFine));

    [RelayCommand]
    private async Task Generate()
    {
        if (dialogs is null) return;
        using var form = new GeneratorViewModel(session, Frame, fixedSize: false, generated);
        await dialogs.GenerateAsync(form);
        if (form.Result is { } r) UseGenerated(r);
    }

    /// <summary>Takes a generated terrain and its size.</summary>
    internal void UseGenerated(GeneratorResult r)
    {
        generated = r;
        if (r.Preview is { } p) generatedPreview = (r.Settings, r.Frame.SizeMeters, p);
        Source = HeightSourceKind.Generated;
        if (r.Frame != Frame)
        {
            ApplyFrame(r.Frame);
            if (Frame.Check().Any(c => c.IsError)) RebuildLandRanges();
        }
        OnPropertyChanged(nameof(GeneratedText));
        Recompute();
    }

    // ---- The map beside the form ----

    [ObservableProperty] private Bitmap? preview;
    [ObservableProperty] private double mapMeters = 1;
    [ObservableProperty] private double tileMeters;
    [ObservableProperty] private double tileStepMeters;
    private int previewVersion;
    private (object?, double, double, double, double, double) previewed = (null, -1, 0, 0, 0, 0);

    /// <summary>Draws the heights again when something changed that shows; on another thread, the newest wins.</summary>
    private async void UpdatePreview()
    {
        var frame = Frame;
        if (frame.SizeMeters is not (> 0 and < 1e6)) return;
        var heights = HasFileSource ? raster : null;
        var gen = IsGenerated ? generated?.Settings : null;
        var key = ((object?)heights ?? gen, frame.SizeMeters, FlatHeight, Lowest, Highest, Easting + Northing);
        if (key == previewed) return;
        previewed = key;
        int version = ++previewVersion;
        const int pixels = 472;
        var options = new HeightFitOptions { Lowest = (float)Lowest, Highest = (float)Highest };
        float flat = (float)FlatHeight;
        generating?.Cancel();
        try
        {
            if (gen is not null)
            {
                if (generatedPreview is not { } known || known.Item1 != gen || known.Item2 != frame.SizeMeters)
                {
                    var stop = (generating = new()).Token;
                    var made = await Task.Run(() => TerrainGenerator.Make(gen, 512, (float)(frame.SizeMeters / 512), GeneratorDetail.Preview, cancel: stop), stop);
                    generatedPreview = (gen, frame.SizeMeters, made);
                }
                if (version != previewVersion) return;
            }
            var shown = generatedPreview?.Item3.Heights;
            var px = await Task.Run(() =>
            {
                if (gen is not null) return TerrainThumbnail.Render(shown!, pixels);
                var small = frame with { GridSize = 512, CellSize = frame.SizeMeters / 512 };
                return TerrainThumbnail.Render(heights is null ? HeightmapFitter.Flat(small, flat) : HeightmapFitter.Fit(heights, small, options).Heights, pixels);
            });
            if (version != previewVersion) return;
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try { Preview = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(pixels, pixels), new Vector(96, 96), pixels * 4); }
            finally { pin.Free(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is ArgumentException or InvalidDataException or OverflowException)
        {
            Preview = null; // the form says what is wrong with the file
        }
    }

    /// <summary>Images carry no units: the form asks for the height of black and white.</summary>
    public bool NeedsRange => HasFileSource && raster is { HasUnits: false };

    public Mapframe Frame => new()
    {
        GridSize = GridSize,
        CellSize = CellSize,
        LandRange = LandRange?.Cells ?? 0,
        SatelliteResolution = SatelliteResolution,
        TileSize = TileSize,
        Easting = Easting,
        Northing = Northing,
    };

    /// <summary>The heights read from the chosen file, for tests and the Create step.</summary>
    public HeightRaster? Raster => raster;

    partial void OnSourceChanged(HeightSourceKind value)
    {
        OnPropertyChanged(nameof(IsFlat));
        OnPropertyChanged(nameof(IsFile));
        OnPropertyChanged(nameof(IsWrp));
        OnPropertyChanged(nameof(IsGenerated));
        // A file chosen for the other kind does not count.
        bool fits = HeightFile is not null && HeightFile.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase) == (value == HeightSourceKind.Wrp);
        if (HasFileSource && !fits) { raster = null; HeightFile = null; HeightFileInfo = ""; }
        OnPropertyChanged(nameof(NeedsRange));
        OnPropertyChanged(nameof(SourceIndex));
        OnPropertyChanged(nameof(HasFileSource));
        OnPropertyChanged(nameof(HasFileInfo));
    }

    private void OnAnyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (updating) return;
        switch (e.PropertyName)
        {
            case nameof(Name):
                UpdateAutoPaths();
                Recompute();
                break;
            case nameof(TerrainSize):
                SetSize(TerrainSize);
                break;
            case nameof(GridSize):
                // A finer or coarser grid over the same ground: the cell follows exactly, the size stays.
                SetCell((TerrainSize > 0 ? TerrainSize : GridSize * CellSize) / GridSize, note: "");
                break;
            case nameof(CellSize):
                SetCell(CellSize, note: "");
                break;
            case nameof(AddonPath) or nameof(ProjectFile) or nameof(LandRange) or nameof(SatelliteResolution) or nameof(TileSize)
                or nameof(Easting) or nameof(Northing) or nameof(Source) or nameof(FlatHeight) or nameof(Lowest) or nameof(Highest) or nameof(IsReading):
                Recompute();
                break;
        }
    }

    /// <summary>Follows the name until the user types their own folder or file.</summary>
    private void UpdateAutoPaths()
    {
        var folderName = (Name ?? "").Trim().ToLowerInvariant();
        var addon = Path.Combine(session.Settings.AddonPrefix, folderName);
        if (AddonPath == autoAddon) AddonPath = addon;
        autoAddon = addon;
        var project = session.DefaultProjectFile(string.IsNullOrWhiteSpace(Name) ? "NewTerrain" : Name.Trim());
        if (ProjectFile == autoProject) ProjectFile = project;
        autoProject = project;
    }

    /// <summary>A typed size: grid and cell by GameRealisticMap's rule, and a note when the size had to move.</summary>
    private void SetSize(double meters)
    {
        if (meters <= 0 || double.IsNaN(meters)) return;
        var m = Mapframe.Suggest(meters) with { Easting = Easting, Northing = Northing };
        ApplyFrame(m);
        SizeNote = Math.Abs(m.SizeMeters - meters) < 0.01 ? ""
            : Tr($"{meters:#,0.##} m is not a grid × cell size; the nearest is {m.SizeMeters:#,0.###} m ({m.GridSize} × {m.CellSize:0.###} m).");
        Recompute();
    }

    private void SetCell(double cell, string note)
    {
        updating = true;
        CellSize = cell;
        TerrainSize = GridSize * cell;
        SizeNote = note;
        updating = false;
        RebuildLandRanges();
        Recompute();
    }

    private void ApplyFrame(Mapframe m)
    {
        updating = true;
        GridSize = m.GridSize;
        CellSize = m.CellSize;
        TerrainSize = m.SizeMeters;
        SizeNote = "";
        SatelliteResolution = m.SatelliteResolution;
        TileSize = m.TileSize;
        Easting = m.Easting;
        Northing = m.Northing;
        updating = false;
        RebuildLandRanges(m.LandRange);
    }

    /// <summary>
    /// Texture layer choices for the current size: powers of two up to the height grid. Without a
    /// given count the one that keeps a cell near 40 m is chosen again.
    /// </summary>
    private void RebuildLandRanges(int? cells = null)
    {
        double size = GridSize * CellSize;
        int wanted = cells ?? Mapframe.SuggestedLandRange(size, GridSize);
        updating = true;
        LandRanges.Clear();
        for (int c = 32; c <= Math.Max(32, GridSize); c *= 2)
            LandRanges.Add(new LandRangeOption(c, string.Create(CultureInfo.InvariantCulture, $"{size / c:0.###} m, {c} × {c}")));
        LandRange = LandRanges.FirstOrDefault(o => o.Cells == wanted) ?? LandRanges.Last();
        if (cells is null && Frame.Check().Any(p => p.IsError))
        {
            // The usual choice gives cells that are no whole number of pixels or tiles too small:
            // take the working choice nearest to 40 m cells, if there is one.
            var working = LandRanges.Where(o => !(Frame with { LandRange = o.Cells }).Check().Any(p => p.IsError))
                .OrderBy(o => Math.Abs(size / o.Cells - 40)).FirstOrDefault();
            if (working is not null) LandRange = working;
        }
        updating = false;
    }

    [RelayCommand]
    private void ApplyPreset(SizePreset preset)
    {
        ApplyFrame(preset.Frame with { Easting = Easting, Northing = Northing });
        Recompute();
    }

    [RelayCommand]
    private async Task BrowseHeightFile()
    {
        if (dialogs is null) return;
        var wrp = Source == HeightSourceKind.Wrp;
        var path = wrp
            ? await dialogs.OpenFileAsync(Tr("Heights from a WRP"), Tr("Arma world (*.wrp)"), ["*.wrp"])
            : await dialogs.OpenFileAsync("Heightmap", "Heightmaps", HeightmapReader.Extensions.Where(e => e != "*.wrp").ToArray());
        if (path is not null) await LoadHeightFileAsync(path);
    }

    [RelayCommand]
    private async Task BrowseProjectFile()
    {
        if (dialogs is null) return;
        var path = await dialogs.SaveFileAsync(Tr("Save the new terrain as"), ProjectFile, Tr("Terrain Studio project"), "*" + Formats.Project.ProjectFile.Extension);
        if (path is not null) ProjectFile = path;
    }

    /// <summary>Reads a heightmap and, when it says its own size, sets the mapframe to match it.</summary>
    public async Task LoadHeightFileAsync(string path)
    {
        Source = path.EndsWith(".wrp", StringComparison.OrdinalIgnoreCase) ? HeightSourceKind.Wrp : HeightSourceKind.File;
        int version = ++readVersion;
        HeightFile = path;
        raster = null;
        HeightFileInfo = Tr("Reading ") + Path.GetFileName(path) + " …";
        IsReading = true;
        try
        {
            var read = await Task.Run(() => HeightmapReader.Read(path));
            if (version != readVersion) return;
            raster = read;
            var info = read.Describe();
            if (read.SuggestMapframe() is { } m)
            {
                ApplyFrame(m);
                info += Tr("\nSize, grid and position are taken from the file.");
            }
            else if (!read.HasUnits)
            {
                updating = true;
                Lowest = 0;
                Highest = 500;
                updating = false;
            }
            HeightFileInfo = info;
        }
        catch (Exception e)
        {
            if (version != readVersion) return;
            HeightFileInfo = Tr("Could not read the file: ") + e.Message;
        }
        finally
        {
            if (version == readVersion) IsReading = false;
            OnPropertyChanged(nameof(NeedsRange));
            Recompute();
        }
    }

    private void Recompute()
    {
        var frame = Frame;
        var t = frame.Tiles;
        ImageText = t.IsValid ? Tr($"Satellite {frame.ImageSizePx:N0} px, overlap {t.OverlapPx} px") : Tr($"Satellite {frame.ImageSizePx:N0} px");
        TilesText = t.IsValid ? Tr($"{t.Count} × {t.Count} tiles, one marked") : Tr("No valid tile layout");
        MapMeters = frame.SizeMeters;
        TileMeters = t.IsValid ? t.TileSizePx * frame.SatelliteResolution : 0;
        TileStepMeters = t.IsValid ? t.StepPx * frame.SatelliteResolution : 0;
        RaiseInputs();
        UpdatePreview();
        var drive = session.Settings.EffectiveProjectDrive();
        FolderText = drive is null ? AddonPath + Tr("  (no project drive found)") : Path.Combine(drive, AddonPath ?? "");
        foreach (var p in Presets)
            p.IsActive = Math.Abs(p.Meters - frame.SizeMeters) < 0.01;

        var problems = frame.Check().Select(p => new FormProblem(p.IsError, p.Message)).ToList();
        if (string.IsNullOrWhiteSpace(Name) || !NamePattern.IsMatch(Name.Trim()))
            problems.Insert(0, new FormProblem(true, Tr("The name must start with a letter and hold only letters, digits and _ (it becomes the world's class name).")));
        if (string.IsNullOrWhiteSpace(AddonPath) || Path.IsPathRooted(AddonPath) || AddonPath.Contains("..") || AddonPath.StartsWith('\\'))
            problems.Add(new FormProblem(true, Tr(@"The terrain folder must be relative to the project drive, e.g. z\yourtag\addons\yourmap.")));
        if (string.IsNullOrWhiteSpace(ProjectFile) || !ProjectFile.EndsWith(Formats.Project.ProjectFile.Extension, StringComparison.OrdinalIgnoreCase))
            problems.Add(new FormProblem(true, Tr("The project file must end in .dtsproj.")));
        else
        {
            if (drive is not null && !string.IsNullOrWhiteSpace(AddonPath) &&
                Path.GetFullPath(ProjectFile).StartsWith(Path.GetFullPath(Path.Combine(drive, AddonPath)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                problems.Add(new FormProblem(false, Tr("The project file lies inside the terrain folder, so the packer would put it into the PBO.")));
            if (File.Exists(ProjectFile))
                problems.Add(new FormProblem(false, Tr("A project with this name exists there and will be replaced.")));
        }
        if (drive is null)
            problems.Add(new FormProblem(false, Tr("No project drive found (P:\\ or one opened before). Models and satellite need it later.")));
        if (IsGenerated && generated is null) problems.Add(new FormProblem(true, Tr("Generate a terrain to take the heights from.")));
        if (HasFileSource)
        {
            if (IsReading) problems.Add(new FormProblem(true, Tr("The heightmap is still being read.")));
            else if (raster is null) problems.Add(new FormProblem(true, Source == HeightSourceKind.Wrp ? Tr("Choose a WRP to take the heights from.") : Tr("Choose a heightmap file.")));
            else if (raster.SuggestMapframe() is { } own && Math.Abs(own.SizeMeters - frame.SizeMeters) > 0.5)
                problems.Add(new FormProblem(false, Tr($"The heights are stretched from {own.SizeMeters:#,0.##} m to {frame.SizeMeters:#,0.##} m.")));
            else if (NeedsRange && Highest <= Lowest) problems.Add(new FormProblem(true, Tr("The highest height must be above the lowest.")));
        }

        Problems.Clear();
        foreach (var p in problems) Problems.Add(p);
        AllFine = problems.Count == 0;
        CanCreate = !problems.Any(p => p.IsError) && !session.IsLoading;
        CreateCommand.NotifyCanExecuteChanged();
    }

    private bool CanRunCreate() => CanCreate;

    [RelayCommand(CanExecute = nameof(CanRunCreate))]
    private async Task Create()
    {
        Recompute();
        if (!CanCreate) return;
        var request = new NewTerrainRequest(
            Name.Trim(), AddonPath.Trim(), Path.GetFullPath(ProjectFile.Trim()), Frame,
            HasFileSource ? raster : null, (float)FlatHeight,
            new HeightFitOptions { Lowest = (float)Lowest, Highest = (float)Highest })
        {
            HeightSource = Source switch { HeightSourceKind.Flat => Tr("flat ground"), HeightSourceKind.Generated => EditorSession.SourceOf(generated!), _ => Path.GetFileName(HeightFile) },
            Generated = IsGenerated ? generated : null,
        };
        void Tell(object? sender, PropertyChangedEventArgs e) { if (e.PropertyName == nameof(EditorSession.LoadingText)) Making = session.LoadingText; }
        session.PropertyChanged += Tell;
        try
        {
            if (await session.CreateTerrainAsync(request)) Created?.Invoke();
        }
        finally
        {
            session.PropertyChanged -= Tell;
            Making = null;
        }
    }

    /// <summary>Raised after the terrain was made and opened.</summary>
    public event Action? Created;
}
