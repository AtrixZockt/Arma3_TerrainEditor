using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>How far it is with a newer version.</summary>
public enum UpdateState { NotLooked, Looking, Newest, Found, Loading, Ready, Failed }

/// <summary>Newer versions of the program: the note in the title bar and the page in the settings.</summary>
public sealed partial class UpdatesViewModel(EditorSession session, IFileDialogs? dialogs, IUpdates? source) : ObservableObject
{
    public static string Version { get; } = typeof(UpdatesViewModel).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";
    public string ThisVersion => Version;

    private AppSettings S => session.Settings;
    private bool Can => source is { CanUpdate: true };

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasNote), nameof(NoteText), nameof(Title), nameof(SubTitle), nameof(GoText), nameof(StateText), nameof(IsGood), nameof(ActionText), nameof(NewsTitle), nameof(News), nameof(HasNews)), NotifyCanExecuteChangedFor(nameof(LookCommand), nameof(GoCommand))]
    private UpdateState state;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(NoteText), nameof(SubTitle), nameof(StateText))] private int percent;

    /// <summary>The newer version, once one was found.</summary>
    public NewVersion? Newer { get; private set; }
    private DateTime looked;

    /// <summary>What went wrong with the last button pressed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SubTitle))] private string trouble = "";

    // ---- The note in the title bar ----

    public bool HasNote => State is UpdateState.Found or UpdateState.Loading or UpdateState.Ready;
    [ObservableProperty] private bool isOpen;
    public string NoteText => State switch { UpdateState.Ready => Tr($"Version {Newer?.Version} is ready"), UpdateState.Loading => Tr($"Loading {Newer?.Version}, {Percent}%"), _ => Tr($"Version {Newer?.Version} is out") };
    public string Title => State == UpdateState.Ready ? Tr($"Version {Newer?.Version} is ready") : Tr($"Version {Newer?.Version} is out");
    public string SubTitle => Trouble.Length > 0 ? Trouble : State switch
    {
        UpdateState.Ready => Tr("It is installed when you close the program."),
        UpdateState.Loading => Tr($"It is being loaded, {Percent}%."),
        _ => Tr($"You have {Version}."),
    };
    public string GoText => State == UpdateState.Ready ? Tr("Restart now") : Tr("Install");

    [RelayCommand] private void Flip() => IsOpen = !IsOpen;
    [RelayCommand] private void Later() => IsOpen = false;

    /// <summary>Loads the version found, or with one ready asks the window to close: the program starts again as the new one.</summary>
    [RelayCommand(CanExecute = nameof(CanGo))]
    private async Task Go()
    {
        if (State != UpdateState.Ready) { await LoadAsync(); return; }
        if (source!.RunsTwice) { Trouble = Tr("The program is open twice. Close the other window first."); return; }
        Trouble = "";
        IsOpen = false;
        Restart();
    }

    /// <summary>The program ends and starts again, as the newer version if one is ready.</summary>
    public void Restart()
    {
        WantsRestart = true;
        RestartWanted?.Invoke();
    }
    private bool CanGo() => State is UpdateState.Found or UpdateState.Ready;

    /// <summary>The window is asked to close, so that the program can start anew.</summary>
    public event Action? RestartWanted;
    public bool WantsRestart { get; set; }

    // ---- The page in the settings ----

    public string StateText => !Can ? Tr("Only the installed program can look for one") : State switch
    {
        UpdateState.NotLooked => Tr("Not looked yet"),
        UpdateState.Looking => Tr("Looking…"),
        UpdateState.Newest => Tr($"You have it, looked {(looked.Date == DateTime.Today ? Tr("today") : Tr("on ") + looked.ToString(Tr("d MMMM"), Texts.Culture))} at {looked:HH:mm}"),
        UpdateState.Found => $"{Newer?.Version}",
        UpdateState.Loading => Tr($"{Newer?.Version}, loading, {Percent}%"),
        UpdateState.Ready => Tr($"{Newer?.Version}, installed when you close"),
        _ => Tr("GitHub could not be reached"),
    };
    public bool IsGood => State is UpdateState.Found or UpdateState.Loading or UpdateState.Ready;
    public string ActionText => State switch { UpdateState.Ready => Tr("Restart now"), UpdateState.Found or UpdateState.Loading => Tr("Install"), _ => Tr("Look now") };

    [RelayCommand(CanExecute = nameof(CanLook))]
    private Task Look() => State is UpdateState.Found or UpdateState.Ready ? Go() : LookAsync();
    private bool CanLook() => Can && State is not (UpdateState.Looking or UpdateState.Loading);

    public static IReadOnlyList<string> Wishes { get; } = [Tr("Install it when I close the program"), Tr("Only tell me"), Tr("Do not look for one")];
    public int WishIndex
    {
        get => (int)S.Updates;
        set
        {
            if (value < 0 || value == (int)S.Updates) return;
            S.Updates = (UpdateWish)value;
            S.Save();
            OnPropertyChanged(nameof(WishChanged));
            OnPropertyChanged();
            if (S.Updates == UpdateWish.Install && State == UpdateState.Found) _ = LoadAsync();
        }
    }
    public bool WishChanged => S.Updates != UpdateWish.Install;

    public bool TestVersions { get => S.TestVersions; set { if (S.TestVersions == value) return; S.TestVersions = value; S.Save(); OnPropertyChanged(); } }

    [RelayCommand]
    private void Reset(string what)
    {
        if (what == "wish") WishIndex = 0;
        if (what == "tests") TestVersions = false;
    }

    /// <summary>What is new in the newer version, or in this one: its notes lie beside the program.</summary>
    public IReadOnlyList<string> News => Newer is { } n && IsGood ? Some(n.News) : own ??= Some(Own());
    public bool HasNews => News.Count > 0;
    public string NewsTitle => IsGood ? Tr($"What is new in {Newer?.Version}") : Tr($"What was new in {Version}");
    private IReadOnlyList<string>? own;
    private static IReadOnlyList<string> Some(IReadOnlyList<string> all) => all.Count <= 10 ? all : [.. all.Take(9), Tr($"and {all.Count - 9} more")];
    private static IReadOnlyList<string> Own()
    {
        try { return VelopackUpdates.NewsIn(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "whats-new.md"))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    [RelayCommand] private void ShowAll() => dialogs?.OpenPage(VelopackUpdates.Project + "/releases");

    // ---- Doing it ----

    /// <summary>At the start, unless the settings say not to.</summary>
    public Task StartAsync() => Can && S.Updates != UpdateWish.Never ? LookAsync() : Task.CompletedTask;

    private async Task LookAsync()
    {
        if (!Can || State is UpdateState.Looking or UpdateState.Loading) return;
        State = UpdateState.Looking;
        try
        {
            Newer = await source!.LookAsync(S.TestVersions);
            looked = DateTime.Now;
            State = Newer is null ? UpdateState.Newest : UpdateState.Found;
        }
        catch (Exception e) // no network, GitHub's limit, a proxy: whatever it is, the editor works without
        {
            session.Info(Tr("Newer versions could not be looked for: ") + e.Message);
            State = UpdateState.Failed;
        }
        if (State == UpdateState.Found && S.Updates == UpdateWish.Install) await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (State != UpdateState.Found) return;
        Trouble = "";
        Percent = 0;
        State = UpdateState.Loading;
        try
        {
            await source!.LoadAsync(p => Avalonia.Threading.Dispatcher.UIThread.Post(() => Percent = p));
            session.Info(Tr($"Version {Newer?.Version} is loaded and is installed when the program is closed."));
            State = UpdateState.Ready;
        }
        catch (Exception e)
        {
            session.Warn(Tr($"Version {Newer?.Version} could not be loaded: ") + e.Message);
            Trouble = Tr("It could not be loaded. Try again later.");
            State = UpdateState.Found;
        }
    }

    /// <summary>The program ends: with a version ready it is exchanged now, and that starts it again if this was wanted.</summary>
    public bool Finish()
    {
        if (State != UpdateState.Ready || source!.RunsTwice) return false;
        try { source.InstallAtExit(WantsRestart); return true; }
        catch (Exception e) { session.Warn(Tr("The new version could not be installed: ") + e.Message); return false; }
    }
}
