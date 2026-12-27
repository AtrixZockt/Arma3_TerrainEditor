using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>A zone whose outline an area can take.</summary>
public sealed record OutlineChoice(string Name, IRelayCommand Take);

/// <summary>The page of the Terrain and of the Ground panel for filled areas: the area worked on, or what the next one starts with.</summary>
public sealed partial class FillViewModel : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly EditorSession session;
    private readonly AreaKind kind;
    private bool refreshing, posted, filling;

    public FillViewModel(EditorSession session, AreaKind kind)
    {
        (this.session, this.kind) = (session, kind);
        session.AreasChanged += Refresh;
        session.AreaOutlineChanged += () => { if (IsActive) OnPropertyChanged(nameof(SizeText)); };
        session.SurfacesChanged += Refresh;
        session.HeightLayersChanged += () => { measured = null; Refresh(); };
        session.PaintChanged += Refresh;
        session.ZoneChanged += () => OnPropertyChanged(nameof(HasZones));
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.IsFill) or nameof(EditorSession.Terrain) or nameof(EditorSession.DrawsArea) or nameof(EditorSession.RefillAreas)) Refresh();
            else if (e.PropertyName == nameof(EditorSession.IsPickingHeight)) OnPropertyChanged(nameof(Picking));
            else if (e.PropertyName is nameof(EditorSession.CursorText) or nameof(EditorSession.CursorHeight)) QueueCursor();
        };
        Refresh();
    }

    public EditorSession Session => session;
    private FilledArea A => session.SelectedArea is { } a && a.Kind == kind ? a : kind == AreaKind.Height ? session.Settings.HeightFill : session.Settings.SurfaceFill;
    private FilledArea First => kind == AreaKind.Height ? AppSettings.FirstHeightFill : AppSettings.FirstSurfaceFill;

    /// <summary>The tool is in use, in the mode this page belongs to.</summary>
    public bool IsActive => session.IsFill && session.FillKind == kind;
    public bool IsHeight => kind == AreaKind.Height;
    public bool IsSurface => kind == AreaKind.Surface;
    private bool Picked => session.SelectedArea?.Kind == kind;

    // ---- The options over the scene ----

    // Two buttons, one of them always down.
    public bool Edits { get => !session.DrawsArea; set => session.DrawsArea = !value; }
    public bool Draws { get => session.DrawsArea; set => session.DrawsArea = value; }

    public ObservableCollection<string> Layers { get; } = [];

    /// <summary>The height layer of the area, or the one the next goes into; the topmost first.</summary>
    public int LayerIndex
    {
        get
        {
            if (filling) return -1;
            var all = session.HeightLayers;
            int id = Picked ? A.Layer : session.ActiveHeightLayer?.Id ?? 0;
            for (int i = 0; i < all.Count; i++) if (all[i].Id == id) return all.Count - 1 - i;
            return 0;
        }
        set
        {
            var all = session.HeightLayers;
            if (refreshing || value < 0 || value >= all.Count) return;
            int id = all[all.Count - 1 - value].Id;
            if (Picked) session.EditArea(a => a with { Layer = id }, Tr("Move area to another layer"));
            session.SelectHeightLayer(id);
        }
    }

    // ---- What it is filled with: a height ----

    public bool IsLevel { get => A.Way == AreaWay.Level; set => SetWay(AreaWay.Level); }
    public bool IsRaise { get => A.Way == AreaWay.Raise; set => SetWay(AreaWay.Raise); }
    public bool IsEven { get => A.Way == AreaWay.Even; set => SetWay(AreaWay.Even); }
    public bool HasBorder => IsHeight && !IsEven;
    public bool ShowsLevel => IsHeight && IsLevel;
    public bool ShowsRaise => IsHeight && IsRaise;
    public bool ShowsEven => IsHeight && IsEven;

    [RelayCommand]
    private void SetWay(AreaWay way) => Set(a => a with { Way = way });

    public string Height { get => A.OwnHeight || Picked && A.IsFilled ? A.Height.ToString("0.0#", Inv) : ""; set => Number(value, (a, v) => a with { Height = v, OwnHeight = true }); }
    public bool HasOwnHeight => A.OwnHeight;
    public string HeightNote => A.OwnHeight ? "" : Tr("the average of its edge");
    public bool Picking { get => session.IsPickingHeight; set => session.IsPickingHeight = value; }

    public string By { get => A.By.ToString("0.0#", Inv); set => Number(value, (a, v) => a with { By = v }); }
    public bool ByChanged => A.By != First.By;
    public string Border { get => Text(A.Border); set => Number(value, (a, v) => a with { Border = v }); }
    public double BorderSlider { get => A.Border / 0.3; set => Slide(value, BorderSlider, v => a => a with { Border = MathF.Round((float)(v * 0.3)) }); }
    public bool BorderChanged => A.Border != First.Border;

    public bool KeepBuildings { get => A.Protection.Buildings; set => Set(a => a with { Protection = a.Protection with { Buildings = value } }); }
    public string BuildingMargin { get => Text(A.Protection.BuildingMargin); set => Number(value, (a, v) => a with { Protection = a.Protection with { BuildingMargin = v } }); }
    public bool BuildingsChanged => !A.Protection.Buildings || A.Protection.BuildingMargin != First.Protection.BuildingMargin;
    public bool KeepRoads { get => A.Protection.Roads; set => Set(a => a with { Protection = a.Protection with { Roads = value } }); }
    public string RoadMargin { get => Text(A.Protection.RoadMargin); set => Number(value, (a, v) => a with { Protection = a.Protection with { RoadMargin = v } }); }
    public bool RoadsChanged => !A.Protection.Roads || A.Protection.RoadMargin != First.Protection.RoadMargin;
    public bool HasRoads => session.Terrain?.World.Roads is not null;
    public bool ObjectsFollow { get => A.ObjectsFollow; set => Set(a => a with { ObjectsFollow = value }); }
    public bool FollowChanged => !A.ObjectsFollow;

    // ---- What it is filled with: a surface ----

    public ObservableCollection<string> Surfaces { get; } = [];
    public int SurfaceIndex { get => filling ? -1 : session.ActiveSurface; set { if (!refreshing && value >= 0) session.SetActiveSurface(value); } }

    private float lastUneven = 6;
    public bool IsUneven { get => A.Uneven > 0; set => Set(a => a with { Uneven = value ? lastUneven : 0 }); }
    public string Uneven { get => Text(A.Uneven > 0 ? A.Uneven : lastUneven); set => Number(value, (a, v) => a with { Uneven = lastUneven = MathF.Max(0.5f, v) }); }
    public string Cover { get => Text(A.Cover * 100); set => Number(value, (a, v) => a with { Cover = v / 100 }); }
    public double CoverSlider { get => A.Cover * 100; set => Slide(value, CoverSlider, v => a => a with { Cover = MathF.Max(5, (float)Math.Round(v / 5) * 5) / 100 }); }
    public bool CoverChanged => A.Cover != 1;

    public bool BySlope { get => A.Where.BySlope; set => Where(w => w with { BySlope = value }); }
    public string SlopeFrom { get => Text(A.Where.SlopeFrom); set => Number(value, (a, v) => a with { Where = a.Where with { SlopeFrom = v } }); }
    public string SlopeTo { get => Text(A.Where.SlopeTo); set => Number(value, (a, v) => a with { Where = a.Where with { SlopeTo = v } }); }
    public bool SlopeChanged => A.Where.BySlope || A.Where.SlopeFrom != First.Where.SlopeFrom || A.Where.SlopeTo != First.Where.SlopeTo;
    public bool BySurface { get => A.Where.BySurface; set => Where(w => w with { BySurface = value }); }
    public bool SurfaceChanged => A.Where.BySurface || A.Where.Over.Count > 0;
    public ObservableCollection<SurfaceChoice> Over { get; } = [];
    public string OverText => Over.Where(o => o.IsOn).Select(o => o.Name).ToList() is { Count: > 0 } on ? on[0] + string.Concat(on.Skip(1).Select(n => ", " + Texts.Lower(n))) : Tr("All");
    private void SetOver(string id, bool on) => Where(w => w with { BySurface = true, Over = on ? [.. w.Over.Where(o => !Same(o, id)), id] : [.. w.Over.Where(o => !Same(o, id))] });
    private void Where(Func<SurfaceWhere, SurfaceWhere> change) => Set(a => a with { Where = change(a.Where) });
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public bool MakeRoom { get => A.GiveWay > 0; set => Set(a => a with { GiveWay = value ? First.GiveWay : 0 }); }
    public bool MakeRoomChanged => A.GiveWay != First.GiveWay;
    public string Room { get => Text(A.GiveWay); set => Number(value, (a, v) => a with { GiveWay = MathF.Max(1, v) }); }
    public string MakeRoomText => A.Gone.Count > 0 && session.Mask is { } m
        ? string.Join(", ", A.Gone.Select(g => Texts.Lower(EditorSession.Nice(g.Surface, m)))) + (A.Gone.Count == 1 ? Tr(" gives way there, ") : Tr(" give way there, ")) + EditorSession.PatchText(A.Gone.Sum(g => g.SquareMetres))
        : !MakeRoom ? Tr("the area is not filled there") : A.Full.Count > 0 ? Tr("the rarest covers more than this") : Tr("the rarest surface gives way");

    /// <summary>The tile that is fullest under the area, and whether that is in the way.</summary>
    public string TileLabel { get; private set; } = Tr("Tiles");
    public string TileText { get; private set; } = "";
    public bool TileIsFull { get; private set; }

    public bool ColourSatellite { get => session.Paint.ColourSatellite; set { if (!refreshing) { session.Paint.ColourSatellite = value; session.PaintEdited(); } } }

    // ---- This area ----

    public string SizeText => session.DrawsArea && IsActive
        ? session.AreaDrawing.Count is 0 ? Tr("click the first corner") : Tr($"{session.AreaDrawing.Count} corner{(session.AreaDrawing.Count == 1 ? "" : "s")} so far")
        : Picked && session.SelectedArea is { } a ? Tr($"{EditorSession.AreaText(a.Size)}, {a.Points.Length} corners") : Tr("none picked");
    public string DugText { get; private set; } = "";
    public string BankedText { get; private set; } = "";
    public string WasText { get; private set; } = "";
    public string? Name
    {
        get => Picked ? A.Name : null;
        set { if (Picked && !string.IsNullOrWhiteSpace(value) && value.Trim() != A.Name) session.RenameArea(A.Id, value); else OnPropertyChanged(); }
    }
    public bool HasArea => Picked;

    public bool HasZones => session.Terrain?.World.Zones.Count > 0;
    public IReadOnlyList<OutlineChoice> Zones => [.. (session.Terrain?.World.Zones ?? []).OrderBy(z => z.Name, StringComparer.CurrentCultureIgnoreCase).Select(z => new OutlineChoice(z.Name, new RelayCommand(() => session.TakeOutline([.. z.Points]))))];
    [RelayCommand]
    private Task FromShapes() => session.AskAreaShapesAsync();

    public bool CanGoOn => session.Terrain is not null && !session.DrawsArea;
    [RelayCommand]
    private void Next() => session.NextArea();

    public bool IsDone => Picked && A is { IsFilled: true, Stale: false };
    public string TurnText => IsDone ? Tr("Take back") : Tr("Fill");
    public bool CanTurn => Picked || session.DrawsArea && IsActive && session.AreaDrawing.Count > 2;
    public string TurnTip => IsDone ? Tr("The ground as it was before this area; its outline and settings stay") : Tr("Fill it as it is set here (Enter)");
    [RelayCommand]
    private void Turn() { if (IsDone) session.EmptyArea(); else session.FillArea(); }

    /// <summary>The arrow beside a changed value.</summary>
    [RelayCommand]
    private void Reset(string what) => Set(a => what switch
    {
        "height" => a with { OwnHeight = false },
        "by" => a with { By = First.By },
        "border" => a with { Border = First.Border },
        "buildings" => a with { Protection = a.Protection with { Buildings = true, BuildingMargin = First.Protection.BuildingMargin } },
        "roads" => a with { Protection = a.Protection with { Roads = true, RoadMargin = First.Protection.RoadMargin } },
        "follow" => a with { ObjectsFollow = true },
        "uneven" => a with { Uneven = 0 },
        "cover" => a with { Cover = 1 },
        "slope" => a with { Where = a.Where with { BySlope = false, SlopeFrom = First.Where.SlopeFrom, SlopeTo = First.Where.SlopeTo } },
        "over" => a with { Where = a.Where with { BySurface = false, Over = [] } },
        "make" => a with { GiveWay = First.GiveWay },
        _ => a,
    });

    // ---- Under the cursor ----

    public string CursorHeight { get; private set; } = "";
    public string CursorSlope { get; private set; } = "";

    private void QueueCursor()
    {
        if (posted || !IsActive || IsSurface) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; RefreshCursor(); }, DispatcherPriority.Input);
    }

    private void RefreshCursor()
    {
        (CursorHeight, CursorSlope) = ("", "");
        if (IsActive && session is { Terrain.World.Heights: { } h, CursorGround: { } g })
            (CursorHeight, CursorSlope) = (string.Create(Inv, $"{h.SurfaceHeight(g.X, g.Z):0.0} m"), string.Create(Inv, $"{MathF.Acos(Math.Clamp(h.Normal(g.X, g.Z).Y, -1, 1)) * 180 / MathF.PI:0.0}°"));
        OnPropertyChanged(nameof(CursorHeight));
        OnPropertyChanged(nameof(CursorSlope));
    }

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);

    private void Set(Func<FilledArea, FilledArea> change)
    {
        if (refreshing || !IsActive) return;
        session.EditArea(change);
        OnPropertyChanged(string.Empty); // a button of the way in use stays down
    }

    private void Number(string text, Func<FilledArea, float, FilledArea> set)
    {
        if (text.Length > 0 && InspectorViewModel.TryParse(text, out double v)) Set(a => set(a, (float)v));
        else OnPropertyChanged(string.Empty); // not a number: the field shows the value in force
    }

    private void Slide(double value, double was, Func<double, Func<FilledArea, FilledArea>> set)
    {
        if (Math.Abs(value - was) > 0.3) Set(set(value));
    }

    private FilledArea? measured; // what the numbers of this area are of
    private HeightLayer? measuredIn;

    private void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        try
        {
            if (IsActive)
            {
                if (A.Uneven > 0) lastUneven = A.Uneven;
                if (IsHeight) RefreshHeights();
                else RefreshSurfaces();
            }
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        RefreshCursor();
    }

    private void RefreshHeights()
    {
        Put(Layers, [.. session.HeightLayers.Reverse().Select(l => l.Name + (l.Locked ? Tr("  (locked)") : l.Visible ? "" : Tr("  (hidden)"))).DefaultIfEmpty(Tr("By hand"))]);
        var a = Picked ? session.SelectedArea : null;
        var layer = session.HeightLayers.FirstOrDefault(l => l.Id == a?.Layer);
        if (ReferenceEquals(a?.Ground, measured?.Ground) && ReferenceEquals(layer, measuredIn) && a is not null) return;
        (measured, measuredIn) = (a, layer);
        (DugText, BankedText) = ("", "");
        if (a is null || session.Terrain is not { } t) return;
        if (!a.IsFilled) { DugText = BankedText = Tr("not filled"); return; }
        var (dug, deep, banked, high) = AreaWork.Volumes(t.World, a);
        DugText = dug < 0.5 ? Tr("nothing") : Tr($"{dug:#,0} m³, up to {deep:0.0} m deep");
        BankedText = banked < 0.5 ? Tr("nothing") : Tr($"{banked:#,0} m³, up to {high:0.0} m high");
    }

    private void RefreshSurfaces()
    {
        (WasText, TileLabel, TileText, TileIsFull) = ("", Tr("Tiles"), "", false);
        if (session.Mask is not { } mask) return;
        Put(Surfaces, [.. mask.Surfaces.Select(s => EditorSession.Nice(s.Name, mask))]);
        if (!mask.Surfaces.Select(s => s.Name).SequenceEqual(Over.Select(o => o.Id)))
        {
            Over.Clear();
            for (int i = 0; i < mask.Surfaces.Count; i++) Over.Add(new SurfaceChoice(mask.Surfaces[i].Name, Surfaces[i], false, SetOver));
        }
        foreach (var o in Over) o.IsOn = A.Where.Over.Any(n => Same(n, o.Id));
        if (!Picked || session.SelectedArea is not { } a) return;
        if (!a.IsFilled) WasText = Tr("not filled");
        else if (a.Paint?.For(mask)?.Was(a.Surface) is { Count: > 0 } was)
        {
            // A few stray pixels do not say what lay there.
            int all = was.Sum(w => w.Pixels);
            WasText = string.Join(", ", was.Where((w, i) => i == 0 || w.Pixels > all * 0.03).Take(4).Select(w => Texts.Lower(EditorSession.Nice(w.Surface, mask))));
        }
        else if (a.Full.Count > 0) WasText = Tr("not filled, no room");
        else WasText = Texts.Lower(EditorSession.Nice(a.Surface, mask)) + Tr(" already");

        if (a.Full.Count > 0)
        {
            (TileLabel, TileIsFull) = (a.Full.Count == 1 ? Tr($"Tile {a.Full[0].Column}, {a.Full[0].Row}") : Tr($"{a.Full.Count} tiles"), true);
            TileText = a.Full.Count == 1 ? Tr("has its 6 surfaces already") : Tr("have their 6 surfaces already");
            return;
        }
        var (lo, hi) = (a.Points.Aggregate(System.Numerics.Vector2.Min), a.Points.Aggregate(System.Numerics.Vector2.Max));
        var (x0, y0) = mask.PixelAt(lo.X, hi.Y);
        var (x1, y1) = mask.PixelAt(hi.X, lo.Y);
        var (c0, r0) = mask.TileOf(x0, y0);
        var (c1, r1) = mask.TileOf(x1, y1);
        var (n, c, r) = (from row in Enumerable.Range(r0, r1 - r0 + 1) from column in Enumerable.Range(c0, c1 - c0 + 1) select (mask.SurfacesIn(column, row), column, row)).Max();
        TileLabel = Tr($"Tile {c}, {r}");
        TileText = n > SurfaceMask.MostPerTile ? Tr($"{n} surfaces, {n - SurfaceMask.MostPerTile} too many") : Tr($"{n} surface{(n == 1 ? "" : "s")}{(a.IsFilled ? Tr(", this one is among them") : "")}");
        TileIsFull = n > SurfaceMask.MostPerTile;
    }

    /// <summary>Another list. The box that shows it loses what it had picked, and takes the same number again only after another one.</summary>
    private void Put(ObservableCollection<string> into, IReadOnlyList<string> names)
    {
        if (into.SequenceEqual(names)) return;
        filling = true;
        OnPropertyChanged(IsHeight ? nameof(LayerIndex) : nameof(SurfaceIndex));
        into.Clear();
        foreach (var n in names) into.Add(n);
        filling = false;
    }
}
