using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>An entry of a list: a value for all shapes, or the column it is read from.</summary>
public sealed record ShapeChoice(string Label, object? Value, int Column = -1)
{
    public override string ToString() => Label;
}

/// <summary>A list to choose from; it says when the person chose something else.</summary>
public sealed class ShapeList(Action changed) : ObservableObject
{
    private int index = -1;
    private bool filling;

    public ObservableCollection<ShapeChoice> Options { get; } = [];
    public ShapeChoice? Now => (uint)index < (uint)Options.Count ? Options[index] : null;
    public int Column => Now?.Column ?? -1;

    // A list refilled behind its index would show nothing: it has none meanwhile.
    public int Index { get => filling ? -1 : index; set { if (filling || value < 0 || value == index) return; index = value; OnPropertyChanged(); changed(); } }

    public void Fill(IEnumerable<ShapeChoice> options, Func<ShapeChoice, bool> now)
    {
        filling = true;
        OnPropertyChanged(nameof(Index));
        Options.Clear();
        foreach (var o in options) Options.Add(o);
        index = -1;
        for (int i = 0; i < Options.Count && index < 0; i++) if (now(Options[i])) index = i;
        filling = false;
        OnPropertyChanged(nameof(Index));
    }

    public void Pick(Func<ShapeChoice, bool> wanted)
    {
        for (int i = 0; i < Options.Count; i++) if (wanted(Options[i])) { Index = i; return; }
    }
}

/// <summary>Something with a check box in the window: a file to import, or a kind of thing to export.</summary>
public abstract partial class ShapeItem(ShapesViewModel owner, string name, ShapeKind kind) : ObservableObject
{
    protected ShapesViewModel Owner { get; } = owner;
    public string Name { get; } = name;
    public ShapeKind Kind { get; } = kind;
    public string Note { get; protected set; } = "";
    public bool IsAreas => Kind == ShapeKind.Areas;
    public bool IsLines => Kind == ShapeKind.Lines;
    public bool IsPoints => Kind == ShapeKind.Points;
    [ObservableProperty] private bool isOn = true;
    [ObservableProperty] private bool isPicked;
    partial void OnIsOnChanged(bool value) { if (value) Owner.Picked = this; Owner.Refresh(); }

    [RelayCommand]
    private void Pick() => Owner.Picked = this;
}

