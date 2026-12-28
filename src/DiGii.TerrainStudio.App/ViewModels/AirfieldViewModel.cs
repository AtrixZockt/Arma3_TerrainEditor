using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One thing that was looked at about an airfield, and what can be done about it.</summary>
public sealed record AirfieldCheckRow(CheckLevel? Level, string Title, string Text, string FixText = "", System.Windows.Input.ICommand? Fix = null)
{
    public bool IsGood => Level is null;
    public bool IsWarning => Level == CheckLevel.Warning;
    public bool IsHint => Level == CheckLevel.Hint;
    public bool HasFix => Fix is not null;
}

/// <summary>One airfield in the list of all.</summary>
public sealed record AirfieldRow(int Id, string Name, string Text, bool IsMain);

/// <summary>The Airfield panel: a list of all airfields, and of the one picked the runway, the directions, the taxiways, the ground, and what is good and bad about them.</summary>
public sealed partial class AirfieldViewModel : Tool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private bool refreshing;

    public AirfieldViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Airfield";
        Title = Tr("Airfield");
        session.AirfieldsChanged += Refresh;
        session.AirfieldLooked += Look;
        session.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(EditorSession.Terrain)) Refresh(); };
        Look();
    }

    public EditorSession Session => session;
    public bool HasTerrain => session.Terrain is not null;
    private Airfield? F => session.SelectedAirfield;
    public bool HasField => F is not null;
    public bool HasNone => !HasField;

    // ---- All of them ----

    /// <summary>The airfields to pick from, the main one first.</summary>
    public IReadOnlyList<AirfieldRow> Fields { get; private set; } = [];
    public string FieldsNote => Fields.Count.ToString(Inv);
    public bool DrawsNew { get => session.AirfieldMode == AirfieldMode.Draw; set { if (!refreshing) session.AirfieldMode = value ? AirfieldMode.Draw : AirfieldMode.Edit; Refresh(); } }

    /// <summary>What to do while no airfield is picked.</summary>
    public string NeedText => DrawsNew ? Tr("Drag from one end of the new runway to the other, in the scene or on the map.")
        : Fields.Count == 0 ? Tr("There is no airfield on this terrain yet.") : Tr("Click an airfield in the list, or its runway in the scene, to work on it.");

    [RelayCommand] private void Pick(AirfieldRow? row) { if (row is not null) session.SelectAirfield(row.Id); }
    [RelayCommand] private void ShowAll() => session.SelectAirfield(0);

    private void Refresh()
    {
        refreshing = true;
        // The same list as long as nothing in it changed: its rows stay under the mouse.
        AirfieldRow[] fields = [.. session.AirfieldList.Select((f, i) => new AirfieldRow(f.Id, f.Name, Tr($"Runway {f.StartNumber} / {f.EndNumber}, {f.Length:0} m"), i == 0))];
        if (!fields.SequenceEqual(Fields)) Fields = fields;
        OnPropertyChanged(string.Empty);
        refreshing = false;
    }

    private void Change(Func<Airfield, Airfield> change, string step, bool now = true)
    {
        if (refreshing || F is null) return;
        session.ChangeAirfield(change, step);
        if (now) session.CommitAirfield();
        Refresh();
    }

    private void Number(string? text, Func<Airfield, float, Airfield> set, string step)
    {
        if (refreshing) return;
        if (float.TryParse(text?.Trim().Replace(',', '.'), NumberStyles.Float, Inv, out var v) && float.IsFinite(v)) Change(f => set(f, v), step);
        else Refresh();
    }

    // ---- The airfield ----

    public string Name
    {
        get => F?.Name ?? "";
        set { if (!refreshing && value is not null && value != Name) session.ChangeAirfield(f => f with { Name = value }, Tr("Rename")); }
    }

    private int Place => session.AirfieldList is var all && F is { } f ? Math.Max(0, all.ToList().FindIndex(a => a.Id == f.Id)) : 0;
    public bool IsMain { get => Place == 0; set { if (!refreshing && value && F is { } f) session.MakeMainAirfield(f.Id); Refresh(); } }
    public bool IsOther { get => Place > 0; set { if (!refreshing && value && F is { } f && IsMain && session.AirfieldList.Count > 1) session.MakeMainAirfield(session.AirfieldList[1].Id); Refresh(); } }

    /// <summary>The first and only one is the main one.</summary>
    public bool CanBeOther => session.AirfieldList.Count > 1;
    public string ScriptText => $"plane landAt {Place}";

    // ---- The runway ----

    private static string Runway => Tr("Change runway of");
    private static string Directions => Tr("Change directions of");
    private static string Landing => Tr("Change landing on");

    public string Length { get => Text(F?.Length, "0.#"); set => Number(value, (f, v) => About(f, f.Heading, v), Runway); }
    public string Width { get => Text(F?.Width, "0.#"); set => Number(value, (f, v) => f with { Width = v }, Runway); }
    public string Heading { get => Text(F?.Heading, "0.0"); set => Number(value, (f, v) => About(f, v, f.Length), Runway); }
    public string NamedText => F is { } f ? Tr($"named {f.StartNumber} / {f.EndNumber}") : "";
    private static string Text(float? v, string format) => v is { } n ? n.ToString(format, Inv) : "";

    /// <summary>Another direction or length: the middle stays where it is.</summary>
    private static Airfield About(Airfield f, float heading, float length)
    {
        length = Math.Max(1, length);
        var middle = f.Middle;
        var turned = f with { Heading = heading, Length = length };
        var start = middle - turned.Along * (length / 2);
        return turned with { X = start.X, Z = start.Y };
    }

    // ---- Landing and taking off ----

    public string FromStartText => F is { } f ? From(-f.Along) : "";
    public string FromEndText => F is { } f ? From(f.Along) : "";
    public string ToStartText => F is { } f ? To(-f.Along) : "";
    public string ToEndText => F is { } f ? To(f.Along) : "";

    private static int Wind(System.Numerics.Vector2 way) => (int)MathF.Round(Airfield.HeadingOf(way) / 45) % 8;
    internal static string From(System.Numerics.Vector2 side) => Wind(side) switch
    {
        0 => Tr("from the north"), 1 => Tr("from the north-east"), 2 => Tr("from the east"), 3 => Tr("from the south-east"),
        4 => Tr("from the south"), 5 => Tr("from the south-west"), 6 => Tr("from the west"), _ => Tr("from the north-west"),
    };
    internal static string To(System.Numerics.Vector2 side) => Wind(side) switch
    {
        0 => Tr("to the north"), 1 => Tr("to the north-east"), 2 => Tr("to the east"), 3 => Tr("to the south-east"),
        4 => Tr("to the south"), 5 => Tr("to the south-west"), 6 => Tr("to the west"), _ => Tr("to the north-west"),
    };

    public bool LandsFromStart { get => F is { LandsBack: false }; set { if (value) Change(f => f with { LandsBack = false }, Directions); } }
    public bool LandsFromEnd { get => F is { LandsBack: true }; set { if (value) Change(f => f with { LandsBack = true }, Directions); } }
    public bool LeavesToStart { get => F is { LeavesBack: true }; set { if (value) Change(f => f with { LeavesBack = true }, Directions); } }
    public bool LeavesToEnd { get => F is { LeavesBack: false }; set { if (value) Change(f => f with { LeavesBack = false }, Directions); } }

    private const float Least = 3, Most = 4.6f;
    private static float SlopeOf(double degrees) => MathF.Round((float)Math.Tan(degrees * Math.PI / 180), 6);
    public string Glide { get => Text(F?.GlideDegrees, "0.0"); set => Number(value, (f, v) => MathF.Abs(v - f.GlideDegrees) < 0.05f ? f : f with { Glide = SlopeOf(v) }, Landing); }
    public double GlideSlider
    {
        get => Math.Clamp(((F?.GlideDegrees ?? Least) - Least) / (Most - Least) * 100, 0, 100);
        set
        {
            double degrees = Math.Round((Least + Math.Clamp(value, 0, 100) / 100 * (Most - Least)) * 10) / 10;
            if (!refreshing && F is { } f && Math.Abs(degrees - f.GlideDegrees) > 0.05) Change(a => a with { Glide = SlopeOf(degrees) }, Landing, now: false);
        }
    }
    public string Touch { get => Text(F?.Touch, "0.#"); set => Number(value, (f, v) => f with { Touch = v }, Landing); }

    // ---- Taxiways ----

    private static string Way(IReadOnlyList<System.Numerics.Vector2>? way) => way is null or { Count: 0 } ? Tr("none yet") : Tr($"{way.Count} points, {Airfield.LengthOf(way):0} m");
    public string OffText => Way(F?.TaxiOff);
    public string InText => Way(F?.TaxiIn);
    public bool DrawsOff { get => session.AirfieldMode == AirfieldMode.TaxiOff; set => Draw(value ? AirfieldMode.TaxiOff : AirfieldMode.Edit); }
    public bool DrawsIn { get => session.AirfieldMode == AirfieldMode.TaxiIn; set => Draw(value ? AirfieldMode.TaxiIn : AirfieldMode.Edit); }
    private void Draw(AirfieldMode mode) { if (!refreshing && F is not null) session.AirfieldMode = mode; Refresh(); }
    public string TurnRadius { get => Text(F?.TurnRadius, "0.#"); set => Number(value, (f, v) => f with { TurnRadius = v }, Tr("Change taxiway of")); }
    [RelayCommand] private void Suggest() => session.SuggestTaxiways();

    // ---- The ground ----

    private static string Levelling => Tr("Change ground of");
    public IReadOnlyList<string> LevelKinds { get; } = [Tr("An even slope"), Tr("One height")];
    public int LevelKind { get => F is { EvenSlope: false } ? 1 : 0; set { if (value >= 0 && value != LevelKind) Change(f => f with { EvenSlope = value == 0 }, Levelling); } }
    public string Border { get => Text(F?.Border, "0.#"); set => Number(value, (f, v) => f with { Border = v }, Levelling); }
    public bool LevelTaxiways { get => F?.LevelTaxiways ?? true; set { if (value != LevelTaxiways) Change(f => f with { LevelTaxiways = value }, Levelling); } }
    public string LevelText => session.AirfieldEarth is null ? Tr("Level the runway") : Tr("Level again");
    public string ClearText => session.AirfieldReport is { ToClear.Count: > 0 and var n } ? Tr($"Clear {n:N0}") : Tr("Clear||airfield");
    public bool CanClear => session.AirfieldReport is { ToClear.Count: > 0 };
    public string EarthText => session.AirfieldEarth is { } m ? EditorSession.EarthText(m) : "";
    public bool HasEarth => session.AirfieldEarth is not null;
    [RelayCommand] private void Level() => session.LevelAirfield();
    [RelayCommand] private void Clear() => session.ClearAirfield();

    // ---- In the game ----

    public bool IsOwnConfig => session.AirfieldsAreInOwnConfig;
    public string ConfigLabel => IsOwnConfig ? Tr("Read from") : Tr("Written to");
    public string ConfigText => !IsOwnConfig ? Tr("config.cpp, with the next pack") : session.AirfieldsDifferFromConfig ? Tr("your own config.cpp, which does not have the changes yet") : Tr("your own config.cpp");
    [RelayCommand] private Task CopyLines() => session.CopyAirfieldLinesAsync();
    [RelayCommand] private void Delete() { if (F is { } f) session.DeleteAirfield(f.Id); }
    [RelayCommand] private void Show() => session.ShowAirfieldInScene();

    // ---- What is good and what is not ----

    public IReadOnlyList<AirfieldCheckRow> Checks { get; private set; } = [];
    public string CheckNote => session.AirfieldReport is not { } r ? "" : r.Warnings switch { 0 => Tr("All good"), 1 => Tr("1 warning"), var n => Tr($"{n} warnings") };

    private void Look()
    {
        Checks = F is { } f && session.AirfieldReport is { } r ? [.. Rows(f, r)] : [];
        Refresh();
    }

    private static string Num(float v, string format = "0.0") => v.ToString(format, Inv);

    private IEnumerable<AirfieldCheckRow> Rows(Airfield f, AirfieldReport r)
    {
        const CheckLevel Warn = CheckLevel.Warning;
        if (r.IsUnderWater) yield return new(Warn, Tr("The runway is too low"), Tr($"Its lowest place is {Num(r.Lowest)} m high; the sea reaches there"));
        yield return r.IsBumpy ? new(Warn, Tr("The runway is bumpy"), Tr($"Up to {Num(r.Bumps)} m off an even slope"), Tr("Level it"), LevelCommand)
            : r.IsSteep ? new(Warn, Tr("The runway is steep"), Tr($"Goes up {Num(MathF.Abs(r.Slope) * 100)} % all along"), f.EvenSlope ? "" : Tr("Level it"), f.EvenSlope ? null : LevelCommand)
            : MathF.Abs(r.Slope) * f.Length < 0.3f ? new(null, Tr("The runway is level"), Tr($"{Num(MathF.Max(r.Lowest, 0))} m high all along"))
            : new(null, Tr("The runway is even"), Tr($"Rises {Num(MathF.Abs(r.Slope) * f.Length)} m, {Num(MathF.Abs(r.Slope) * 100)} % all along"));

        if (r.HasPlants)
            yield return r.OnRunway > 0
                ? new(Warn, Tr($"{r.OnRunway:N0} plants and stones on the runway"), r.OnTaxiways > 0 ? Tr($"{r.OnTaxiways:N0} more on the taxiways") : Tr("The taxiways are free"), Tr("Clear||airfield"), ClearCommand)
                : new(Warn, Tr($"{r.OnTaxiways:N0} plants and stones on the taxiways"), Tr("The runway is free"), Tr("Clear||airfield"), ClearCommand);
        if (r.Built.Count > 0) yield return new(Warn, r.Built.Count == 1 ? Tr("Something is built in the way") : Tr($"{r.Built.Count:N0} things are built in the way"), string.Join(", ", r.Built.Select(NameOf).Distinct().Take(3)) + Tr(". Move them away yourself."), Tr("Show it"), ShowBuiltCommand);
        if (!r.HasPlants && r.Built.Count == 0) yield return new(null, Tr("Nothing stands in the way"), Tr("Runway and taxiways are free"));

        var i = r.WayIn;
        yield return r.WayInIsTight
            ? new(Warn, Tr("Too low on the way in"), i.Room < 0 ? Tr($"{What(i, true)} is {Num(-i.Room, "0")} m higher than the path, {Num(i.Far, "0")} m before touchdown") : Tr($"Only {Num(i.Room)} m over {What(i)}, {Num(i.Far, "0")} m before touchdown"), Tr("Other end"), OtherEndCommand)
            : new(null, Tr("The way in is free"), Tr($"{Num(i.Room)} m of room over {What(i)}, {Num(i.Far, "0")} m before touchdown"));
        var o = r.WayOut;
        yield return r.WayOutIsSteep
            ? new(Warn, Tr("Too steep after take-off"), Tr($"Needs {Num(o.Room * 100, "0")} % to get over {What(o)} {Num(o.Far, "0")} m behind the end"), Tr("Other way"), OtherWayCommand)
            : new(null, Tr("The way out is free"), o.Room < 0.001f ? Tr("Nothing higher than the runway") : Tr($"{Num(o.Room * 100)} % is enough to get over {What(o)}"));

        yield return r.TaxiwaysFit ? new(null, Tr("The taxiways fit"), Tr("They end where planes line up"))
            : new(Warn, Tr("The taxiways do not fit"), f.TaxiOff.Count == 0 || f.TaxiIn.Count == 0 ? Tr("One of them is missing") : Tr("They do not begin or end on the runway in the direction planes roll"), Tr("Suggest"), SuggestCommand);
        if (f.Length < AirfieldReport.ShortUnder) yield return new(CheckLevel.Hint, Tr("A short runway"), Tr($"{f.Length:0} m. Try it with the planes you have in mind"));
    }

    private string NameOf(int k) => session.Terrain is { } t && k < t.World.Objects.Count ? t.World.Models[t.World.Objects[k].ModelIndex].Name : "";

    private string What(NearestThing n, bool first = false)
    {
        var category = n.Object >= 0 && session.Terrain is { } t && n.Object < t.World.Objects.Count ? t.World.Models[t.World.Objects[n.Object].ModelIndex].Category : (ObjectCategory?)null;
        return (category, first) switch
        {
            (null, false) => Tr("the ground"), (null, true) => Tr("The ground"),
            (ObjectCategory.Tree, false) => Tr("a tree"), (ObjectCategory.Tree, true) => Tr("A tree"),
            (ObjectCategory.Bush, false) => Tr("a bush"), (ObjectCategory.Bush, true) => Tr("A bush"),
            (ObjectCategory.Rock, false) => Tr("a stone"), (ObjectCategory.Rock, true) => Tr("A stone"),
            _ => NameOf(n.Object),
        };
    }

    [RelayCommand] private void OtherEnd() => Change(f => f with { LandsBack = !f.LandsBack }, Directions);
    [RelayCommand] private void OtherWay() => Change(f => f with { LeavesBack = !f.LeavesBack }, Directions);
    [RelayCommand]
    private void ShowBuilt()
    {
        if (session.AirfieldReport is not { Built: { Count: > 0 } built } || session.Terrain is not { } t || built[0] >= t.World.Objects.Count) return;
        session.Focus(t.World.Objects[built[0]].Transform.Translation, 60);
    }
}

