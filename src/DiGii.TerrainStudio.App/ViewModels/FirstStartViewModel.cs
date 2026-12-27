using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>What the program found on this PC, shown once, before the first terrain.</summary>
public sealed partial class FirstStartViewModel : ObservableObject
{
    private readonly EditorSession session;
    private readonly SettingsViewModel settings;

    private readonly Action<string?>? guide;

    public FirstStartViewModel(EditorSession session, SettingsViewModel settings, Action<string?>? guide = null)
    {
        this.guide = guide;
        this.session = session;
        this.settings = settings;
        settings.PropertyChanged += OnSettings;
        Looked = LookAsync();
    }

    /// <summary>The packers are looked for; done when they are known.</summary>
    public Task Looked { get; }

    private async Task LookAsync()
    {
        await session.FindPackersAsync();
        OnPropertyChanged(string.Empty);
    }

    private void OnSettings(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => OnPropertyChanged(string.Empty);

    public bool HasGame => session.Arma.Game is not null;
    public string GameText => session.Arma.Game ?? Tr("Not found. It is needed to try a terrain in the game, and for the names of mods.");

    private string? Drive => session.Settings.EffectiveProjectDrive();
    public bool HasFiles => Drive is { } d && Directory.Exists(Path.Combine(d, "a3"));
    public string FilesText => HasFiles ? Tr($"{Drive} has them: models, textures and surfaces are read from there")
        : (Drive is { } d ? Tr($"There is no folder a3 in {d}.") : Tr("No project drive with a folder a3 was found.")) + Tr(" Without it, objects show as boxes and the ground without textures. Arma 3 Tools make the drive P:, and Mikero's Arma3P unpacks the game onto it.");

    private Formats.Build.BuildTools? Tools => session.Packers;
    public bool IsLooking => Tools is null;
    public bool HasPacker => Tools is { } t && (t.PboProject is not null || t.Hemtt is not null);
    public bool LacksPacker => !IsLooking && !HasPacker;
    public string PackerText => Tools switch
    {
        null => Tr("Looking…"),
        { PboProject: not null, Hemtt: not null } => Tr("pboProject and HEMTT were found"),
        { PboProject: not null } => Tr("pboProject was found. HEMTT works too."),
        { Hemtt: not null } => Tr("HEMTT was found. pboProject works too."),
        _ => Tr("Neither pboProject nor HEMTT was found. One of them is needed to bring a terrain into the game."),
    };

    public string Note => settings.FolderNote.Length > 0 ? settings.FolderNote : HasGame && HasFiles && !LacksPacker ? "" : Tr("You can start without them and choose them later.");
    public bool NoteWarns => settings.FolderNote.Length > 0;

    /// <summary>The page about the project drive and what else is needed.</summary>
    [RelayCommand] private void Guide() => guide?.Invoke("what-you-need");

    [RelayCommand] private Task Choose(string what) => settings.ChooseCommand.ExecuteAsync(what);

    /// <summary>Another language: the program starts anew in it and shows this window again.</summary>
    public int LanguageIndex
    {
        get => Texts.All.ToList().FindIndex(l => l.Code == Texts.Language);
        set
        {
            if (value < 0 || value == LanguageIndex || StartsAnew) return;
            StartsAnew = true;
            settings.LanguageIndex = value + 1;
            Leave?.Invoke();
        }
    }
    public static IReadOnlyList<string> Languages { get; } = [.. Texts.All.Select(l => l.Name)];
    public bool StartsAnew { get; private set; }
    public event Action? Leave;

    /// <summary>The window has been seen: it does not come again.</summary>
    public void Finish()
    {
        settings.PropertyChanged -= OnSettings;
        if (StartsAnew) return;
        session.Settings.FirstStartDone = true;
        session.Settings.Save();
    }
}
