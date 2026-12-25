using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Roads;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The Height profile panel of the measuring tool: the ground along the way, and the straight line over it.</summary>
public sealed partial class MeasureProfileViewModel : Tool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;

    public MeasureProfileViewModel(EditorSession session)
    {
        this.session = session;
        Id = "MeasureProfile";
        Title = "Height profile";
        session.MeasureChanged += Refresh;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsMeasure)) Refresh(); };
    }

    /// <summary>Its height is that of the ground, its ground the straight line.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasProfile), nameof(ReadText))] private RoadProfile? profile;
    [ObservableProperty] private IReadOnlyList<ProfileMark> marks = [];
    public bool HasProfile => Profile is not null;
    public string LineName => session.MeasureOnGround ? "Straight line" : "Point to point";

    /// <summary>The place the mouse is over, or -1. The scene marks it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ReadText))] private int hover = -1;
    partial void OnHoverChanged(int value) => session.ProfilePlace = Profile is { } p && (uint)value < (uint)p.Points.Length ? p.Points[value] : null;

    public string ReadText => Profile is not { } p ? ""
        : (uint)Hover < (uint)p.At.Length ? string.Create(Inv, $"{p.At[Hover]:#,0} m: ground {p.Height[Hover]:0.0} m, {char.ToLowerInvariant(LineName[0]) + LineName[1..]} {p.Ground[Hover]:0.0} m")
        : string.Create(Inv, $"{EditorSession.Metres(p.Length, whole: true)}, {p.Height.Min():0} to {p.Height.Max():0} m high");

    private void Refresh()
    {
        Hover = -1;
        var m = session.IsMeasure && !session.MeasuresArea ? session.Measured : null;
        Profile = m?.Profile;
        Marks = Profile is null ? [] : [.. m!.Points.Select((_, i) => new ProfileMark(i, m.After[i], false, m.Heights[i]))];
        OnPropertyChanged(nameof(LineName));
    }
}
