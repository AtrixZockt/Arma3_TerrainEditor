using System.ComponentModel;
using Avalonia.Collections;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats.Build;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>How messages of a build look, for the view.</summary>
public static class BuildLook
{
    private static readonly IBrush Good = new ImmutableSolidColorBrush(0xFF7CC27F), Bad = new ImmutableSolidColorBrush(0xFFEC7A70), Warn = new ImmutableSolidColorBrush(0xFFE5B45C), Info = new ImmutableSolidColorBrush(0xFF8FB4D8);

    public static readonly IValueConverter Icon = new FuncValueConverter<BuildLevel, Geometry>(l => l switch { BuildLevel.Good => Icons.Check, BuildLevel.Bad => Icons.Cross, BuildLevel.Warning => Icons.Warning, _ => Icons.Info });
    public static readonly IValueConverter Colour = new FuncValueConverter<BuildLevel, IBrush>(l => l switch { BuildLevel.Good => Good, BuildLevel.Bad => Bad, BuildLevel.Warning => Warn, _ => Info });
    public static readonly IValueConverter HasButton = new FuncValueConverter<BuildAction, bool>(a => a != BuildAction.None);
    /// <summary>The button that puts it right, not one that only shows something.</summary>
    public static readonly IValueConverter IsRemedy = new FuncValueConverter<BuildAction, bool>(a => a is BuildAction.PackWithHemtt or BuildAction.MountDrive);
    public static readonly IValueConverter Button = new FuncValueConverter<BuildAction, string>(a => a switch
    {
        BuildAction.PackWithHemtt => Tr("Pack with HEMTT"),
        BuildAction.MountDrive => Tr("Set up the drive"),
        BuildAction.TerrainSettings => Tr("Terrain settings…"),
        BuildAction.UsedContent => Tr("Mods used…"),
        BuildAction.Airfields => Tr("Airfields"),
        BuildAction.ShowInstaller => Tr("Show the installer"),
        BuildAction.ShowTarget => Tr("Show the file"),
        _ => Tr("Show"),
    });
}

/// <summary>The Build panel below the scene: the steps of a build, what came of it, and the ones before.</summary>
public sealed partial class BuildViewModel : Tool
{
    private readonly EditorSession session;

    public BuildViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Build";
        Title = "Build";
        session.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(EditorSession.CurrentBuild):
                    ShowLog = false;
                    Run = session.CurrentBuild;
                    break;
                case nameof(EditorSession.IsBuilding):
                    foreach (var c in new IRelayCommand[] { CancelCommand, TryAgainCommand, ActCommand }) c.NotifyCanExecuteChanged();
                    break;
            }
        };
        session.Builds.CollectionChanged += (_, _) =>
        {
            if (Run is null || !session.Builds.Contains(Run)) Run = session.Builds.FirstOrDefault();
            OnPropertyChanged(nameof(HasBuilds));
        };
        Run = session.Builds.FirstOrDefault();
    }

    public EditorSession Session => session;
    public bool HasBuilds => session.Builds.Count > 0;

    /// <summary>The build that is looked at.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRun), nameof(Log))] private BuildRun? run;
    public bool HasRun => Run is not null;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowMessages), nameof(Log))] private bool showLog;
    public bool ShowMessages => !ShowLog;

    /// <summary>The log is read only when it is asked for.</summary>
    public AvaloniaList<string>? Log => ShowLog ? Run?.Log : null;

    public string SayText => Run is not { } r ? "" : r.IsRunning ? (r.Steps.FirstOrDefault(s => s.IsRunning)?.Name is { } step ? step + "…" : "") : r.Said;
    public bool SayIsBad => Run?.IsBad == true;
    public bool CanStop => Run?.IsRunning == true;
    public bool HasFile => Run is { IsGood: true, File: not null };
    public bool CanTryAgain => SayIsBad && Run == session.Builds.FirstOrDefault();

    partial void OnRunChanged(BuildRun? oldValue, BuildRun? newValue)
    {
        Follow(oldValue, false);
        Follow(newValue, true);
        Say();
    }

    private void Follow(BuildRun? r, bool on)
    {
        if (r is null) return;
        if (on) r.PropertyChanged += OnRun; else r.PropertyChanged -= OnRun;
        foreach (var s in r.Steps) if (on) s.PropertyChanged += OnRun; else s.PropertyChanged -= OnRun;
    }

    private void OnRun(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BuildStep.State) or nameof(BuildRun.IsRunning) or nameof(BuildRun.Said) or nameof(BuildRun.Success) or nameof(BuildRun.File)) Say();
    }

    private void Say()
    {
        foreach (var n in new[] { nameof(SayText), nameof(SayIsBad), nameof(CanStop), nameof(HasFile), nameof(CanTryAgain) }) OnPropertyChanged(n);
    }

    [RelayCommand]
    private void Messages() => ShowLog = false;
    [RelayCommand]
    private void FullLog() => ShowLog = true;

    private bool IsIdle() => !session.IsBuilding;
    private bool IsBusy() => session.IsBuilding;

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private Task Cancel() => session.CancelBuildAsync();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task TryAgain() => session.BuildAsync(Run?.Wish ?? BuildWish.Pack);

    [RelayCommand]
    private void ShowFile() { if (Run?.File is { } f) session.Dialogs?.ShowFolder(f); }

    public Task CopyAsync(IEnumerable<string> lines) => session.Dialogs?.CopyTextAsync(string.Join(Environment.NewLine, lines)) ?? Task.CompletedTask;

    /// <summary>The button of a message.</summary>
    [RelayCommand]
    private async Task Act(BuildMessage m)
    {
        switch (m.Action)
        {
            case BuildAction.ShowChecks:
                session.WantPanel("Checks");
                break;
            case BuildAction.PackWithHemtt when !session.IsBuilding:
                session.Settings.Build.Hemtt = true;
                session.SaveBuildSettings();
                session.RaiseBuildSettings();
                await session.BuildAsync(Run?.Wish ?? BuildWish.Pack);
                break;
            case BuildAction.MountDrive when !session.IsBuilding && m.Target is { } folder:
                var tools = await session.FindPackersAsync(again: true);
                if (tools.HasDrive || await tools.MountAsync(folder)) await session.BuildAsync(Run?.Wish ?? BuildWish.Pack);
                else session.Error(Tr($"Windows could not make {folder} the drive {tools.Drive[..2]}."));
                break;
            case BuildAction.TerrainSettings:
                await session.AskTerrainSettingsAsync();
                break;
            case BuildAction.Airfields:
                session.Tool = EditTool.Airfields;
                break;
            case BuildAction.UsedContent:
                await session.ShowUsedContentAsync();
                break;
            case BuildAction.ShowInstaller or BuildAction.ShowTarget when m.Target is { } file:
                session.Dialogs?.ShowFolder(file);
                break;
        }
    }
}
