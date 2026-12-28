using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>The names of plants and mixes as people read them. The game only has the names of their classes.</summary>
public static partial class PlantNames
{
    // Class names of the game's mixes; anything else is made readable from its class name.
    private static readonly Dictionary<string, string> Mixes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GrassDryClutter"] = Tr("Dry grass"), ["GrassGreenClutter"] = Tr("Green grass"), ["GrassWildClutter"] = Tr("Wild grass"), ["WildFieldClutter"] = Tr("Wild field"), ["WeedClutter"] = Tr("Weeds"),
        ["ThornClutter"] = Tr("Thorns"), ["StonyClutter"] = Tr("Stony ground"), ["StonyThistleClutter"] = Tr("Stones and thistles"), ["MudClutter"] = Tr("Mud"), ["ForestPineClutter"] = Tr("Pine forest"),
        ["SeabedClutter"] = Tr("Seabed"), ["DirtClutter"] = Tr("Dirt"), ["RubbleClutter"] = Tr("Rubble"), ["StratisForestPineClutter"] = Tr("Pine forest"), ["StratisDryGrassClutter"] = Tr("Dry grass"),
        ["StratisGreenGrassClutter"] = Tr("Green grass"), ["StratisRockyClutter"] = Tr("Stony ground"), ["StratisThistlesClutter"] = Tr("Thorns"), ["StratisSeabedClutter"] = Tr("Seabed"), ["MaldenForestClutter"] = Tr("Pine forest"),
        ["GrassTallGroup"] = Tr("Tall grass"), ["RainForestGroup"] = Tr("Rainforest"), ["GrassShortGroup"] = Tr("Short grass"), ["VolcanoGroup"] = Tr("Volcano"), ["CliffGroup"] = Tr("Cliff"), ["RedDirtGroup"] = Tr("Red dirt"),
        ["SeabedExpGroup"] = Tr("Seabed"), ["KLGrass1"] = Tr("Meadow"), ["KLGrass2"] = Tr("Dry meadow"), ["KLForestCon"] = Tr("Conifer forest"), ["KLForestDec"] = Tr("Beech forest"), ["KLField"] = Tr("Wheat field"),
        ["KLStubble"] = Tr("Stubble field"), ["KLSoil"] = Tr("Soil"), ["KlWeatheredTarmac"] = Tr("Old tarmac"),
    };

    public static string OfMix(string name) => Mixes.TryGetValue(name, out var known) ? known : Readable(Regex.Replace(name, "(Clutter|Group)$", ""));

    /// <summary>StrGrassDryGroup is "Grass dry group".</summary>
    public static string OfPlant(string name) => Readable(name);

    private static string Readable(string name)
    {
        var n = Regex.Replace(name, "^(Str(?=[A-Z])|c_)", "");
        n = Humps().Replace(n, " ").Replace('_', ' ').Replace("Exp", "").Trim();
        n = Regex.Replace(n, "mediumgroup", "medium group", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\bbigl\b", "big", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, "^sea ?weed", "seaweed", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, "^(Str )?big ?fallen ?branches", "Fallen branches", RegexOptions.IgnoreCase);
        n = Regex.Replace(n, @"\bweat", "wheat", RegexOptions.IgnoreCase);
        n = Regex.Replace(Regex.Replace(n, @"(?<=\D)0?(\d)$", " $1"), " +", " ").Trim().ToLowerInvariant();
        return n.Length == 0 ? name : char.ToUpperInvariant(n[0]) + n[1..];
    }

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex Humps();
}

/// <summary>A plant that grows on the surface, with its share of the spots.</summary>
public sealed partial class PlantRow(PlantsViewModel panel, int index, string plant, string model) : ObservableObject
{
    public int Index { get; } = index;
    public string Plant { get; } = plant;
    public string Model { get; } = model;
    public string Name { get; } = PlantNames.OfPlant(plant);
    [ObservableProperty] private Bitmap? thumbnail;
    [ObservableProperty] private bool isPicked;
    [ObservableProperty] private bool isFixed;

