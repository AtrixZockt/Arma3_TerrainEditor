using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Build;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The grass and other plants on the ground: what the game knows, what the terrain says, and what the scene shows of it.</summary>
public sealed partial class EditorSession
{
    private Task<PlantCatalogue>? readingPlants;
    private string? plantsReadFor;
    private string? plantStep; // what is being changed; not an undo step yet
    private PlantSettings? plantsBefore;
    private DispatcherTimer? plantTimer;

    /// <summary>The scene shows the plants on the ground around the camera.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PlantsTip))] private bool showPlants = true;
    partial void OnShowPlantsChanged(bool value) { View.ShowPlants = value; ViewChanged?.Invoke(); }

    public string PlantsTip => Settings.Graphics.Quality.PlantDistance is > 0 and var to ? Tr($"Plants on the ground, up to {to:0} m") : Tr("Plants on the ground (off in the settings)");

    /// <summary>All plants, mixes and surfaces the game has; empty until they are read.</summary>
    public PlantCatalogue Plants { get; private set; } = PlantCatalogue.Empty;

    /// <summary>What this terrain says about its plants.</summary>
    public PlantSettings PlantSettings => Terrain?.World.Plants ?? new();

    /// <summary>What grows changed, or what the game has was read.</summary>
    public event Action? PlantsChanged;

    /// <summary>Its config.cpp was written by hand: the editor writes nothing about plants into it.</summary>
    public bool PlantsAreInOwnConfig { get; private set; }

    /// <summary>The class the plants come from: the map the terrain is built upon, or its own when config.cpp is the owner's.</summary>
    public string PlantWorld => Plants.Map(plantWorld) is null ? BaseMap.Of(PlantBase).Class : plantWorld; // a config.cpp may be written so that only the game can read it
    private string plantWorld = BaseMap.All[0].Class;

    /// <summary>That map's name.</summary>
    public string PlantMapName => BaseMap.Of(PlantBase).Name;
    private string? PlantBase { get; set; }

    public GrownSurface GrownOn(GroundSurface surface) => GrownSurface.Of(surface, Terrain?.World.Plants, Plants, PlantWorld);

    /// <summary>Whether the terrain can say what grows on a surface; not for the game's own pictures.</summary>
    public bool CanGrow(GroundSurface surface) => GameFiles.CanOwn(surface.Texture, Terrain?.World.AddonPath, Plants);

    /// <summary>What stands where, for the scene; null while the ground or the plants are not read.</summary>
    internal PlantGrowth? MakeGrowth() => Terrain is { } t && Mask is { } mask && !Plants.IsEmpty ? new PlantGrowth(t.World, mask, Plants, PlantWorld) : null;

