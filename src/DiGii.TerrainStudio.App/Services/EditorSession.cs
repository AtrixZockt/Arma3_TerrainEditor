using System.Collections.ObjectModel;
using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

public enum LogLevel { Info, Warning, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Text)
{
    public string TimeText => Time.ToString("HH:mm:ss");
    public string LevelText => Level switch { LogLevel.Warning => "warn", LogLevel.Error => "error", _ => "info" };
    public bool IsInfo => Level == LogLevel.Info;
    public bool IsWarning => Level == LogLevel.Warning;
    public bool IsError => Level == LogLevel.Error;
}

/// <summary>Everything the new-terrain form decided.</summary>
public sealed record NewTerrainRequest(
    string Name, string AddonPath, string ProjectFile, Mapframe Frame,
    HeightRaster? Heights, float FlatHeight, HeightFitOptions Fit)
{
    /// <summary>The name of the file the heights come from.</summary>
    public string? HeightSource { get; init; }

    /// <summary>The heights are generated from these instead.</summary>
    public ViewModels.GeneratorResult? Generated { get; init; }
}

/// <summary>
/// Everything the panels share: the open terrain, the selection, view options and the log.
/// Lives on the UI thread; loading runs in the background and reports back here.
/// </summary>
public sealed partial class EditorSession : ObservableObject
{
    public EditorSession(AppSettings? settings = null, ModelThumbnails? thumbnails = null)
    {
        Settings = settings ?? AppSettings.Load();
        ObjectsChanged += ForgetGroups; // first: the others may ask
        ObjectsChanged += change => objectIndex?.Update(change.Objects);
        ObjectsChanged += NoteForChecks;
        LayersChanged += QueueLook;
        SurfacesChanged += QueueLook;
        ZoneChanged += QueueLook;
        ZoneChanged += () => zoneStrip = null;
        ZoneOutlineChanged += () => zoneStrip = null;
        SelectionChanged += PrepareSurfaces;
        if (thumbnails is not null)
        {
            this.thumbnails = thumbnails;
            thumbnails.Unavailable += Warn;
        }
        Map.PropertyChanged += (_, _) => Settings.Save();
        Light = new SceneLight(this);
        Shared = new SharedScene(this); // it hears of changes before the views, which come later
        Settings.Graphics.Quality.Apply(View);
        ApplyCamera();
    }

    public AppSettings Settings { get; }

    /// <summary>The terrain on the graphics card and the cameras, for the scene and the map.</summary>
    public SharedScene Shared { get; }

    /// <summary>What the map shows.</summary>
    public MapOptions Map => Settings.Map;

    /// <summary>What the scene draws; the map has <see cref="SharedScene.MapView"/>.</summary>
    public ViewSettings View { get; } = new();

    /// <summary>The light of the scene; the map always has the same.</summary>
    public SceneLight Light { get; }

    internal void SetLight(DayLight light)
    {
        light.Apply(View);
        ViewChanged?.Invoke();
    }

    private ModelThumbnails? thumbnails;

    /// <summary>Pictures of models for the asset browser and inspector; the worker starts on first use.</summary>
    public ModelThumbnails Thumbnails => thumbnails ??= CreateThumbnails();

