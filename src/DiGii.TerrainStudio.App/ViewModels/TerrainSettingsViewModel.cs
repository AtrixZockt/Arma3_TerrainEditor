using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One of the files the game needs, and what happens to it.</summary>
public sealed class GameFileRow(GameFile file, bool isYours)
{
    public GameFile File { get; } = file;
    public string Name => File.Name;
    public bool IsWritten => File.State == GameFileState.ToWrite;
    /// <summary>With a config.cpp of the owner's only a missing prefix is written, and only when it is packed.</summary>
    public string StateText => File.State switch
    {
        GameFileState.ToWrite => isYours ? Tr("missing, written with the next build") : Tr("is written"),
        GameFileState.Current => Tr("up to date"),
        GameFileState.Yours => Tr("yours, stays as it is"),
        _ => Tr("not needed"),
    };
}

/// <summary>
/// The window with what the game wants to know about a terrain: its name, light, pictures. config.cpp and the files beside it are
/// written from it. With a config.cpp somebody wrote by hand it only shows what that says.
/// </summary>
public sealed partial class TerrainSettingsViewModel : ObservableObject, IDisposable
{
    private readonly EditorSession session;
    private readonly LoadedTerrain terrain;
    private readonly TerrainWorld world; // under the name and in the folder typed here
    private readonly OwnConfig? own;
    private readonly CancellationTokenSource stop = new();
    private IReadOnlyList<string> addons = [];
    private GameSettings settings;
    private GameFiles? plan;
    private byte[]? menu;
    private int planning;

    public TerrainSettingsViewModel(EditorSession session)
    {
        this.session = session;
        terrain = session.Terrain!;
        world = terrain.World.Snapshot();
        settings = session.GameSettings;
        shortName = world.Name;
        folder = world.AddonPath ?? "";
        CanMove = session.CanMoveTerrain;
        CanWrite = terrain.Drive is not null;
        own = session.ReadOwnConfig();
        var config = session.AddonFolder is { } f ? Path.Combine(f, GameFiles.Config) : null;
        IsYours = config is not null && (File.Exists(config) ? !session.Written.IsOurs(config) : File.Exists(config + ".ignore"));
        HasMenuFile = session.AddonFolder is { } g && File.Exists(Path.Combine(g, GameFiles.MenuPictureFile(world.Name)));
        // A new terrain gets a picture by itself; another one can be taken from a better place.
        if (!IsYours && CanWrite && !HasMenuFile) menu = Shoot();
        Ready = StartAsync();
    }

    /// <summary>Done once the list of files is complete.</summary>
    internal Task Ready { get; private set; }

    /// <summary>The window closes.</summary>
    public event Action? Done;

    /// <summary>config.cpp was written by hand: nothing here can be changed.</summary>
    public bool IsYours { get; }
    public bool IsOurs => !IsYours;

    /// <summary>There is a project drive to write to.</summary>
    public bool CanWrite { get; }

    // ---- The terrain ----

    /// <summary>The short name and the folder can only be changed while nothing of the terrain is on the project drive.</summary>
    public bool CanMove { get; }
    public bool IsPlaced => !CanMove;

    public string TitleText { get => settings.Title is { Length: > 0 } t ? t : world.Name; set => Change(settings with { Title = value.Trim() is { Length: > 0 } t && t != world.Name ? t : null }); }
    public string Author { get => settings.Author; set => Change(settings with { Author = value.Trim() }); }

    [ObservableProperty] private string shortName, folder;
    partial void OnShortNameChanged(string value) => Rename();
    partial void OnFolderChanged(string value)
    {
        if (CanMove && CleanFolder(value) is { } clean && clean != value) Folder = clean;
        else Rename();
    }

    private void Rename()
    {
        if (!CanMove) return;
        (world.Name, world.AddonPath) = (ShortName.Trim(), CleanFolder(Folder));
        OnPropertyChanged(nameof(TitleText));
        Plan();
    }

    private static string? CleanFolder(string text) => text.Trim().Replace('/', '\\').Trim('\\') is { Length: > 0 } t ? t : null;

    // ---- The world around it ----

    public static IReadOnlyList<string> Bases { get; } = BaseMap.All.Select(b => Tr("As on ") + b.Name).ToList();
    public int BaseIndex
    {
        get => BaseMap.All.ToList().IndexOf(BaseMap.Of(settings.Base));
        set
        {
            if (value < 0 || value == BaseIndex) return;
            var (before, now) = (BaseMap.Of(settings.Base), BaseMap.All[value]);
            // What was not set by hand comes from the new map.
            bool place = settings.Latitude == before.Latitude && settings.Longitude == before.Longitude, time = settings.StartDate == before.StartDate && settings.StartTime == before.StartTime;
            Change(settings with
            {
                Base = now.Class, Latitude = place ? now.Latitude : settings.Latitude, Longitude = place ? now.Longitude : settings.Longitude,
                StartDate = time ? now.StartDate : settings.StartDate, StartTime = time ? now.StartTime : settings.StartTime,
            });
        }
    }

