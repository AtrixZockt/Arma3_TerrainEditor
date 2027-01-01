using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.World;

/// <summary>Everything the editor holds about one terrain.</summary>
public sealed class TerrainWorld
{
    public TerrainWorld(string name, HeightField heights)
    {
        Name = name;
        Heights = heights;
    }

    public string Name { get; set; }

    /// <summary>The ground as it is: the imported heights with all <see cref="HeightLayers"/> over them.</summary>
    public HeightField Heights { get; }

    /// <summary>The heights without the layers; null as long as there never was a layer (then <see cref="Heights"/> are the imported ones).</summary>
    public float[]? BaseHeights { get; set; }

    /// <summary>The file the imported heights came from, by name only; null when that is not known.</summary>
    public string? HeightSource { get; set; }

    /// <summary>
    /// What was changed on the ground, lowest first. A layer in this list is never changed, only replaced by a changed
    /// copy (<see cref="Editing.ChangeHeights"/>), so undo can go back to it.
    /// </summary>
    public List<HeightLayer> HeightLayers { get; } = new();

    public SurfaceGrid? Surfaces { get; set; }

    /// <summary>Which surface lies where, pixel by pixel; null until it is read, or when the terrain has none.</summary>
    public SurfaceMask? Mask { get; set; }

    /// <summary>What the project file kept of the mask, until <see cref="Mask"/> is put together from it and the tiles.</summary>
    public SavedMask? SavedMask { get; set; }

    /// <summary>The satellite and mask tiles on the project drive; null when the terrain has none yet.</summary>
    public SatelliteTileSet? Satellite { get; set; }

    /// <summary>The satellite picture since it was changed here; null as long as the tiles are all there is.</summary>
    public NewSatellite? NewSatellite { get; set; }

    private RoadNetwork? roads;
    private IReadOnlyList<Road>? roadList;

    /// <summary>The roads as lines, for drawing and for the tools that keep off them; null when the terrain has none. Setting them (as roads.shp has them) makes the list anew.</summary>
    public RoadNetwork? Roads
    {
        get => roads;
        set
        {
            (roads, roadList) = (value, null);
            if (value is { Library.Count: > 0 }) FileRoadTypes = value.Library;
        }
    }

    /// <summary>The roads one by one, as they are worked on. Changed only by <see cref="Editing.ChangeRoads"/>.</summary>
    public IReadOnlyList<Road> RoadList => roadList ??= roads is null ? [] : [.. roads.Roads.Select((r, i) => new Road { Id = i + 1, Name = r.Name, Type = r.Type, Order = r.Order, Points = r.Points })];

    /// <summary>The roads were changed here: the project keeps them, whatever roads.shp holds.</summary>
    public bool RoadsAreOwn { get; set; }

    /// <summary>The kinds of road; the ones every terrain can start with as long as no roadslib.cfg names others.</summary>
    public IReadOnlyDictionary<int, RoadType> RoadTypes
    {
        get => roadTypes ?? FileRoadTypes ?? StandardRoads.Types;
        set => roadTypes = value;
    }

    /// <summary>The kinds roadslib.cfg has; null when there is none.</summary>
    public IReadOnlyDictionary<int, RoadType>? FileRoadTypes { get; set; }

    /// <summary>A fingerprint of roads.shp as it was last read or written, to tell whether another program changed it.</summary>
    public string? RoadsPrint { get; set; }
    private IReadOnlyDictionary<int, RoadType>? roadTypes;

    /// <summary>The kinds were changed here and roadslib.cfg has to be written.</summary>
    public bool HasOwnRoadTypes => roadTypes is not null;

    /// <summary>Other roads, or the same with other kinds.</summary>
    public void SetRoads(IReadOnlyList<Road> list, IReadOnlyDictionary<int, RoadType>? types = null)
    {
        if (types is not null) roadTypes = types;
        var kinds = RoadTypes;
        roads = list.Count == 0 && roads is null && !HasOwnRoadTypes ? null
            : new RoadNetwork([.. list.Select(r => new RoadLine(r.Line, WidthOf(r.Type), r.Type) { Name = r.Name, Order = r.Order })], roads?.SourcePath)
              { Library = kinds, Textures = kinds.Values.Where(t => t.Texture is not null).ToDictionary(t => t.Id, t => t.Texture!) };
        roadList = list;
    }

    public float WidthOf(int type) => RoadTypes.TryGetValue(type, out var t) ? t.Width : RoadType.UnknownWidth;

    private IReadOnlyList<PlaceName> places = [];

