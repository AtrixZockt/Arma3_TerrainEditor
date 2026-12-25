using System.Globalization;
using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Roads;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A point of the road in its height profile.</summary>
/// <param name="At">Metres from the start.</param>
/// <param name="Height">How high it is, where it does not lie on the line.</param>
public sealed record ProfileMark(int Index, float At, bool IsPicked, float? Height = null);

/// <summary>The Height profile panel: how the road picked goes up and down, and where it cuts into the ground or lies above it.</summary>
public sealed partial class RoadProfileViewModel : Tool
{
    private readonly EditorSession session;
    private bool posted;

    public RoadProfileViewModel(EditorSession session)
    {
        this.session = session;
        Id = "RoadProfile";
        Title = "Height profile";
        session.RoadsChanged += Queue;
        session.RoadLineChanged += Queue;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsRoads)) Queue(); };
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProfile), nameof(ReadText))] private RoadProfile? profile;
    [ObservableProperty] private IReadOnlyList<ProfileMark> marks = [];
    public bool HasProfile => Profile is not null;
    public string NothingText => session.Terrain is null ? "" : session.RoadList.Count == 0 ? "No roads yet." : "No road picked.";

    /// <summary>The station the mouse is over, or -1. The scene marks the place.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ReadText))] private int hover = -1;
    partial void OnHoverChanged(int value) => session.ProfilePlace = Profile is { } p && (uint)value < (uint)p.Points.Length ? p.Points[value] : null;

    public string ReadText
    {
        get
        {
            if (Profile is not { } p) return "";
            if ((uint)Hover >= (uint)p.At.Length) return string.Create(Inv, $"{EditorSession.RoadLength(p.Length)}, {p.Steepest:0} % at the steepest");
            int a = Math.Max(0, Hover - 5), b = Math.Min(p.At.Length - 1, Hover + 5);
            float slope = p.At[b] > p.At[a] ? 100 * MathF.Abs(p.Height[b] - p.Height[a]) / (p.At[b] - p.At[a]) : 0;
            return string.Create(Inv, $"{p.At[Hover]:#,0} m: road {p.Height[Hover]:0.0} m, ground {p.Ground[Hover]:0.0} m, {slope:0} %");
        }
    }

    public void PickPoint(int index)
    {
        if (session.SelectedRoad is { } r) session.SelectRoad(r.Id, index);
    }

    private void Queue()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; Refresh(); }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        var p = session.IsRoads ? session.RoadProfile() : null;
        Hover = -1;
        Profile = p;
        Marks = p is not null && session.SelectedRoad is { HasHandles: true } r
            ? [.. r.Handles.Select((h, i) => new ProfileMark(i, i == 0 ? 0 : i == r.Handles.Length - 1 ? p.Length : Math.Min(p.Length, RoadLines.Along(r.Line, h)), i == session.SelectedRoadPoint))] : [];
        OnPropertyChanged(nameof(NothingText));
    }
}