/// <summary>A file to import and what becomes of its shapes.</summary>
public sealed partial class ShapeFileItem : ShapeItem
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private readonly bool ready;

    public ShapeFileItem(ShapesViewModel owner, EditorSession session, ShapeLayer layer, ShapeUse? wanted) : base(owner, layer.Name, layer.Kind)
    {
        (this.session, Layer) = (session, layer);
        Note = About(layer.Kind, layer.Parts);
        void Changed() { if (ready) Refresh(); }
        (NameList, RecipeList, HeightList, SurfaceList, LineList, RoadList, ModelList, TurnedList, SizeList, IntoList, KindList) =
            (new(Changed), new(Changed), new(Changed), new(Changed), new(Changed), new(RoadChosen), new(Changed), new(Changed), new(Changed), new(Changed), new(Changed));
        var t = layer.Table;
        var world = session.Terrain!.World;
        var file = Path.GetFileNameWithoutExtension(layer.File);

        int name = t.Find("NAME", "TITLE", "LABEL", "TEXT");
        if (name < 0) name = Array.FindIndex([.. t.Columns], c => !c.IsNumber && c.Name.Contains("NAME", StringComparison.OrdinalIgnoreCase));
        NameList.Fill([.. IsPoints ? [] : new[] { new ShapeChoice(IsLines ? Tr("after their kind") : $"{file} 1, 2, 3…", null) }, .. Columns(false)], c => c.Column == name);

        var recipes = session.Settings.Recipes.Select(r => r.Name).Where(n => n.Length > 0).ToList();
        int recipe = Known("RECIPE", v => recipes.Contains(v, StringComparer.OrdinalIgnoreCase));
        RecipeList.Fill([new(Tr("none yet"), ""), .. recipes.Select(r => new ShapeChoice(r, r)), .. Columns(false)], c => c.Column == recipe);

        var lines = session.Settings.LineRecipes.Select(r => r.Name).Where(n => n.Length > 0).ToList();
        int line = Known("RECIPE", v => lines.Contains(v, StringComparer.OrdinalIgnoreCase));
        var inUse = session.SavedLineRecipe?.Name;
        LineList.Fill([.. inUse is null ? [new ShapeChoice(Tr("as the line tool is set"), "")] : Array.Empty<ShapeChoice>(), .. lines.Select(r => new ShapeChoice(r, r)), .. Columns(false)],
            c => line >= 0 ? c.Column == line : string.Equals((string?)c.Value, inUse ?? "", StringComparison.OrdinalIgnoreCase));

        // Any file numbers its lines in ID; only with ORDER beside it, as Terrain Builder writes it, is it the kind of road.
        int road = t.Find("ORDER") >= 0 ? t.Find("ID") : -1, type = session.NewRoadType;
        RoadList.Fill([.. session.RoadTypes.Values.OrderBy(r => r.Id).Select(r => new ShapeChoice(string.Create(Inv, $"{r.Name}, {r.Width:0.#} m"), r.Id)), .. t.Find("ID") is >= 0 and var id0 ? [new ShapeChoice(Tr("from the column ") + t.Columns[id0].Name, null, id0)] : Array.Empty<ShapeChoice>(), .. Columns(true)],
            c => road >= 0 ? c.Column == road : c.Value is int id && id == type);
        join = road < 0;
        RoadsHere = world.RoadList.Count;

        // The model: the column that names most of them, else the one of the selected object.
        var columns = IsPoints ? Columns(false).Select(c => (c.Column, Paths: Models(c.Column))).Where(c => c.Paths.Count > 0).OrderByDescending(c => c.Paths.Count).ThenBy(c => t.Columns[c.Column].Name == "MODEL" ? 0 : 1).ToList() : [];
        int model = columns.Count > 0 ? columns[0].Column : -1;
        var selected = session.Selection.Count > 0 ? world.Models[world.Objects[session.Selection.First()].ModelIndex].Path : null;
        if (IsPoints)
            ModelList.Fill([.. Columns(false), .. world.Models.Models.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(m => new ShapeChoice(m.Name, m.Path))],
                c => model >= 0 ? c.Column == model : selected is not null && Equals(c.Value, selected));
        int turned = t.Find("HEADING", "YAW", "ROTATION", "DIRECTION", "ANGLE"), size = t.Find("SCALE", "SIZE");
        TurnedList.Fill([new(Tr("at random"), null), new(Tr("not at all"), 0f), .. Columns(true)], c => c.Column == turned);
        SizeList.Fill([new(Tr("at random"), null), .. Columns(true)], c => c.Column == size);
        var plants = (model >= 0 ? columns[0].Paths : selected is not null ? [selected] : []).Select(p => world.Models.TryGetIndex(p, out int m) ? world.Models[m].Category : ObjectCategory.Other).ToList();
        if (plants.Count > 0 && plants.All(c => c is ObjectCategory.Tree or ObjectCategory.Bush)) (from, to) = (0.9f, 1.15f);
        IntoList.Fill([new(Tr("New: ") + file, file), .. world.Layers.Where(l => !l.Locked).Select(l => new ShapeChoice(l.Name, l.Name))], _ => true);

        int kind = t.Find("TYPE", "KIND");
        if (kind >= 0 && !Values(kind).Any(v => PlaceKind.Of(v) is not null || PlaceKind.All.Any(k => string.Equals(k.Title, v, StringComparison.OrdinalIgnoreCase)))) kind = -1;
        KindList.Fill([.. PlaceKind.All.Select(k => new ShapeChoice(k.Title, k.Type)), .. Columns(false)], c => kind >= 0 ? c.Column == kind : Equals(c.Value, "NameLocal"));

        var possible = layer.Kind switch
        {
            ShapeKind.Areas => new[] { (ShapeUse.Zones, Tr("Zones")), (ShapeUse.Heights, Tr("Heights")), (ShapeUse.Ground, Tr("Ground")) },
            ShapeKind.Lines => [(ShapeUse.Lines, Tr("Lines")), (ShapeUse.Roads, Tr("Roads"))],
            _ => [(ShapeUse.Objects, Tr("Objects")), (ShapeUse.Places, Tr("Place names"))],
        };
        use = wanted is { } w && possible.Any(p => p.Item1 == w) ? w
            : IsLines && (road >= 0 || layer.Name.Contains("road", StringComparison.OrdinalIgnoreCase)) ? ShapeUse.Roads
            : IsPoints && model < 0 && name >= 0 ? ShapeUse.Places : possible[0].Item1;
        Uses = [.. possible.Select(p => new ShapeUseItem(this, p.Item1, p.Item2))];
        FillHeights();
        FillSurfaces();
        ready = true;
        Refresh();
    }

    public ShapeLayer Layer { get; }
    public IReadOnlyList<ShapeUseItem> Uses { get; }

    private ShapeUse use;
    public ShapeUse Use { get => use; set { if (use == value) return; use = value; Owner.Picked = this; Refresh(); } }

    public ShapeList NameList { get; }
    public ShapeList RecipeList { get; }
    public ShapeList HeightList { get; }
    public ShapeList SurfaceList { get; }
    public ShapeList LineList { get; }
    public ShapeList RoadList { get; }
    public ShapeList ModelList { get; }
    public ShapeList TurnedList { get; }
    public ShapeList SizeList { get; }
    public ShapeList IntoList { get; }
    public ShapeList KindList { get; }

    // ---- Which rows are there ----

    public bool IsZones => Use == ShapeUse.Zones;
    public bool IsHeights => Use == ShapeUse.Heights;
    public bool IsGround => Use == ShapeUse.Ground;
    public bool BecomesLines => Use == ShapeUse.Lines;
    public bool IsRoads => Use == ShapeUse.Roads;
    public bool IsObjects => Use == ShapeUse.Objects;
    public bool IsPlaces => Use == ShapeUse.Places;
    public bool HasName => !IsObjects;
    public bool HasFill => IsZones && (RecipeList.Column >= 0 || RecipeList.Now?.Value is string { Length: > 0 });
    public bool HasHeight => IsHeights && Way != AreaWay.Even;
    public bool HasOwnHeight => HasHeight && HeightList.Now?.Value is "own";
    public bool HasReplace => IsRoads && RoadsHere > 0;
    public bool HasSizeList => IsObjects && SizeList.Options.Count > 1;
    public string SizeLabel => HasSizeList ? "" : Tr("Size");
    public bool HasSizes => IsObjects && SizeList.Column < 0;

    // ---- Their values ----

    private bool fill = true, wholePieces = true, uneven = true, join, replace;
    private float own, unevenBy = 6, from = 1, to = 1;
    private AreaWay way;

    public bool FillThem { get => fill; set { fill = value; Refresh(); } }
    public string FillText { get; private set; } = "";
    public static IReadOnlyList<string> Ways { get; } = [Tr("To a height"), Tr("Higher or lower"), Tr("Evened out")];
    public AreaWay Way => way;
    public int WayIndex { get => (int)way; set { if (value < 0 || (int)way == value) return; way = (AreaWay)value; FillHeights(); Refresh(); } }
    public string OwnHeight { get => Text(own); set => Take(value, v => own = v); }
    public bool Uneven { get => uneven; set { uneven = value; Refresh(); } }
    public string UnevenBy { get => Text(unevenBy); set => Take(value, v => unevenBy = Math.Clamp(v, 0.5f, 50)); }
    public bool WholePieces { get => wholePieces; set { wholePieces = value; Refresh(); } }
    public bool JoinRoads { get => join; set { join = value; Refresh(); } }
    public bool ReplaceRoads { get => replace; set { replace = value; Refresh(); } }
    public int RoadsHere { get; }
    public string ReplaceText => RoadsHere == 1 ? Tr("the road here now") : Tr($"the {RoadsHere.ToString("N0", Inv)} roads here now");
    public string SizeFrom { get => from.ToString("0.00", Inv); set => Take(value, v => { from = Math.Clamp(v, 0.05f, 20); to = Math.Max(from, to); }); }
    public string SizeTo { get => to.ToString("0.00", Inv); set => Take(value, v => { to = Math.Clamp(v, 0.05f, 20); from = Math.Min(from, to); }); }

    /// <summary>How many things it makes, and what is wrong with it.</summary>
    public int Count { get; private set; }
    public string? Problem { get; private set; }
    public bool HasProblem => Problem is not null;

    private void RoadChosen()
    {
        if (!ready) return;
        join = RoadList.Column < 0; // a road network from a file has its crossings already
        Refresh();
    }

    private void FillHeights()
    {
        var now = HeightList.Now;
        HeightList.Fill([.. way == AreaWay.Level ? [new ShapeChoice(Tr("the average of each edge"), null)] : Array.Empty<ShapeChoice>(), new ShapeChoice(way == AreaWay.Level ? Tr("the same for all") : Tr("all by the same"), Tr("own")), .. Columns(true)],
            c => now is null || c.Column == now.Column && Equals(c.Value, now.Value) || way != AreaWay.Level && now.Column < 0);
    }

    /// <summary>The surfaces come late: the ground is read when the window opens.</summary>
    internal void FillSurfaces()
    {
        if (!IsAreas) return;
        var before = SurfaceList.Now;
        var mask = session.Mask;
        var names = mask?.Surfaces.Select(s => s.Name).ToList() ?? [];
        bool Is(string v) => mask is not null && names.Any(n => string.Equals(n, v, StringComparison.OrdinalIgnoreCase) || string.Equals(EditorSession.Nice(n, mask), v, StringComparison.OrdinalIgnoreCase));
        int column = before is null || before.Column < 0 && before.Value is null ? Columns(false).Select(c => (c.Column, Hits: Values(c.Column).Count(Is))).Where(c => c.Hits > 0).OrderByDescending(c => c.Hits).Select(c => c.Column).FirstOrDefault(-1) : before.Column;
        var active = before?.Value as string ?? ((uint)session.ActiveSurface < (uint)names.Count ? names[session.ActiveSurface] : names.FirstOrDefault());
        SurfaceList.Fill([.. names.Select(n => new ShapeChoice(EditorSession.Nice(n, mask!), n)), .. Columns(false)], c => column >= 0 ? c.Column == column : Equals(c.Value, active));
        if (ready) Refresh();
    }

    /// <summary>The columns with numbers, or those with text.</summary>
    private IEnumerable<ShapeChoice> Columns(bool numbers) =>
        Layer.Table.Columns.Select((c, i) => (c, i)).Where(c => c.c.IsNumber == numbers && !(numbers && c.c.Name.ToUpperInvariant() is "ID" or "FID" or "OBJECTID" or "ORDER")).Select(c => new ShapeChoice(Tr("from the column ") + c.c.Name, null, c.i));

    private IEnumerable<string> Values(int column) => Layer.Table.Rows.Select(r => r[column]).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);
    private int Known(string column, Func<string, bool> known) => Layer.Table.Find(column) is >= 0 and var c && Values(c).Any(known) ? c : -1;
    private List<string> Models(int column) => [.. Formats.TerrainBuilder.TbObjectExchange.ResolveNames(session.Terrain!.World, Values(column)).Paths.Values];

    public ShapeJob Job => new(Layer, Use)
    {
        Name = HasName ? NameList.Column : -1,
        Recipe = BecomesLines ? new((string?)LineList.Now?.Value ?? "", LineList.Column) : new((string?)RecipeList.Now?.Value ?? "", RecipeList.Column),
        FillZones = FillThem && HasFill,
        Way = Way, Height = new(Way == AreaWay.Raise || HasOwnHeight ? own : null, HeightList.Column),
        Surface = new((string?)SurfaceList.Now?.Value ?? "", SurfaceList.Column), Uneven = Uneven ? unevenBy : 0,
        WholePieces = WholePieces,
        RoadType = new(RoadList.Now?.Value is int id ? id : 3, RoadList.Column), Join = JoinRoads ? 10 : 0, ReplaceRoads = ReplaceRoads,
        Model = new((string?)ModelList.Now?.Value ?? "", ModelList.Column), Turned = new(TurnedList.Now?.Value as float?, TurnedList.Column),
        Size = new((from, to), SizeList.Column), Into = (string?)IntoList.Now?.Value ?? "",
        Kind = new((string?)KindList.Now?.Value ?? "NameLocal", KindList.Column),
    };

    private void Refresh()
    {
        Check();
        foreach (var u in Uses) u.Refresh();
        OnPropertyChanged(string.Empty);
        Owner.Refresh();
    }

    internal void Check()
    {
        var job = Job;
        (Count, Problem) = session.CheckShapes(job, Owner.Origin);
        FillText = HasFill && session.ShapesFillEstimate(job, Owner.Origin) is var many ? Tr($"about {many.ToString("N0", Inv)} objects") : "";
        foreach (var n in new[] { nameof(Problem), nameof(HasProblem), nameof(FillText) }) OnPropertyChanged(n);
    }

    private static string Text(float v) => v.ToString("0.##", Inv);

    private void Take(string text, Action<float> set)
    {
        if (float.TryParse(text.Replace(',', '.'), NumberStyles.Float, Inv, out float v) && float.IsFinite(v)) set(v);
        Refresh();
    }

    internal static string About(ShapeKind kind, IReadOnlyList<ShapePart> parts)
    {
        string N(int n, string one) => Texts.Some(n, one);
        if (kind == ShapeKind.Areas) return $"{N(parts.Count(p => p.Clockwise >= 0), "area")}, {(parts.Sum(p => p.Clockwise) / 10_000).ToString("N1", Inv)} ha";
        if (kind == ShapeKind.Points) return N(parts.Count, "point");
        double length = 0;
        foreach (var p in parts)
            for (int i = 1; i < p.Points.Length; i++) length += Math.Sqrt(Math.Pow(p.Points[i].X - p.Points[i - 1].X, 2) + Math.Pow(p.Points[i].Y - p.Points[i - 1].Y, 2));
        return $"{N(parts.Count, "line")}, {(length < 1000 ? length.ToString("0", Inv) + " m" : (length / 1000).ToString("N1", Inv) + " km")}";
    }
}

