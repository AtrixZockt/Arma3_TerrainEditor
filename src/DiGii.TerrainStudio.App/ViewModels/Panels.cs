using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The tools of the left mouse button and their options: the scene and the map have the same.</summary>
public abstract partial class ToolDocumentViewModel : Document
{
    protected ToolDocumentViewModel(EditorSession session, ObjectBrushViewModel brush, LineViewModel line, SculptViewModel sculpt, GroundViewModel ground, RoadViewModel road, string name)
    {
        Session = session;
        Grid = new GridViewModel(session);
        Brush = brush;
        Line = line;
        Sculpt = sculpt;
        Ground = ground;
        Road = road;
        Id = name;
        Title = name;
        CanClose = false;
        CanFloat = true;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.Tool))
            {
                foreach (var name in new[] { nameof(ToolSelect), nameof(ToolMove), nameof(ToolRotate), nameof(ToolScale), nameof(ToolBrush), nameof(ToolZone), nameof(ToolLine), nameof(ToolNames), nameof(ToolMeasure), nameof(ToolAirfields) }) OnPropertyChanged(name);
            }
            else if (e.PropertyName == nameof(EditorSession.UsesLasso))
            {
                OnPropertyChanged(nameof(TakesBox));
                OnPropertyChanged(nameof(TakesLasso));
            }
            else if (e.PropertyName == nameof(EditorSession.TakeOnly)) OnPropertyChanged(nameof(TakeOnly));
            else if (e.PropertyName == nameof(EditorSession.BrushErases))
            {
                OnPropertyChanged(nameof(BrushPaints));
                OnPropertyChanged(nameof(BrushErases));
            }
            else if (e.PropertyName == nameof(EditorSession.ZoneMode))
            {
                foreach (var name in new[] { nameof(ZoneEdits), nameof(ZoneDraws), nameof(ZoneClears) }) OnPropertyChanged(name);
            }
            else if (e.PropertyName == nameof(EditorSession.MeasuresArea))
            {
                OnPropertyChanged(nameof(MeasuresWay));
                OnPropertyChanged(nameof(MeasuresArea));
            }
            else if (e.PropertyName == nameof(EditorSession.AirfieldMode))
            {
                foreach (var name in new[] { nameof(AirfieldEdits), nameof(AirfieldDraws) }) OnPropertyChanged(name);
            }
            else if (e.PropertyName == nameof(EditorSession.NameMode))
            {
                foreach (var name in new[] { nameof(NamesEdit), nameof(NamesAdd) }) OnPropertyChanged(name);
            }
            else if (e.PropertyName == nameof(EditorSession.LineMode))
            {
                foreach (var name in new[] { nameof(LineEdits), nameof(LineDraws), nameof(LineAlong) }) OnPropertyChanged(name);
            }
        };
    }

    public EditorSession Session { get; }

    /// <summary>The settings beside the Grid switch.</summary>
    public GridViewModel Grid { get; }

    /// <summary>The brush's panel: its radius and layer are also in the scene's tool options.</summary>
    public ObjectBrushViewModel Brush { get; }

    /// <summary>The Line panel: what lines are made of.</summary>
    public LineViewModel Line { get; }

    /// <summary>The Terrain panel: the height brushes, their size and layer.</summary>
    public SculptViewModel Sculpt { get; }

    /// <summary>The Ground panel: the surface tools, their size and surface.</summary>
    public GroundViewModel Ground { get; }

    /// <summary>The Road panel: the road tools, and what the road picked or the next one gets.</summary>
    public RoadViewModel Road { get; }

    public bool ToolSelect => Session.Tool == EditTool.Select;
    public bool ToolMove => Session.Tool == EditTool.Move;
    public bool ToolRotate => Session.Tool == EditTool.Rotate;
    public bool ToolScale => Session.Tool == EditTool.Scale;
    public bool ToolBrush => Session.Tool == EditTool.Brush;
    public bool ToolZone => Session.Tool == EditTool.Zone;
    public bool ToolLine => Session.Tool == EditTool.Line;
    public bool ToolNames => Session.Tool == EditTool.Names;
    public bool ToolMeasure => Session.Tool == EditTool.Measure;
    public bool ToolAirfields => Session.Tool == EditTool.Airfields;

    [RelayCommand]
    private void SetTool(EditTool tool) => Session.Tool = tool;

    public bool TakesBox { get => !Session.UsesLasso; set => Session.UsesLasso = !value; }
    public bool TakesLasso { get => Session.UsesLasso; set => Session.UsesLasso = value; }

    public static IReadOnlyList<string> TakeNames { get; } = [.. FindViewModel.KindNames.Skip(1).Prepend(Tr("Everything"))];
    public int TakeOnly { get => FindViewModel.IndexOf(Session.TakeOnly); set { if (value >= 0) Session.TakeOnly = FindViewModel.KindAt(value); } }

    // Two buttons, one of them always down.
    public bool BrushPaints { get => !Session.BrushErases; set { Session.BrushErases = !value; OnPropertyChanged(); OnPropertyChanged(nameof(BrushErases)); } }
    public bool BrushErases { get => Session.BrushErases; set { Session.BrushErases = value; OnPropertyChanged(); OnPropertyChanged(nameof(BrushPaints)); } }

    // Three buttons, one of them always down; pressing that one again goes back to the corners.
    public bool ZoneEdits { get => Session.ZoneMode == ZoneMode.Edit; set => SetZoneMode(ZoneMode.Edit); }
    public bool ZoneDraws { get => Session.ZoneMode == ZoneMode.Draw; set => SetZoneMode(value ? ZoneMode.Draw : ZoneMode.Edit); }
    public bool ZoneClears { get => Session.ZoneMode == ZoneMode.DrawClearing; set => SetZoneMode(value ? ZoneMode.DrawClearing : ZoneMode.Edit); }

    public bool LineEdits { get => Session.LineMode == LineMode.Edit; set => SetLineMode(LineMode.Edit); }
    public bool LineDraws { get => Session.LineMode == LineMode.Draw; set => SetLineMode(value ? LineMode.Draw : LineMode.Edit); }
    public bool LineAlong { get => Session.LineMode == LineMode.AlongRoad; set => SetLineMode(value ? LineMode.AlongRoad : LineMode.Edit); }

    // Two buttons, one of them always down.
    public bool NamesEdit { get => Session.NameMode == NameMode.Edit; set => SetNameMode(NameMode.Edit); }
    public bool NamesAdd { get => Session.NameMode == NameMode.Add; set => SetNameMode(value ? NameMode.Add : NameMode.Edit); }

    public bool AirfieldEdits { get => Session.AirfieldMode == AirfieldMode.Edit; set => SetAirfieldMode(AirfieldMode.Edit); }
    public bool AirfieldDraws { get => Session.AirfieldMode == AirfieldMode.Draw; set => SetAirfieldMode(value ? AirfieldMode.Draw : AirfieldMode.Edit); }

    private void SetAirfieldMode(AirfieldMode mode)
    {
        Session.AirfieldMode = mode;
        foreach (var name in new[] { nameof(AirfieldEdits), nameof(AirfieldDraws) }) OnPropertyChanged(name);
    }

    public bool MeasuresWay { get => !Session.MeasuresArea; set => Session.MeasuresArea = !value; }
    public bool MeasuresArea { get => Session.MeasuresArea; set => Session.MeasuresArea = value; }

    private void SetNameMode(NameMode mode)
    {
        Session.NameMode = mode;
        foreach (var name in new[] { nameof(NamesEdit), nameof(NamesAdd) }) OnPropertyChanged(name);
    }

    private void SetLineMode(LineMode mode)
    {
        Session.LineMode = mode;
        foreach (var name in new[] { nameof(LineEdits), nameof(LineDraws), nameof(LineAlong) }) OnPropertyChanged(name);
    }

    private void SetZoneMode(ZoneMode mode)
    {
        Session.ZoneMode = mode;
        foreach (var name in new[] { nameof(ZoneEdits), nameof(ZoneDraws), nameof(ZoneClears) }) OnPropertyChanged(name);
    }
}