    private float share;
    internal void Show(float now)
    {
        if (now == share) return;
        share = now;
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(Share));
    }

    public string Percent
    {
        get => (share * 100).ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            if (PlantsViewModel.Parsed(value) is { } v) panel.SetShare(Index, (float)(v / 100));
            OnPropertyChanged();
        }
    }

    public double Share { get => share * 100; set { if (Math.Abs(value - share * 100) > 0.4) panel.SetShare(Index, (float)Math.Round(value) / 100); OnPropertyChanged(); } }

    [RelayCommand] private void Pick() => panel.PickRow(Index);
    [RelayCommand] private void Remove() => panel.TakeOut(Index);
}

/// <summary>The Plants panel: the grass and other plants that grow on the surface picked in the Surfaces panel.</summary>
public sealed partial class PlantsViewModel : Tool
{
    private readonly EditorSession session;
    private readonly Dictionary<string, SurfacePlants> kept = []; // the mix a surface had before it was set to nothing or to the game's
    private bool posted;
    private int picked;

    public PlantsViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Plants";
        Title = Tr("Plants");
        session.PlantsChanged += Refresh;
        session.SurfacesChanged += Queue;
        session.SurfacesLoaded += Queue;
        session.PaintChanged += Queue;
        session.Thumbnails.Ready += (model, picture) => { foreach (var r in Rows) if (r.Model.Equals(model, StringComparison.OrdinalIgnoreCase)) r.Thumbnail = PlantPictures.Of(picture); };
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Terrain)) { kept.Clear(); Queue(); } };
        Refresh();
    }

    private void Queue()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; Refresh(); }, DispatcherPriority.Background);
    }

    internal static double? Parsed(string? text) => double.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;
    private static string Text(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    // ---- The surface ----

    private GroundSurface? Surface => session.Mask is { } m && session.ActiveSurface is >= 0 and var s && s < m.Surfaces.Count ? m.Surfaces[s] : null;
    private GrownSurface? grown;
    private SurfacePlants? Own => session.PlantSettings.Of(Surface?.Texture);

    public bool HasSurface => Surface is not null;
    public string EmptyText => session.Terrain is null ? "" : session.IsGroundBusy ? Tr("Reading the ground…") : Tr("The terrain has no surfaces yet.");
    public string Name => Surface is { } s ? EditorSession.Nice(s.Name, session.Mask!) : "";
    public string File => Surface?.Texture is { } t ? Path.GetFileName(t) : "";
    public Bitmap? Picture => Surface is null ? null : SurfacePictures.Of(session.SurfaceTextures, session.ActiveSurface);

    public bool IsGame => grown is not null && Own is null;
    public bool IsOwn => Own is { Plants.Count: > 0 };
    public bool IsNothing => Own is { Plants.Count: 0 };

    /// <summary>The surface has a picture of the terrain's own, so the terrain can say what grows on it.</summary>
    public bool CanChange => Surface is { } s && session.CanGrow(s);

    /// <summary>What a surface nobody has said anything about has: nothing.</summary>
    public string GameText => session.PlantsAreInOwnConfig ? Tr("As in config.cpp") : Tr("As in the game");
    public string GameTip => grown?.Rule is null ? Tr("The game does not know this ground picture: nothing grows there") : Tr("What the game lets grow on this ground picture");

    /// <summary>Why nothing can be changed here.</summary>
    public string Note => Surface is null || CanChange ? "" : session.Plants.IsEmpty ? Tr("The files of the game's maps are not on the project drive, so the plants are not known.")
        : Surface.Texture is null ? Tr("This surface has no ground picture.")
        : Tr("The game knows a surface by its ground picture, on every map alike. For plants of your own it needs a picture of your own, for example a photo of grass from above. What grows now stays and can then be changed.");
    public bool HasNote => Note.Length > 0;
    public bool CanGetOwnPicture => HasNote && !session.Plants.IsEmpty;

    [RelayCommand] private Task OwnPicture() => session.GiveOwnPictureAsync();
    [RelayCommand] private Task OwnMaterial() => session.AskMaterialAsync(edit: true);

    [RelayCommand]
    private async Task Show(PlantSource source)
    {
        if (Surface is not { Texture: { } texture } s || !CanChange) return;
        var key = PlantSettings.Key(texture);
        if (Own is { Plants.Count: > 0 } now) kept[key] = now;
        switch (source)
        {
            case PlantSource.Game when !IsGame: session.SetPlantsOn(s, null, Step); break;
            case PlantSource.Nothing when !IsNothing: session.SetPlantsOn(s, Start() with { Plants = [] }, Step); break;
            case PlantSource.Own when !IsOwn:
                if (kept.TryGetValue(key, out var before)) session.SetPlantsOn(s, before, Step);
                else if (Start() is { Plants.Count: > 0 } start) session.SetPlantsOn(s, start, Step);
                else await session.AskPlantsAsync(mixes: true);
                break;
        }
        Refresh();
    }

    private string Step => Tr("Change plants on ") + Name;

    /// <summary>What a mix of one's own begins with: what grows there now.</summary>
    private SurfacePlants Start() => Own ?? (grown?.Rule is { } r
        ? new SurfacePlants { Plants = session.Plants.Mix(r.Mix)?.Plants ?? [], Footsteps = r.Footsteps, Dust = r.Dust, Speed = r.Speed }
        : new SurfacePlants());

    private void Change(Func<SurfacePlants, SurfacePlants> change)
    {
        if (Surface is not { } s || !CanChange) { Refresh(); return; }
        session.SetPlantsOn(s, change(Start()), Step);
    }

    // ---- What grows ----

    public ObservableCollection<PlantRow> Rows { get; } = [];
    public string CoveredText => grown is not { Plants.Count: > 0 } g ? Tr("nothing") : Tr($"{Text(Math.Round(g.Covered * 100, 1))} % covered");
    public string BareText => Text(Math.Round((1 - (grown?.Covered ?? 0)) * 100, 1)) + " %";

    private void ChangePlant(int index, Func<PlantShare, PlantShare> change) => Change(p => index >= p.Plants.Count ? p : p with { Plants = [.. p.Plants.Select((x, i) => i == index ? change(x) : x)] });

    /// <summary>No more than the others leave.</summary>
    internal void SetShare(int index, float share)
    {
        var others = Start().Plants.Where((_, i) => i != index).Sum(p => p.Share);
        ChangePlant(index, p => p with { Share = Math.Clamp(share, 0.001f, Math.Max(0.001f, 1 - others)) });
    }

    internal void PickRow(int index)
    {
        picked = index;
        Refresh();
    }

    internal void TakeOut(int index)
    {
        if (picked >= index && picked > 0) picked--;
        Change(p => p with { Plants = [.. p.Plants.Where((_, i) => i != index)] });
    }

    [RelayCommand] private Task Add() => session.AskPlantsAsync(mixes: false);
    [RelayCommand] private Task TakeMix() => session.AskPlantsAsync(mixes: true);

    // ---- The plant picked ----

    private PlantShare? Picked => Start().Plants.ElementAtOrDefault(picked);
    private GroundPlant? Plain => Picked is { } p ? session.Plants.Plant(p.Plant, session.PlantWorld) : null;
    public bool HasPicked => Plain is not null;
    public string PickedName => Picked is { } p ? PlantNames.OfPlant(p.Plant) : "";

    public string SizeFrom { get => Text(Picked?.ScaleMin ?? Plain?.ScaleMin ?? 0); set => Number(value, 0.1, 4, v => ChangePlant(picked, p => p with { ScaleMin = v, ScaleMax = Math.Max(v, p.ScaleMax ?? Plain!.ScaleMax) })); }
    public string SizeTo { get => Text(Picked?.ScaleMax ?? Plain?.ScaleMax ?? 0); set => Number(value, 0.1, 4, v => ChangePlant(picked, p => p with { ScaleMax = v, ScaleMin = Math.Min(v, p.ScaleMin ?? Plain!.ScaleMin) })); }
    public bool SizeChanged => Picked is { } p && Plain is { } o && ((p.ScaleMin ?? o.ScaleMin) != o.ScaleMin || (p.ScaleMax ?? o.ScaleMax) != o.ScaleMax);

    public string Wind { get => Text((Picked?.Wind ?? Plain?.Wind ?? 0) * 100); set => Number(value, 0, 100, v => ChangePlant(picked, p => p with { Wind = v / 100 })); }
    public double WindSlider { get => (Picked?.Wind ?? Plain?.Wind ?? 0) * 100; set => Slide(value, WindSlider, v => ChangePlant(picked, p => p with { Wind = v / 100 })); }
    public bool WindChanged => Picked is { Wind: { } w } && w != Plain?.Wind;

    // ---- Walking and driving on it ----

    internal static readonly (string Id, string Name)[] Sounds =
    [
        ("grass", Tr("Grass")), ("drygrass", Tr("Dry grass")), ("grasstall_exp", Tr("Tall grass")), ("forest_exp", Tr("Forest")), ("dirt", Tr("Dirt")), ("gravel", Tr("Gravel")), ("sand", Tr("Sand")),
        ("stony", Tr("Stony")), ("rock", Tr("Rock")), ("concrete", Tr("Concrete")), ("asphalt_exp", Tr("Asphalt")), ("wood", Tr("Wood")), ("metal", Tr("Metal")),
    ];
    public ObservableCollection<string> Footsteps { get; } = [.. Sounds.Select(s => s.Name)];
    private string Sound => Own?.Footsteps ?? grown?.Rule?.Footsteps ?? new SurfacePlants().Footsteps;
    public int FootstepsIndex
    {
        get => Array.FindIndex(Sounds, s => s.Id.Equals(Sound, StringComparison.OrdinalIgnoreCase)) is >= 0 and var i ? i : Sounds.Length;
        set { if (value >= 0 && value < Sounds.Length && value != FootstepsIndex) Change(p => p with { Footsteps = Sounds[value].Id }); }
    }

    private float DustNow => Own?.Dust ?? grown?.Rule?.Dust ?? new SurfacePlants().Dust;
    private float SpeedNow => Own?.Speed ?? grown?.Rule?.Speed ?? new SurfacePlants().Speed;
    public string Dust { get => Text(DustNow * 100); set => Number(value, 0, 100, v => Change(p => p with { Dust = v / 100 })); }
    public double DustSlider { get => DustNow * 100; set => Slide(value, DustSlider, v => Change(p => p with { Dust = v / 100 })); }
    public string Speed { get => Text(SpeedNow * 100); set => Number(value, 10, 100, v => Change(p => p with { Speed = v / 100 })); }
    public double SpeedSlider { get => SpeedNow * 100; set => Slide(value, SpeedSlider, v => Change(p => p with { Speed = Math.Max(10, v) / 100 })); }

    // ---- On the whole terrain ----

    private PlantMap? Map => session.Plants.Map(session.PlantWorld);
    private string AsOn(bool changed) => changed || Map is null ? "" : session.PlantsAreInOwnConfig ? Tr("as in config.cpp") : Tr("as on ") + session.PlantMapName;
    public string Spacing { get => Text(session.PlantSettings.Spacing ?? Map?.Spacing ?? 0); set => Number(value, PlantSettings.LeastSpacing, PlantSettings.MostSpacing, v => session.EditPlants(p => p with { Spacing = v == Map?.Spacing ? null : v }, Tr("Distance between plants"))); }
    public string SpacingNote => AsOn(SpacingChanged);
    public bool SpacingChanged => session.PlantSettings.Spacing is not null;
    public string Distance { get => Text(session.PlantSettings.Distance ?? Map?.Distance ?? 0); set => Number(value, PlantSettings.LeastDistance, PlantSettings.MostDistance, v => session.EditPlants(p => p with { Distance = v == Map?.Distance ? null : v }, Tr("How far plants are seen"))); }
    public string DistanceNote => AsOn(DistanceChanged);
    public bool DistanceChanged => session.PlantSettings.Distance is not null;

    // ---- With the next pack ----

    public string PictureText => CanChange ? Tr("your own") : Tr("the game's, nothing to do");
    public string PlantsText
    {
        get
        {
            if (session.PlantsAreInOwnConfig) return Tr("not written: config.cpp is yours");
            if (Rows.Count(r => r.Model.Length == 0) is > 0 and var lost) return Tr($"{lost} in no map on the project drive, left out");
            // Every map has its own plants; those of others come along with the terrain.
            int lacking = grown?.Plants.Count(p => Map?.Plants.ContainsKey(p.Plant.Name) == false) ?? 0;
            return lacking == 0 ? grown is { Plants.Count: > 0 } ? Tr($"all known on {session.PlantMapName}") : Tr("none") : Tr($"{lacking} not known on {session.PlantMapName}, written into the terrain");
        }
    }
    public bool CanCopyLines => session.PlantsAreInOwnConfig && session.PlantLines() is { World.Length: > 0 } or { Surfaces.Length: > 0 } && session.PlantsAreInOwnConfig;

    [RelayCommand]
    private async Task CopyLines()
    {
        var (world, surfaces) = session.PlantLines();
        var text = (world.Length > 0 ? Tr("// Into the class of the terrain in CfgWorlds:") + "\n" + world + "\n" : "") + (surfaces.Length > 0 ? Tr("// At the end of config.cpp:") + "\n" + surfaces : "");
        if (session.Dialogs is { } d) await d.CopyTextAsync(text.ReplaceLineEndings("\r\n"));
    }

    // ---- ----

    [RelayCommand]
    private void Reset(string what)
    {
        switch (what)
        {
            case "size": ChangePlant(picked, p => p with { ScaleMin = null, ScaleMax = null }); break;
            case "wind": ChangePlant(picked, p => p with { Wind = null }); break;
            case "spacing": session.EditPlants(p => p with { Spacing = null }, Tr("Distance between plants")); break;
            case "distance": session.EditPlants(p => p with { Distance = null }, Tr("How far plants are seen")); break;
        }
    }

    private void Number(string? text, double least, double most, Action<float> set)
    {
        if (Parsed(text) is { } v) set((float)Math.Clamp(v, least, most));
        OnPropertyChanged(string.Empty); // what was typed may not be what counts
    }

    private static void Slide(double value, double now, Action<float> set)
    {
        if (!double.IsNaN(value) && Math.Abs(value - now) > 0.4) set((float)Math.Round(value));
    }

    private void Refresh()
    {
        grown = Surface is { } s && !session.Plants.IsEmpty ? session.GrownOn(s) : null;
        // By what is set, not by what grows: a plant nobody knows still has its row to take it out.
        var plants = grown is null ? [] : Start().Plants;
        if (!plants.Select(p => p.Plant).SequenceEqual(Rows.Select(r => r.Plant)))
        {
            Rows.Clear();
            for (int i = 0; i < plants.Count; i++)
            {
                var model = session.Plants.Plant(plants[i].Plant, session.PlantWorld)?.Model ?? "";
                var row = new PlantRow(this, i, plants[i].Plant, model);
                if (session.Thumbnails.TryGet(model, out var picture)) row.Thumbnail = PlantPictures.Of(picture);
                Rows.Add(row);
            }
            if (session.ShowsPlantPanel) AskForPictures();
        }
        if (picked >= plants.Count) picked = 0;
        for (int i = 0; i < plants.Count; i++)
        {
            Rows[i].Show(plants[i].Share);
            (Rows[i].IsPicked, Rows[i].IsFixed) = (i == picked, !CanChange);
        }
        // A sound the list does not have is shown by its own name.
        if (Footsteps.Count > Sounds.Length && Footsteps[^1] != Sound || FootstepsIndex < Sounds.Length) while (Footsteps.Count > Sounds.Length) Footsteps.RemoveAt(Footsteps.Count - 1);
        if (FootstepsIndex == Sounds.Length && Footsteps.Count == Sounds.Length) Footsteps.Add(Sound);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>The panel came into view, or went.</summary>
    internal void Shown(bool now)
    {
        session.ShowsPlantPanel = now;
        if (!now) return;
        _ = session.EnsureMaskAsync();
        AskForPictures();
    }

    private void AskForPictures()
    {
        foreach (var r in Rows.Reverse()) if (r is { Thumbnail: null, Model.Length: > 0 }) session.Thumbnails.RequestFirst(r.Model, session.Terrain?.Drive);
    }
}
