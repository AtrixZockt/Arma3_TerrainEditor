using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using Dock.Model.Mvvm.Controls;

namespace DiGii.TerrainStudio.App.ViewModels;

/// <summary>One of the surface tools, for the buttons in the scene.</summary>
public sealed partial class SurfaceToolItem(SurfaceTool tool, Geometry icon) : PaletteItem(EditorSession.SurfaceToolName(tool), icon)
{
    public SurfaceTool Tool { get; } = tool;
}

/// <summary>A surface in the list of those that are painted over.</summary>
public sealed partial class SurfaceChoice(string id, string name, bool on, Action<string, bool> changed) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    [ObservableProperty] private bool isOn = on;
    partial void OnIsOnChanged(bool value) => changed(Id, value);
}

/// <summary>A surface in the tile under the cursor, with how much ground it covers there.</summary>
public sealed record SurfaceShare(string Name, string Area);

/// <summary>The Ground panel: the surface tool in use, where it may paint, what happens in full tiles, and the imported mask.</summary>
public sealed partial class GroundViewModel : Tool
{
    private readonly EditorSession session;
    private bool refreshing, posted;

    public GroundViewModel(EditorSession session)
    {
        this.session = session;
        Picture = new PictureViewModel(session);
        Fill = new FillViewModel(session, Areas.AreaKind.Surface);
        Id = "Ground";
        Title = Tr("Ground");
        PaletteItem.Follow(session, Tools);
        session.PaintChanged += Refresh;
        session.SurfacesChanged += Refresh;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorSession.Terrain) or nameof(EditorSession.IsGround) or nameof(EditorSession.IsFill) or nameof(EditorSession.IsGroundBusy)) Refresh();
            else if (e.PropertyName is nameof(EditorSession.CursorText)) QueueCursor();
        };
        session.ObjectsChanged += change => { if (change.Surface is not null) QueueCursor(); };
        Refresh();
    }

    public EditorSession Session => session;
    private SurfaceSettings S => session.Paint;
    private static SurfaceSettings First => SurfaceSettings.First;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The page for filled areas, in place of the brushes'.</summary>
    public FillViewModel Fill { get; }
    public bool ShowsBrushes => !IsPicturePage && !session.IsFill;

    // ---- The two pages ----

    /// <summary>The page for the satellite picture.</summary>
    public PictureViewModel Picture { get; }
    public bool IsPicturePage { get => session.Picture.Page; set => Turn(true); }
    public bool IsSurfacePage { get => !session.Picture.Page; set => Turn(false); }
    private void Turn(bool picture)
    {
        session.ShowPicturePage(picture);
        OnPropertyChanged(string.Empty); // the button of the page in use stays down
    }

    public bool ShowsPicture => session.IsPicture;
    public bool ShowsSurfaces => session.IsGround && !session.IsPicture;

    // ---- The tools ----

    public IReadOnlyList<SurfaceToolItem> Tools { get; } =
    [
        new(SurfaceTool.Paint, Icons.Drop), new(SurfaceTool.Blend, Icons.Blend), new(SurfaceTool.Fill, Icons.Bucket),
        new(SurfaceTool.Roads, Icons.Along), new(SurfaceTool.Everywhere, Icons.Rules), new(SurfaceTool.Restore, Icons.Reset),
        new(SurfaceTool.Area, Icons.Area),
    ];

    [RelayCommand]
    private void Pick(SurfaceTool tool) => session.SetSurfaceTool(tool);

    public string ToolName => EditorSession.SurfaceToolName(S.Tool);
    public bool IsFill => S.Tool == SurfaceTool.Fill;
    public bool IsRoads => S.Tool == SurfaceTool.Roads;
    public bool IsBlend => S.Tool == SurfaceTool.Blend;
    public bool IsRules => S.Tool == SurfaceTool.Everywhere;
    public bool HasRadius => S.Tool is not (SurfaceTool.Fill or SurfaceTool.Everywhere or SurfaceTool.Area);
    public bool HasSurface => S.Tool is not (SurfaceTool.Blend or SurfaceTool.Restore);
    public bool HasCover => S.Tool is SurfaceTool.Paint or SurfaceTool.Fill or SurfaceTool.Everywhere;
    public bool HasGrain => S.Tool is SurfaceTool.Paint or SurfaceTool.Everywhere;
    public bool HasMask => session.Mask is not null;
    public bool HasTerrain => session.Terrain is not null;

    public string Radius { get => Text(S.Radius); set => Number(value, v => S.Radius = v); }
    public double RadiusSlider { get => S.Radius; set => Slide(value, RadiusSlider, v => S.Radius = MathF.Max(1, MathF.Round((float)v))); }

    public string Edge { get => Text(S.Edge); set => Number(value, v => S.Edge = v); }
    public double EdgeSlider { get => S.Edge; set => Slide(value, EdgeSlider, v => S.Edge = Fives(v)); }
    public bool EdgeChanged => S.Edge != SurfaceSettings.FirstEdge(S.Tool);

    public string Cover { get => Text(S.Cover); set => Number(value, v => S.Cover = v); }
    public double CoverSlider { get => S.Cover; set => Slide(value, CoverSlider, v => S.Cover = MathF.Max(5, Fives(v))); }
    public bool CoverChanged => S.Cover != SurfaceSettings.FirstCover(S.Tool);

    public string Grain { get => Text(S.Grain); set => Number(value, v => S.Grain = v); }
    public double GrainSlider { get => (S.Grain - 1) / 0.39; set => Slide(value, GrainSlider, v => S.Grain = MathF.Round((float)(1 + v * 0.39))); }
    public bool GrainChanged => S.Grain != SurfaceSettings.FirstGrain(S.Tool);

    public string Largest { get => Text(S.FillAtMost); set => Number(value, v => S.FillAtMost = v); }
    public double LargestSlider { get => S.FillAtMost; set => Slide(value, LargestSlider, v => S.FillAtMost = MathF.Max(1, MathF.Round((float)v))); }
    public bool LargestChanged => S.FillAtMost != First.FillAtMost;

    public string Beside { get => Text(S.Beside); set => Number(value, v => S.Beside = v); }
    public double BesideSlider { get => S.Beside / 0.15; set => Slide(value, BesideSlider, v => S.Beside = MathF.Round((float)(v * 0.15) * 2) / 2); }
    public bool BesideChanged => S.Beside != First.Beside;

    // ---- The surface ----

    public ObservableCollection<string> Surfaces { get; } = [];
    public int SurfaceIndex { get => session.ActiveSurface; set { if (!refreshing && value >= 0) session.SetActiveSurface(value); } }

    public bool CanApply => IsRules && HasMask && !session.IsGroundBusy;
    [RelayCommand]
    private Task Apply() => session.ApplyRulesAsync();

    // ---- Only where ----

    public bool BySlope { get => S.Now.BySlope; set => Set(() => S.Now = S.Now with { BySlope = value }); }
    public string SlopeFrom { get => Text(S.Now.SlopeFrom); set => Number(value, v => S.Now = S.Now with { SlopeFrom = v }); }
    public string SlopeTo { get => Text(S.Now.SlopeTo); set => Number(value, v => S.Now = S.Now with { SlopeTo = v }); }
    public bool SlopeChanged => S.Now.BySlope != FirstWhere.BySlope || S.Now.SlopeFrom != FirstWhere.SlopeFrom || S.Now.SlopeTo != FirstWhere.SlopeTo;
    public bool ByHeight { get => S.Now.ByHeight; set => Set(() => S.Now = S.Now with { ByHeight = value }); }
    public string HeightFrom { get => Text(S.Now.HeightFrom); set => Number(value, v => S.Now = S.Now with { HeightFrom = v }); }
    public string HeightTo { get => Text(S.Now.HeightTo); set => Number(value, v => S.Now = S.Now with { HeightTo = v }); }
    public bool HeightChanged => S.Now.ByHeight || S.Now.HeightFrom != FirstWhere.HeightFrom || S.Now.HeightTo != FirstWhere.HeightTo;
    public bool BySurface { get => S.Now.BySurface; set => Set(() => S.Now = S.Now with { BySurface = value }); }
    public bool SurfaceChanged => S.Now.BySurface || S.Now.Over.Count > 0;
    private SurfaceWhere FirstWhere => IsRules ? First.Rules : First.Where;

    public ObservableCollection<SurfaceChoice> Over { get; } = [];
    public string OverText => Over.Where(o => o.IsOn).Select(o => o.Name).ToList() is { Count: > 0 } on ? on[0] + string.Concat(on.Skip(1).Select(n => ", " + Texts.Lower(n))) : Tr("All");

    private void SetOver(string id, bool on)
    {
        if (refreshing) return;
        Set(() => S.Now = S.Now with { BySurface = true, Over = on ? [.. S.Now.Over.Where(o => !Same(o, id)), id] : [.. S.Now.Over.Where(o => !Same(o, id))] });
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- Full tiles, satellite picture, imported mask ----

    public bool MakeRoom { get => S.MakeRoom; set => Set(() => S.MakeRoom = value); }
    public string MakeRoomText => S.MakeRoom ? Tr("the rarest surface gives way") : Tr("the brush stops there");
    public bool MakeRoomChanged => S.MakeRoom != First.MakeRoom;
    public string Room { get => Text(S.Room); set => Number(value, v => S.Room = v); }
    public double RoomSlider { get => S.Room / 10; set => Slide(value, RoomSlider, v => S.Room = MathF.Round((float)v) * 10); }
    public bool RoomChanged => S.Room != First.Room;

    public bool ColourSatellite { get => S.ColourSatellite; set => Set(() => S.ColourSatellite = value); }
    public bool ColourChanged => S.ColourSatellite != First.ColourSatellite;

    public string SourceText => session.Mask is not { } m ? session.IsGroundBusy ? Tr("being read…") : "" : m.Source ?? Tr("made here");
    public bool CanExchange => HasMask && !session.IsGroundBusy;
    [RelayCommand]
    private Task Import() => session.AskImportMaskAsync();
    [RelayCommand]
    private Task Export() => session.AskExportMaskAsync();

    /// <summary>The arrow beside a changed value.</summary>
    [RelayCommand]
    private void Reset(string what) => Set(() =>
    {
        switch (what)
        {
            case "edge": S.Edge = SurfaceSettings.FirstEdge(S.Tool); break;
            case "cover": S.Cover = SurfaceSettings.FirstCover(S.Tool); break;
            case "grain": S.Grain = SurfaceSettings.FirstGrain(S.Tool); break;
            case "largest": S.FillAtMost = First.FillAtMost; break;
            case "beside": S.Beside = First.Beside; break;
            case "slope": S.Now = S.Now with { BySlope = FirstWhere.BySlope, SlopeFrom = FirstWhere.SlopeFrom, SlopeTo = FirstWhere.SlopeTo }; break;
            case "height": S.Now = S.Now with { ByHeight = FirstWhere.ByHeight, HeightFrom = FirstWhere.HeightFrom, HeightTo = FirstWhere.HeightTo }; break;
            case "over": S.Now = S.Now with { BySurface = false, Over = [] }; break;
            case "make": S.MakeRoom = First.MakeRoom; break;
            case "room": S.Room = First.Room; break;
            case "colour": S.ColourSatellite = First.ColourSatellite; break;
        }
    });

    // ---- Under the cursor ----

    public string CursorSurface { get; private set; } = "";
    public string CursorTile { get; private set; } = Tr("Tile");
    public string CursorCount { get; private set; } = "";
    public bool CursorOver { get; private set; }
    public bool CursorFull { get; private set; }
    public ObservableCollection<SurfaceShare> CursorShares { get; } = [];

    private void QueueCursor()
    {
        if (posted || !session.IsGround) return;
        posted = true;
        Dispatcher.UIThread.Post(() => { posted = false; RefreshCursor(); }, DispatcherPriority.Input);
    }

    private void RefreshCursor()
    {
        (CursorSurface, CursorTile, CursorCount, CursorOver, CursorFull) = ("", Tr("Tile"), "", false, false);
        var shares = new List<SurfaceShare>();
        if (session is { IsGround: true, Mask: { } mask, CursorGround: { } g })
        {
            var (x, y) = mask.PixelAt(g.X, g.Z);
            byte now = mask[x, y], was = mask.Imported(x, y);
            string Of(byte s) => s < mask.Surfaces.Count ? EditorSession.Nice(mask.Surfaces[s].Name, mask) : Tr("not known");
            CursorSurface = Of(now) + (now == was ? Tr(", as imported") : Tr(", was ") + Texts.Lower(Of(was)));
            var (c, r) = mask.TileOf(x, y);
            int n = mask.SurfacesIn(c, r);
            CursorTile = Tr($"Tile {c}, {r}");
            (CursorOver, CursorFull) = (n > SurfaceMask.MostPerTile, n == SurfaceMask.MostPerTile);
            CursorCount = Tr($"{n} surface{(n == 1 ? "" : "s")}{(CursorOver ? Tr($", {n - SurfaceMask.MostPerTile} too many") : CursorFull ? Tr(", full") : "")}");
            var counts = mask.CountsOf(c, r).ToArray();
            shares.AddRange(counts.Select((pixels, s) => (pixels, s)).Where(p => p.pixels > 0).OrderByDescending(p => p.pixels)
                .Select(p => new SurfaceShare(Of((byte)p.s), EditorSession.PatchText(p.pixels * mask.Resolution * mask.Resolution))));
        }
        if (!shares.SequenceEqual(CursorShares))
        {
            CursorShares.Clear();
            foreach (var s in shares) CursorShares.Add(s);
        }
        foreach (var name in new[] { nameof(CursorSurface), nameof(CursorTile), nameof(CursorCount), nameof(CursorOver), nameof(CursorFull) }) OnPropertyChanged(name);
    }

    // ---- What the views show ----

    public bool GroundSatellite { get => S.Ground == GroundColour.Satellite; set => Set(() => S.Ground = GroundColour.Satellite); }
    public bool GroundSurfaces { get => S.Ground == GroundColour.Surfaces; set => Set(() => S.Ground = GroundColour.Surfaces); }
    public bool GroundTextures { get => S.Ground == GroundColour.Textures; set => Set(() => S.Ground = GroundColour.Textures); }
    public bool Tiles { get => S.Tiles; set => Set(() => S.Tiles = value); }
    public bool Roads { get => S.Roads; set => Set(() => S.Roads = value); }

    // ---- Values ----

    private static string Text(float v) => v.ToString("0.##", Inv);
    private static float Fives(double v) => (float)Math.Round(v / 5) * 5;

    private void Set(Action change)
    {
        if (refreshing) return;
        change();
        session.PaintEdited();
    }

    private void Number(string text, Action<float> set)
    {
        if (text.Length > 0 && InspectorViewModel.TryParse(text, out double v)) Set(() => set((float)v));
        else OnPropertyChanged(string.Empty); // not a number: the field shows the value in force
    }

    private void Slide(double value, double was, Action<double> set)
    {
        if (Math.Abs(value - was) > 0.3) Set(() => set(value));
    }

    private void Refresh()
    {
        refreshing = true;
        try
        {
            foreach (var t in Tools) t.IsActive = ShowsSurfaces && t.Tool == S.Tool;
            var mask = session.Mask;
            var names = mask?.Surfaces.Select(s => EditorSession.Nice(s.Name, mask)).ToList() ?? [];
            if (!names.SequenceEqual(Surfaces))
            {
                Surfaces.Clear();
                foreach (var n in names) Surfaces.Add(n);
            }
            var ids = mask?.Surfaces.Select(s => s.Name).ToList() ?? [];
            if (!ids.SequenceEqual(Over.Select(o => o.Id)))
            {
                Over.Clear();
                for (int i = 0; i < ids.Count; i++) Over.Add(new SurfaceChoice(ids[i], names[i], false, SetOver));
            }
            foreach (var o in Over) o.IsOn = S.Now.Over.Any(n => Same(n, o.Id));
            OnPropertyChanged(string.Empty);
        }
        finally { refreshing = false; }
        RefreshCursor();
    }
}