    private ModelThumbnails CreateThumbnails()
    {
        var t = new ModelThumbnails(Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "cache", "model-thumbs"));
        t.Unavailable += Warn;
        return t;
    }

    /// <summary>The .dtsproj the open terrain is saved in; null for a WRP that was not saved yet.</summary>
    [ObservableProperty] private string? projectPath;

    /// <summary>Raised when the recent list in <see cref="Settings"/> changed.</summary>
    public event Action? RecentChanged;

    public ObservableCollection<LogEntry> Log { get; } = new();

    [ObservableProperty] private LoadedTerrain? terrain;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string loadingText = "";

    /// <summary>Index into the terrain's objects, or -1.</summary>
    [ObservableProperty] private int selectedObject = -1;

    /// <summary>Index into the terrain's models (from the hierarchy or asset list), or -1.</summary>
    [ObservableProperty] private int selectedModel = -1;

    /// <summary>Where the mouse is on the ground: "6593.5, 5432.6", its map grid "065 054" and its height.</summary>
    [ObservableProperty] private string cursorText = "";
    [ObservableProperty] private string cursorGrid = "";
    [ObservableProperty] private string cursorHeight = "";
    [ObservableProperty] private string statsText = "";
    [ObservableProperty] private string statsTip = "";

    /// <summary>The console's newest line, for the status bar.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(LastMessage), nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError), nameof(LastIsError))] private LogEntry? lastEntry;
    public string LastMessage => LastEntry?.Text ?? "";

    /// <summary>What the status bar says: with the brush what it would place, with a zone what it holds, else the newest message.</summary>
    public string StatusText => BuildText ?? ToolText ?? LastMessage;
    private string? ToolText => IsBrush && BrushText.Length > 0 ? BrushText : IsZone && ZoneText.Length > 0 ? ZoneText : IsLine && LineText.Length > 0 ? LineText : IsNames ? NamesText : IsMeasure && MeasureText.Length > 0 ? MeasureText : IsAirfields ? AirfieldText : IsSculpt && SculptText.Length > 0 ? SculptText : IsGround && GroundText.Length > 0 ? GroundText : IsRoads && RoadText.Length > 0 ? RoadText : IsTransformTool ? PickText.Length > 0 ? PickText : FindText : null;
    public bool StatusIsWarning => BuildText is null && ToolText is null && LastEntry?.IsWarning == true;
    public bool StatusIsError => BuildText is null && ToolText is null && LastIsError;
    public bool LastIsError => LastEntry?.IsError == true;
    [ObservableProperty] private string gpuText = "";

    [ObservableProperty] private bool showSatellite = true;
    [ObservableProperty] private bool showGrid;

    /// <summary>The scene or the map fills the screen, without the panels.</summary>
    [ObservableProperty] private bool fullScreen;

    [ObservableProperty] private bool showObjects = true;
    [ObservableProperty] private bool showWater = true;
    [ObservableProperty] private bool showModels = true;

    /// <summary>Raised when something the viewport draws changed without a new terrain.</summary>
    public event Action? ViewChanged;

    /// <summary>Asks the viewport to fly to a world position (Arma axes).</summary>
    public event Action<Vector3, float>? FocusRequested;

    /// <summary>Asks the viewport to show the whole terrain.</summary>
    public event Action? WholeTerrainRequested;

    public void ViewWholeTerrain() => WholeTerrainRequested?.Invoke();

    public string Title => Terrain is null ? "DiGii Terrain Studio"
        : $"{Terrain.World.Name}{(IsDirty ? "*" : "")}{(ProjectPath is null ? Tr(" (not saved)") : "")} — DiGii Terrain Studio";

    /// <summary>The open terrain's name in the title bar, with a star while something is not saved.</summary>
    public string DocumentName => Terrain is null ? "" : Terrain.World.Name + (IsDirty ? "*" : "");

    /// <summary>Beside it: the addon it is packed as, or its file.</summary>
    public string DocumentPath => Terrain is null ? "" : (Terrain.World.AddonPath ?? ProjectPath ?? "") + (ProjectPath is null ? Tr("  (not saved as a project)") : "");

    partial void OnProjectPathChanged(string? value) => RaiseTitle();

    private void RaiseTitle()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DocumentName));
        OnPropertyChanged(nameof(DocumentPath));
    }

    public bool HasSelection => SelectedObject >= 0;

    public string SelectedObjectText => Selection.Count > 1 ? Tr($"{Selection.Count:N0} objects selected") : ObjectSummary(SelectedObject);

    public bool HasTerrainOrLoading => Terrain is not null || IsLoading;

    partial void OnTerrainChanged(LoadedTerrain? value)
    {
        ForgetFound();
        StartHistory(value);
        StartBuilds(value);
        SelectedObject = -1;
        SelectedModel = -1;
        RaiseTitle();
        OnPropertyChanged(nameof(HasTerrainOrLoading));
    }

    partial void OnIsLoadingChanged(bool value) => OnPropertyChanged(nameof(HasTerrainOrLoading));

    partial void OnSelectedObjectChanged(int value)
    {
        SyncSelectionFrom(value);
        if (value >= 0 && Terrain is { } t)
            SelectedModel = t.World.Objects[value].ModelIndex;
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedObjectText));
        ViewChanged?.Invoke();
    }

    partial void OnShowSatelliteChanged(bool value) { View.ShowSatellite = value; ViewChanged?.Invoke(); }
    partial void OnShowGridChanged(bool value) { View.ShowGrid = value; ViewChanged?.Invoke(); }

    /// <summary>The camera flies level, as in the Eden editor; off: where it looks.</summary>
    public bool KeepCameraHeight
    {
        get => Settings.KeepCameraHeight;
        set
        {
            if (Settings.KeepCameraHeight == value) return;
            Settings.KeepCameraHeight = value;
            Settings.Save();
            OnPropertyChanged();
        }
    }
    partial void OnShowObjectsChanged(bool value) { View.ShowObjects = value; ViewChanged?.Invoke(); }
    partial void OnShowWaterChanged(bool value) { View.ShowWater = value; ViewChanged?.Invoke(); }
    partial void OnShowModelsChanged(bool value) { View.ShowModels = value; ViewChanged?.Invoke(); }

    public void Info(string text) => Add(LogLevel.Info, text);
    public void Warn(string text) => Add(LogLevel.Warning, text);
    public void Error(string text) => Add(LogLevel.Error, text);

    /// <summary>
    /// The log is also written beside the settings (%LOCALAPPDATA%\DiGii Terrain Studio\log.txt), new for every start. The one
    /// before stays as log-before.txt: after a crash the program has been started again when somebody looks for it.
    /// </summary>
    public string LogFile => Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "log.txt");

    public string LogBefore => Path.Combine(Path.GetDirectoryName(LogFile)!, "log-before.txt");

    private static string? crashLog;

    /// <summary>The program ends because of an error nobody caught: what it was goes to the end of the log.</summary>
    public static void LogCrash(object error)
    {
        if (crashLog is not { } file) return;
        try { File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Crash   {error}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private readonly object logLock = new();
    private bool logStarted;

    private void WriteLogFile(LogLevel level, string text)
    {
        try
        {
            lock (logLock)
            {
                if (!logStarted)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                    if (File.Exists(LogFile)) File.Move(LogFile, LogBefore, overwrite: true);
                    File.WriteAllText(LogFile, "");
                    crashLog = LogFile;
                    logStarted = true;
                }
                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level,-7} {text}{Environment.NewLine}");
            }
        }
        catch (IOException)
        {
            // A second instance may hold the file; the panel still shows everything.
        }
    }

    private void Add(LogLevel level, string text)
    {
        WriteLogFile(level, text);
        var entry = new LogEntry(DateTime.Now, level, text);
        if (Dispatcher.UIThread.CheckAccess()) Show(entry);
        else Dispatcher.UIThread.Post(() => Show(entry));

        void Show(LogEntry e)
        {
            Log.Add(e);
            LastEntry = e;
        }
    }

    public void Focus(Vector3 position, float distance) => FocusRequested?.Invoke(position, distance);

    public void FocusSelected()
    {
        if (IsZone && SelectedZone is { } zone) { FocusZone(zone); return; }
        if (IsLine && SelectedLine is { } line) { FocusLine(line); return; }
        if (IsNames && (SelectedPlace is not null || SelectedSummit is not null)) { FocusPlace(); return; }
        if (IsMeasure && Measured is { } way) { FocusMeasure(way); return; }
        if (IsAirfields && SelectedAirfield is not null) { FocusAirfield(); return; }
        if (selection.Count == 0 && work is { } open) { FocusLinked(open.Placed); return; }
        if (Terrain is null || SelectedObject < 0) return;
        if (selection.Count > 1)
        {
            // All of them in view, wherever they stand.
            var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (int k in selection) (min, max) = (Vector3.Min(min, Terrain.World.Objects[k].Position), Vector3.Max(max, Terrain.World.Objects[k].Position));
            Focus((min + max) / 2, Math.Max(25f, (max - min).Length() * 0.9f + 10));
            return;
        }
        var o = Terrain.World.Objects[SelectedObject];
        var m = Terrain.World.Models[o.ModelIndex];
        float size = m.HasBounds ? (m.BoundsMax!.Value - m.BoundsMin!.Value).Length() : 5f;
        Focus(o.Position, Math.Max(15f, size * 2.5f));
    }

    /// <summary>Opens a project (.dtsproj) or a WRP, or imports a Terrain Builder project (.tv4p).</summary>
    /// <param name="recovered">The file is the safety copy of another one.</param>
    public async Task OpenAsync(string path, string? driveRoot = null, SafetyCopy? recovered = null)
    {
        if (IsLoading) return;
        if (Terrain is not null && BeforeReplacingTerrain is { } ask && !await ask()) return;
        bool project = path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase);
        bool terrainBuilder = path.EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase);
        IsLoading = true;
        LoadingText = Tr("Opening ") + Path.GetFileName(path);
        Info(Tr("Opening ") + path);
        try
        {
            var progress = new Progress<string>(m => LoadingText = m);
            string? drive = driveRoot ?? (TerrainLoader.FindDrive(path) is null ? Settings.EffectiveProjectDrive() : null);
            var loaded = await Task.Run(() => project ? TerrainLoader.OpenProject(path, progress)
                : terrainBuilder ? TerrainLoader.ImportTerrainBuilder(path, drive, progress)
                : TerrainLoader.OpenWrp(path, drive, progress));
            if (!project) loaded.World.HeightSource ??= Path.GetFileName(path);
            Report(loaded.Log);
            if (terrainBuilder)
                Info(Tr("Imported from Terrain Builder; the project was only read. File › Save keeps it as a Terrain Studio project."));
            LoadingText = Tr("Uploading to the graphics card");
            ProjectPath = recovered is null ? loaded.ProjectPath : recovered.Project;
            Terrain = loaded;
            if (recovered is null) await RememberAsync(loaded, path);
            else TakeSafetyCopy(recovered);
        }
        catch (Exception e)
        {
            Error(Tr($"Could not open {Path.GetFileName(path)}: {e.Message}"));
            IsLoading = false;
        }
    }

    /// <summary>Makes the terrain the new-terrain form describes, saves it, and opens it.</summary>
    public async Task<bool> CreateTerrainAsync(NewTerrainRequest request)
    {
        if (IsLoading) return false;
        if (Terrain is not null && BeforeReplacingTerrain is { } ask && !await ask()) return false;
        IsLoading = true;
        LoadingText = Tr("Making ") + request.Name;
        try
        {
            var drive = Settings.EffectiveProjectDrive();
            var progress = new Progress<string>(m => { if (IsLoading) LoadingText = m; });
            AirfieldSite? airfield = null;
            var (loaded, notes) = await Task.Run(() =>
            {
                IReadOnlyList<string> fitNotes = [];
                HeightField heights;
                if (request.Generated is { } g)
                    (heights, airfield) = TerrainGenerator.Make(g.Settings, request.Frame.GridSize, (float)request.Frame.CellSize, progress: progress);
                else if (request.Heights is { } raster)
                    (heights, fitNotes) = HeightmapFitter.Fit(raster, request.Frame, request.Fit);
                else
                    heights = HeightmapFitter.Flat(request.Frame, request.FlatHeight);
                var t = TerrainLoader.CreateNew(request.Name, request.AddonPath, request.Frame, heights, drive);
                t.World.HeightSource = request.HeightSource;
                if (airfield is { } site) t.World.Airfields = [RunwayOn(t.World, site)];
                ProjectFile.Save(request.ProjectFile, t.World, t.Drive?.Root ?? drive);
                return (t with { ProjectPath = Path.GetFullPath(request.ProjectFile) }, fitNotes);
            });
            Report(loaded.Log);
            foreach (var n in notes) Info(Tr("Heights: ") + n);
            if (request.Generated is { } made) TellAirfield(made.Settings, airfield);
            Info(Tr("Saved as ") + loaded.ProjectPath);
            LoadingText = Tr("Uploading to the graphics card");
            ProjectPath = loaded.ProjectPath;
            Terrain = loaded;
            await RememberAsync(loaded, loaded.ProjectPath!);
            return true;
        }
        catch (Exception e)
        {
            Error(Tr($"Could not make the terrain: {e.Message}"));
            IsLoading = false;
            return false;
        }
    }

    private readonly SemaphoreSlim saving = new(1);

    /// <summary>A save is being written: until it is on the disk the terrain counts as unsaved, so closing asks.</summary>
    private bool isSaving;

    /// <summary>Saves the open terrain as a project; with no path, where it was saved before.</summary>
    public async Task<bool> SaveAsync(string? path = null)
    {
        if (Terrain is not { } t) return false;
        path ??= ProjectPath;
        if (path is null) return false;
        await saving.WaitAsync(); // one after the other
        try
        {
            if (Terrain != t) return false;
            FinishPrefabEdit();
            FinishPending();
            // What is changed while the file is written is not in it, and must still count as unsaved.
            var world = t.World.Snapshot();
            var history = History;
            bool dirty = history?.IsDirty == true;
            history?.MarkSaved();
            isSaving = dirty;
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                await Task.Run(() => ProjectFile.Save(path, world, t.Drive?.Root));
                Info(Tr($"Saved {Path.GetFileName(path)} ({sw.ElapsedMilliseconds} ms)"));
            }
            catch (Exception e)
            {
                if (dirty) history?.MarkChanged();
                Error(Tr($"Could not save {Path.GetFileName(path)}: {e.Message}"));
                return false;
            }
            finally
            {
                isSaving = false;
                RaiseHistoryState();
            }
            if (Terrain == t)
            {
                ProjectPath = Path.GetFullPath(path);
                ForgetSafetyCopy();
            }
            await RememberAsync(t, Path.GetFullPath(path));
            return true;
        }
        finally
        {
            saving.Release();
        }
    }

    /// <summary>Where a project of this terrain goes by default: a folder of its own beside the game data, never inside the addon (it would be packed).</summary>
    public string DefaultProjectFile(string name)
    {
        var root = Settings.EffectiveProjectDrive() ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return Path.Combine(root, "DiGii Terrain Studio", name, name + ProjectFile.Extension);
    }

    public void CloseTerrain()
    {
        if (IsLoading) return;
        Terrain = null;
        ProjectPath = null;
    }

    /// <summary>What a line of the log says when something is not there, in every language.</summary>
    private static readonly string[] Lacks = ["not found", "missing", "nicht gefunden", "fehlt", "fehlen"];

    private void Report(IReadOnlyList<string> log)
    {
        foreach (var line in log)
        {
            if (Lacks.Any(w => line.Contains(w, StringComparison.OrdinalIgnoreCase)) || line.StartsWith("No ") || line.StartsWith("Kein"))
                Warn(line.Trim());
            else
                Info(line.Trim());
        }
    }

    /// <summary>Learns the project drive and addon prefix, and puts the terrain on the recent list.</summary>
    private async Task RememberAsync(LoadedTerrain loaded, string path)
    {
        var w = loaded.World;
        if (loaded.Drive is { } d && !Settings.ProjectDriveChosen) Settings.ProjectDrive = d.Root;
        if (!Settings.AddonPrefixChosen && w.AddonPath is { } addon && Path.GetDirectoryName(addon) is { Length: > 0 } prefix) Settings.AddonPrefix = prefix;
        var thumbs = Path.Combine(Path.GetDirectoryName(Settings.FilePath) ?? AppSettings.Folder, "cache", "thumbs");
        var thumb = await Task.Run(() => TerrainThumbnail.Write(w, path, thumbs));
        string detail = $"{w.SizeMeters / 1000:0.##} km · {w.LiveObjectCount:N0} objects · {DateTime.Now:d MMM}";
        Settings.AddRecent(new RecentTerrain(Path.GetFullPath(path), w.Name, detail, DateTime.Now, thumb)
        {
            SizeMeters = w.SizeMeters, Objects = w.LiveObjectCount, HeightGrid = w.Heights.SamplesX, HeightCell = w.Heights.CellSize,
            Lowest = w.Heights.MinHeight, Highest = w.Heights.MaxHeight, Tiles = w.Mapframe.Tiles is { IsValid: true } tiles ? tiles.Count : 0,
            Layers = w.Layers.Count, Libraries = w.Libraries.Count,
        });
        RecentChanged?.Invoke();
    }

    /// <summary>Called by the viewport once the terrain is on the graphics card.</summary>
    public void SceneReady(TimeSpan upload)
    {
        IsLoading = false;
        LoadingText = "";
        Info(Tr($"Ready ({upload.TotalMilliseconds:0} ms to upload)"));
    }

    /// <summary>Shows or hides a layer's objects in the scene. Hidden objects cannot be picked; a selected one is let go.</summary>
    public void SetLayerVisible(int layer, bool visible)
    {
        if (Terrain is not { } t || (uint)layer >= (uint)t.World.Layers.Count) return;
        t.World.Layers[layer].Visible = visible;
        if (!visible && selection.Any(k => t.World.Objects[k].Layer == layer))
            Select(selection.Where(k => t.World.Objects[k].Layer != layer).ToList());
        LayersChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    /// <summary>Shows and hides several layers at once.</summary>
    public void SetLayersVisible(Func<int, bool> visible)
    {
        if (Terrain is not { } t) return;
        for (int l = 0; l < t.World.Layers.Count; l++) t.World.Layers[l].Visible = visible(l);
        if (selection.Any(k => !IsLayerVisible(t.World, t.World.Objects[k].Layer)))
            Select(selection.Where(k => IsLayerVisible(t.World, t.World.Objects[k].Layer)).ToList());
        LayersChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    /// <summary>Raised when a layer was shown, hidden or changed.</summary>
    public event Action? LayersChanged;

    public string ObjectSummary(int index)
    {
        if (Terrain is null || index < 0) return "";
        var w = Terrain.World;
        var o = w.Objects[index];
        return $"{w.Models[o.ModelIndex].Name} #{o.Id}";
    }

    /// <summary>Tells the status bar where the mouse is on the ground: X east, Y north, height, as Terrain Builder and the game count.</summary>
    public void ShowCursor(Vector3? ground)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        CursorText = ground is { } g ? string.Create(inv, $"{g.X:0.0}, {g.Z:0.0}") : "";
        CursorHeight = ground is { } h ? string.Create(inv, $"{h.Y:0.0} m") : "";
        CursorGrid = ground is { X: >= 0, Z: >= 0 } p ? $"{(int)(p.X / 100):000} {(int)(p.Z / 100):000}" : "";
    }

    public static string FormatMeters(float v) => v.ToString("#,0.00", System.Globalization.CultureInfo.InvariantCulture).Replace(",", " ");
}
