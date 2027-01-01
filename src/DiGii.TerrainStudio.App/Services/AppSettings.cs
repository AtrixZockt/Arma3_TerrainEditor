using System.Text.Json;
using DiGii.TerrainStudio.App.Docking;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A terrain opened before, for the start screen. Entries of older versions have only <see cref="Detail"/>.</summary>
public sealed record RecentTerrain(string Path, string Name, string Detail, DateTime Opened, string? Thumbnail)
{
    public double SizeMeters { get; init; }
    public int Objects { get; init; }
    public int HeightGrid { get; init; }
    public double HeightCell { get; init; }
    public float Lowest { get; init; }
    public float Highest { get; init; }
    public int Tiles { get; init; }
    public int Layers { get; init; }
    public int Libraries { get; init; }
}

/// <summary>What the editor remembers between starts, in %LOCALAPPDATA%\DiGii Terrain Studio\settings.json.</summary>
public sealed class AppSettings
{
    public static string Folder { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiGii Terrain Studio");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where settings are read from and written to; tests point it elsewhere.</summary>
    public string? FilePath { get; set; }

    /// <summary>The project drive's root, e.g. P:\ or E:\PDrive. Learned from the terrains opened, unless it was chosen.</summary>
    public string? ProjectDrive { get; set; }

    /// <summary>The project drive was chosen in the settings: opening a terrain does not change it.</summary>
    public bool ProjectDriveChosen { get; set; }

    /// <summary>The folder of Arma 3 chosen in the settings; null: the one Steam knows.</summary>
    public string? ArmaFolder { get; set; }

    /// <summary>The folder new terrains go in, relative to the project drive: z\tag\addons.</summary>
    public string AddonPrefix { get; set; } = FirstAddonPrefix;
    public const string FirstAddonPrefix = @"z\yourtag\addons";

    /// <summary>It was typed in the settings: opening a terrain does not change it.</summary>
    public bool AddonPrefixChosen { get; set; }

    /// <summary>What the views trade for speed.</summary>
    public GraphicsSettings Graphics { get; set; } = new();

    /// <summary>How the camera of the scene flies and looks.</summary>
    public CameraSettings Camera { get; set; } = new();

    /// <summary>The keys that differ from the first ones (see <see cref="KeyMap"/>).</summary>
    public Dictionary<string, string> Keys { get; set; } = new();

    /// <summary>While something is not saved, a copy of the terrain is kept beside the settings, in case the program ends unexpectedly.</summary>
    public bool SafetyCopies { get; set; } = true;
    public int SafetyMinutes { get; set; } = 10;

    /// <summary>How many copies are kept of a file the editor writes over.</summary>
    public int BackupsKept { get; set; } = 5;

    /// <summary>The terrain used last opens by itself at the start.</summary>
    public bool OpenLastTerrain { get; set; }

    /// <summary>What happens with newer versions of the program, and whether those still being tried out count.</summary>
    public UpdateWish Updates { get; set; }
    public bool TestVersions { get; set; }

    /// <summary>The language of the program, "en" or "de"; empty: the one of Windows. It counts from the next start.</summary>
    public string Language { get; set; } = "";

    /// <summary>The window of the first start has been seen.</summary>
    public bool FirstStartDone { get; set; }

    public List<RecentTerrain> Recent { get; set; } = new();

    /// <summary>The object brush as it was last used.</summary>
    public BrushSettings Brush { get; set; } = new();

    /// <summary>Brushes saved under a name; they serve every terrain.</summary>
    public List<BrushSettings> Brushes { get; set; } = new();

    /// <summary>What zones are filled with, saved under names; they serve every terrain. The first start has one to begin with.</summary>
    public List<ZoneRecipe> Recipes { get; set; } = [ZoneRecipe.PineForest(), ZoneRecipe.PineForestWithEdge()];

    /// <summary>Which of the recipes that came later were added already, so one that was deleted does not come back.</summary>
    public int RecipesGiven { get; set; }

    /// <summary>What was last looked for among the objects.</summary>
    public SavedSearch Search { get; set; } = new("", new());

    /// <summary>Searches saved under names; they serve every terrain.</summary>
    public List<SavedSearch> Searches { get; set; } = [.. SavedSearch.Ready];

    /// <summary>What lines are made of, saved under names; the first start has those that need only the game's own objects.</summary>
    public List<LineRecipe> LineRecipes { get; set; } = [.. LineRecipe.Ready];

    /// <summary>The objects of a line are set again after each change.</summary>
    public bool ResetLines { get; set; } = true;

    /// <summary>Points of walls go where whole pieces fill the sides.</summary>
    public bool WholePieces { get; set; } = true;

    /// <summary>The place names tool draws the area of every name, not only of the one picked.</summary>
    public bool NameAreas { get; set; }

    /// <summary>It marks clear summits that have no name.</summary>
    public bool NameSummits { get; set; } = true;

    /// <summary>Folders with compositions besides those of the profiles and the Workshop.</summary>
    public List<string> CompositionFolders { get; set; } = new();

    /// <summary>A zone is filled again after each change of its outline or settings.</summary>
    public bool RefillZones { get; set; } = true;

    /// <summary>The zone tool marks the places that stay free because something was taken out there.</summary>
    public bool ShowKeptPlaces { get; set; } = true;

    /// <summary>A filled area is filled again after each change of its outline or settings, and what the next one starts with.</summary>
    public bool RefillAreas { get; set; } = true;

    /// <summary>A river is dug again after each change; and what the next one starts with.</summary>
    public bool RedigRivers { get; set; } = true;
    public Rivers.River River { get; set; } = FirstRiver;
    internal static readonly Rivers.River FirstRiver = new() { Id = 0, Widths = [12], Bed = "stony", Bank = "dirt" };
    public Areas.FilledArea HeightFill { get; set; } = FirstHeightFill;
    public Areas.FilledArea SurfaceFill { get; set; } = FirstSurfaceFill;
    internal static readonly Areas.FilledArea FirstHeightFill = new() { Id = 0 }, FirstSurfaceFill = new() { Id = 0, Kind = Areas.AreaKind.Surface };

    /// <summary>Moved and placed objects stand on floors, roofs and piers, not only on the ground.</summary>
    public bool SnapToSurfaces { get; set; } = true;

    /// <summary>Prefabs dragged into the scene stay linked to their prefab.</summary>
    public bool PlaceLinked { get; set; } = true;

    /// <summary>Walls, fences and piers join end to end.</summary>
    public bool SnapEnds { get; set; } = true;

    /// <summary>Moved and placed objects are set on a grid, and how many metres its lines are apart.</summary>
    public bool GridOn { get; set; }
    public float GridEvery { get; set; } = 5;

    /// <summary>The measuring tool stays on the ground; off: its points can be set on objects too. And it writes the length on each side.</summary>
    public bool MeasureOnGround { get; set; } = true;
    public bool MeasureLengths { get; set; } = true;

    /// <summary>The airfields tool shows the way planes come in, and the taxiways.</summary>
    public bool FlightPaths { get; set; } = true;
    public bool Taxiways { get; set; } = true;

    /// <summary>The camera flies level, as in the Eden editor; off: where it looks.</summary>
    public bool KeepCameraHeight { get; set; } = true;

    /// <summary>The height brushes.</summary>
    public SculptSettings Sculpt { get; set; } = new();

    /// <summary>The surface brushes and what the views show while the ground is painted.</summary>
    public SurfaceSettings Paint { get; set; } = new();

    /// <summary>The brushes for the satellite picture.</summary>
    public PictureSettings Picture { get; set; } = new();

    /// <summary>What a new road gets, and how the ground looks while roads are worked on.</summary>
    public RoadSettings Roads { get; set; } = new();

    /// <summary>How the satellite picture was last made from the ground.</summary>
    public SatelliteSettings Satellite { get; set; } = new();

    /// <summary>What the last picture of a terrain showed.</summary>
    public TerrainPictureSettings TerrainPicture { get; set; } = new();

    /// <summary>What was last generated.</summary>
    public GeneratorChoice Generator { get; set; } = new();

    /// <summary>How terrains are packed, and how the game is started on them.</summary>
    public BuildSettings Build { get; set; } = new();

    /// <summary>Who made the terrains, for config.cpp.</summary>
    public string Author { get; set; } = "";

    /// <summary>How the panels lay when the window was last closed; null: as at the first start.</summary>
    public PanelLayout? Layout { get; set; }

    /// <summary>The saved layout in use; empty: the default one.</summary>
    public string LayoutName { get; set; } = "";

    /// <summary>Layouts saved under names.</summary>
    public List<NamedLayout> Layouts { get; set; } = [];

    /// <summary>What the map shows.</summary>
    public MapOptions Map { get; set; } = new();

    public static AppSettings Load(string? path = null)
    {
        path ??= System.IO.Path.Combine(Folder, "settings.json");
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
                if (s is not null)
                {
                    s.FilePath = path;
                    if (!Enum.IsDefined(s.Updates)) s.Updates = UpdateWish.Install;
                    s.FirstStartDone |= s.Recent.Count > 0; // used before there was such a window
                    s.Brush.Clamp();
                    s.Sculpt.Clamp();
                    (s.Graphics ??= new()).Clamp();
                    (s.Camera ??= new()).Clamp();
                    s.Keys ??= new();
                    if (!EditorSession.GridSteps.Contains(s.GridEvery)) s.GridEvery = 5;
                    s.SafetyMinutes = Math.Clamp(s.SafetyMinutes, 1, 60);
                    s.BackupsKept = Math.Clamp(s.BackupsKept, 1, 50);
                    (s.Paint ??= new()).Clamp();
                    s.River = (s.River ?? FirstRiver) is var next ? next.Clamped() with { Id = 0, Widths = [next.Widths is [var wide, ..] && float.IsFinite(wide) ? Math.Clamp(wide, Rivers.River.LeastWidth, Rivers.River.MostWidth) : 12], Dug = true } : FirstRiver;
                    s.HeightFill = (s.HeightFill ?? FirstHeightFill).Clamped() with { Id = 0, Kind = Areas.AreaKind.Height, Height = 0, OwnHeight = false };
                    s.SurfaceFill = (s.SurfaceFill ?? FirstSurfaceFill).Clamped() with { Id = 0, Kind = Areas.AreaKind.Surface };
                    (s.Picture ??= new()).Clamp();
                    (s.Roads ??= new()).Clamp();
                    (s.Build ??= new()).Clamp();
                    (s.Satellite ??= new()).Clamp();
                    s.TerrainPicture = (s.TerrainPicture ?? new()).Clamped();
                    (s.Generator ??= new()).Clamp();
                    s.Layouts = [.. (s.Layouts ?? []).Where(l => l is { Name.Length: > 0, Layout.Main: not null })];
                    if (s.Layout?.Main is null) s.Layout = null;
                    if (s.Search is not { Name: not null, Query.Model: not null }) s.Search = new("", new());
                    s.Searches = [.. (s.Searches ?? []).Where(x => x is { Name.Length: > 0, Query.Model: not null })];
                    foreach (var b in s.Brushes) b.Clamp();
                    if (s.RecipesGiven < 1 && ZoneRecipe.PineForestWithEdge() is var edged && !s.Recipes.Any(r => string.Equals(r.Name, edged.Name, StringComparison.OrdinalIgnoreCase))) s.Recipes.Add(edged);
                    s.RecipesGiven = 1;
                    foreach (var r in s.Recipes) r.Clamp();
                    s.LineRecipes = [.. (s.LineRecipes ?? []).OfType<LineRecipe>().Select(r => r.Clamped())];
                    return s;
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken settings file must not stop the editor; it is rewritten on the next save.
        }
        return new AppSettings { FilePath = path, RecipesGiven = 1 };
    }

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Puts a terrain at the top of the recent list (at most 12, files that still exist).</summary>
    public void AddRecent(RecentTerrain entry)
    {
        Recent.RemoveAll(r => string.Equals(r.Path, entry.Path, StringComparison.OrdinalIgnoreCase) || !File.Exists(r.Path));
        Recent.Insert(0, entry);
        if (Recent.Count > 12) Recent.RemoveRange(12, Recent.Count - 12);
        Save();
    }

    /// <summary>The project drive to use: the remembered one, else P:\ when it holds the game data.</summary>
    public string? EffectiveProjectDrive()
    {
        if (ProjectDrive is not null && Directory.Exists(ProjectDrive)) return ProjectDrive;
        return Directory.Exists(@"P:\a3") ? @"P:\" : null;
    }
}