    public string Latitude { get => Degrees(settings.Latitude); set => Change(Read(value, 90) is { } v ? settings with { Latitude = v } : settings); }
    public string Longitude { get => Degrees(settings.Longitude); set => Change(Read(value, 180) is { } v ? settings with { Longitude = v } : settings); }

    private static string Degrees(double v) => v.ToString("0.0###", CultureInfo.InvariantCulture);
    private static double? Read(string text, double most) => double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && Math.Abs(v) <= most ? v : null;

    private static readonly string[] DateForms = ["d/M/yyyy", "d.M.yyyy", "yyyy-M-d", Tr("d MMMM yyyy"), Tr("d MMM yyyy")];
    public string StartDate
    {
        get => DateOnly.TryParseExact(settings.StartDate, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString(Tr("d MMMM yyyy"), Texts.Culture) : settings.StartDate;
        set => Change(DateOnly.TryParseExact(value.Trim(), DateForms, Texts.Culture, DateTimeStyles.None, out var d) ? settings with { StartDate = d.ToString("d/M/yyyy", CultureInfo.InvariantCulture) } : settings);
    }
    public string StartTime { get => settings.StartTime; set => Change(BuildSettings.Read(value) is { } t ? settings with { StartTime = t.ToString("HH:mm", CultureInfo.InvariantCulture) } : settings); }

    public static IReadOnlyList<string> Outsides { get; } = [Tr("Sea"), Tr("Land")];
    public int OutsideIndex { get => (int)settings.Outside; set { if (value >= 0) Change(settings with { Outside = (OutsideMap)value }); } }

    /// <summary>A terrain built upon Livonia has its water anyway.</summary>
    public bool RiverWater { get => settings.RiverWater || !CanRiverWater; set { if (CanRiverWater) Change(settings with { RiverWater = value }); } }
    public bool CanRiverWater => settings.Base != "Enoch";

    // ---- Pictures and texts ----

    public static IReadOnlyList<string> Pictures { get; } = [Tr("From the satellite picture"), Tr("From the heights")];
    public bool HasSatellite => terrain.Satellite is not null;
    public int PictureIndex { get => HasSatellite ? (int)settings.Picture : 1; set { if (value >= 0 && HasSatellite) Change(settings with { Picture = (MapPicture)value }); } }

    private bool HasMenuFile { get; }
    public string MenuText => menu is not null ? Tr("The view of the 3D camera") : HasMenuFile ? Tr("The one taken before") : Tr("none");
    public bool CanShoot => session.Shared.Scene is not null;

    private byte[]? Shoot() => session.Shared.Shoot(GamePictures.MenuWidth, GamePictures.MenuHeight);

    [RelayCommand]
    private void Take()
    {
        if (Shoot() is not { } shot) return;
        menu = shot;
        OnPropertyChanged(nameof(MenuText));
        chosen = GameFiles.MenuPictureFile(world.Name);
        Plan();
    }

    public string Loading { get => settings.Loading; set => Change(settings with { Loading = value }); }

    // ---- What a config.cpp of the owner's says ----

    public string OwnTitle => own?.Title ?? "–";
    public string OwnAuthor => own?.Author ?? "–";
    public string OwnName => own?.Class ?? world.Name;
    public string OwnFolder => world.AddonPath ?? "–";
    public string OwnBase => own?.Base is { } b ? Tr("As on ") + (BaseMap.All.FirstOrDefault(m => m.Class.Equals(b, StringComparison.OrdinalIgnoreCase))?.Name ?? b) : "–";
    public string OwnPosition => own is { Latitude: { } n, Longitude: { } e } ? OwnConfig.Position(n, e) : "–";
    public string OwnStart => own is { StartDate: { } d } ? d + (own.StartTime is { } t ? ", " + t : "") : FromBase;
    public string OwnOutside => own?.LandOutside switch { true => Tr("Land"), false => Tr("Sea"), _ => FromBase };
    public string OwnWater => own?.Water switch { null => FromBase, var m when m.Equals("#waterriver", StringComparison.OrdinalIgnoreCase) => Tr("like the river of Livonia"), var m => m };
    /// <summary>What a config.cpp does not say comes from the map it is built upon.</summary>
    private string FromBase => own?.Base is null ? "–" : Texts.LowerFirst(OwnBase);
    public string OwnMap => Inside(own?.MapPicture);
    public string OwnMenu => Inside(own?.MenuPicture);
    public string OwnTexts => own is null ? "–" : own.LoadingTexts == 1 ? Tr("1 text") : Tr($"{own.LoadingTexts} texts");

    /// <summary>A path without the terrain's own folder in front.</summary>
    private string Inside(string? path)
    {
        if (path is null) return Tr("none");
        path = path.TrimStart('\\');
        return world.AddonPath is { } a && path.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase) ? path[(a.Length + 1)..] : path;
    }

    // ---- The files ----