/// <summary>The Flight paths panel: the runway from the side.</summary>
public sealed partial class FlightPathsViewModel : Tool
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;

    public FlightPathsViewModel(EditorSession session)
    {
        this.session = session;
        Id = "FlightPaths";
        Title = Tr("Flight paths");
        session.AirfieldLooked += Refresh;
        session.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsAirfields)) Refresh(); };
        Refresh();
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasView), nameof(ReadText))] private FlightView? view;
    public bool HasView => View is not null;

    /// <summary>Where the mouse is over the picture. The scene marks the place.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ReadText))] private double hover = double.NaN;
    partial void OnHoverChanged(double value) => session.ProfilePlace = View is { } v && !double.IsNaN(value) ? v.Field.At((float)value) : null;

    public string ReadText
    {
        get
        {
            if (View is not { Field: { } f, Profile: { } p }) return "";
            if (double.IsNaN(Hover))
                return Tr($"Lands on {(f.LandsBack ? f.EndNumber : f.StartNumber)} {AirfieldViewModel.From(-f.Landing)}, takes off {AirfieldViewModel.To(f.Leaving)}");
            float ground = p.GroundAt((float)Hover), touch = f.LandsBack ? f.Length - f.Touch : f.Touch;
            float before = f.LandsBack ? (float)Hover - touch : touch - (float)Hover;
            var text = Tr($"Ground {ground.ToString("0.0", Inv)} m");
            return before <= 0 ? text : text + Tr($", the path {(MathF.Max(0, p.GroundAt(touch)) + before * f.Glide - MathF.Max(0, ground)).ToString("0.0", Inv)} m above it");
        }
    }

    private void Refresh()
    {
        View = session is { IsAirfields: true, SelectedAirfield: { } f, FlightProfile: { } p, AirfieldReport: { } r } ? new(f, p, r) : null;
        if (View is null) Hover = double.NaN;
    }
}
