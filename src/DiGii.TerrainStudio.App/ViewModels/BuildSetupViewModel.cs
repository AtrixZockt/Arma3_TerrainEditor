using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Build;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A mod the game can be started with.</summary>
public sealed partial class PlayMod(ArmaMod mod, bool isOn, Action changed) : ObservableObject
{
    public string Name { get; } = mod.Name;
    public string Folder { get; } = mod.Folder;
    public string KindText { get; } = mod.IsCreatorDlc ? "Creator DLC" : mod.WorkshopId > 0 ? "" : Tr("in the game's folder");
    [ObservableProperty] private bool isOn = isOn;
    partial void OnIsOnChanged(bool value) => changed();
}

/// <summary>The Build panel beside the inspector: how the terrain is packed and how the game starts.</summary>
public sealed partial class BuildSetupViewModel : Tool
{
    public EditorSession Session => session;
    private readonly EditorSession session;
    private bool filling, refreshing;

    public BuildSetupViewModel(EditorSession session)
    {
        this.session = session;
        Id = "BuildSetup";
        Title = "Build";
        session.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(EditorSession.Terrain) or nameof(EditorSession.IsLoading) or nameof(EditorSession.IsBuilding):
                    foreach (var c in new IRelayCommand[] { PlayCommand, PackCommand, OnlyStartCommand, SettingsCommand }) c.NotifyCanExecuteChanged();
                    OnPropertyChanged(nameof(IsIdle));
                    OnPropertyChanged(nameof(IsFirstBuild));
                    if (e.PropertyName != nameof(EditorSession.IsBuilding)) Refresh();
                    break;
                case nameof(EditorSession.Packers) or nameof(EditorSession.ModFolder):
                    Refresh();
                    break;
            }
        };
        session.BuildSettingsChanged += Refresh;
    }

    private BuildSettings Set => session.Settings.Build;

    private void Save([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        session.SaveBuildSettings();
        OnPropertyChanged(name);
    }

    public void Refresh()
    {
        // A list that gets other entries tells its choice anew, which is not a choice of the user's.
        refreshing = true;
        OnPropertyChanged(string.Empty);
        refreshing = false;
        OnPropertyChanged(nameof(Packer));
    }

    /// <summary>The panel came into view: which packers are there, and what the terrain's folder holds.</summary>
    public async Task LookAsync()
    {
        Refresh();
        await session.FindPackersAsync();
        if (Mods.Count == 0 && !filling) await FillModsAsync();
    }

    /// <summary>Pack or Play was asked for, and nothing was packed yet.</summary>
    public bool IsFirstBuild => session.IsFirstBuild;
    public bool IsIdle => !session.IsBuilding && session.Terrain is not null;

    // ---- Pack ----

    public IReadOnlyList<string> PackerNames =>
    [
        session.Packers is not { } p ? "pboProject" : p.PboProject is { } a ? "pboProject " + a.Version : Tr("pboProject (not installed)"),
        session.Packers is not { } q ? "HEMTT" : q.Hemtt is { } b ? "HEMTT " + b.Version : Tr("HEMTT (not installed)"),
    ];
    public int Packer
    {
        get => Set.Hemtt ? 1 : 0;
        set
        {
            if (refreshing || value is not (0 or 1) || value == 1 == Set.Hemtt) return;
            Set.Hemtt = value == 1;
            Save();
            OnPropertyChanged(nameof(PackerNote));
            OnPropertyChanged(nameof(PackerIsBad));
        }
    }

    public string PackerNote => session.Packers is not { } p ? "" : Set.Hemtt
        ? p.Hemtt is null ? Tr("install it from hemtt.dev") : Tr($"takes the game’s data from {p.Drive}a3")
        : p.PboProject is not { } pbo ? Tr("part of Mikero’s tools") : pbo.DePbo switch
        {
            DePboState.Works => Tr($"DePbo {pbo.DePboVersion} opens WRPs"),
            DePboState.OpensNoWrp => Tr($"DePbo {pbo.DePboVersion} opens no WRP"),
            DePboState.Missing => Tr("DePbo is missing"),
            _ => $"DePbo {pbo.DePboVersion}",
        };
    public bool PackerIsBad => session.Packers is { } p && (Set.Hemtt ? p.Hemtt is null : p.PboProject is not { DePbo: DePboState.Works or DePboState.Untried });

    public string ModPath => session.ModFolder;
    /// <summary>The end of the path, which tells one mod from another.</summary>
    public string ModText
    {
        get
        {
            var parts = ModPath.TrimEnd('\\').Split('\\');
            return parts.Length <= 3 ? ModPath : "…\\" + string.Join('\\', parts[^2..]);
        }
    }

    [RelayCommand]
    private async Task ChooseMod()
    {
        if (session.Terrain is not { } t || session.Dialogs is not { } d || await d.OpenFolderAsync(Tr("The mod to pack the terrain into")) is not { } folder) return;
        // A folder with mods in it gets one for the terrain; a mod is taken as it is.
        bool isMod = Path.GetFileName(folder.TrimEnd('\\')).StartsWith('@') || Directory.Exists(Path.Combine(folder, "addons"));
        session.ModFolder = isMod ? folder.TrimEnd('\\') : Path.Combine(folder, "@" + t.World.Name);
    }

    public bool Sign
    {
        get => Set.Sign;
        set { if (value != Set.Sign) _ = SetSignAsync(value); }
    }
    public string SignText => Set.Sign && Set.KeyFile is { } k ? Path.GetFileName(k) : Tr("for servers that ask for it");
    public bool HasKey => Set.Sign && Set.KeyFile is not null;

    private async Task SetSignAsync(bool on)
    {
        Set.Sign = on && (Set.KeyFile is { } k && File.Exists(k) || await PickKeyAsync());
        session.SaveBuildSettings();
        foreach (var n in new[] { nameof(Sign), nameof(SignText), nameof(HasKey) }) OnPropertyChanged(n);
    }

    private async Task<bool> PickKeyAsync()
    {
        if (session.Dialogs is not { } d || await d.OpenFileAsync(Tr("The key to sign with"), Tr("Private key (*.biprivatekey)"), ["*.biprivatekey"]) is not { } file) return false;
        Set.KeyFile = file;
        return true;
    }

    [RelayCommand]
    private async Task ChooseKey()
    {
        if (!await PickKeyAsync()) return;
        session.SaveBuildSettings();
        OnPropertyChanged(nameof(SignText));
    }

    // ---- Before that ----

    public bool Check { get => Set.Check; set { if (value == Set.Check) return; Set.Check = value; Save(); } }
    public bool StopAtErrors { get => Set.StopAtErrors; set { if (value == Set.StopAtErrors) return; Set.StopAtErrors = value; Save(); } }
    public bool WriteTiles { get => Set.WriteTiles; set { if (value == Set.WriteTiles) return; Set.WriteTiles = value; Save(); } }

    // ---- In Arma 3 ----

    public static IReadOnlyList<string> Starts { get; } = [Tr("On foot at the camera"), Tr("Open in Eden")];
    public static IReadOnlyList<string> Weathers { get; } = [Tr("Clear||weather"), Tr("Cloudy"), Tr("Rain"), Tr("Fog")];
    public int Start { get => (int)Set.Start; set { if (value < 0 || value == (int)Set.Start) return; Set.Start = (PlayStart)value; Save(); } }
    public int Weather { get => (int)Set.Weather; set { if (value < 0 || value == (int)Set.Weather) return; Set.Weather = (PlayWeather)value; Save(); } }
    public string Time
    {
        get => Set.Time;
        set
        {
            if (BuildSettings.Read(value) is { } t) { Set.Time = t.ToString("HH:mm", CultureInfo.InvariantCulture); session.SaveBuildSettings(); }
            OnPropertyChanged(); // what was typed gives way to the time in force
        }
    }
    public bool Windowed { get => Set.Windowed; set { if (value == Set.Windowed) return; Set.Windowed = value; Save(); } }

    public ObservableCollection<PlayMod> Mods { get; } = new();
    public string ModsText
    {
        get
        {
            var on = Mods.Where(m => m.IsOn).Select(m => m.Name).ToList();
            return Set.PlayWith.Count == 0 ? Tr("none") : on.Count == 0 ? $"{Set.PlayWith.Count}" : string.Join(", ", on);
        }
    }
    [ObservableProperty] private string modsNote = "";

    private async Task FillModsAsync()
    {
        filling = true;
        try
        {
            var found = await session.Arma.InstalledAsync();
            Mods.Clear();
            foreach (var m in found) Mods.Add(new PlayMod(m, Set.PlayWith.Contains(m.Folder, StringComparer.OrdinalIgnoreCase), OnModChanged));
            ModsNote = found.Count == 0 ? Tr("No mods are installed.") : "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ModsNote = e.Message; }
        finally { filling = false; }
        OnPropertyChanged(nameof(ModsText));
    }

    private void OnModChanged()
    {
        if (filling) return;
        Set.PlayWith = Mods.Where(m => m.IsOn).Select(m => m.Folder).ToList();
        session.SaveBuildSettings();
        OnPropertyChanged(nameof(ModsText));
    }

    /// <summary>Ticks the mods the terrain has something from, besides those ticked already.</summary>
    [RelayCommand]
    private async Task UseTerrainMods()
    {
        ModsNote = Tr("Looking…");
        try
        {
            var used = await session.ModsInUseAsync();
            filling = true;
            int there = 0;
            foreach (var m in Mods) if (used.Contains(m.Folder, StringComparer.OrdinalIgnoreCase)) { m.IsOn = true; there++; }
            filling = false;
            OnModChanged();
            ModsNote = there == 0 ? Tr("The terrain uses none of these.") : there == 1 ? Tr("1 is used by the terrain.") : Tr($"{there} are used by the terrain.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { ModsNote = e.Message; }
        finally { filling = false; }
    }

    // ---- Files for the game ----

    private GameFileState? ConfigState
    {
        get
        {
            if (session.AddonFolder is not { } folder) return null;
            var file = Path.Combine(folder, GameFiles.Config);
            return File.Exists(file) ? session.Written.IsOurs(file) ? GameFileState.Current : GameFileState.Yours : File.Exists(file + ".ignore") ? GameFileState.Yours : GameFileState.ToWrite;
        }
    }
    public string ConfigText => session.Terrain is null ? "" : ConfigState switch
    {
        null => Tr("no folder on the project drive"),
        GameFileState.ToWrite => Tr("not there yet"),
        GameFileState.Yours => Tr("yours, stays as it is"),
        _ => Tr("written by the editor"),
    };
    public bool ConfigIsMissing => session.Terrain is not null && ConfigState is null or GameFileState.ToWrite;

    private bool CanBuild() => IsIdle && !session.IsLoading;

    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task Settings() => session.AskTerrainSettingsAsync();
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task Play() => session.BuildAsync(BuildWish.PackAndPlay);
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task Pack() => session.BuildAsync(BuildWish.Pack);
    [RelayCommand(CanExecute = nameof(CanBuild))]
    private Task OnlyStart() => session.BuildAsync(BuildWish.OnlyPlay);
}