    public ObservableCollection<GameFileRow> Files { get; } = new();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OpenName))] private GameFileRow? selected;
    [ObservableProperty] private string text = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasPicture))] private Bitmap? picture;
    public bool HasPicture => Picture is not null;
    public string OpenName => Selected?.Name ?? "";
    private string chosen = GameFiles.Config;

    /// <summary>Why nothing can be written.</summary>
    public string Problem => IsYours ? "" : !CanWrite ? Tr("There is no project drive, so the files cannot be written yet.")
        : world.AddonPath is not { } a || a.Split('\\').Length < 2 || a.IndexOfAny([':', '"', '*', '?', '<', '>', '|']) >= 0 || a.Contains("..") ? Tr("The folder has to be one on the project drive, like z\\yourtag\\addons\\") + (world.Name.Length > 0 ? world.Name : Tr("name")) + "."
        : !GameFiles.IsClassName(world.Name) ? Tr("The short name may have letters, digits and _ only, and starts with a letter.") : "";
    public bool HasProblem => Problem.Length > 0;
    public string Note => IsYours ? own is null ? Tr("This config.cpp could not be read here. It is never changed.") : Tr("You wrote these files yourself: they are read, never changed.")
        : HasProblem ? Problem : Tr("Once you change one of these files yourself, it is only read from then on.");

    public bool HasCancel => IsOurs;
    public string OkText => IsYours ? Tr("Close") : plan?.ToWrite.Any() == true ? Tr("Write files") : "OK";

    private void Change(GameSettings to)
    {
        bool same = to == settings;
        settings = to;
        OnPropertyChanged(string.Empty); // also when it stayed: what was typed gives way to the value in force
        if (!same) Plan();
    }

    private async Task StartAsync()
    {
        try
        {
            Plan();
            if (IsYours || !CanWrite) return;
            await session.EnsureMaskAsync(); // which surfaces are the terrain's own
            if (stop.IsCancellationRequested) return;
            (addons, _) = await session.AddonsInUseAsync(terrain, stop.Token);
            Plan();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { session.Warn(Tr("The mods the terrain uses could not be looked up for config.cpp: ") + e.Message); }
    }

    /// <summary>What would be written now. The files there are compared, no picture is made.</summary>
    private void Plan()
    {
        foreach (var n in new[] { nameof(Problem), nameof(HasProblem), nameof(Note) }) OnPropertyChanged(n);
        OkCommand.NotifyCanExecuteChanged();
        plan = null;
        if (CanWrite && world.AddonPath is not null && !(IsOurs && HasProblem))
            try { plan = session.PlanGameFiles(terrain, settings, addons, menu, world); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { session.Warn(Tr("The files of the terrain could not be compared: ") + e.Message); }
        var name = chosen;
        Files.Clear();
        foreach (var f in plan?.Files ?? []) Files.Add(new GameFileRow(f, IsYours));
        Selected = Files.FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Files.FirstOrDefault();
        OnPropertyChanged(nameof(OkText));
    }

    partial void OnSelectedChanged(GameFileRow? value)
    {
        int now = ++planning;
        Text = value?.File.Text.ReplaceLineEndings("\n") ?? "";
        Picture = null;
        if (value is null) return;
        chosen = value.Name;
        if (value.Name.EndsWith(".paa", StringComparison.OrdinalIgnoreCase) && plan is { } p) _ = ShowPictureAsync(value, p, now);
    }

    /// <summary>A picture is shown as itself: the one on the disk, or the one that would be written.</summary>
    private async Task ShowPictureAsync(GameFileRow row, GameFiles p, int now)
    {
        var file = Path.Combine(p.Folder, row.Name);
        var shot = row.Name == GameFiles.MenuPictureFile(world.Name) ? menu : null;
        bool map = row.Name == GameFiles.MapPictureFile, made = row.IsWritten;
        var s = settings;
        var shown = await Task.Run(() =>
        {
            if (made && shot is not null) return Show(shot, GamePictures.MenuWidth, GamePictures.MenuHeight);
            if (made && map) return Show(session.RenderMap(terrain, s, 512), 512, 512);
            return made ? null : SurfacePictures.ReadPlain(file);
        });
        if (now == planning) Picture = shown;
    }

    private static Bitmap Show(byte[] rgba, int width, int height) => SurfacePictures.Plain(rgba, width, height);

    // ---- The buttons ----

    [RelayCommand]
    private void Cancel() => Done?.Invoke();

    private bool CanOk() => IsYours || !CanWrite || !HasProblem;

    [RelayCommand(CanExecute = nameof(CanOk))]
    private async Task Ok()
    {
        if (IsYours) { Done?.Invoke(); return; }
        await Ready; // what the mods need belongs into config.cpp
        if (CanMove && world.AddonPath is { } addon && !HasProblem) session.MoveTerrain(world.Name, addon);
        session.SetGameSettings(settings);
        if (plan is { } p && p.ToWrite.Any())
        {
            try
            {
                var made = await Task.Run(p.Write);
                session.Info(Tr($"Written into {p.Folder}: {string.Join(", ", made)}"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                session.Error(Tr("The files for the game could not be written: ") + e.Message);
                Plan();
                return;
            }
        }
        Done?.Invoke();
    }

    public void Dispose()
    {
        stop.Cancel();
        planning++;
    }
}
