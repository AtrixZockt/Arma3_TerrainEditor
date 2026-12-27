using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>How the window that adds mods to the project drive was left.</summary>
public enum UnpackOutcome
{
    /// <summary>There was nothing to add.</summary>
    Nothing,
    Cancelled,
    /// <summary>Go on without the mods.</summary>
    Skipped,
    Done,
}

/// <summary>A mod that can be added.</summary>
public sealed partial class UnpackRow(UnpackMod mod) : ObservableObject
{
    public UnpackMod Mod { get; } = mod;
    public string Name => Mod.Mod.Name;
    public string NeededText { get; } = UnpackViewModel.Size(mod.NeededBytes);
    public string WholeText { get; } = UnpackViewModel.Size(mod.AllBytes);
    public string Tip { get; } = Tr($"{mod.NeededFiles.ToString("N0", CultureInfo.InvariantCulture)} files are needed: the models with their textures and materials.\nThe whole mod: {mod.All.Sum(a => a.Files).ToString("N0", CultureInfo.InvariantCulture)} files that are not on the project drive yet, in {mod.All.Count} addons.\n{mod.Mod.Folder}");
    [ObservableProperty] private bool isTicked = true;
}

/// <summary>
/// The window that puts mods on the project drive: only the files that are needed, or the whole mod. Nothing that is on the
/// drive already is touched.
/// </summary>
public sealed partial class UnpackViewModel : ObservableObject, IDisposable
{
    private readonly ProjectDrive drive;
    private readonly string? then;
    private readonly CancellationTokenSource stop = new();

    public UnpackViewModel(GameClasses classes, IReadOnlyCollection<string> files, ProjectDrive drive, string? own, string? then)
    {
        this.drive = drive;
        this.then = then;
        Drive = drive.Root;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(drive.Root))!).AvailableFreeSpace; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { free = long.MaxValue; }
        Planned = PlanAsync(classes, files, own);
    }

    /// <summary>Looking up what is needed; the list is there when it is done.</summary>
    public Task Planned { get; }

    private async Task PlanAsync(GameClasses classes, IReadOnlyCollection<string> files, string? own)
    {
        try
        {
            var token = stop.Token;
            var plan = await Task.Run(() => ModUnpacker.Plan(classes, files, drive, own, token), token);
            foreach (var m in plan)
            {
                var row = new UnpackRow(m);
                row.PropertyChanged += (_, _) => Tell();
                Rows.Add(row);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Problem = e.Message; }
        IsLooking = false;
        Tell();
    }

    public ObservableCollection<UnpackRow> Rows { get; } = new();
    public string Drive { get; }
    private readonly long free;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChoose))] private bool isLooking = true;

    /// <summary>All of the ticked mods; otherwise only the files that are needed.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OnlyNeeded))] private bool whole;
    partial void OnWholeChanged(bool value) => Tell();
    public bool OnlyNeeded { get => !Whole; set => Whole = !value; }

    public bool CanChoose => !IsLooking && !IsBusy && Result is null;

    private IEnumerable<UnpackRow> Chosen => Rows.Where(r => r.IsTicked);
    private long Bytes => Chosen.Sum(r => Whole ? r.Mod.AllBytes : r.Mod.NeededBytes);
    private bool Fits => Bytes + (200L << 20) < free;

    public string SumText => IsLooking ? Tr("Looking up which files are needed…")
        : Problem.Length > 0 ? ""
        : Result is { } r ? Tr($"{r.Files.ToString("N0", CultureInfo.InvariantCulture)} files added, {Size(r.Bytes)}")
        : IsBusy ? Tr($"{Size(done)} of {Size(Bytes)}  {at}")
        : Tr($"{Size(Bytes)} to add, {(free == long.MaxValue ? "" : Size(free) + Tr(" free on "))}{Drive}");
    public bool IsTooMuch => CanChoose && !Fits;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProblem))] private string problem = "";
    public bool HasProblem => Problem.Length > 0;

    public string AddText => Result is not null ? then is null ? Tr("Close") : char.ToUpperInvariant(then[0]) + then[1..] : then is null ? Tr("Add") : Tr("Add and ") + then;
    public string SkipText => then is null ? "" : char.ToUpperInvariant(then[0]) + then[1..] + Tr(" without");
    public bool CanSkip => then is not null && !IsBusy && Result is null;
    public string CancelText => IsBusy ? Tr("Stop") : Tr("Cancel");

    // ---- Doing it ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanChoose))] private bool isBusy;
    [ObservableProperty] private double progress;
    private long done;
    private string at = "";

    public UnpackResult? Result { get; private set; }

    /// <summary>Files may have been written, also when it was stopped later.</summary>
    public bool Started { get; private set; }
    public UnpackOutcome Outcome { get; private set; } = UnpackOutcome.Cancelled;

    /// <summary>The window closes.</summary>
    public event Action? Done;

    private bool CanAdd() => !IsLooking && !IsBusy && (Result is not null || Chosen.Any() && Fits);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task Add()
    {
        if (Result is not null) { Done?.Invoke(); return; } // what went wrong has been read
        var addons = Chosen.SelectMany(r => Whole ? r.Mod.All : r.Mod.Needed).ToList();
        long all = Math.Max(1, Bytes);
        IsBusy = Started = true;
        Tell();
        var token = stop.Token;
        var said = new Progress<(long Bytes, string Addon)>(p => { if (Result is null) { (done, at) = p; Progress = 100.0 * done / all; OnPropertyChanged(nameof(SumText)); } });
        try
        {
            Result = await Task.Run(() => ModUnpacker.Unpack(addons, drive, said, token));
            Outcome = UnpackOutcome.Done;
        }
        catch (OperationCanceledException)
        {
            Outcome = UnpackOutcome.Cancelled; // whole files that came stay: they are used next time
            Done?.Invoke();
            return;
        }
        finally { IsBusy = false; }
        if (Result.Problems.Count > 0)
        {
            Problem = string.Join("\n", Result.Problems.Take(6)) + (Result.Problems.Count > 6 ? Tr($"\nand {Result.Problems.Count - 6} more, listed in the console") : "");
            Tell();
            OnPropertyChanged(nameof(CanChoose));
            return;
        }
        Done?.Invoke();
    }

    [RelayCommand]
    private void Skip()
    {
        Outcome = UnpackOutcome.Skipped;
        Done?.Invoke();
    }

    /// <summary>Stops what is running; otherwise closes the window.</summary>
    [RelayCommand]
    private void Cancel()
    {
        stop.Cancel();
        if (!IsBusy) Done?.Invoke();
    }

    private void Tell()
    {
        OnPropertyChanged(nameof(SumText));
        OnPropertyChanged(nameof(IsTooMuch));
        OnPropertyChanged(nameof(AddText));
        OnPropertyChanged(nameof(CanSkip));
        OnPropertyChanged(nameof(CancelText));
        AddCommand.NotifyCanExecuteChanged();
    }

    internal static string Size(long bytes) => bytes switch
    {
        >= 10L << 30 => (bytes / (double)(1L << 30)).ToString("0", CultureInfo.InvariantCulture) + " GB",
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        >= 10L << 20 => (bytes / (double)(1L << 20)).ToString("0", CultureInfo.InvariantCulture) + " MB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        _ => Math.Max(bytes == 0 ? 0 : 1, bytes >> 10).ToString(CultureInfo.InvariantCulture) + " kB",
    };

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }
}
