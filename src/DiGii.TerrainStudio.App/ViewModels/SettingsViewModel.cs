using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A command and its key, on the Keys page.</summary>
public sealed partial class KeyRow(StudioKey key, string name, SettingsViewModel owner) : ObservableObject
{
    public StudioKey Key { get; } = key;
    public string Name { get; } = name;

    /// <summary>The next key pressed is for this one.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Text))] private bool isWaiting;
    public string Text => IsWaiting ? Tr("Press a key…") : owner.Keys.Text(Key);
    public bool IsChanged => owner.Keys.IsChanged(Key);

    /// <summary>Which others lie on the same key, or why one could not be set.</summary>
    public string Note => Refused.Length > 0 ? Refused : owner.Keys.Also(Key).ToList() is { Count: > 0 } also ? Tr("also ") + string.Join(", ", also.Select(SettingsViewModel.NameOf)) : "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Note))] private string refused = "";
    [ObservableProperty] private bool isShown = true;

    internal void Refresh() => OnPropertyChanged(string.Empty);

    [RelayCommand] private void Set() => owner.WaitFor(this);
    [RelayCommand] private void Reset() => owner.PutBack(this);
}

public sealed partial class KeyGroup(string title, IReadOnlyList<KeyRow> rows) : ObservableObject
{
    public string Title { get; } = title;
    public IReadOnlyList<KeyRow> Rows { get; } = rows;
    [ObservableProperty] private bool isShown = true;
}

