using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The 3D scene, shown as a document tab in the middle of the layout, with the options of the tool in use.</summary>
public sealed partial class SceneDocumentViewModel : Document
{
    public static string TerrainLevelTip { get; } = $"Objects keep their height above the terrain; a prefab follows the slope. {Controls.SceneKeys.VerticalModeName} switches, or hold Ctrl while placing.";
    public static string SeaLevelTip { get; } = $"Objects keep their height above the sea; a prefab stands exactly as it was built, whatever the slope. {Controls.SceneKeys.VerticalModeName} switches, or hold Ctrl while placing.";
    public static string SurfacesTip { get; } = $"Objects stand on floors, roofs and piers, not only on the ground. {Controls.SceneKeys.SurfaceSnappingName} switches, or hold Shift to do without.";

    public SceneDocumentViewModel(EditorSession session, ObjectBrushViewModel brush)
    {
        Session = session;
        Brush = brush;
        Id = "Scene";
        Title = "Scene";
        CanClose = false;
        CanFloat = true;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.Tool))
            {
                foreach (var name in new[] { nameof(ToolSelect), nameof(ToolMove), nameof(ToolRotate), nameof(ToolScale), nameof(ToolBrush), nameof(ToolZone) }) OnPropertyChanged(name);
            }
            else if (e.PropertyName == nameof(EditorSession.BrushErases))
            {
                OnPropertyChanged(nameof(BrushPaints));
                OnPropertyChanged(nameof(BrushErases));
            }
            else if (e.PropertyName == nameof(EditorSession.ZoneMode))
            {
                foreach (var name in new[] { nameof(ZoneEdits), nameof(ZoneDraws), nameof(ZoneClears) }) OnPropertyChanged(name);
            }
        };
    }

    public EditorSession Session { get; }

    /// <summary>The brush's panel: its radius and layer are also in the scene's tool options.</summary>
    public ObjectBrushViewModel Brush { get; }

    public bool ToolSelect => Session.Tool == EditTool.Select;
    public bool ToolMove => Session.Tool == EditTool.Move;
    public bool ToolRotate => Session.Tool == EditTool.Rotate;
    public bool ToolScale => Session.Tool == EditTool.Scale;
    public bool ToolBrush => Session.Tool == EditTool.Brush;
    public bool ToolZone => Session.Tool == EditTool.Zone;

    [RelayCommand]
    private void SetTool(EditTool tool) => Session.Tool = tool;

    // Two buttons, one of them always down.
    public bool BrushPaints { get => !Session.BrushErases; set { Session.BrushErases = !value; OnPropertyChanged(); OnPropertyChanged(nameof(BrushErases)); } }
    public bool BrushErases { get => Session.BrushErases; set { Session.BrushErases = value; OnPropertyChanged(); OnPropertyChanged(nameof(BrushPaints)); } }

    // Three buttons, one of them always down; pressing that one again goes back to the corners.
    public bool ZoneEdits { get => Session.ZoneMode == ZoneMode.Edit; set => SetZoneMode(ZoneMode.Edit); }
    public bool ZoneDraws { get => Session.ZoneMode == ZoneMode.Draw; set => SetZoneMode(value ? ZoneMode.Draw : ZoneMode.Edit); }
    public bool ZoneClears { get => Session.ZoneMode == ZoneMode.DrawClearing; set => SetZoneMode(value ? ZoneMode.DrawClearing : ZoneMode.Edit); }

    private void SetZoneMode(ZoneMode mode)
    {
        Session.ZoneMode = mode;
        foreach (var name in new[] { nameof(ZoneEdits), nameof(ZoneDraws), nameof(ZoneClears) }) OnPropertyChanged(name);
    }
}

/// <summary>Messages from loading, checks and exports.</summary>
public sealed partial class ConsoleViewModel : Tool
{
    public ConsoleViewModel(EditorSession session)
    {
        Session = session;
        Id = "Console";
        Title = "Console";
        session.Log.CollectionChanged += OnLog;
        Filter();
    }

    public EditorSession Session { get; }

    /// <summary>The messages of the kinds that are switched on.</summary>
    public ObservableCollection<LogEntry> Entries { get; } = new();

    [ObservableProperty] private bool showInfo = true;
    [ObservableProperty] private bool showWarnings = true;
    [ObservableProperty] private bool showErrors = true;
    partial void OnShowInfoChanged(bool value) => Filter();
    partial void OnShowWarningsChanged(bool value) => Filter();
    partial void OnShowErrorsChanged(bool value) => Filter();

    public string InfoCount => Session.Log.Count(e => e.Level == LogLevel.Info).ToString("N0");
    public string WarningCount => Session.Log.Count(e => e.IsWarning).ToString("N0");
    public string ErrorCount => Session.Log.Count(e => e.IsError).ToString("N0");

    private bool Shows(LogEntry e) => e.Level switch { LogLevel.Warning => ShowWarnings, LogLevel.Error => ShowErrors, _ => ShowInfo };

    private void OnLog(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e is { Action: System.Collections.Specialized.NotifyCollectionChangedAction.Add, NewItems: { } added } && e.NewStartingIndex == Session.Log.Count - added.Count)
            foreach (LogEntry entry in added) { if (Shows(entry)) Entries.Add(entry); }
        else Filter();
        RaiseCounts();
    }

    private void Filter()
    {
        Entries.Clear();
        foreach (var e in Session.Log.Where(Shows)) Entries.Add(e);
    }

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(InfoCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(ErrorCount));
    }

    /// <summary>Empties the panel; the log file keeps everything.</summary>
    [RelayCommand]
    private void Clear() => Session.Log.Clear();
}
