using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A picture for a road: one the game or this terrain has a kind of road with.</summary>
public sealed partial class RoadPicture(RoadType of) : ObservableObject
{
    public RoadType Of { get; } = of;
    public string Name { get; } = of.Name;
    public string Tip { get; } = of.Texture ?? "";
    [ObservableProperty] private Bitmap? picture;
}

/// <summary>Adds a kind of road to the terrain, or changes one.</summary>
public sealed partial class RoadTypeFormViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly string[] Maps = ["main road", "road", "track", "trail"];
    private readonly RoadType? edited;
    private readonly IReadOnlyList<RoadType> others;

    public RoadTypeFormViewModel(IEnumerable<RoadType> types, RoadType? edited, ProjectDrive? drive)
    {
        this.edited = edited;
        others = [.. types.Where(t => t.Id != edited?.Id)];
        foreach (var t in others.Prepend(edited).Concat(StandardRoads.Types.Values).OfType<RoadType>().Where(t => t.Texture is not null).DistinctBy(t => t.Texture, StringComparer.OrdinalIgnoreCase))
            Choices.Add(new RoadPicture(t));
        (name, width, texture, endTexture, material) = (edited?.Name ?? "", (edited?.Width ?? 6).ToString("0.##", Inv), edited?.Texture ?? "", edited?.EndTexture ?? "", edited?.Material ?? "");
        (offset, mapIndex) = ((edited?.PathOffset ?? 1.5f).ToString("0.##", Inv), Math.Max(0, Array.IndexOf(Maps, edited?.Map ?? "track")));
        choice = Choices.FirstOrDefault(c => Same(c.Of.Texture, edited?.Texture));
        if (drive is not null) Pictures = ReadPicturesAsync(drive);
    }

    internal Task Pictures { get; } = Task.CompletedTask;
    private async Task ReadPicturesAsync(ProjectDrive drive)
    {
        foreach (var c in Choices.ToList()) c.Picture = await Task.Run(() => SurfacePictures.ReadRoad(drive, c.Of.Texture!));
    }

    public string Title => edited is null ? Tr("Add road type") : Tr("Edit road type");
    public string OkText => edited is null ? Tr("Add") : Tr("Apply");
    public ObservableCollection<RoadPicture> Choices { get; } = [];
    public IReadOnlyList<string> MapChoices { get; } = [Tr("Main road"), Tr("Road"), Tr("Track"), Tr("Trail")];

    [ObservableProperty] private RoadPicture? choice;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string name;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string width;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string texture;
    [ObservableProperty] private string endTexture;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string material;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Problem))] private string offset;
    [ObservableProperty] private int mapIndex;

    /// <summary>Picking a picture fills in the files that go with it.</summary>
    partial void OnChoiceChanged(RoadPicture? value)
    {
        if (value is null) return;
        (Texture, EndTexture, Material) = (value.Of.Texture ?? "", value.Of.EndTexture ?? "", value.Of.Material ?? "");
    }

    private static bool Same(string? a, string? b) => a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static float? Value(string text) => InspectorViewModel.TryParse(text, out double v) ? (float)v : null;

    public string? Problem
    {
        get
        {
            if (Name.Trim().Length == 0) return Tr("It needs a name");
            if (others.Any(t => Same(t.Name, Name.Trim()))) return Tr("There is a road type with this name");
            if (Value(Width) is not (>= 0.5f and <= 40)) return Tr("The width is 0.5 to 40 m");
            if (Texture.Trim().Length == 0) return Tr("It needs a picture");
            if (Material.Trim().Length == 0) return Tr("It needs a material");
            return Value(Offset) is not (>= 0 and <= 20) ? Tr("The AI keeps 0 to 20 m from the edge") : null;
        }
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Problem)) ApplyCommand.NotifyCanExecuteChanged();
    }

    public RoadType? Result { get; private set; }
    public event Action? Done;

    private bool CanApply() => Problem is null;
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        static string? File(string s) => s.Trim().TrimStart('\\') is { Length: > 0 } p ? p : null;
        Result = new RoadType(edited?.Id ?? others.Select(t => t.Id).DefaultIfEmpty().Max() + 1, Value(Width)!.Value)
        {
            Name = Name.Trim(), Texture = File(Texture), EndTexture = File(EndTexture) ?? File(Texture), Material = File(Material), Map = Maps[Math.Max(0, MapIndex)], PathOffset = Value(Offset)!.Value,
        };
        Done?.Invoke();
    }
}