/// <summary>The terrain in 3D.</summary>
public sealed class SceneDocumentViewModel(EditorSession session, ObjectBrushViewModel brush, LineViewModel line, SculptViewModel sculpt, GroundViewModel ground, RoadViewModel road) : ToolDocumentViewModel(session, brush, line, sculpt, ground, road, Tr("Scene"));

/// <summary>The terrain from above.</summary>
public sealed class MapDocumentViewModel : ToolDocumentViewModel
{
    public MapDocumentViewModel(EditorSession session, ObjectBrushViewModel brush, LineViewModel line, SculptViewModel sculpt, GroundViewModel ground, RoadViewModel road) : base(session, brush, line, sculpt, ground, road, Tr("Map"))
    {
        session.Map.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MapOptions.Ground)) RaiseGround();
        };
    }

    public MapOptions Map => Session.Map;

    // Three buttons, one of them always down.
    public bool GroundSatellite { get => Is(GroundColour.Satellite); set => Set(GroundColour.Satellite); }
    public bool GroundHeight { get => Is(GroundColour.Height); set => Set(GroundColour.Height); }
    public bool GroundSlope { get => Is(GroundColour.Slope); set => Set(GroundColour.Slope); }

    private bool Is(GroundColour ground) => Map.Ground == ground;

    private void Set(GroundColour ground)
    {
        Map.Ground = ground;
        RaiseGround(); // the one pressed again stays down
    }

    private void RaiseGround()
    {
        OnPropertyChanged(nameof(GroundSatellite));
        OnPropertyChanged(nameof(GroundHeight));
        OnPropertyChanged(nameof(GroundSlope));
    }
}

/// <summary>Messages from loading, checks and exports.</summary>
public sealed partial class ConsoleViewModel : Tool
{
    public ConsoleViewModel(EditorSession session)
    {
        Session = session;
        Id = "Console";
        Title = Tr("Console");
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
