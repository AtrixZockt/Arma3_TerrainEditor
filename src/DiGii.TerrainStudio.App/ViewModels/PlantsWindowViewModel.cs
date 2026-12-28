using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The maps the plants are from, to show only those of one.</summary>
public sealed record PlantOrigin(string Name, int Count, int Group);

/// <summary>A plant in the window, or one of the pictures of a mix.</summary>
public sealed partial class PlantTile(GroundPlant plant, int group, string from) : ObservableObject
{
    public GroundPlant Plant { get; } = plant;
    public int Group { get; } = group;
    public string Name { get; } = PlantNames.OfPlant(plant.Name);
    public string Tip { get; } = $"{plant.Name}\n{from}";
    [ObservableProperty] private Bitmap? picture;
}

/// <summary>A mix in the window, with the pictures of what is most in it.</summary>
public sealed class MixTile(PlantMix mix, int group, IReadOnlyList<PlantTile> pictures)
{
    public PlantMix Mix { get; } = mix;
    public int Group { get; } = group;
    public string Name { get; } = PlantNames.OfMix(mix.Name);
    public IReadOnlyList<PlantTile> Pictures { get; } = pictures;
    public string About { get; } = $"{(mix.Map is { } m ? m + ", " : "")}{(mix.Covered * 100).ToString("0.#", CultureInfo.InvariantCulture)} %";
    public string Tip { get; } = string.Join("\n", mix.Plants.OrderByDescending(p => p.Share).Select(p => $"{(p.Share * 100).ToString("0.##", CultureInfo.InvariantCulture)} %  {PlantNames.OfPlant(p.Plant)}"));
}

/// <summary>The window with everything that can grow: the mixes of the game's surfaces, and the single plants of its maps.</summary>
public sealed partial class PlantsWindowViewModel : ObservableObject
{
    private const float FirstShare = 0.05f;
    private static readonly string[] Origins = [Tr("Altis, Stratis, Malden"), "Tanoa", "Livonia", Tr("Mods")];

    private readonly EditorSession session;
    private readonly IReadOnlyList<PlantShare> now;
    private readonly List<PlantTile> plants = [];
    private readonly List<MixTile> mixes = [];
    private readonly PlantCatalogue catalogue;

    public PlantsWindowViewModel(EditorSession session, GroundSurface surface, bool mixes)
    {
        (this.session, catalogue) = (session, session.Plants);
        Title = Tr("Plants for ") + EditorSession.Nice(surface.Name, session.Mask!);
        now = session.PlantSettings.Of(surface.Texture)?.Plants ?? catalogue.Mix(catalogue.RuleOf(surface.Texture)?.Mix)?.Plants ?? [];
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in catalogue.Maps.OrderBy(m => GroupOf(m.Name)))
            foreach (var p in map.Plants.Values)
                if (seen.Add(p.Name)) plants.Add(new PlantTile(p, GroupOf(map.Name), GroupOf(map.Name) == 3 ? map.Name : Origins[GroupOf(map.Name)]));
        var tiles = plants.ToDictionary(p => p.Plant.Name, StringComparer.OrdinalIgnoreCase);
        // Two surfaces of a map may have the same mix under two names, as Dirt and Dry grass have.
        var same = new HashSet<string>();
        foreach (var m in catalogue.Mixes.Where(m => m.Plants.Count > 0).OrderBy(m => GroupOf(m.Map)).ThenBy(m => m.Map))
            if (same.Add(GroupOf(m.Map) + string.Concat(m.Plants.OrderBy(p => p.Plant).Select(p => $"|{p.Plant.ToLowerInvariant()} {p.Share}"))))
                this.mixes.Add(new MixTile(m, GroupOf(m.Map), [.. m.Plants.OrderByDescending(p => p.Share).Select(p => tiles.GetValueOrDefault(p.Plant)).OfType<PlantTile>().Take(5)]));
        Chosen.CollectionChanged += (_, _) => Judge();
        session.Thumbnails.Ready += OnPicture;
        IsMixes = mixes;
        List();
    }

    private static int GroupOf(string? map) => map switch { "Altis" or "Stratis" or "Malden" => 0, "Tanoa" => 1, "Livonia" => 2, _ => 3 };

    public string Title { get; }

    // ---- The two pages ----

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsSingle), nameof(OkText), nameof(SearchHint))] private bool isMixes;
    public bool IsSingle => !IsMixes;
    [RelayCommand] private void ShowMixes() { IsMixes = true; List(); }
    [RelayCommand] private void ShowSingle() { IsMixes = false; List(); }

    public ObservableCollection<PlantOrigin> From { get; } = [];
    [ObservableProperty] private PlantOrigin? origin;
    partial void OnOriginChanged(PlantOrigin? value) { if (value is not null) Fill(); }

    // ---- Looking for some ----

    [ObservableProperty] private string search = "";
    partial void OnSearchChanged(string value) => List();
    private string[] Words => Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Has(PlantTile p, string word) => p.Name.Contains(word, StringComparison.OrdinalIgnoreCase) || p.Plant.Name.Contains(word, StringComparison.OrdinalIgnoreCase);
    private IEnumerable<PlantTile> FoundPlants => plants.Where(p => Words.All(w => Has(p, w)));

    /// <summary>A mix is found by its name, and by the plants in it.</summary>
    private IEnumerable<MixTile> FoundMixes => mixes.Where(m => Words.All(w => m.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || m.Mix.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
        || m.Mix.Plants.Any(p => p.Plant.Contains(w, StringComparison.OrdinalIgnoreCase) || PlantNames.OfPlant(p.Plant).Contains(w, StringComparison.OrdinalIgnoreCase))));

    public string SearchHint => IsMixes ? Tr("Search mixes and what is in them") : Tr("Search plants");
    public bool NothingFound => (IsMixes ? Mixes.Count : Plants.Count) == 0;

    /// <summary>Other plants are in the list: those chosen have to be marked again.</summary>
    public event Action? Listed;

    public ObservableCollection<MixTile> Mixes { get; } = [];
    public ObservableCollection<PlantTile> Plants { get; } = [];
    [ObservableProperty] private MixTile? mix;
    partial void OnMixChanged(MixTile? value) => Judge();
    public ObservableCollection<PlantTile> Chosen { get; } = [];

    private void List()
    {
        var groups = IsMixes ? FoundMixes.Select(m => m.Group) : FoundPlants.Select(p => p.Group);
        var counts = groups.GroupBy(g => g).ToDictionary(g => g.Key, g => g.Count());
        int was = Origin?.Group ?? -1;
        From.Clear();
        From.Add(new(Tr("All"), counts.Values.Sum(), -1));
        // A map without any that match stays in the list, or it would jump while one types.
        var there = (IsMixes ? mixes.Select(m => m.Group) : plants.Select(p => p.Group)).ToHashSet();
        for (int g = 0; g < Origins.Length; g++) if (there.Contains(g)) From.Add(new(Origins[g], counts.GetValueOrDefault(g), g));
        Origin = From.FirstOrDefault(f => f.Group == was) ?? From[0];
        Judge();
    }

    private void Fill()
    {
        int g = Origin?.Group ?? -1;
        var kept = Mix;
        if (IsMixes) Put(Mixes, FoundMixes.Where(m => g < 0 || m.Group == g));
        else Put(Plants, FoundPlants.Where(p => g < 0 || p.Group == g));
        if (IsMixes) Mix = kept is not null && Mixes.Contains(kept) ? kept : null;
        OnPropertyChanged(nameof(NothingFound));
        Listed?.Invoke();
        // Those in the list first, then the rest.
        var wanted = (IsMixes ? Mixes.SelectMany(m => m.Pictures) : Plants).Concat(plants).ToList();
        foreach (var p in wanted) if (p.Picture is null && session.Thumbnails.TryGet(p.Plant.Model, out var there)) p.Picture = PlantPictures.Of(there);
        session.Thumbnails.Request(wanted.Where(p => p.Picture is null).Select(p => p.Plant.Model), session.Terrain?.Drive);

        static void Put<T>(ObservableCollection<T> into, IEnumerable<T> items) { into.Clear(); foreach (var i in items) into.Add(i); }
    }

    private void OnPicture(string model, Bitmap? picture)
    {
        foreach (var p in plants) if (p.Plant.Model.Equals(model, StringComparison.OrdinalIgnoreCase)) p.Picture = PlantPictures.Of(picture);
    }

    // ---- What is taken ----

    public string OkText => IsMixes ? Tr("Take this mix") : Tr("Add");
    public bool CanTake => IsMixes ? Mix is not null : Chosen.Count > 0;

    public string AboutText
    {
        get
        {
            var names = IsMixes ? Mix?.Mix.Plants.Select(p => p.Plant).ToList() ?? [] : Chosen.Select(p => p.Plant.Name).ToList();
            if (names.Count == 0) return IsMixes ? Tr("Pick a mix: it takes the place of what grows there now") : Tr("Pick one plant or several");
            var text = IsMixes ? Tr($"{Mix!.Name}: {names.Count} plants, on {(Mix.Mix.Covered * 100).ToString("0.#", CultureInfo.InvariantCulture)} % of the spots") : names.Count == 1 ? Tr("1 plant chosen") : Tr($"{names.Count} plants chosen");
            int lacking = catalogue.Map(session.PlantWorld) is { } map ? names.Count(n => !map.Plants.ContainsKey(n)) : 0;
            return text + (lacking == 0 ? "" : lacking == names.Count ? Tr($". {session.PlantMapName} does not know them, so they are written into your terrain") : Tr($". {session.PlantMapName} does not know {lacking} of them, so they are written into your terrain"));
        }
    }

    private void Judge()
    {
        OnPropertyChanged(nameof(CanTake));
        OnPropertyChanged(nameof(AboutText));
        TakeCommand.NotifyCanExecuteChanged();
    }

    public IReadOnlyList<PlantShare>? Result { get; private set; }
    public event Action? Done;

    [RelayCommand(CanExecute = nameof(CanTake))]
    private void Take()
    {
        if (IsMixes) Result = Mix!.Mix.Plants;
        else
        {
            var added = Chosen.Where(c => now.All(p => !p.Plant.Equals(c.Plant.Name, StringComparison.OrdinalIgnoreCase))).Select(c => new PlantShare(c.Plant.Name, FirstShare)).ToList();
            // Where every spot is taken the others make room.
            float there = now.Sum(p => p.Share), room = Math.Max(0, 1 - added.Count * FirstShare);
            Result = [.. now.Select(p => there > room ? p with { Share = p.Share * room / there } : p), .. added.Select(p => p with { Share = Math.Min(FirstShare, 1f / added.Count) })];
        }
        Done?.Invoke();
    }

    /// <summary>The window is gone.</summary>
    public void Close() => session.Thumbnails.Ready -= OnPicture;
}