    /// <summary>Reads what the game has, once the ground is read, and again when that has pictures from elsewhere.</summary>
    public async Task ReadPlantsAsync()
    {
        if (Terrain is not { Drive: { } } t || Mask is null) return;
        var reading = PlantsOf(t);
        var read = await reading;
        if (Terrain != t || readingPlants != reading || Plants == read) return;
        Plants = read;
        PlantsChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    /// <summary>The same for work in the background, which needs them now.</summary>
    private Task<PlantCatalogue> PlantsOf(LoadedTerrain t)
    {
        var drive = t.Drive!;
        var folder = t.World.AddonPath is { } addon ? drive.Resolve(addon) : null;
        var config = folder is null ? null : Path.Combine(folder, GameFiles.Config);
        bool own = config is not null && (File.Exists(config) ? !Written.IsOurs(config) : File.Exists(config + ".ignore"));
        var (cls, from) = (BaseMap.Of(GameSettings.Base).Class, (string?)GameSettings.Base);
        if (own && ReadOwnConfig() is { } said) (cls, from) = (said.Class, said.Base);
        bool other = (PlantsAreInOwnConfig, plantWorld, PlantBase) != (own, cls, from);
        (PlantsAreInOwnConfig, plantWorld, PlantBase) = (own, cls, from);
        // Pictures of the terrain itself are explained by a config the editor writes from what is said here.
        var inside = t.World.AddonPath is { } a ? a.Trim('\\') + "\\" : "?";
        var textures = (Mask?.Surfaces ?? []).Select(s => s.Texture).OfType<string>().Where(x => !PlantReader.IsGame(x) && !x.StartsWith(inside, StringComparison.OrdinalIgnoreCase)).Order().ToList();
        var key = string.Join("|", [drive.Root, own ? folder : "", .. textures]);
        if (readingPlants is null || plantsReadFor != key)
        {
            plantsReadFor = key;
            readingPlants = Task.Run(() =>
            {
                var problems = new List<string>();
                var read = PlantCatalogue.Empty;
                try { read = PlantReader.Read(drive, textures, own ? folder : null, problems); }
                catch (Exception e) { problems.Add(e.Message); }
                if (problems.Count > 0) Dispatcher.UIThread.Post(() => { foreach (var p in problems) Warn(Tr("Plants: ") + p); });
                return read;
            });
        }
        else if (other) Dispatcher.UIThread.Post(() => PlantsChanged?.Invoke());
        return readingPlants;
    }

    private void ForgetPlants()
    {
        plantTimer?.Stop();
        (readingPlants, plantsReadFor, plantStep, plantsBefore, Plants) = (null, null, null, null, PlantCatalogue.Empty);
        PlantsChanged?.Invoke();
    }

    // ---- Changing them ----

    private bool HasPlantChanges => plantStep is not null;

    /// <summary>
    /// Changes what grows. The scene shows it at once; it becomes one undo step after a short pause, so dragging a slider is one step.
    /// </summary>
    public void EditPlants(Func<PlantSettings, PlantSettings> change, string step)
    {
        if (Terrain is not { } t || History is null) return;
        if (plantStep is not null && plantStep != step) CommitPlants();
        bool first = plantStep is null;
        if (first) plantsBefore = t.World.Plants;
        t.World.Plants = change(PlantSettings);
        plantStep = step;
        if (first) RaiseHistoryState();
        plantTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => CommitPlants()) { IsEnabled = false };
        plantTimer.Stop();
        plantTimer.Start();
        PlantsChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    public void SetPlantsOn(GroundSurface surface, SurfacePlants? plants, string step)
    {
        if (surface.Texture is { } texture) EditPlants(p => p.With(texture, plants), step);
    }

    /// <summary>What was changed is one undo step from now on.</summary>
    public void CommitPlants()
    {
        plantTimer?.Stop();
        if (plantStep is not { } step || Terrain is not { } t || History is null) return;
        plantStep = null;
        var edit = new ChangePlants(step, plantsBefore, t.World.Plants);
        plantsBefore = null;
        History.Record(edit, new ObjectChange([], Plants: true));
    }

    private void PlantsChangedBy(ObjectChange change)
    {
        if (change.Plants) PlantsChanged?.Invoke();
    }

    /// <summary>The panel with the plants is in view: the surfaces say what grows on them.</summary>
    [ObservableProperty] private bool showsPlantPanel;

    /// <summary>What to put into a config.cpp written by hand.</summary>
    public (string World, string Surfaces) PlantLines() => Terrain is { } t ? GameFiles.PlantLines(t.World, GameSettings with { Base = PlantBase ?? GameSettings.Base }, Mask?.Surfaces ?? [], Plants) : ("", "");

    /// <summary>The window with all mixes and plants, for the surface in use.</summary>
    public async Task AskPlantsAsync(bool mixes)
    {
        if (Dialogs is not { } d || Mask is not { } mask || ActiveSurface is not (>= 0 and var s) || !CanGrow(mask.Surfaces[s])) return;
        var surface = mask.Surfaces[s];
        var form = new ViewModels.PlantsWindowViewModel(this, surface, mixes);
        await d.PlantsAsync(form);
        if (form.Result is not { } plants || Terrain is null) return;
        var own = PlantSettings.Of(surface.Texture) ?? (Plants.RuleOf(surface.Texture) is { } r ? new SurfacePlants { Footsteps = r.Footsteps, Dust = r.Dust, Speed = r.Speed } : new SurfacePlants());
        SetPlantsOn(surface, own with { Plants = plants }, (mixes ? Tr("Take a mix on ") : Tr("Add plants on ")) + Nice(surface.Name, mask));
        CommitPlants();
    }
}
