using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Arma;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A mod, a DLC or a part of the game the terrain takes something from; or a heading above them.</summary>
public sealed class UsedRow
{
    public UsedRow(string heading) => Name = heading;

    public UsedRow(UsedSource source, IReadOnlyList<string> required)
    {
        Source = source;
        Name = source.Name;
        Missing = source.IsGame ? [] : source.Addons.Except(required, StringComparer.OrdinalIgnoreCase).ToList();
        Lacking = source.Files.Where(f => !f.OnDrive).ToList();
        KindText = source.IsGame ? "" : source.IsCreatorDlc ? "Creator DLC" : source.IsExpansion ? "DLC" : source.Mod is null ? Tr("not installed") : source.Mod.WorkshopId > 0 ? "Workshop" : Tr("mod");
    }

    public UsedSource? Source { get; }
    public string Name { get; }
    public string KindText { get; } = "";
    public bool IsHeading => Source is null;
    public bool IsSource => Source is not null;
    public string ObjectsText => Source is { Objects: > 0 } s ? N(s.Objects) : "";
    public string ModelsText => Source is { Models: > 0 } s ? N(s.Models) : Source is null ? "" : Tr("ground or roads");

    /// <summary>Addons of it that config.cpp does not require.</summary>
    public IReadOnlyList<string> Missing { get; } = [];

    /// <summary>What of it is not on the project drive.</summary>
    public IReadOnlyList<UsedFile> Lacking { get; } = [];

    public string StateText => Source is null || Source.IsGame && Lacking.Count == 0 ? "" : Lacking.Count > 0 ? Files(Lacking.Count) + Tr(" not on the project drive")
        : Missing.Count > 0 ? Tr("not in config.cpp") : Source.Addons.Count == 0 ? Tr("addon unknown") : Tr("in config.cpp");
    public bool IsGap => Lacking.Count > 0 || Missing.Count > 0;

    internal static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
    internal static string Files(int n) => n == 1 ? Tr("1 file") : N(n) + Tr(" files");
}

/// <summary>An addon name config.cpp has or needs.</summary>
public sealed record UsedAddon(string Name, bool IsThere, bool IsGuess)
{
    public bool IsMissing => !IsThere;
    public string? Tip => IsGuess ? Tr("The DLC is encrypted: this is the name of its file, which is usually but not always what the addon is called. Look the object up in the game's editor to be sure.") : IsThere ? Tr("config.cpp requires it") : Tr("config.cpp does not require it yet");
}

/// <summary>A model or texture of the shown mod.</summary>
public sealed record UsedModel(string Count, string Name, string Path, bool OnDrive);

/// <summary>
/// The window that tells what the terrain uses of mods and DLCs: what players need, what config.cpp has to require, and which
/// models are not on the project drive.
/// </summary>
public sealed partial class UsedContentViewModel : ObservableObject, IDisposable
{
    private readonly EditorSession session;
    private readonly CancellationTokenSource stop = new();
    private GameClasses? classes;
    private UsedContent? used;

    public UsedContentViewModel(EditorSession session)
    {
        this.session = session;
        Loaded = LoadAsync();
    }

