using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Roads;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One of the road tools, for the buttons in the scene.</summary>
public sealed partial class RoadToolItem(RoadTool tool, string name, Geometry icon) : ObservableObject
{
    public RoadTool Tool { get; } = tool;
    public string Name { get; } = name;
    public Geometry Icon { get; } = icon;
    public string Tip => $"{Name} ({(int)Tool + 1})";
    [ObservableProperty] private bool isActive;
}

/// <summary>
/// The Road panel: the road picked in the scene, the ground and the plants under it, and the files of all roads. While none is
/// picked it holds what the next one gets.
/// </summary>
public sealed partial class RoadViewModel : Tool
{
    /// <summary>On Altis 95 % of the curves of wide roads are wider than this.</summary>
    private const float TightWide = 34, TightNarrow = 10, Wide = 7;

    private readonly EditorSession session;
    private bool refreshing, posted;

    public RoadViewModel(EditorSession session)
    {
        this.session = session;
        Id = "Road";
        Title = "Road";
        session.RoadsChanged += Refresh;
        session.RoadLineChanged += QueueLine;
        session.SurfacesChanged += () => { if (session.IsRoads) Refresh(); };
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsRoads) or nameof(EditorSession.RoadTool)) Refresh();
        };
        Refresh();
    }

    public EditorSession Session => session;
    private Road? R => session.SelectedRoad;
    private RoadSettings D => session.RoadDefaults;
    private static readonly BedSettings First = new();
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---- The tools ----

    public IReadOnlyList<RoadToolItem> Tools { get; } =
    [
        new(RoadTool.Edit, "Edit points", Icons.Select), new(RoadTool.Draw, "Draw a road", Icons.Pen),
        new(RoadTool.Way, "Find a gentle way", Icons.Way), new(RoadTool.Cut, "Cut in two", Icons.Cut),
    ];

    [RelayCommand]
    private void Pick(RoadTool tool) => session.SetRoadTool(tool);
    public bool IsWay => session.RoadTool == RoadTool.Way;

    public bool HasTerrain => session.Terrain is not null;
    public bool HasRoad => R is not null;
    public bool HasNone => R is null;

    // ---- The road ----

    public string Name
    {
        get => R?.Title ?? "";
        set
        {
            if (refreshing || R is not { } r) return;
            if (value.Trim() is { Length: > 0 } name) { if (name != r.Title) session.ChangeRoad(o => o with { Name = name }, "Rename road"); }
            else OnPropertyChanged();
        }
    }

    private int Kind => R?.Type ?? session.NewRoadType;
    private readonly List<int> kinds = [];

    /// <summary>"Asphalt road, 9 m": the kinds of road by their number.</summary>
    public ObservableCollection<string> Types { get; } = [];
    public int TypeIndex
    {
        get => relisting ? -1 : kinds.IndexOf(Kind);
        set { if (!refreshing && (uint)value < (uint)kinds.Count) SetType(session, kinds[value]); }
    }

    /// <summary>The road picked becomes one of this kind; without one, the next to be drawn.</summary>
    internal static void SetType(EditorSession session, int kind)
    {
        if (session.SelectedRoad is not null) session.ChangeRoad(r => EditorSession.OfType(r, kind), "Change road type");
        else
        {
            session.RoadDefaults.Type = kind;
            session.RoadDefaultsEdited();
        }
    }

    public string TypeName => session.RoadTypeOf(Kind).Name;
    public string WidthText => string.Create(Inv, $"{session.RoadTypeOf(Kind).Width:0.#} m wide");
    [RelayCommand]
    private void ShowTypes() => session.WantPanel("RoadTypes");

    public string LengthText { get; private set; } = "";
    public string CurveText { get; private set; } = "";
    public bool CurveTight { get; private set; }
    public string StartText { get; private set; } = "";
    public string EndText { get; private set; } = "";
    public string SteepestText { get; private set; } = "";
    public bool SteepestMuch { get; private set; }
    public string MovesText { get; private set; } = "";
    public bool Moves => Fit && HasRoad;

    // ---- The point ----

    private Vector2[]? Points => R is { HasHandles: true } r ? r.Handles : null;
    public bool HasPoint => Points is { } p && (uint)session.SelectedRoadPoint < (uint)p.Length;
    public string PointTitle => HasPoint ? $"Point {session.SelectedRoadPoint + 1} of {Points!.Length}" : "Point";
    public string PointX { get => HasPoint ? Points![session.SelectedRoadPoint].X.ToString("0.0", Inv) : ""; set => Move(value, (p, v) => p with { X = v }); }
    public string PointY { get => HasPoint ? Points![session.SelectedRoadPoint].Y.ToString("0.0", Inv) : ""; set => Move(value, (p, v) => p with { Y = v }); }

    private void Move(string text, Func<Vector2, float, Vector2> to)
    {
        if (refreshing || !HasPoint) return;
        var was = Points![session.SelectedRoadPoint];
        if (!InspectorViewModel.TryParse(text, out double v) || Vector2.Distance(was, to(was, (float)v)) < 0.05f) { OnPropertyChanged(string.Empty); return; }
        session.MoveRoadPoint(to(was, (float)v));
        session.EndRoadLine("Move road point");
    }

    [RelayCommand]
    private void RemovePoint() => session.RemoveRoadPoint();
    public bool CanRemovePoint => HasPoint && Points!.Length > 2;

    /// <summary>A road is cut between its ends, not at them.</summary>
    public bool CanSplit => HasPoint && session.SelectedRoadPoint > 0 && session.SelectedRoadPoint < Points!.Length - 1;
    [RelayCommand]
    private void Split() { if (CanSplit) session.CutRoad(R!.Id, Points![session.SelectedRoadPoint]); }

    // ---- The ground under it ----

    public bool Fit
    {
        get => R?.Fit ?? D.Fit;
        set => Change(r => r with { Fit = value }, () => D.Fit = value);
    }
    public string FitText => Fit ? "level across, soft sides" : HasRoad ? "the road lies on the ground as it is" : "it lies on the ground as it is";

    private float SteepestNow => R?.Bed.Steepest ?? D.Steepest;
    private void SetSteepest(float v)
    {
        v = Math.Clamp(v, RoadSettings.MinSteepest, RoadSettings.MaxSteepest);
        Change(r => r with { Bed = r.Bed with { Steepest = v } }, () => D.Steepest = v);
        if (!HasRoad && session.WayTo is not null) session.FindWay();
    }
    public string Steepest { get => Text(SteepestNow); set => Number(value, SetSteepest); }
    public double SteepestSlider { get => (SteepestNow - 3) / 0.32; set => Slide(value, SteepestSlider, v => SetSteepest(MathF.Round((float)(3 + v * 0.32)))); }
    public bool SteepestChanged => SteepestNow != First.Steepest;

    private void Bed(Func<BedSettings, BedSettings> change) => Change(r => r with { Bed = change(r.Bed) }, () => { });
    private BedSettings B => R?.Bed ?? First;

    public string Even { get => Text(B.Smooth); set => Number(value, v => Bed(b => b with { Smooth = Math.Clamp(v, 0, 200) })); }
    public double EvenSlider { get => B.Smooth / 2; set => Slide(value, EvenSlider, v => Bed(b => b with { Smooth = (float)Math.Round(v * 2 / 5) * 5 })); }
    public bool EvenChanged => B.Smooth != First.Smooth;

    public string Verge { get => Text(B.Verge); set => Number(value, v => Bed(b => b with { Verge = Math.Clamp(v, 0, 10) })); }
    public double VergeSlider { get => B.Verge * 10; set => Slide(value, VergeSlider, v => Bed(b => b with { Verge = Halves(v / 10) })); }
    public bool VergeChanged => B.Verge != First.Verge;

    public string Banks { get => Text(B.Banks); set => Number(value, v => Bed(b => b with { Banks = Math.Clamp(v, 10, 100) })); }
    public double BanksSlider { get => (B.Banks - 10) / 0.9; set => Slide(value, BanksSlider, v => Bed(b => b with { Banks = (float)Math.Round((10 + v * 0.9) / 5) * 5 })); }
    public bool BanksChanged => B.Banks != First.Banks;

    // ---- Plants and rocks ----

    public bool Clear { get => R?.Clear ?? D.Clear; set => Change(r => r with { Clear = value }, () => D.Clear = value); }
    public string ClearText => !Clear ? "they stay where they are" : R is not { } r ? "off the road and its edges" : r.Cleared.Count > 0 ? $"{r.Cleared.Count.ToString("N0", Inv)} taken away" : "none in the way";
    public string Beside { get => Text(R?.Beside ?? 1.5f); set => Number(value, v => Change(r => r with { Beside = Math.Clamp(v, 0, 15) }, () => { })); }
    public double BesideSlider { get => (R?.Beside ?? 1.5f) / 0.15; set => Slide(value, BesideSlider, v => Change(r => r with { Beside = Halves(v * 0.15) }, () => { })); }
    public bool BesideChanged => R is { } r && r.Beside != 1.5f;

    // ---- Paint beside it ----

    public bool Paints { get => R?.Paint is not null; set { if (!refreshing && value != Paints) _ = SetPaintAsync(value); } }

    private async Task SetPaintAsync(bool on)
    {
        if (R is not { } r) return;
        if (!on) { session.ChangeRoad(o => o with { Paint = null }, "Paint beside road"); return; }
        if (await session.EnsureMaskAsync() && R?.Id == r.Id && session.Mask is { Surfaces.Count: > 0 } mask)
        {
            var dirt = mask.Surfaces.Find(s => s.Name.Contains("dirt", StringComparison.OrdinalIgnoreCase)) ?? mask.Surfaces[Math.Clamp(session.ActiveSurface, 0, mask.Surfaces.Count - 1)];
            session.ChangeRoad(o => o with { Paint = dirt.Name }, "Paint beside road");
        }
        Refresh(); // it could not be: the box is empty again
    }

    private readonly List<string> surfaces = [];
    public ObservableCollection<string> Surfaces { get; } = [];
    public int SurfaceIndex
    {
        get => relisting ? -1 : surfaces.FindIndex(s => string.Equals(s, R?.Paint, StringComparison.OrdinalIgnoreCase));
        set { if (!refreshing && Paints && (uint)value < (uint)surfaces.Count) session.ChangeRoad(r => r with { Paint = surfaces[value] }, "Paint beside road"); }
    }
    public string PaintWidth { get => Text(R?.PaintBeside ?? 1.5f); set => Number(value, v => Change(r => r with { PaintBeside = Math.Clamp(v, 0, 15) }, () => { })); }
    public double PaintSlider { get => (R?.PaintBeside ?? 1.5f) / 0.15; set => Slide(value, PaintSlider, v => Change(r => r with { PaintBeside = Halves(v * 0.15) }, () => { })); }
    public bool PaintWidthChanged => R is { } r && r.PaintBeside != 1.5f;

    // ---- What new roads get, all roads ----

    /// <summary>Ends snap to roads near them.</summary>
    public bool Join { get => D.Join; set { if (!refreshing && value != D.Join) { D.Join = value; session.RoadDefaultsEdited(); } } }

    public string CountText => session.RoadList.Count == 0 ? "" : session.RoadList.Count.ToString("N0", Inv);
    public bool HasRoads => session.RoadList.Count > 0;
    public bool HasFitted => session.RoadList.Any(r => r.Fit);
    public string FileText => session.Terrain is not { } t ? "" : session.RoadList.Count == 0 && !t.World.RoadsAreOwn ? "none yet"
        : !t.World.RoadsAreOwn ? "roads.shp, as it is" : session.RoadFile is null ? "roads.shp, once it has a folder on the project drive" : "roads.shp, written when you pack";
    [RelayCommand]
    private Task Import() => session.AskImportRoadsAsync();
    [RelayCommand]
    private Task Export() => session.AskExportRoadsAsync();
    [RelayCommand]
    private void FitAgain() => session.FitRoadsAgain();

    // ---- What the scene shows ----

    public bool GroundSatellite { get => D.Ground == GroundColour.Satellite; set => SetGround(GroundColour.Satellite); }
    public bool GroundSlope { get => D.Ground == GroundColour.Slope; set => SetGround(GroundColour.Slope); }
    private void SetGround(GroundColour ground)
    {
        if (refreshing) return;
        D.Ground = ground;
        session.RoadDefaultsEdited();
    }

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);
    private static float Halves(double v) => MathF.Round((float)v * 2) / 2;

    /// <summary>The arrow beside a changed value.</summary>
    [RelayCommand]
    private void Reset(string what)
    {
        switch (what)
        {
            case "steepest": SetSteepest(First.Steepest); break;
            case "even": Bed(b => b with { Smooth = First.Smooth }); break;
            case "verge": Bed(b => b with { Verge = First.Verge }); break;
            case "banks": Bed(b => b with { Banks = First.Banks }); break;
            case "beside": Change(r => r with { Beside = 1.5f }, () => { }); break;
            case "paint": Change(r => r with { PaintBeside = 1.5f }, () => { }); break;
        }
    }

    /// <summary>Changes the road picked; without one, what new roads get.</summary>
    private void Change(Func<Road, Road> road, Action defaults)
    {
        if (refreshing) return;
        if (HasRoad) session.ChangeRoad(road);
        else
        {
            defaults();
            session.RoadDefaultsEdited();
        }
    }

    private void Number(string text, Action<float> set)
    {
        if (refreshing) return;
        if (text.Length > 0 && InspectorViewModel.TryParse(text, out double v)) set((float)v);
        OnPropertyChanged(string.Empty); // not a number, or one that was held within its limits: the field shows the value in force
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (!refreshing && Math.Abs(value - was) > 0.3) set(value);
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            foreach (var t in Tools) t.IsActive = session.IsRoads && t.Tool == session.RoadTool;
            var types = session.RoadTypes.Values.OrderBy(t => t.Id).ToList();
            if (!session.RoadTypes.ContainsKey(Kind)) types.Add(session.RoadTypeOf(Kind));
            Keep(nameof(TypeIndex), kinds, Types, types.Select(t => t.Id), types.Select(t => string.Create(Inv, $"{t.Name}, {t.Width:0.#} m")));
            var (ids, names) = session.Mask is { } mask ? (mask.Surfaces.Select(s => s.Name), mask.Surfaces.Select(s => EditorSession.Nice(s.Name, mask)))
                : R?.Paint is { } only ? ([only], [only]) : ((IEnumerable<string>)[], (IEnumerable<string>)[]);
            Keep(nameof(SurfaceIndex), surfaces, Surfaces, ids, names);
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        QueueLine();
    }

    private bool relisting;

    /// <summary>
    /// A list and the names shown for it. Only touched when it changed: a drop-down drops its choice with its list, and
    /// takes the same one again only after it was told that there is none.
    /// </summary>
    private void Keep<T>(string choice, List<T> ids, ObservableCollection<string> shown, IEnumerable<T> nowIds, IEnumerable<string> nowNames)
    {
        var (a, b) = (nowIds.ToList(), nowNames.ToList());
        if (a.SequenceEqual(ids) && b.SequenceEqual(shown)) return;
        relisting = true;
        OnPropertyChanged(choice);
        ids.Clear();
        ids.AddRange(a);
        shown.Clear();
        foreach (var n in b) shown.Add(n);
        relisting = false;
    }

    /// <summary>The line changes with every move of the mouse: what is measured on it follows when there is time.</summary>
    private void QueueLine()
    {
        if (posted) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; RefreshLine(); }, DispatcherPriority.Background);
    }

    private void RefreshLine()
    {
        (LengthText, CurveText, CurveTight, StartText, EndText, SteepestText, SteepestMuch, MovesText) = ("", "", false, "", "", "", false, "");
        if (R is { } r && session.RoadProfile() is { } p)
        {
            var (from, to) = (p.Height[0], p.Height[^1]);
            string climb = MathF.Abs(to - from) < 0.5f ? $"at {from:0} m" : $"{(to > from ? "climbs" : "falls")} from {from:0} to {to:0} m";
            LengthText = string.Create(Inv, $"{EditorSession.RoadLength(p.Length)}, {climb}");
            float radius = RoadCurve.Tightest(r.Line);
            CurveTight = radius < (session.RoadTypeOf(r.Type).Width > Wide ? TightWide : TightNarrow);
            CurveText = radius > 2000 ? "nearly straight" : string.Create(Inv, $"{radius:0} m radius{(CurveTight ? ", tight for this road" : "")}");
            string End(bool start) => session.RoadAtEnd(r, start) is { } on ? $"on {on.Title}{(r.Fit ? ", at its height" : "")}" : "in the open";
            (StartText, EndText) = (End(true), End(false));
            SteepestMuch = p.Steepest > 20;
            SteepestText = string.Create(Inv, $"{p.Steepest:0} %{(r.Fit ? $", was {p.GroundSteepest:0} %" : "")}");
            MovesText = string.Create(Inv, $"cuts to {p.Cut:0.0} m, banks to {p.Fill:0.0} m");
        }
        refreshing = true;
        try
        {
            foreach (var name in new[] { nameof(LengthText), nameof(CurveText), nameof(CurveTight), nameof(StartText), nameof(EndText), nameof(SteepestText), nameof(SteepestMuch), nameof(MovesText),
                nameof(HasPoint), nameof(PointTitle), nameof(PointX), nameof(PointY), nameof(CanRemovePoint), nameof(CanSplit) }) OnPropertyChanged(name);
        }
        finally { refreshing = false; }
    }
}
