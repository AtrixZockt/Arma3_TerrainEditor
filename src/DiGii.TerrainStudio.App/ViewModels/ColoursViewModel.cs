using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A colour to paint the satellite picture with.</summary>
public sealed record ColourItem(string Name, string Colour, KeptColour? Own)
{
    public IBrush Patch { get; } = new ImmutableSolidColorBrush(Color.Parse(Colour));
    public bool IsOwn => Own is not null;
    public string Tip => Name == Colour ? Colour : $"{Name}\n{Colour}";
}

/// <summary>The Colours panel: those of the surfaces in the picture, those painted with here, and those the owner keeps.</summary>
public sealed partial class ColoursViewModel : Tool
{
    private readonly EditorSession session;

    public ColoursViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Colours";
        Title = Tr("Colours");
        session.PaintChanged += Refresh;
        session.SurfacesLoaded += Refresh;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsPicture)) Refresh(); };
        Refresh();
    }

    public IReadOnlyList<SurfaceList> Lists { get; } = [new(Tr("Of the surfaces"), Icons.Tiles), new(Tr("Used here"), Icons.Drop), new(Tr("My colours"), Icons.Pen)];
    [ObservableProperty] private int listIndex;
    partial void OnListIndexChanged(int value) { if (value >= 0) Refresh(); }

    public ObservableCollection<ColourItem> Items { get; } = [];

    /// <summary>A click paints with the colour from now on; the one in use is marked.</summary>
    public ColourItem? Selected
    {
        get => Items.FirstOrDefault(i => i.Colour == session.Picture.Colour);
        set { if (value is not null && value.Colour != session.Picture.Colour) session.SetPictureColour(value.Colour); }
    }

    public string About => ListIndex switch { 1 => Tr("Painted with on this terrain"), 2 => Tr("For every terrain"), _ => Tr("As the picture shows them on this terrain") };
    public string NothingText => Items.Count > 0 ? "" : ListIndex switch { 1 => Tr("Nothing was painted with a colour yet."), 2 => Tr("Keep this colour puts the one in use here."), _ => "" };
    public bool HasTerrain => session.Terrain is not null;

    [RelayCommand] private async Task Keep()
    {
        int n = session.Picture.Own.Count;
        await session.AskKeepColourAsync();
        if (session.Picture.Own.Count > n) ListIndex = 2;
    }
    [RelayCommand] private void Drop(ColourItem item) { if (item.Own is { } own) session.DropColour(own); }

    private void Refresh()
    {
        List<ColourItem> surfaces = session.Mask is not { } mask ? [] :
            [.. mask.Surfaces.Select((s, i) => (s.Name, Colour: session.SatelliteColours.ElementAtOrDefault(i))).Where(s => s.Colour is not null)
                .Select(s => new ColourItem(EditorSession.Nice(s.Name, mask), SatelliteSettings.Text(s.Colour!.Value * 255), null))];
        List<ColourItem> used = [.. (session.Terrain?.World.PictureColours ?? []).Where(c => SatelliteSettings.Read(c) is not null).Select(c => new ColourItem(c, c, null))];
        List<ColourItem> own = [.. session.Picture.Own.Select(o => new ColourItem(o.Name, o.Colour, o))];
        List<ColourItem>[] all = [surfaces, used, own];
        for (int k = 0; k < 3; k++) Lists[k].CountText = all[k].Count.ToString(CultureInfo.InvariantCulture);
        var now = all[Math.Clamp(ListIndex, 0, 2)];
        if (!now.Select(i => (i.Name, i.Colour, i.IsOwn)).SequenceEqual(Items.Select(i => (i.Name, i.Colour, i.IsOwn))))
        {
            Items.Clear();
            foreach (var i in now) Items.Add(i);
        }
        foreach (var name in new[] { nameof(Selected), nameof(About), nameof(NothingText), nameof(HasTerrain) }) OnPropertyChanged(name);
    }
}