    /// <summary>Looking everything up; the list is there when it is done.</summary>
    public Task Loaded { get; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsBusy))] private string busyText = Tr("Reading the addons of the game and the mods…");
    [ObservableProperty] private double busyPart;
    public bool IsBusy => BusyText.Length > 0;

    private async Task LoadAsync()
    {
        try
        {
            classes ??= await session.Arma.LoadAsync(new Progress<double>(p => BusyPart = 100 * p), stop.Token);
            await LookAsync();
        }
        catch (OperationCanceledException) { return; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { session.Error(Tr("Could not look up the mods: ") + e.Message); }
        BusyText = "";
    }

    private async Task LookAsync()
    {
        if (session.Terrain is not { } t || session.Drive is not { } drive) { Summary = Tr("There is no project drive, so nothing can be looked up."); return; }
        var world = t.World.Snapshot();
        string? keep = Selected?.Name;
        var token = stop.Token;
        used = await Task.Run(() => new UsedContent(world, classes!, drive, token), token);
        Rows.Clear();
        var mods = used.Mods.ToList();
        if (mods.Count > 0) Rows.Add(new UsedRow(Tr("Mods and DLCs")));
        foreach (var s in mods) Rows.Add(new UsedRow(s, used.Required));
        var game = used.Sources.Where(s => s.IsGame).ToList();
        if (game.Count > 0) Rows.Add(new UsedRow(Tr("Part of every Arma 3 installation")));
        foreach (var s in game) Rows.Add(new UsedRow(s, used.Required));

        int dlcs = mods.Count(m => m.IsCreatorDlc || m.IsExpansion), others = mods.Count - dlcs;
        Summary = mods.Count == 0 ? (used.Sources.Count == 0 ? Tr("Nothing is placed on the terrain yet.") : Tr("Everything comes from Arma 3 itself: players need no mod besides the terrain."))
            : Tr("Players need ") + string.Join(Tr(" and "), new[] { others == 0 ? "" : others == 1 ? Tr("1 mod") : Tr($"{others} mods"), dlcs == 0 ? "" : dlcs == 1 ? Tr("1 DLC") : Tr($"{dlcs} DLCs") }.Where(s => s.Length > 0)) + Tr(" besides the terrain.");
        HasMods = mods.Count > 0;
        ConfigLine = used.RequiredAddonsLine();
        int lack = used.NotRequired.Count;
        ConfigText = used.ConfigFile is null ? (mods.Count == 0 ? Tr("The terrain has no config.cpp yet.") : Tr("The terrain has no config.cpp yet. When you write it, it needs this line:"))
            : lack == 0 ? Tr("config.cpp requires every addon the terrain uses.") : lack == 1 ? Tr("config.cpp lacks 1 addon. With it the line reads:") : Tr($"config.cpp lacks {lack} addons. With them the line reads:");
        IsConfigFine = used.ConfigFile is not null && lack == 0;
        HasConfigLine = lack > 0;
        HasConfig = used.ConfigFile is not null;
        Selected = Rows.FirstOrDefault(r => r.IsSource && r.Name == keep) ?? Rows.FirstOrDefault(r => r.IsSource);
        foreach (var name in new[] { nameof(ConfigPath) }) OnPropertyChanged(name);
        CopyModsCommand.NotifyCanExecuteChanged();
    }

    public ObservableCollection<UsedRow> Rows { get; } = new();
    [ObservableProperty] private string summary = "";
    [ObservableProperty] private bool hasMods;

    // ---- config.cpp: only read, its owner writes it ----

    [ObservableProperty] private string configText = "";
    [ObservableProperty] private string configLine = "";
    [ObservableProperty] private bool isConfigFine;
    [ObservableProperty] private bool hasConfigLine;
    [ObservableProperty] private bool hasConfig;
    public string? ConfigPath => used?.ConfigFile;
    [RelayCommand] private void ShowConfig() { if (used?.ConfigFile is { } file) session.Dialogs?.ShowFolder(file); }

    /// <summary>What was copied, until something else is.</summary>
    [ObservableProperty] private string copied = "";

    [RelayCommand]
    private async Task CopyLine()
    {
        if (used is null || session.Dialogs is not { } d) return;
        await d.CopyTextAsync(ConfigLine);
        Copied = Tr("Copied. Paste it over the requiredAddons line of config.cpp.");
    }

    [RelayCommand(CanExecute = nameof(HasMods))]
    private async Task CopyMods()
    {
        if (used is null || session.Dialogs is not { } d) return;
        await d.CopyTextAsync(used.ModList());
        Copied = Tr("Copied the names with their Workshop pages.");
    }

    // ---- The one shown on the right ----

    [ObservableProperty] private UsedRow? selected;
    public ObservableCollection<UsedAddon> Addons { get; } = new();
    public ObservableCollection<UsedModel> Files { get; } = new();
    public bool HasAddons => Addons.Count > 0;
    public string AddonsNote => Selected?.Source is not { } s || s.IsGame ? "" : s.Addons.Count > 0 ? "" : Tr("No config of it was found, so the addon's name is unknown.");
    public string AboutText => Selected?.Source is not { } s ? "" : s.IsGame ? Tr("Always loaded, nothing to require")
        : s.IsExpansion ? Tr("Players need to own it and switch it on in the launcher") : s.IsCreatorDlc ? Tr("Creator DLC: players need to own it") : s.Mod is null ? Tr("No installed mod has these files") : s.Mod.WorkshopId > 0 ? "Steam Workshop" : s.Mod.Folder;
    public bool HasPage => Selected?.Source?.Mod?.WorkshopId > 0;
    public bool HasObjects => Selected?.Source?.Objects > 0;
    public bool CanAdd => Selected is { Lacking.Count: > 0, Source: { IsGame: false, Mod: not null, Guessed: false } };
    public string LackText => Selected is { Lacking.Count: > 0 and var n } r ? UsedRow.Files(n) + (n == 1 ? Tr(" is") : Tr(" are")) + Tr(" not on the project drive") + (r.Source!.Guessed ? Tr(". The DLC is encrypted: its models cannot be shown here.") : r.Source.IsGame ? Tr(". Unpack the game's data again.") : ".") : "";
    public bool HasLack => LackText.Length > 0;

    partial void OnSelectedChanged(UsedRow? value)
    {
        Addons.Clear();
        Files.Clear();
        if (value?.Source is { } s)
        {
            if (!s.IsGame) foreach (var a in s.Addons) Addons.Add(new(a, !value.Missing.Contains(a), s.Guessed));
            foreach (var f in s.Files) Files.Add(new(f.Kind switch { UseKind.Ground => Tr("ground"), UseKind.Road => Tr("road"), _ => UsedRow.N(f.Objects) }, f.Path[(f.Path.LastIndexOf('\\') + 1)..].Replace(".p3d", "", StringComparison.OrdinalIgnoreCase), f.Path, f.OnDrive));
        }
        foreach (var name in new[] { nameof(HasAddons), nameof(AddonsNote), nameof(AboutText), nameof(HasPage), nameof(HasObjects), nameof(CanAdd), nameof(LackText), nameof(HasLack) }) OnPropertyChanged(name);
    }

    [RelayCommand] private void OpenPage() { if (Selected?.Source?.Mod is { WorkshopId: > 0 } m) session.Dialogs?.OpenPage(ArmaFolders.WorkshopPage(m.WorkshopId)); }

    /// <summary>The window closes.</summary>
    public event Action? Done;

    /// <summary>Selects its objects in the scene, to look at or to replace them.</summary>
    [RelayCommand]
    private void SelectObjects()
    {
        if (Selected?.Source is not { } s) return;
        session.SelectAllOf(s.Files.Where(f => f.Kind == UseKind.Object).Select(f => f.Path));
        Done?.Invoke();
    }

    /// <summary>Puts the missing files on the project drive.</summary>
    [RelayCommand]
    private async Task Add()
    {
        if (Selected is not { } row || classes is null) return;
        try { if (await session.AskUnpackAsync(classes, row.Lacking.Select(f => f.Path).ToList()) != UnpackOutcome.Nothing) await LookAsync(); }
        catch (OperationCanceledException) { }
    }

    public void Dispose() => stop.Cancel();
}
