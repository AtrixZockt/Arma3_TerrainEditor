using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A kind of road in the Road types panel.</summary>
public sealed partial class RoadTypeItem(RoadType type) : ObservableObject
{
    public RoadType Type { get; } = type;
    public string Name { get; } = type.Name.Length > 0 ? type.Name : Tr($"Type {type.Id}");
    public string Width { get; } = string.Create(CultureInfo.InvariantCulture, $"{type.Width:0.#} m");
    public string Tip => Tr($"{Name}, {Width} wide\n{Type.Texture ?? Tr("no picture")}");
    [ObservableProperty] private Bitmap? picture;
}

/// <summary>The Road types panel: what a road can be. A click gives the road picked that kind, or the next one drawn.</summary>
public sealed partial class RoadTypesViewModel : Tool
{
    private readonly EditorSession session;
    private readonly Dictionary<string, Bitmap?> pictures = new(StringComparer.OrdinalIgnoreCase);
    private bool refreshing, posted;

    public RoadTypesViewModel(EditorSession session)
    {
        this.session = session;
        Id = "RoadTypes";
        Title = Tr("Road types");
        session.RoadsChanged += Queue;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsRoads)) Queue(); };
        Queue();
    }

    public ObservableCollection<RoadTypeItem> Items { get; } = [];

    /// <summary>The pictures being read, for those who wait for them.</summary>
    internal Task Pictures { get; private set; } = Task.CompletedTask;

    private int Kind => session.SelectedRoad?.Type ?? session.NewRoadType;
    public RoadTypeItem? Selected
    {
        get => Items.FirstOrDefault(i => i.Type.Id == Kind);
        set { if (!refreshing && value is not null && value.Type.Id != Kind) RoadViewModel.SetType(session, value.Type.Id); }
    }

    public string About => session.Terrain is null ? "" : $"roadslib.cfg, Road{Kind:0000}";

    /// <summary>Why the kinds cannot be changed here; shown over the buttons.</summary>
    public string? Problem { get; private set; }
    public bool CanChange => session.Terrain is not null && Problem is null;
    public string AddTip => Problem ?? Tr("Another kind of road for this terrain");
    public string EditTip => Problem ?? Tr("Another name, width or picture for the selected kind");

    [RelayCommand]
    private Task Add() => session.AskRoadTypeAsync(null);
    [RelayCommand]
    private Task Edit() => Selected is { } s ? session.AskRoadTypeAsync(s.Type) : Task.CompletedTask;

    private void Queue()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; Refresh(); }, DispatcherPriority.Background);
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            Problem = session.RoadTypesProblem();
            var types = session.Terrain is null ? [] : session.RoadTypes.Values.OrderBy(t => t.Id).ToList();
            if (!types.SequenceEqual(Items.Select(i => i.Type)))
            {
                Items.Clear();
                foreach (var t in types) Items.Add(new RoadTypeItem(t) { Picture = t.Texture is { } p ? pictures.GetValueOrDefault(p) : null });
            }
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        // The pictures are read once the roads are worked on.
        if (session.IsRoads && Pictures.IsCompleted && Items.Any(i => i.Type.Texture is { } p && !pictures.ContainsKey(p))) Pictures = ReadPicturesAsync();
    }

    private async Task ReadPicturesAsync()
    {
        if (session.Terrain?.Drive is not { } drive) return;
        foreach (var texture in Items.Select(i => i.Type.Texture).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            if (!pictures.ContainsKey(texture)) pictures[texture] = await Task.Run(() => SurfacePictures.ReadRoad(drive, texture));
            foreach (var i in Items) if (string.Equals(i.Type.Texture, texture, StringComparison.OrdinalIgnoreCase)) i.Picture = pictures[texture];
        }
    }
}
