using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.ViewModels;

public sealed record GridStep(string Label, float Every, bool IsOn);

/// <summary>The small panel beside the Grid switch: how far apart the lines are, where they are counted from, how they are turned.</summary>
public sealed partial class GridViewModel : ObservableObject
{
    private readonly EditorSession session;

    public GridViewModel(EditorSession session)
    {
        this.session = session;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(EditorSession.GridEvery)) OnPropertyChanged(nameof(Steps));
            else if (e.PropertyName == nameof(EditorSession.GridTurned)) OnPropertyChanged(nameof(Turned));
            else if (e.PropertyName == nameof(EditorSession.GridFromObject))
            {
                OnPropertyChanged(nameof(FromObject));
                OnPropertyChanged(nameof(FromCorner));
            }
        };
        session.SelectionChanged += () => OnPropertyChanged(nameof(HasObject));
    }

    public IReadOnlyList<GridStep> Steps => [.. EditorSession.GridSteps.Select(s => new GridStep($"{s:0.##} m", s, s == session.GridEvery))];
    public bool FromObject => session.GridFromObject;
    public bool FromCorner => !session.GridFromObject;
    public bool HasObject => session.SelectedObject >= 0;

    public string Turned
    {
        get => session.GridTurned.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            if (InspectorViewModel.TryParse(value, out double v)) Set(() => session.GridTurned = (float)v);
            OnPropertyChanged();
        }
    }

    /// <summary>Whoever sets the grid up wants it.</summary>
    private void Set(Action change)
    {
        change();
        session.GridOn = true;
    }

    [RelayCommand] private void Take(GridStep step) => Set(() => session.GridEvery = step.Every);
    [RelayCommand] private void CountFromCorner() => Set(session.CountGridFromCorner);
    [RelayCommand] private void CountFromObject() => Set(session.CountGridFromObject);
    [RelayCommand] private void TurnAsObject() => Set(session.TurnGridAsObject);
}