/// <summary>One of the things the shapes of a file can become.</summary>
public sealed partial class ShapeUseItem(ShapeFileItem file, ShapeUse use, string title) : ObservableObject
{
    public string Title { get; } = title;
    public bool IsOn => file.Use == use;
    internal void Refresh() => OnPropertyChanged(nameof(IsOn));

    [RelayCommand]
    private void Take() => file.Use = use;
}

/// <summary>A kind of thing that can be written as a shapefile.</summary>
public sealed class ShapeOutItem : ShapeItem
{
    public ShapeOutItem(ShapesViewModel owner, ShapeOutput what, string title, string file, ShapesOut shapes, bool on) : base(owner, title, shapes.Kind)
    {
        (What, File, Shapes) = (what, file, shapes);
        string one = shapes.Kind switch { ShapeKind.Areas => "area", ShapeKind.Lines => "line", _ => "point" };
        Note = shapes.Records.Count == 0 ? Tr("none") : Texts.Some(shapes.Records.Count, one);
        IsOn = on && HasAny;
    }

    public ShapeOutput What { get; }
    public string File { get; }
    public ShapesOut Shapes { get; }
    public bool HasAny => Shapes.Records.Count > 0;
}

/// <summary>Shapes as the map of the window draws them, in metres of the terrain.</summary>
public sealed record DrawnShapes(ShapeKind Kind, bool Fills, bool IsRoad, IReadOnlyList<Vector2[]> Parts);

