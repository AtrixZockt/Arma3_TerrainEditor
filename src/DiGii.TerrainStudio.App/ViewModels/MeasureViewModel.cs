using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A number of the measurement, or a point.</summary>
public sealed record MeasureRow(string Name, string Value);

/// <summary>The Measure panel: the numbers of what is measured, and what can be made of it.</summary>
public sealed partial class MeasureViewModel : Tool
{
    private readonly EditorSession session;

    public MeasureViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Measure";
        Title = Tr("Measure");
        session.MeasureChanged += Refresh;
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Terrain)) Refresh(); };
    }

    public bool HasTerrain => session.Terrain is not null;
    public bool HasNumbers => Main.Count > 0;
    public bool HasNone => !HasNumbers;
    public bool IsWay => HasNumbers && !IsArea;
    public bool IsArea => session.Measured?.IsClosed == true;

    /// <summary>What is still needed.</summary>
    public string NeedText => session.MeasurePoints.Count == 0 ? Tr("Click in the scene or on the map") : session.MeasuresArea ? Tr("An area takes three points at least") : Tr("Click the next point");

    public string MainTitle => IsArea ? Tr("Area") : Tr("Way");
    public IReadOnlyList<MeasureRow> Main { get; private set; } = [];
    public IReadOnlyList<MeasureRow> Heights { get; private set; } = [];
    public IReadOnlyList<MeasureRow> Points { get; private set; } = [];
    public string PointCount => Points.Count.ToString();
    public bool Crosses => session.Measured?.Crosses == true;

    private void Refresh()
    {
        var m = session.Measured;
        var rows = m is null || session.MeasuresArea && !m.IsClosed ? [] : EditorSession.MeasureRows(m).Select(r => new MeasureRow(r.Name, r.Value)).ToList();
        int heights = m?.IsClosed == true ? 2 : 3; // the first of the rows about heights
        Main = [.. rows.Take(heights)];
        Heights = [.. rows.Skip(heights)];
        Points = m is null ? [] : [.. m.Points.Select((_, i) => new MeasureRow((i + 1).ToString(), EditorSession.MeasurePointText(m, i)))];
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand] private void MakeRoad() => session.MeasureToRoad();
    [RelayCommand] private void MakeLine() => session.MeasureToLine();
    [RelayCommand] private void MakeZone() => session.MeasureToZone();
    [RelayCommand] private Task FillIt(Areas.AreaKind kind) => session.MeasureToFill(kind);
    [RelayCommand] private Task Copy() => session.CopyMeasureAsync();
}