/// <summary>The settings of the program, in pages. What is changed works at once and is kept for the next start.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private readonly DispatcherTimer saving;

    public SettingsViewModel(EditorSession session, UpdatesViewModel? updates = null)
    {
        this.session = session;
        Updates = updates ?? new UpdatesViewModel(session, session.Dialogs, null);
        saving = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        saving.Tick += (_, _) => Flush();
        KeyGroup Group(string title, params (StudioKey, string)[] keys) => new(title, [.. keys.Select(k => new KeyRow(k.Item1, k.Item2, this))]);
        KeyGroups = [.. Commands.Select(g => Group(g.Title, g.Keys))];
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.Keys)) RefreshKeys();
            else if (e.PropertyName == nameof(EditorSession.KeepCameraHeight)) OnPropertyChanged(string.Empty);
            else if (e.PropertyName == nameof(EditorSession.Terrain)) OnPropertyChanged(string.Empty); // the drive may have been learned
        };
        session.RecentChanged += () => OnPropertyChanged(string.Empty);
    }

    public EditorSession Session => session;
    private AppSettings S => session.Settings;

    /// <summary>Sliders ask for this at every step, so the file is written once they rest.</summary>
    private void SaveSoon()
    {
        saving.Stop();
        saving.Start();
    }

    /// <summary>Writes what waits (the window closes).</summary>
    public void Flush()
    {
        if (!saving.IsEnabled) return;
        saving.Stop();
        S.Save();
    }

    // ---- Pages ----

    public IReadOnlyList<string> Pages { get; } = [Tr("General"), Tr("Graphics"), Tr("Camera"), Tr("Keys"), Tr("Updates")];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsGeneral), nameof(IsGraphics), nameof(IsCamera), nameof(IsKeys), nameof(IsUpdates))] private string page = Tr("General");
    public bool IsGeneral => Page == Tr("General");
    public bool IsGraphics => Page == Tr("Graphics");
    public bool IsCamera => Page == Tr("Camera");
    public bool IsKeys => Page == Tr("Keys");
    public bool IsUpdates => Page == Tr("Updates");
    public UpdatesViewModel Updates { get; }
    partial void OnPageChanged(string value) => StopWaiting();

    // ---- General ----

    /// <summary>The languages by their own names, so that everybody finds theirs.</summary>
    public static IReadOnlyList<string> Languages { get; } = [Tr("As in Windows"), .. Texts.All.Select(l => l.Name)];
    public int LanguageIndex
    {
        get => Texts.All.ToList().FindIndex(l => l.Code == S.Language) + 1;
        set
        {
            if (value < 0 || value == LanguageIndex) return;
            S.Language = value == 0 ? "" : Texts.All[value - 1].Code;
            S.Save();
            OnPropertyChanged(string.Empty);
        }
    }
    public bool LanguageChanged => S.Language.Length > 0;

    /// <summary>The program still speaks another language than the one chosen.</summary>
    public bool LanguageWaits => Texts.For(S.Language, Program.WindowsLanguage) != Texts.Language;
    [RelayCommand] private void RestartNow() => Updates.Restart();

    [ObservableProperty] private string folderNote = "";

    public string ProjectDrive
    {
        get => S.EffectiveProjectDrive() ?? Tr("Not found");
        set => SetProjectDrive(value);
    }
    public bool ProjectDriveChanged => S.ProjectDriveChosen;

    private void SetProjectDrive(string? folder)
    {
        folder = Cleaned(folder);
        if (folder is null || folder == S.EffectiveProjectDrive()) return;
        if (!Directory.Exists(folder)) { FolderNote = Tr($"There is no folder {folder}"); return; }
        (S.ProjectDrive, S.ProjectDriveChosen) = (folder, true);
        FolderNote = Directory.Exists(Path.Combine(folder, "a3")) ? "" : Tr("It holds no folder a3: the models of the game will be missing");
        Changed();
    }

    public string ArmaFolder
    {
        get => session.Arma.Game ?? Tr("Not found");
        set => SetArma(value);
    }
    public bool ArmaFolderChanged => S.ArmaFolder is not null;

    private void SetArma(string? folder)
    {
        folder = Cleaned(folder);
        if (folder is null || folder == session.Arma.Game) return;
        if (!ArmaFolders.IsGame(folder)) { FolderNote = Tr($"Arma 3 is not in {folder}"); return; }
        S.ArmaFolder = folder;
        FolderNote = "";
        session.ArmaFolderChanged();
        Changed();
    }

    private static string? Cleaned(string? folder)
    {
        folder = folder?.Trim().Trim('"');
        if (string.IsNullOrEmpty(folder)) return null;
        try { return folder.EndsWith(':') ? folder + "\\" : Path.GetPathRoot(folder) == folder ? folder : Path.TrimEndingDirectorySeparator(folder); }
        catch (ArgumentException) { return null; }
    }

    [RelayCommand]
    private async Task ChooseAsync(string what)
    {
        if (session.Dialogs is not { } d) return;
        if (what == "drive" && await d.OpenFolderAsync(Tr("Project drive")) is { } drive) SetProjectDrive(drive);
        if (what == "arma" && await d.OpenFolderAsync(Tr("Folder of Arma 3")) is { } arma) SetArma(arma);
    }

    public string Author { get => S.Author; set { if (value is not null && value.Trim() != S.Author) { S.Author = value.Trim(); Changed(); } } }

    public string AddonFolder
    {
        get => S.AddonPrefix;
        set
        {
            var folder = value?.Trim().Replace('/', '\\').Trim('\\') ?? "";
            if (folder.Length == 0 || folder == S.AddonPrefix || folder.Contains(':') || folder.Split('\\').Any(p => p.Length == 0 || p is "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return;
            (S.AddonPrefix, S.AddonPrefixChosen) = (folder, true);
            Changed();
        }
    }

    public bool SafetyCopies { get => S.SafetyCopies; set { if (S.SafetyCopies == value) return; S.SafetyCopies = value; session.ApplySafety(); Changed(); } }
    public string SafetyMinutes { get => S.SafetyMinutes.ToString(Inv); set => Number(value, v => Minutes(v)); }
    public double SafetySlider { get => Along(S.SafetyMinutes, 1, 60); set => Minutes(Between(value, 1, 60)); }
    public bool SafetyChanged => !S.SafetyCopies || S.SafetyMinutes != 10;
    private void Minutes(double v)
    {
        int minutes = (int)Math.Clamp(Math.Round(v), 1, 60);
        if (minutes == S.SafetyMinutes) return;
        S.SafetyMinutes = minutes;
        session.ApplySafety();
        Changed();
    }

    public string BackupsKept { get => S.BackupsKept.ToString(Inv); set => Number(value, v => Backups(v)); }
    public double BackupsSlider { get => Along(S.BackupsKept, 1, 20); set => Backups(Between(value, 1, 20)); }
    public bool BackupsChanged => S.BackupsKept != 5;
    private void Backups(double v) { S.BackupsKept = (int)Math.Clamp(Math.Round(v), 1, 50); Changed(); }

    public bool HasBackups => Directory.Exists(session.BackupFolder);
    [RelayCommand] private void ShowBackups() => session.Dialogs?.ShowFolder(Path.Combine(session.BackupFolder, "none"));

    public bool OpenLast { get => S.OpenLastTerrain; set { if (S.OpenLastTerrain == value) return; S.OpenLastTerrain = value; Changed(); } }

    // ---- Graphics ----

    private GraphicsQuality Q => S.Graphics.Quality;
    private GraphicsQuality P => S.Graphics.FromPreset;

    private void Look(GraphicsQuality now)
    {
        if (now == Q) return;
        S.Graphics.Quality = now;
        S.Graphics.Clamp();
        session.ApplyGraphics();
        Changed();
    }

    [RelayCommand]
    private void Preset(string name)
    {
        S.Graphics.Preset = name;
        S.Graphics.Clamp();
        if (Q == P) Changed();
        else Look(P);
    }

    private string PresetText(string name) => name == S.Graphics.Preset && Q != P ? Tr(name) + "*" : Tr(name);
    public string LowText => PresetText("Low");
    public string MediumText => PresetText("Medium");
    public string HighText => PresetText("High");
    public bool IsLow => S.Graphics.Preset == "Low";
    public bool IsMedium => S.Graphics.Preset == "Medium";
    public bool IsHigh => S.Graphics.Preset == "High";

    public static IReadOnlyList<string> Looks { get; } = [Tr("As in the game"), Tr("Picture only")];
    public int LookIndex { get => Q.AsInGame ? 0 : 1; set { if (value >= 0) Look(Q with { AsInGame = value == 0 }); } }
    public bool LookChanged => Q.AsInGame != P.AsInGame;

    public bool Relief { get => Q.GroundRelief; set => Look(Q with { GroundRelief = value }); }
    public bool ReliefChanged => Q.GroundRelief != P.GroundRelief;

    public static IReadOnlyList<string> PictureSizes { get; } = [Tr("Full size"), Tr("Half size"), Tr("Quarter size")];
    public int PictureIndex { get => Q.SatelliteSkip; set { if (value >= 0) Look(Q with { SatelliteSkip = value }); } }
    public bool PictureChanged => Q.SatelliteSkip != P.SatelliteSkip;

    private const float UsualHills = 1.25f, UsualDetail = 200;
    public string FarHills { get => Text(Q.GroundDetail / UsualHills * 100); set => Number(value, v => Look(Q with { GroundDetail = (float)(v / 100) * UsualHills })); }
    public double FarHillsSlider { get => Along(Q.GroundDetail / UsualHills * 100, 40, 480); set => Look(Q with { GroundDetail = (float)(Tens(Between(value, 40, 480)) / 100) * UsualHills }); }
    public bool FarHillsChanged => Q.GroundDetail != P.GroundDetail;

    public string Distance { get => Text(Q.ObjectDistance); set => Number(value, v => Look(Q with { ObjectDistance = (float)v })); }
    public double DistanceSlider { get => Along(Q.ObjectDistance, 200, 12_000); set => Look(Q with { ObjectDistance = (float)(Math.Round(Between(value, 200, 12_000) / 100) * 100) }); }
    public bool DistanceChanged => Q.ObjectDistance != P.ObjectDistance;

    public string SmallThings { get => Text(Q.SmallObjects * 100); set => Number(value, v => Look(Q with { SmallObjects = (float)(v / 100) })); }
    public double SmallThingsSlider { get => Along(Q.SmallObjects * 100, 10, 200); set => Look(Q with { SmallObjects = (float)(Fives(Between(value, 10, 200)) / 100) }); }
    public bool SmallThingsChanged => Q.SmallObjects != P.SmallObjects;

    public string PlantsUpTo { get => Text(Q.PlantDistance); set => Number(value, v => Look(Q with { PlantDistance = (float)v })); }
    public double PlantsUpToSlider { get => Along(Q.PlantDistance, 0, 250); set => Look(Q with { PlantDistance = (float)Fives(Between(value, 0, 250)) }); }
    public bool PlantsUpToChanged => Q.PlantDistance != P.PlantDistance;

    public string ShadowsUpTo { get => Text(Q.ShadowDistance); set => Number(value, v => Look(Q with { ShadowDistance = (float)v })); }
    public double ShadowsUpToSlider { get => Along(Q.ShadowDistance, 0, 2000); set => Look(Q with { ShadowDistance = (float)(Math.Round(Between(value, 0, 2000) / 50) * 50) }); }
    public bool ShadowsUpToChanged => Q.ShadowDistance != P.ShadowDistance;

    /// <summary>The renderer counts it in pixels from which a model is drawn at its finest: fewer are better, so here it is turned round.</summary>
    public string Detail { get => Text(UsualDetail / Q.ModelDetail * 100); set => Number(value, v => { if (v > 0) Look(Q with { ModelDetail = (float)(UsualDetail / v * 100) }); }); }
    public double DetailSlider { get => Along(UsualDetail / Q.ModelDetail * 100, 20, 400); set => Look(Q with { ModelDetail = (float)(UsualDetail / Tens(Between(value, 20, 400)) * 100) }); }
    public bool DetailChanged => Q.ModelDetail != P.ModelDetail;

    public static IReadOnlyList<string> TextureSizes { get; } = [.. GraphicsSettings.TextureSizes.Select(t => t + " px")];
    public int TextureIndex { get => Array.IndexOf(GraphicsSettings.TextureSizes, Q.ModelTexture); set { if (value >= 0) Look(Q with { ModelTexture = GraphicsSettings.TextureSizes[value] }); } }
    public bool TextureChanged => Q.ModelTexture != P.ModelTexture;

    public static IReadOnlyList<string> EdgeKinds { get; } = [.. GraphicsSettings.Samples.Select(n => n == 1 ? Tr("Off") : n + "×")];
    public int EdgesIndex { get => Array.IndexOf(GraphicsSettings.Samples, Q.Antialiasing); set { if (value >= 0) Look(Q with { Antialiasing = GraphicsSettings.Samples[value] }); } }
    public bool EdgesChanged => Q.Antialiasing != P.Antialiasing;

    // ---- Camera ----

    private CameraSettings C => S.Camera;
    private void Fly(Action change)
    {
        change();
        C.Clamp();
        session.ApplyCamera();
        Changed();
    }

    public string Speed { get => Text(C.Speed); set => Number(value, v => Fly(() => C.Speed = (float)v)); }
    public double SpeedSlider { get => Along(C.Speed, 10, 500); set => Fly(() => C.Speed = (float)Tens(Between(value, 10, 500))); }
    public bool SpeedChanged => C.Speed != 100;
    public bool SlowNearGround { get => C.SlowNearGround; set { if (C.SlowNearGround != value) Fly(() => C.SlowNearGround = value); } }
    public bool KeepHeight { get => session.KeepCameraHeight; set => session.KeepCameraHeight = value; }
    public string KeepHeightText => KeepHeight ? Tr("as in the Eden editor") : Tr("flies where it looks");
    public string MouseSpeed { get => Text(C.MouseSpeed); set => Number(value, v => Fly(() => C.MouseSpeed = (float)v)); }
    public double MouseSpeedSlider { get => Along(C.MouseSpeed, 10, 400); set => Fly(() => C.MouseSpeed = (float)Tens(Between(value, 10, 400))); }
    public bool MouseSpeedChanged => C.MouseSpeed != 100;
    public bool SwapUpDown { get => C.SwapUpDown; set { if (C.SwapUpDown != value) Fly(() => C.SwapUpDown = value); } }
    public string Field { get => Text(C.FieldOfView); set => Number(value, v => Fly(() => C.FieldOfView = (float)v)); }
    public double FieldSlider { get => Along(C.FieldOfView, 30, 100); set => Fly(() => C.FieldOfView = (float)Math.Round(Between(value, 30, 100))); }
    public bool FieldChanged => C.FieldOfView != CameraSettings.UsualField;

    // ---- Back to what it was ----

    [RelayCommand]
    private void Reset(string what)
    {
        switch (what)
        {
            case "drive":
                (S.ProjectDrive, S.ProjectDriveChosen) = (session.Terrain?.Drive?.Root, false);
                FolderNote = "";
                break;
            case "language":
                S.Language = "";
                break;
            case "arma":
                S.ArmaFolder = null;
                FolderNote = "";
                session.ArmaFolderChanged();
                break;
            case "safety":
                (S.SafetyCopies, S.SafetyMinutes) = (true, 10);
                session.ApplySafety();
                break;
            case "backups": S.BackupsKept = 5; break;
            case "look": Look(Q with { AsInGame = P.AsInGame }); return;
            case "relief": Look(Q with { GroundRelief = P.GroundRelief }); return;
            case "picture": Look(Q with { SatelliteSkip = P.SatelliteSkip }); return;
            case "hills": Look(Q with { GroundDetail = P.GroundDetail }); return;
            case "distance": Look(Q with { ObjectDistance = P.ObjectDistance }); return;
            case "plants": Look(Q with { PlantDistance = P.PlantDistance }); return;
            case "shadows": Look(Q with { ShadowDistance = P.ShadowDistance }); return;
            case "small": Look(Q with { SmallObjects = P.SmallObjects }); return;
            case "detail": Look(Q with { ModelDetail = P.ModelDetail }); return;
            case "textures": Look(Q with { ModelTexture = P.ModelTexture }); return;
            case "edges": Look(Q with { Antialiasing = P.Antialiasing }); return;
            case "speed": Fly(() => C.Speed = 100); return;
            case "slow": Fly(() => C.SlowNearGround = true); return;
            case "height": session.KeepCameraHeight = true; return;
            case "mouse": Fly(() => C.MouseSpeed = 100); return;
            case "swap": Fly(() => C.SwapUpDown = false); return;
            case "field": Fly(() => C.FieldOfView = CameraSettings.UsualField); return;
        }
        Changed();
    }

    private void Changed([CallerMemberName] string? _ = null)
    {
        OnPropertyChanged(string.Empty);
        SaveSoon();
    }

    // ---- Keys ----

    private static readonly (string Title, (StudioKey, string)[] Keys)[] Commands =
    [
        (Tr("Flying"), [(StudioKey.Forward, Tr("Forward")), (StudioKey.Back, Tr("Back")), (StudioKey.Left, Tr("Left")), (StudioKey.Right, Tr("Right")), (StudioKey.Up, Tr("Up")), (StudioKey.Down, Tr("Down")), (StudioKey.Faster, Tr("Faster"))]),
        (Tr("Views"), [(StudioKey.SwitchView, Tr("Scene or map")), (StudioKey.Focus, Tr("Go to the selection")), (StudioKey.Whole, Tr("Whole terrain")), (StudioKey.FullScreen, Tr("Full screen"))]),
        (Tr("Modes"), [(StudioKey.Terrain, Tr("Terrain||mode")), (StudioKey.Ground, Tr("Ground")), (StudioKey.Roads, Tr("Roads"))]),
        (Tr("Tools"), [(StudioKey.Tool1, Tr("Select")), (StudioKey.Tool2, Tr("Move")), (StudioKey.Tool3, Tr("Rotate")), (StudioKey.Tool4, Tr("Scale")), (StudioKey.Tool5, Tr("Brush")), (StudioKey.Tool6, Tr("Zones")), (StudioKey.Tool7, Tr("Lines")), (StudioKey.Tool8, Tr("Place names")), (StudioKey.Tool9, Tr("Measure")), (StudioKey.Tool10, Tr("Airfields"))]),
        (Tr("Snapping"), [(StudioKey.VerticalMode, Tr("Vertical mode")), (StudioKey.SurfaceSnapping, Tr("Surface snapping"))]),
        (Tr("Objects"), [(StudioKey.Undo, Tr("Undo")), (StudioKey.Redo, Tr("Redo")), (StudioKey.Cut, Tr("Cut||and paste")), (StudioKey.Copy, Tr("Copy")), (StudioKey.Paste, Tr("Paste at the cursor")), (StudioKey.Duplicate, Tr("Duplicate")), (StudioKey.Replace, Tr("Replace")), (StudioKey.SelectAll, Tr("Select all")), (StudioKey.Invert, Tr("Invert the selection")), (StudioKey.Find, Tr("Find objects"))]),
        (Tr("File and build"), [(StudioKey.New, Tr("New terrain")), (StudioKey.Open, Tr("Open")), (StudioKey.Save, Tr("Save")), (StudioKey.SaveAs, Tr("Save as")), (StudioKey.Check, Tr("Check")), (StudioKey.Pack, Tr("Pack")), (StudioKey.Play, Tr("Play in Arma"))]),
    ];

    internal static string NameOf(StudioKey key) => Commands.SelectMany(g => g.Keys).First(k => k.Item1 == key).Item2;

    public KeyMap Keys => session.Keys;
    public IReadOnlyList<KeyGroup> KeyGroups { get; }
    private IEnumerable<KeyRow> Rows => KeyGroups.SelectMany(g => g.Rows);

    /// <summary>The command that waits for its key.</summary>
    public KeyRow? Waiting { get; private set; }

    internal void WaitFor(KeyRow row)
    {
        bool same = Waiting == row;
        StopWaiting();
        if (same) return;
        Waiting = row;
        (row.Refused, row.IsWaiting) = ("", true);
    }

    public void StopWaiting()
    {
        if (Waiting is not { } row) return;
        Waiting = null;
        row.IsWaiting = false;
    }

    /// <summary>A key pressed while a command waits for it. False when none does.</summary>
    public bool Press(PhysicalKey position, Key letter, KeyModifiers modifiers)
    {
        if (Waiting is not { } row) return false;
        if (letter == Key.Escape) { StopWaiting(); return true; }
        if (KeyMap.FromPress(row.Key, position, letter, modifiers) is not { } stroke) return true; // Ctrl alone: the rest is still to come
        StopWaiting();
        if (KeyMap.Refusal(row.Key, stroke) is { } why) { row.Refused = why; return true; }
        session.Keys = stroke == KeyMap.FirstOf(row.Key) ? Without(row.Key) : Keys.With(row.Key, stroke);
        return true;
    }

    private KeyMap Without(StudioKey key)
    {
        var changed = Keys.Changed;
        changed.Remove(key.ToString());
        return new KeyMap(changed);
    }

    internal void PutBack(KeyRow row)
    {
        StopWaiting();
        session.Keys = Without(row.Key);
    }

    public bool AnyKeyChanged => Keys.Changed.Count > 0;

    [RelayCommand]
    private void ResetKeys()
    {
        StopWaiting();
        session.Keys = new KeyMap();
    }

    private void RefreshKeys()
    {
        foreach (var r in Rows) { r.Refused = ""; r.Refresh(); }
        OnPropertyChanged(nameof(AnyKeyChanged));
        Find();
    }

    /// <summary>Part of a command's name, or a key as it is printed: "map", "Ctrl+S".</summary>
    [ObservableProperty] private string search = "";
    partial void OnSearchChanged(string value) => Find();

    private void Find()
    {
        var wanted = Search.Trim();
        foreach (var g in KeyGroups)
        {
            foreach (var r in g.Rows)
                r.IsShown = wanted.Length == 0 || r.Text.Equals(wanted, StringComparison.CurrentCultureIgnoreCase)
                    || wanted.Length > 1 && (r.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase) || r.Text.Contains(wanted, StringComparison.CurrentCultureIgnoreCase) || g.Title.Contains(wanted, StringComparison.CurrentCultureIgnoreCase));
            g.IsShown = g.Rows.Any(r => r.IsShown);
        }
        OnPropertyChanged(nameof(NothingFound));
    }

    public bool NothingFound => KeyGroups.All(g => !g.IsShown);

    // ---- Numbers ----

    private static string Text(double v) => Math.Round(v).ToString("0", Inv);
    private static void Number(string? text, Action<double> set)
    {
        if (double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) && double.IsFinite(v)) set(v);
    }
    private static double Along(double v, double least, double most) => Math.Clamp((v - least) / (most - least) * 100, 0, 100);
    private static double Between(double slider, double least, double most) => least + slider / 100 * (most - least);
    private static double Tens(double v) => Math.Round(v / 10) * 10;
    private static double Fives(double v) => Math.Round(v / 5) * 5;
}