/// <summary>The window for shapefiles: several of them into the terrain in one step, or what the terrain has out as shapefiles.</summary>
public sealed partial class ShapesViewModel : ObservableObject, IDisposable
{
    private const int Pixels = 1024, MostColumns = 8, MostRows = 5;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private readonly byte[]?[] pictures = new byte[]?[2];
    private readonly SatelliteTextures? satellite;
    private bool closed, showsHeight, holds, originTaken;
    private ShapeItem? picked;
    private IReadOnlyList<DrawnShapes>? drawn;

    public ShapesViewModel(EditorSession session, ShapeOutput? only = null)
    {
        this.session = session;
        World = session.Terrain!.World;
        satellite = session.Terrain.Satellite;
        showsHeight = satellite is null;
        isImport = only is null;
        holds = true;
        (ShapeOutput What, string Title, bool On)[] kinds =
        [
            (ShapeOutput.Zones, Tr("Zones"), true), (ShapeOutput.Lines, Tr("Lines"), true), (ShapeOutput.Roads, Tr("Roads"), true),
            (ShapeOutput.Places, Tr("Place names"), false), (ShapeOutput.Selection, Tr("Selected objects"), false), (ShapeOutput.Frame, Tr("Frame of the terrain"), true),
        ];
        Outputs = [.. kinds.Select(k => new ShapeOutItem(this, k.What, k.Title, session.ShapeFileName(k.What), session.ShapesOf(k.What), only is null ? k.On : k.What == only))];
        folder = session.ShapesFolder;
        holds = false;
        Picked = null;
        session.SurfacesChanged += TakeSurfaces;
        Drawing = DrawAsync();
        Refresh();
    }