    /// <summary>The names on the map. Changed only by <see cref="Editing.ChangePlaces"/>.</summary>
    public IReadOnlyList<PlaceName> Places { get => places; set => places = PlaceName.Numbered(value); }

    /// <summary>The names as the terrain's config had them when it was last read or written; null while there is none.</summary>
    public IReadOnlyList<PlaceName>? FilePlaces { get; set; }

    private IReadOnlyList<Airfield> airfields = [];

    /// <summary>The airfields, the main one first. Changed only by <see cref="Editing.ChangeAirfields"/>.</summary>
    public IReadOnlyList<Airfield> Airfields { get => airfields; set => airfields = Airfield.Numbered(value); }

    /// <summary>The airfields as the terrain's config had them when it was last read or written; null while that did not happen.</summary>
    public IReadOnlyList<Airfield>? FileAirfields { get; set; }

    /// <summary>The folders of the layer list that stay when they are empty. Changed only by <see cref="Editing.PutInFolder"/>.</summary>
    public IReadOnlyList<string> Folders { get; set; } = [];

    /// <summary>The colours painted on the satellite picture here, the last one first, as #RRGGBB.</summary>
    public IReadOnlyList<string> PictureColours { get; set; } = [];

    /// <summary>Selections and camera views kept under names. Changed only by <see cref="ChangeSaved"/>.</summary>
    public IReadOnlyList<SavedSelection> SavedSelections { get; set; } = [];
    public IReadOnlyList<SavedView> SavedViews { get; set; } = [];

    public ModelLibrary Models { get; } = new();

    public List<WorldObject> Objects { get; } = new();

    /// <summary>Object layers; every object's <see cref="WorldObject.Layer"/> indexes this list. Never empty.</summary>
    public List<ObjectLayer> Layers { get; } = [new ObjectLayer(ObjectLayer.DefaultName)];

    /// <summary>The template libraries the terrain uses, in the order Terrain Builder looks templates up.</summary>
    public List<TemplateLibrary> Libraries { get; } = new();

    /// <summary>
    /// What is in the .tml file of each library as last read or written (path and a fingerprint), to tell whether a
    /// library was changed here or its file by another program.
    /// </summary>
    public Dictionary<string, string> LibraryFiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Outlined areas that are filled with objects. A zone in this list is never changed, only replaced by a
    /// changed copy (<see cref="Editing.ChangeZones"/>), so undo can go back to it.
    /// </summary>
    public List<Zone> Zones { get; } = new();

    /// <summary>
    /// Walls, power lines and rows of trees set along lines. As with zones, one in this list is only ever replaced
    /// (<see cref="Editing.ChangeLines"/>).
    /// </summary>
    public List<Lines.ObjectLine> Lines { get; } = new();

    /// <summary>
    /// Outlines filled with a height or a surface, in the order they were filled: a later one lies over the earlier. As with zones,
    /// one in this list is only ever replaced (<see cref="Editing.ChangeAreas"/>).
    /// </summary>
    public List<Areas.FilledArea> FilledAreas { get; } = new();

    /// <summary>The rivers. As with zones, one in this list is only ever replaced (<see cref="Editing.ChangeRivers"/>).</summary>
    public List<Rivers.River> Rivers { get; } = new();

    /// <summary>
    /// The prefabs that stand here and are linked. As with zones, one in this list is only ever replaced. One without objects is gone;
    /// it stays in the list, for undo may bring the objects back.
    /// </summary>
    public IReadOnlyList<Prefabs.PlacedPrefab> PlacedPrefabs { get; set; } = [];

    /// <summary>An id for a new placed prefab, above those of all of them and of all objects.</summary>
    public int NewPlacedId()
    {
        int id = 0;
        foreach (var p in PlacedPrefabs) id = Math.Max(id, p.Id);
        foreach (var o in Objects) id = Math.Max(id, o.Group);
        return id + 1;
    }

    /// <summary>What the checks found and the owner of the terrain means to be so. Changed only by <see cref="Checks.IgnoreFindings"/>.</summary>
    public HashSet<Checks.IgnoredFinding> IgnoredFindings { get; } = new();

    /// <summary>An id for a new zone, line or river: above those of all of them and of all objects, so undo never finds it taken.</summary>
    public int NewZoneId()
    {
        int id = 0;
        foreach (var z in Zones) id = Math.Max(id, z.Id);
        foreach (var l in Lines) id = Math.Max(id, l.Id);
        foreach (var r in Rivers) id = Math.Max(id, r.Id);
        foreach (var o in Objects) id = Math.Max(id, o.Zone);
        return id + 1;
    }

