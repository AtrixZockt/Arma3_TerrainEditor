using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Collections;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Formats.Build;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What was asked for.</summary>
public enum BuildWish { Pack, PackAndPlay, OnlyPlay }

public enum BuildStepState { Waiting, Running, Done, Failed, Skipped }

/// <summary>The steps of a build, in their order.</summary>
public enum BuildStepKind { Check, Tiles, World, Files, Pack, Play }

public sealed partial class BuildStep(BuildStepKind kind, string name) : ObservableObject
{
    private Stopwatch? clock;

    public BuildStepKind Kind { get; } = kind;
    public string Name { get; } = name;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsWaiting), nameof(IsRunning), nameof(IsDone), nameof(IsFailed), nameof(TimeText))] private BuildStepState state;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimeText))] private double seconds;

    public bool IsWaiting => State is BuildStepState.Waiting or BuildStepState.Skipped;
    public bool IsRunning => State == BuildStepState.Running;
    public bool IsDone => State == BuildStepState.Done;
    public bool IsFailed => State == BuildStepState.Failed;
    public string TimeText => State is BuildStepState.Waiting or BuildStepState.Skipped || Kind == BuildStepKind.Play ? "" : State == BuildStepState.Running && Seconds < 1 ? "…" : BuildRun.Duration(Seconds);

    internal void Begin() { clock = Stopwatch.StartNew(); Seconds = 0; State = BuildStepState.Running; }
    internal void Tick() { if (IsRunning && clock is not null) Seconds = clock.Elapsed.TotalSeconds; }
    internal void End(BuildStepState state) { if (clock is not null) Seconds = clock.Elapsed.TotalSeconds; State = state; }
}

/// <summary>One build: its steps, what came of it and what the packer said. Kept beside the settings, the last ten of every terrain.</summary>
public sealed partial class BuildRun : ObservableObject
{
    private static readonly string[] Names = [Tr("Check the terrain"), Tr("Ground tiles"), Tr("World file"), Tr("Files for the game"), Tr("Pack"), Tr("Start Arma 3")];

    public BuildRun(BuildWish wish, DateTime started)
    {
        Wish = wish;
        Started = started;
        Steps = Names.Select((n, i) => new BuildStep((BuildStepKind)i, i == (int)BuildStepKind.Play && wish == BuildWish.Pack ? n + Tr(" (not asked for)") : n)).ToArray();
        foreach (var s in Steps)
            if (wish == BuildWish.Pack ? s.Kind == BuildStepKind.Play : wish == BuildWish.OnlyPlay && s.Kind != BuildStepKind.Play) s.State = BuildStepState.Skipped;
    }

    public BuildWish Wish { get; }
    public DateTime Started { get; }
    public IReadOnlyList<BuildStep> Steps { get; }
    public ObservableCollection<BuildMessage> Messages { get; } = new();

    public BuildStep this[BuildStepKind kind] => Steps[(int)kind];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsGood), nameof(IsBad), nameof(When), nameof(TimeText))] private bool isRunning;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsGood), nameof(IsBad), nameof(TimeText))] private bool success;
    /// <summary>"Packed Meravos.pbo, 93.6 MB".</summary>
    [ObservableProperty] private string said = "";
    /// <summary>The packed file, when there is one.</summary>
    [ObservableProperty] private string? file;

    public bool IsGood => !IsRunning && Success;
    public bool IsBad => !IsRunning && !Success;

    /// <summary>"Now", "Today, 16:20", "Yesterday, 18:37", "20 December, 21:05".</summary>
    public string When => IsRunning ? Tr("Now") : (DateTime.Now.Date - Started.Date).Days switch { 0 => Tr("Today"), 1 => Tr("Yesterday"), _ => Day(Started) } + Started.ToString(", HH:mm", CultureInfo.InvariantCulture);
    public string TimeText => IsRunning ? "" : !Success ? Tr("failed") : Duration(Steps.Sum(s => s.Kind == BuildStepKind.Play ? 0 : s.Seconds));

    public static string Day(DateTime d) => d.ToString(d.Year == DateTime.Now.Year ? Tr("d MMMM") : Tr("d MMMM yyyy"), Texts.Culture);
    public static string Duration(double seconds) => seconds < 60 ? $"{(int)Math.Round(seconds)} s" : $"{(int)Math.Round(seconds) / 60}:{(int)Math.Round(seconds) % 60:00}";

    // ---- What the packer said ----

    private readonly List<string> fresh = new();
    private AvaloniaList<string>? lines;
    private string? stored; // its file, until it is looked at

    /// <summary>The whole log; that of an earlier build is read when it is asked for.</summary>
    public AvaloniaList<string> Log
    {
        get
        {
            if (lines is not null) return lines;
            lines = new();
            try { if (stored is not null && System.IO.File.Exists(stored)) lines.AddRange(System.IO.File.ReadLines(stored)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { lines.Add(Tr("The log could not be read: ") + e.Message); }
            return lines;
        }
    }

    /// <summary>From any thread; <see cref="Tick"/> shows it.</summary>
    internal void Say(string line) { lock (fresh) fresh.Add(line); }

    /// <summary>Several times a second while it runs: the clock of the step, and what was said since.</summary>
    internal void Tick()
    {
        foreach (var s in Steps) s.Tick();
        string[] more;
        lock (fresh) { more = [.. fresh]; fresh.Clear(); }
        if (more.Length > 0) Log.AddRange(more);
    }

    // ---- Keeping it ----

    private sealed record Saved(BuildWish Wish, DateTime Started, bool Success, string Said, string? File, List<(BuildStepState State, double Seconds)> Steps, List<BuildMessage> Messages);
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, WriteIndented = true };

    internal void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        var name = Path.Combine(folder, Started.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture));
        System.IO.File.WriteAllLines(name + ".log", Log);
        System.IO.File.WriteAllText(name + ".json", JsonSerializer.Serialize(new Saved(Wish, Started, Success, Said, File, Steps.Select(s => (s.State, s.Seconds)).ToList(), Messages.ToList()), Json));
        foreach (var old in Directory.GetFiles(folder, "????????_??????_???.json").OrderByDescending(f => f, StringComparer.Ordinal).Skip(10))
        {
            System.IO.File.Delete(old);
            System.IO.File.Delete(Path.ChangeExtension(old, ".log"));
        }
    }

    /// <summary>The builds kept in a folder, the newest first.</summary>
    internal static IReadOnlyList<BuildRun> Load(string folder)
    {
        var made = new List<BuildRun>();
        if (!Directory.Exists(folder)) return made;
        foreach (var file in Directory.GetFiles(folder, "????????_??????_???.json").OrderByDescending(f => f, StringComparer.Ordinal).Take(10))
        {
            try
            {
                if (JsonSerializer.Deserialize<Saved>(System.IO.File.ReadAllText(file), Json) is not { } s) continue;
                var run = new BuildRun(s.Wish, s.Started) { Success = s.Success, Said = s.Said, File = s.File, stored = Path.ChangeExtension(file, ".log") };
                foreach (var (step, was) in run.Steps.Zip(s.Steps)) (step.State, step.Seconds) = was;
                foreach (var m in s.Messages) run.Messages.Add(m);
                made.Add(run);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return made;
    }
}