    public TerrainWorld World { get; }
    public event Action? Done;

    /// <summary>The map has to be drawn anew.</summary>
    public event Action? Changed;

    // ---- The two pages ----

    private bool isImport;
    public bool IsImport => isImport;
    public bool IsExport => !isImport;

    [RelayCommand]
    private void Turn(string page)
    {
        if (isImport == (page == "import")) return;
        isImport = !isImport;
        Picked = null;
        OnPropertyChanged(string.Empty);
        Refresh();
    }

    public ObservableCollection<ShapeFileItem> Files { get; } = [];
    public IReadOnlyList<ShapeOutItem> Outputs { get; }
    public bool HasFiles => Files.Count > 0;
    public bool IsEmpty => IsImport && Files.Count == 0;
    public bool HasPlace => IsImport && HasFiles;

    [RelayCommand]
    private async Task AddFiles()
    {
        if (session.Dialogs is { } d) await AddAsync(await d.OpenFilesAsync(Tr("Import shapefiles"), Tr("Shapefiles"), ["*.shp"]));
    }

    /// <summary>What could not be read of the files added last.</summary>
    public string? Unread { get; private set; }

    public async Task AddAsync(IReadOnlyList<string> paths, ShapeUse? use = null)
    {
        Unread = null;
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
        {
            if (Files.Any(f => string.Equals(f.Layer.File, path, StringComparison.OrdinalIgnoreCase))) continue;
            try
            {
                var layer = await Task.Run(() => ShapeFile.Open(path));
                if (closed) return;
                if (layer.Kind == ShapeKind.Other || layer.Parts.Count == 0) { Unread = Tr($"{layer.Name} holds no points, lines or areas"); continue; }
                holds = true;
                if (!originTaken) fromCorner = session.ShapesCountFromCorner(Files.Select(f => f.Layer).Append(layer).SelectMany(l => l.Parts));
                Files.Add(new ShapeFileItem(this, session, layer, use));
                foreach (var f in Files) f.Check();
                holds = false;
                Picked ??= Files[0];
            }
            catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException or ArgumentException)
            {
                Unread = Tr($"{Path.GetFileName(path)} could not be read: {e.Message}");
            }
        }
        OnPropertyChanged(string.Empty);
        Refresh();
    }

    private void TakeSurfaces() { foreach (var f in Files) f.FillSurfaces(); }

    /// <summary>The one whose table is shown.</summary>
    public ShapeItem? Picked
    {
        get => picked;
        set
        {
            value ??= IsImport ? Files.FirstOrDefault() : Outputs?.FirstOrDefault(o => o.IsOn);
            if (picked is not null) picked.IsPicked = false;
            picked = value;
            if (picked is not null) picked.IsPicked = true;
            foreach (var n in new[] { nameof(Picked), nameof(TableName), nameof(TableNote), nameof(Head), nameof(Rows) }) OnPropertyChanged(n);
        }
    }

    // ---- Where the shapes lie ----

    private bool fromCorner;
    private float moveEast, moveNorth;
    private string[]? origins; // one list for good: a new one would undo the choice
    public string[] Origins => origins ??= [Tr($"Terrain Builder's {World.Mapframe.Easting.ToString("N0", Inv)}, {World.Mapframe.Northing.ToString("N0", Inv)}"), Tr("The south-west corner")];
    public int OriginIndex { get => fromCorner ? 1 : 0; set { if (value < 0 || value == OriginIndex) return; (fromCorner, originTaken) = (value == 1, true); Moved(); } }
    public string MoveEast { get => moveEast.ToString("0.##", Inv); set => Move(value, ref moveEast); }
    public string MoveNorth { get => moveNorth.ToString("0.##", Inv); set => Move(value, ref moveNorth); }
    internal ShapeOrigin Origin => new(fromCorner ? 0 : World.Mapframe.Easting, fromCorner ? 0 : World.Mapframe.Northing, new(moveEast, moveNorth));

    private void Move(string text, ref float value)
    {
        if (float.TryParse(text.Replace(',', '.'), NumberStyles.Float, Inv, out float v) && float.IsFinite(v)) value = v;
        Moved();
    }

    private void Moved()
    {
        holds = true;
        foreach (var f in Files) f.Check();
        holds = false;
        OnPropertyChanged(string.Empty);
        Refresh();
    }

    public string OriginNote { get; private set; } = "";
    public bool OriginIsWrong { get; private set; }
    public string Message { get; private set; } = "";
    public bool MessageWarns { get; private set; }

    // ---- What it comes to ----

    public string Summary { get; private set; } = "";
    public string GoText => IsImport ? Tr("Import") : Tr("Export");
    public bool IsBusy { get; private set; }

    internal void Refresh()
    {
        if (holds) return;
        drawn = null;
        if (IsImport) RefreshImport(); else RefreshExport();
        foreach (var n in new[] { nameof(OriginNote), nameof(OriginIsWrong), nameof(Message), nameof(MessageWarns), nameof(Summary), nameof(Unread) }) OnPropertyChanged(n);
        GoCommand.NotifyCanExecuteChanged();
        Changed?.Invoke();
    }

    private void RefreshImport()
    {
        var on = Files.Where(f => f.IsOn).ToList();
        var parts = on.SelectMany(f => f.Layer.Parts).ToList();
        (Message, MessageWarns, OriginNote, OriginIsWrong) = ("", false, "", false);
        if (parts.Count > 0)
        {
            var (size, lo, hi, outside) = (World.SizeMeters, new Vector2(float.MaxValue), new Vector2(float.MinValue), 0);
            foreach (var p in parts)
            {
                bool lies = false;
                foreach (var q in Origin.OnMap(p))
                {
                    (lo, hi) = (Vector2.Min(lo, q), Vector2.Max(hi, q));
                    lies |= q.X >= -1 && q.Y >= -1 && q.X <= size + 1 && q.Y <= size + 1;
                }
                if (!lies) outside++;
            }
            MessageWarns = outside > 0;
            OriginIsWrong = outside == parts.Count;
            var off = (lo + hi) / 2 - new Vector2(size / 2);
            bool east = MathF.Abs(off.X) >= MathF.Abs(off.Y);
            float far = east ? off.X : off.Y;
            string away = MathF.Abs(far) >= 1000 ? (MathF.Abs(far) / 1000).ToString("N0", Inv) + " km" : MathF.Abs(far).ToString("N0", Inv) + " m";
            Message = outside == 0 ? Tr("All shapes lie on the terrain")
                : OriginIsWrong ? Tr($"All shapes lie {away} {(east ? far > 0 ? Tr("east") : Tr("west") : far > 0 ? Tr("north") : Tr("south"))} of the terrain")
                : Tr($"{outside.ToString("N0", Inv)} of {parts.Count.ToString("N0", Inv)} shapes lie outside and are left out");
            var corner = (E: parts.Min(p => p.Points.Min(q => q.X)), N: parts.Min(p => p.Points.Min(q => q.Y)));
            OriginNote = OriginIsWrong ? Tr($"the files start at {corner.E.ToString("N0", Inv)}, {corner.N.ToString("N0", Inv)}") : originTaken ? "" : Tr("found in the files by itself");
        }
        var makes = on.Where(f => f.Count > 0).GroupBy(f => f.Use switch { ShapeUse.Heights => "height area", ShapeUse.Ground => "painted area", ShapeUse.Roads => "road", ShapeUse.Lines => "line", ShapeUse.Objects => "object", ShapeUse.Zones => "zone", _ => "place name" })
            .Select(g => (Word: g.Key, Count: g.Sum(f => f.Count))).Select(g => Texts.Some(g.Count, g.Word)).ToList();
        Summary = IsBusy ? Tr("Importing…") : makes.Count > 0 ? Tr($"Makes {string.Join(", ", makes)}. One step, Ctrl+Z takes it back.") : Files.Count == 0 ? "" : on.Count == 0 ? Tr("Nothing chosen") : Tr("Nothing to import yet");
    }

    private void RefreshExport()
    {
        (Message, MessageWarns, OriginNote, OriginIsWrong) = (Tr("What is written"), false, "", false);
        var on = Outputs.Where(o => o.IsOn).ToList();
        int there = 0;
        try { there = on.Count(o => File.Exists(Path.Combine(folder, o.File))); }
        catch (ArgumentException) { }
        Summary = IsBusy ? Tr("Exporting…") : on.Count == 0 ? Tr("Nothing chosen")
            : Tr($"{on.Count} {(on.Count == 1 ? Tr("shapefile") : Tr("shapefiles"))} for QGIS, Terrain Builder and others") + (there > 0 ? Tr($". {(there == on.Count ? on.Count == 1 ? Tr("It is") : Tr("All are") : there == 1 ? Tr("1 is") : there + Tr(" are"))} there already and replaced") : "");
    }

    private bool CanGo => !IsBusy && (IsImport ? Files.Any(f => f.IsOn && f.Count > 0) : Outputs.Any(o => o.IsOn) && Path.IsPathFullyQualified(folder));

    [RelayCommand(CanExecute = nameof(CanGo))]
    private async Task Go()
    {
        IsBusy = true;
        Refresh();
        bool done = false;
        try
        {
            if (IsImport) done = await session.ImportShapesAsync([.. Files.Where(f => f.IsOn && f.Count > 0).Select(f => f.Job)], Origin);
            else if (done = await session.ExportShapesAsync(folder, [.. Outputs.Where(o => o.IsOn).Select(o => o.What)], fromCorner)) session.ShapesFolder = folder;
        }
        finally { IsBusy = false; }
        if (done) { Done?.Invoke(); return; }
        Refresh();
        (Message, MessageWarns) = (IsImport ? Tr("Nothing was imported: the console says why") : Tr("Could not write there: the console says why"), true);
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(MessageWarns));
    }

    [RelayCommand]
    private void Cancel() => Done?.Invoke();

    private string folder;
    public string Folder { get => folder; set { folder = value.Trim(); OnPropertyChanged(); Refresh(); } }

    [RelayCommand]
    private async Task BrowseFolder()
    {
        if (session.Dialogs is { } d && await d.OpenFolderAsync(Tr("Where the shapefiles go")) is { } chosen) Folder = chosen;
    }

    // ---- The table ----

    private ShapeTable Table => picked switch { ShapeFileItem f => f.Layer.Table, ShapeOutItem o => o.Shapes.Table, _ => ShapeTable.None };
    public string TableName => picked switch { ShapeFileItem f => f.Name, ShapeOutItem o => o.File, _ => "" };
    public string TableNote => picked is null ? "" : Table.Columns.Count == 0 ? Tr("it has no table") : (Table.Columns.Count > MostColumns ? Tr($"the first {MostColumns} of its {Table.Columns.Count} columns") : picked is ShapeOutItem ? Tr("the columns that are written along") : Tr("its columns, first rows"));
    public IReadOnlyList<string> Head => [.. Table.Columns.Take(MostColumns).Select(c => c.Name)];
    public IReadOnlyList<string[]> Rows => [.. Table.Rows.Take(MostRows).Select(r => r.Take(MostColumns).ToArray())];

    // ---- The map ----

    public IReadOnlyList<DrawnShapes> Drawn => drawn ??= IsImport
        ? [.. Files.Where(f => f.IsOn).Select(f => new DrawnShapes(f.Kind, true, f.Use == ShapeUse.Roads, [.. f.Layer.Parts.Select(p => Origin.OnMap(p))]))]
        : [.. Outputs.Where(o => o.IsOn).Select(o => new DrawnShapes(o.Kind, o.What != ShapeOutput.Frame, o.What == ShapeOutput.Roads, [.. o.Shapes.Records.SelectMany(r => r)]))];

    /// <summary>The picture being drawn; a test waits for it.</summary>
    internal Task Drawing { get; private set; }
    public Bitmap? Map { get; private set; }
    public bool HasSatellite => satellite is not null;
    public bool ShowsHeight => showsHeight;
    public bool ShowsSatellite => !showsHeight;

    [RelayCommand]
    private void Show(string what)
    {
        if (showsHeight == (what == "height")) return;
        showsHeight = !showsHeight;
        OnPropertyChanged(nameof(ShowsHeight));
        OnPropertyChanged(nameof(ShowsSatellite));
        Drawing = DrawAsync();
    }

    private async Task DrawAsync()
    {
        bool asked = showsHeight;
        try
        {
            var px = pictures[asked ? 1 : 0] ??= await Task.Run(() => asked ? TerrainThumbnail.Render(World.Heights, Pixels) : CropViewModel.Turned(SatellitePicture.Render(satellite!, World.SizeMeters, Pixels)));
            if (closed || asked != showsHeight) return;
            var old = Map;
            var pin = GCHandle.Alloc(px, GCHandleType.Pinned);
            try { Map = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new PixelSize(Pixels, Pixels), new Avalonia.Vector(96, 96), Pixels * 4); }
            finally { pin.Free(); }
            Changed?.Invoke();
            old?.Dispose();
        }
        catch (Exception e) when (!closed)
        {
            session.Error(Tr("The map could not be drawn: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
        }
    }

    public void Dispose()
    {
        closed = true;
        session.SurfacesChanged -= TakeSurfaces;
    }
}