    /// <summary>Number of objects in each layer (deleted ones not counted).</summary>
    public int[] CountByLayer()
    {
        var counts = new int[Layers.Count];
        foreach (var o in Objects)
            if (!o.Deleted && (uint)o.Layer < (uint)counts.Length) counts[o.Layer]++;
        return counts;
    }

    /// <summary>Objects that are not deleted.</summary>
    public int LiveObjectCount
    {
        get
        {
            int n = 0;
            foreach (var o in Objects) if (!o.Deleted) n++;
            return n;
        }
    }

    /// <summary>
    /// The terrain as it is now, for writing it on another thread while editing goes on. Surfaces, models, zones and
    /// libraries are shared: they are only added to or replaced, never changed. Heights are copied once they have layers,
    /// for a brush writes into them; so is the mask, when a project has to keep something of it.
    /// </summary>
    public TerrainWorld Snapshot()
    {
        var copy = new TerrainWorld(Name, BaseHeights is null ? Heights : Heights.Copy())
        {
            Surfaces = Surfaces, Satellite = Satellite, Roads = Roads, roadList = roadList, roadTypes = roadTypes, FileRoadTypes = FileRoadTypes, RoadsPrint = RoadsPrint, RoadsAreOwn = RoadsAreOwn, PlacedPrefabs = PlacedPrefabs, Places = Places, FilePlaces = FilePlaces, Airfields = Airfields, FileAirfields = FileAirfields, Folders = Folders, PictureColours = PictureColours, SavedSelections = SavedSelections, SavedViews = SavedViews, SourcePath = SourcePath, SourceFormat = SourceFormat,
            Mapframe = Mapframe, AddonPath = AddonPath, LayersFolder = LayersFolder, BaseHeights = BaseHeights, HeightSource = HeightSource,
            SavedMask = SavedMask, Game = Game, Plants = Plants, Materials = Materials, NewSatellite = NewSatellite?.Copy(), Mask = Mask is { NeedsSaving: true } m ? m.Copy() : null,
        };
        copy.HeightLayers.AddRange(HeightLayers);
        copy.Models.AddRange(Models);
        copy.Objects.AddRange(Objects);
        copy.Layers.Clear();
        copy.Layers.AddRange(Layers.Select(l => l.Copy()));
        copy.Libraries.AddRange(Libraries);
        foreach (var (file, print) in LibraryFiles) copy.LibraryFiles[file] = print;
        copy.Zones.AddRange(Zones);
        copy.Lines.AddRange(Lines);
        copy.FilledAreas.AddRange(FilledAreas);
        copy.Rivers.AddRange(Rivers);
        copy.IgnoredFindings.UnionWith(IgnoredFindings);
        return copy;
    }

    private int nextId = -1;

    /// <summary>An id no object has had, for a new object (above every id in use, deleted ones included).</summary>
    public int NewObjectId()
    {
        if (nextId < 0)
        {
            nextId = 1;
            foreach (var o in Objects) nextId = Math.Max(nextId, o.Id + 1);
        }
        return nextId++;
    }

    /// <summary>Where the terrain came from (a WRP path, a project file), for display.</summary>
    public string? SourcePath { get; set; }

    /// <summary>Format of the source, e.g. "8WVR" or "OPRW v25".</summary>
    public string? SourceFormat { get; set; }

    public float SizeMeters => Heights.SizeX;

    /// <summary>Size, texture layer, satellite and tile layout. Taken from the WRP when one was opened.</summary>
    public Mapframe Mapframe { get; set; } = new();

    /// <summary>The terrain's addon folder relative to the project drive, e.g. z\arm\addons\meravos.</summary>
    public string? AddonPath { get; set; }

    /// <summary>What config.cpp and the files beside it are written from; null until somebody set it. Not used when they are written by hand.</summary>
    public GameSettings? Game { get; set; }

    /// <summary>The grass and other plants on the ground; null as long as they are the game's. Changed only by <see cref="Editing.ChangePlants"/>.</summary>
    public PlantSettings? Plants { get; set; }

    /// <summary>What the ground materials made here were made from.</summary>
    public IReadOnlyList<GroundMaterial> Materials { get; set; } = [];
    public GroundMaterial? MaterialOf(string? texture) => texture is null ? null : Materials.FirstOrDefault(m => m.Picture == PlantSettings.Key(texture));

    /// <summary>The folder with the satellite and mask tiles (data\layers), when the terrain has some.</summary>
    public string? LayersFolder { get; set; }
}
