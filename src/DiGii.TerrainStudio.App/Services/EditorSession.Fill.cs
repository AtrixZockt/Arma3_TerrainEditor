using System.Numerics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// Areas filled with a height (Terrain mode) or a surface (Ground mode): which one is worked on, drawing and changing outlines, and
/// filling. As with zones a copy is changed, and goes into the terrain as one undo step together with what filling did.
/// </summary>
public sealed partial class EditorSession
{
    private readonly List<Vector2> areaDrawing = [];
    private FilledArea? area;
    private string? areaStep; // changes not in the terrain yet, and what their undo step is called
    private bool recordingArea, fillUnsaved;
    private DispatcherTimer? areaTimer;

    /// <summary>The left mouse button works on filled areas, with the Terrain or the Ground mode's tool for them.</summary>
    public bool IsFill => IsSculpt && Sculpt.Tool == HeightTool.Area || IsGround && !IsPicture && Paint.Tool == SurfaceTool.Area;

    public AreaKind FillKind => IsGround ? AreaKind.Surface : AreaKind.Height;

    /// <summary>The next clicks are the corners of a new area; else they pick areas and change their corners.</summary>
    [ObservableProperty] private bool drawsArea;
    partial void OnDrawsAreaChanged(bool value)
    {
        areaDrawing.Clear();
        if (value) SelectArea(0);
        if (IsFill) SayFill("");
        AreasChanged?.Invoke();
    }

    /// <summary>The area worked on; null when none is picked. Changed with <see cref="EditArea"/>.</summary>
    public FilledArea? SelectedArea => area;

    /// <summary>The corner of <see cref="SelectedArea"/> picked last, or -1.</summary>
    public int AreaCorner { get; private set; } = -1;
    public IReadOnlyList<Vector2> AreaDrawing => areaDrawing;

    /// <summary>The areas of this mode, in the order they were filled.</summary>
    public IEnumerable<FilledArea> AreaList => Terrain?.World.FilledAreas.Where(a => a.Kind == FillKind) ?? [];

    /// <summary>The settings of the area worked on, or else those the next one starts with.</summary>
    public FilledArea FillNow => area ?? (FillKind == AreaKind.Height ? Settings.HeightFill : Settings.SurfaceFill);

    /// <summary>Another area was picked, or areas or their settings changed.</summary>
    public event Action? AreasChanged;

    /// <summary>Only what the views show changed: a corner moved or was picked, the outline drawn grew.</summary>
    public event Action? AreaOutlineChanged;

    private bool HasAreaChanges => areaStep is not null;

    /// <summary>An area is filled again after each change.</summary>
    public bool RefillAreas
    {
        get => Settings.RefillAreas;
        set
        {
            if (Settings.RefillAreas == value) return;
            Settings.RefillAreas = value;
            Settings.Save();
            OnPropertyChanged();
            if (value && area is { Stale: true }) { FillArea(); }
        }
    }

    /// <summary>What the tool has to say, in the status bar of its mode.</summary>
    private void SayFill(string text)
    {
        if (IsGround) GroundText = text;
        else SculptText = text;
    }

    /// <summary>Another tool or page: takes this one up when it is the one for areas.</summary>
    private void FillToolChanged()
    {
        OnPropertyChanged(nameof(IsFill));
        if (IsFill) EnterFill();
    }

    /// <summary>The tool was taken up: with nothing there to change yet, the next click draws.</summary>
    private void EnterFill()
    {
        if (area is not null && area.Kind != FillKind) SelectArea(0);
        DrawsArea = area is null && !AreaList.Any();
        AreasChanged?.Invoke();
    }

    private void LeaveFill()
    {
        CommitArea();
        DrawsArea = false;
        SelectArea(0);
        if (!fillUnsaved) return;
        fillUnsaved = false;
        Settings.Save();
    }

    private void ForgetAreas()
    {
        areaTimer?.Stop();
        areaStep = null;
        area = null;
        AreaCorner = -1;
        areaDrawing.Clear();
        DrawsArea = false;
        AreasChanged?.Invoke();
    }

    /// <summary>An edit, undo or redo changed areas: what is shown follows.</summary>
    private void AreasChangedBy(ObjectChange change)
    {
        if (change.Areas && !recordingArea)
        {
            TakeArea(area?.Id ?? 0);
            DrawWhenEmpty();
        }
        if (change.Areas || area is not null && change.Ground is not null) AreasChanged?.Invoke();
    }

    /// <summary>The last area is gone: with nothing left to pick the next click draws again.</summary>
    private void DrawWhenEmpty()
    {
        if (IsFill && !DrawsArea && !AreaList.Any()) DrawsArea = true;
    }

    // ---- Picking ----

    private void TakeArea(int id)
    {
        area = Terrain?.World.FilledAreas.FirstOrDefault(a => a.Id == id);
        if (area is null || AreaCorner >= area.Points.Length) AreaCorner = -1;
    }

    /// <summary>Works on another area; 0 = on none.</summary>
    public void SelectArea(int id)
    {
        if ((area?.Id ?? 0) == id) return;
        CommitArea();
        TakeArea(id);
        AreaCorner = -1;
        if (area is not null)
        {
            DrawsArea = false;
            // The layer or the surface in use is the area's, so what the panels mark is what it has.
            if (area.Kind == AreaKind.Height) activeHeights = area.Layer;
            else if (Mask is { } m && m.Surfaces.Any(s => string.Equals(s.Name, area.Surface, StringComparison.OrdinalIgnoreCase)) && !string.Equals(Paint.Surface, area.Surface, StringComparison.OrdinalIgnoreCase))
            {
                Paint.Surface = area.Surface;
                PaintEdited();
            }
            if (area.Kind == AreaKind.Height) HeightLayersChanged?.Invoke();
        }
        if (IsFill) SayFill("");
        AreasChanged?.Invoke();
    }

    /// <summary>Takes up the tool of an area and works on it.</summary>
    public void OpenArea(int id)
    {
        if (Terrain?.World.FilledAreas.FirstOrDefault(a => a.Id == id) is not { } a) return;
        if (a.Kind == AreaKind.Height) SetHeightTool(HeightTool.Area);
        else SetSurfaceTool(SurfaceTool.Area);
        SelectArea(id);
    }

    /// <summary>The area at a place on the map; the smallest where several lie over each other.</summary>
    public FilledArea? AreaAt(Vector2 at) => AreaList.Where(a => new Outline(a.Points).Contains(at)).MinBy(a => a.Size);

    public void SelectAreaCorner(int corner)
    {
        AreaCorner = area is not null && (uint)corner < (uint)area.Points.Length ? corner : -1;
        AreaOutlineChanged?.Invoke();
    }

    // ---- Drawing ----

    /// <summary>Goes on with a new area.</summary>
    public void NextArea()
    {
        SelectArea(0);
        DrawsArea = true;
    }

    public void AddAreaPoint(Vector2 at)
    {
        if (Terrain is null || !DrawsArea) return;
        if (areaDrawing.Count > 0 && Vector2.Distance(areaDrawing[^1], at) < 0.05f) return; // a double click
        areaDrawing.Add(at);
        ShowAreaDrawing();
    }

    public void RemoveLastAreaPoint()
    {
        if (areaDrawing.Count == 0) return;
        areaDrawing.RemoveAt(areaDrawing.Count - 1);
        ShowAreaDrawing();
    }

    private void ShowAreaDrawing()
    {
        SayFill(areaDrawing.Count == 0 ? "" : Tr("Drawing an area"));
        AreaOutlineChanged?.Invoke();
        AreasChanged?.Invoke();
    }

    /// <summary>Closes the outline being drawn and fills it.</summary>
    public bool FinishArea()
    {
        if (Terrain is null || !DrawsArea) return false;
        if (areaDrawing.Count < 3) { SayFill(Tr("It takes three corners at least")); return false; }
        return AddAreas([areaDrawing.ToArray()]);
    }

    /// <summary>New areas with these outlines and the settings used last, filled at once. The last one is picked.</summary>
    public bool AddAreas(IReadOnlyList<Vector2[]> outlines, IReadOnlyList<string>? names = null)
    {
        if (Terrain is not { } t || History is null || outlines.Count == 0) return false;
        FinishPending();
        if (FillKind == AreaKind.Surface && Mask is null) { SayFill(Tr("The surfaces of the ground are not read yet")); _ = EnsureMaskAsync(); return false; }
        var world = t.World;
        HeightLayer? create = null;
        if (FillKind == AreaKind.Height && ActiveHeightLayer is null) create = new HeightLayer { Id = world.HeightLayers.Select(l => l.Id).DefaultIfEmpty().Max() + 1, Name = Tr("By hand") };
        var kept = FillKind == AreaKind.Height ? Settings.HeightFill : Settings.SurfaceFill;
        int id = world.FilledAreas.Select(a => a.Id).DefaultIfEmpty().Max() + 1;
        var taken = world.FilledAreas.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = new List<FilledArea>();
        for (int i = 0, n = 1; i < outlines.Count; i++)
        {
            string name = names?[i] ?? "";
            if (name.Length == 0) { while (taken.Contains("Area " + n)) n++; name = Tr("Area ") + n; }
            taken.Add(name);
            added.Add(kept with
            {
                Id = id++, Name = name, Kind = FillKind, Points = outlines[i], Layer = create?.Id ?? ActiveHeightLayer?.Id ?? 0,
                Surface = FillKind == AreaKind.Surface ? Mask!.Surfaces[ActiveSurface].Name : "",
            });
        }
        if (FillProblem(added[0], create) is { } problem) { Warn(problem + "."); SayFill(problem); return false; }
        areaDrawing.Clear();
        if (FillKind == AreaKind.Height) Settings.HeightFill = kept with { Height = 0, OwnHeight = false };
        area = added[^1];
        AreaCorner = -1;
        DrawsArea = false;
        Fill(outlines.Count == 1 ? Tr("Fill an area") : Tr($"Fill {outlines.Count} areas"), [.. world.FilledAreas, .. added], [.. added.Select(a => a.Id)], [], create);
        return true;
    }

    // ---- Changing ----

    /// <summary>
    /// Changes a setting of the area worked on, or without one those of the next. It goes into the terrain after a short pause, so
    /// dragging a slider is one undo step.
    /// </summary>
    public void EditArea(Func<FilledArea, FilledArea> change, string? step = null)
    {
        var now = change(FillNow).Clamped();
        if (now == FillNow) return;
        // The next area starts with the same. A height is right for one place only: typed before drawing it is for the area to come.
        var kept = now with { Id = 0, Name = "", Points = [], Height = area is null ? now.Height : 0, OwnHeight = area is null && now.OwnHeight, Layer = 0, Surface = "", Gone = [], Full = [], WasFull = [], Stale = false, Ground = null, Paint = null };
        if (now.Kind == AreaKind.Height) Settings.HeightFill = kept;
        else Settings.SurfaceFill = kept;
        fillUnsaved = true;
        if (area is not null)
        {
            area = now;
            AreaEdited(step);
        }
        AreasChanged?.Invoke();
    }

    private void AreaEdited(string? step)
    {
        if (History is null) return;
        bool first = areaStep is null;
        areaStep = step ?? areaStep ?? Tr("Change area ") + area!.Name;
        if (first) RaiseHistoryState();
        areaTimer ??= new DispatcherTimer(ZonePause, DispatcherPriority.Background, (_, _) => CommitArea()) { IsEnabled = false };
        areaTimer.Stop();
        areaTimer.Start();
    }

    /// <summary>Puts what was changed into the terrain now, as one undo step.</summary>
    public void CommitArea()
    {
        areaTimer?.Stop();
        if (areaStep is not { } step) return;
        areaStep = null;
        if (Terrain is not { } t || area is not { } a || t.World.FilledAreas.FirstOrDefault(o => o.Id == a.Id) is not { } before) return;
        bool differs = !a.FillsAs(before);
        if (!differs && a.Name == before.Name) { RaiseHistoryState(); return; } // changed and changed back
        var problem = differs && before.IsFilled ? FillProblem(before) ?? FillProblem(a) : null;
        // In another layer it can only be filled anew: what it did to the one before has to come out of that.
        if (problem is not null && a.Layer != before.Layer) { area = before; Warn(problem + "."); SayFill(problem); AreasChanged?.Invoke(); RaiseHistoryState(); return; }
        bool fill = differs && before.IsFilled && problem is null && (RefillAreas || a.Layer != before.Layer);
        if (!fill && differs && before.IsFilled) a = area = a with { Stale = true };
        Fill(step, [.. t.World.FilledAreas.Select(o => o.Id == a.Id ? a : o)], fill ? [a.Id] : [], []);
        if (problem is not null) SayFill(problem);
        else if (!fill && differs && before.IsFilled) SayFill(Tr("Changed, but not filled again: press Enter"));
    }

    public void MoveAreaCorner(Vector2 to)
    {
        if (area is null || AreaCorner < 0) return;
        var points = (Vector2[])area.Points.Clone();
        points[AreaCorner] = to;
        area = area with { Points = points };
        AreaOutlineChanged?.Invoke();
    }

    /// <summary>A new corner on the edge that starts at a corner; it is picked, so it can be dragged on.</summary>
    public void InsertAreaCorner(int edge, Vector2 at)
    {
        if (area is null || (uint)edge >= (uint)area.Points.Length) return;
        area = area with { Points = [.. area.Points[..(edge + 1)], at, .. area.Points[(edge + 1)..]] };
        SelectAreaCorner(edge + 1);
    }

    /// <summary>The outline was changed with the mouse; the button is up again.</summary>
    public void EndAreaOutline(string step)
    {
        if (area is null) return;
        AreaEdited(step);
        CommitArea();
    }

    /// <summary>Escape while dragging: the area as the terrain has it.</summary>
    public void CancelAreaOutline()
    {
        TakeArea(area?.Id ?? 0);
        AreaOutlineChanged?.Invoke();
    }

    /// <summary>Delete: the last corner drawn, the corner picked, or the area.</summary>
    public void AreaDelete()
    {
        if (DrawsArea) { RemoveLastAreaPoint(); return; }
        if (area is null) return;
        if (AreaCorner < 0) { DeleteArea(area.Id); return; }
        if (area.Points.Length <= 3) { SayFill(Tr("An area keeps three corners at least")); return; }
        int gone = AreaCorner;
        AreaCorner = -1;
        area = area with { Points = [.. area.Points[..gone], .. area.Points[(gone + 1)..]] };
        EndAreaOutline(Tr("Remove corner"));
    }

    /// <summary>Enter: fills the outline being drawn or an area that is not as it says, else is done with it.</summary>
    public void AreaEnter()
    {
        if (DrawsArea) { FinishArea(); return; }
        CommitArea();
        if (area is null) return;
        if (area.Stale || !area.IsFilled) FillArea();
        else SelectArea(0);
    }

    /// <summary>Escape: drops the outline being drawn, then the corner picked, then the area, then the mode.</summary>
    public void AreaEscape()
    {
        if (areaDrawing.Count > 0) { areaDrawing.Clear(); ShowAreaDrawing(); }
        else if (DrawsArea && AreaList.Any()) DrawsArea = false;
        else if (AreaCorner >= 0) SelectAreaCorner(-1);
        else if (area is not null) SelectArea(0);
        else if (IsGround) SwitchGround();
        else SwitchMode();
    }

    /// <summary>Another outline: for the area worked on, or a new area.</summary>
    public void TakeOutline(Vector2[] points)
    {
        if (points.Length < 3) return;
        CommitArea();
        if (area is null) { AddAreas([points]); return; }
        AreaCorner = -1;
        area = area with { Points = points };
        EndAreaOutline(Tr("Another outline"));
    }

    /// <summary>The areas of a shapefile as outlines: one for the area worked on, or new areas.</summary>
    public async Task AskAreaShapesAsync()
    {
        if (Terrain is null || Dialogs is null) return;
        var path = await Dialogs.OpenFileAsync(Tr("Fill the areas of a shapefile"), Tr("Shapefile"), ["*.shp"]);
        if (path is not null) await AreasFromShapesAsync(path);
    }

    public async Task<bool> AreasFromShapesAsync(string path)
    {
        if (Terrain is not { } t || await ReadOutlinesAsync(path) is not { } read || Terrain != t || !IsFill) return false;
        var outlines = read.Where(r => !r.Hole).Select(r => r.Points).ToList();
        if (read.Count > outlines.Count) Warn(Tr($"{Path.GetFileName(path)} has holes in its areas; they are filled as well."));
        if (outlines.Count == 0) return false;
        if (outlines.Count == 1) { TakeOutline(outlines[0]); return true; }
        SelectArea(0);
        string file = Path.GetFileNameWithoutExtension(path);
        return AddAreas(outlines, [.. outlines.Select((_, i) => $"{file} {i + 1}")]);
    }

    public void RenameArea(int id, string name)
    {
        if (Terrain is not { } t || string.IsNullOrWhiteSpace(name)) return;
        FinishPending();
        if (!t.World.FilledAreas.Any(a => a.Id == id)) return;
        var after = t.World.FilledAreas.Select(a => a.Id == id ? a with { Name = name.Trim() } : a).ToArray();
        History?.Do(new ChangeAreas(Tr("Rename area"), t.World.FilledAreas.ToArray(), after));
    }

    public async Task DeleteAreaAsync(int id)
    {
        if (Terrain is { } t && t.World.FilledAreas.FirstOrDefault(a => a.Id == id) is { Kind: AreaKind.Surface, IsFilled: true } && !await EnsureMaskAsync()) return;
        DeleteArea(id);
    }

    /// <summary>Deletes an area; the ground is as it was without it.</summary>
    public void DeleteArea(int id)
    {
        if (Terrain is not { } t || History is null) return;
        CommitArea();
        if (t.World.FilledAreas.FirstOrDefault(a => a.Id == id) is not { } gone) return;
        if (gone.IsFilled && FillProblem(gone) is { } problem) { Warn(problem + "."); return; }
        if (area?.Id == id) (area, AreaCorner) = (null, -1);
        Fill(Tr("Delete area ") + gone.Name, [.. t.World.FilledAreas.Where(a => a.Id != id)], [], []);
        DrawWhenEmpty();
        SayFill(Tr($"Deleted {gone.Name}"));
    }

    public void FocusArea(FilledArea on)
    {
        if (Terrain is not { } t || on.Points.Length == 0) return;
        var outline = new Outline(on.Points);
        var middle = (outline.Min + outline.Max) / 2;
        Focus(new Vector3(middle.X, t.World.Heights.SurfaceHeight(middle.X, middle.Y), middle.Y), Math.Max(40, Vector2.Distance(outline.Min, outline.Max) * 1.1f));
    }

    // ---- Filling ----

    /// <summary>Why an area cannot be filled or taken back now, or null.</summary>
    private string? FillProblem(FilledArea a, HeightLayer? create = null)
    {
        if (Terrain is not { } t) return Tr("No terrain open");
        if (a.Kind == AreaKind.Surface) return Mask is null ? Tr("The surfaces of the ground are not read yet") : null;
        if (create is not null) return null;
        if (t.World.HeightLayers.FirstOrDefault(l => l.Id == a.Layer) is not { } layer) return Tr("Its height layer is gone");
        return layer.Locked ? Tr($"Height layer {layer.Name} is locked") : !layer.Visible ? Tr($"Height layer {layer.Name} is hidden") : layer.Strength <= 0 ? Tr($"Height layer {layer.Name} has a strength of 0 %") : null;
    }

    /// <summary>Fills the area worked on, or closes the outline being drawn and fills that.</summary>
    public bool FillArea()
    {
        if (DrawsArea) return FinishArea();
        if (Terrain is not { } t || History is null || area is not { } a) return false;
        areaTimer?.Stop();
        areaStep = null; // what was set just now goes along
        if (FillProblem(a) is { } problem) { Warn(problem + "."); SayFill(problem); return false; }
        Fill(Tr("Fill ") + a.Name, [.. t.World.FilledAreas.Select(o => o.Id == a.Id ? a : o)], [a.Id], []);
        return true;
    }

    /// <summary>The ground as it was before the area worked on. Its outline and settings stay.</summary>
    public void EmptyArea()
    {
        CommitArea();
        if (Terrain is not { } t || History is null || area is not { IsFilled: true } a) return;
        if (FillProblem(a) is { } problem) { Warn(problem + "."); SayFill(problem); return; }
        Fill(Tr("Take back ") + a.Name, t.World.FilledAreas.ToArray(), [], [a.Id]);
        SayFill(Tr($"Took back {a.Name}: the ground is as it was"));
    }

    /// <summary>Which tiles had no room for the surface of an area.</summary>
    private static string FullText(FilledArea a) => a.Full.Count == 1 ? Tr($"tile {a.Full[0].Column}, {a.Full[0].Row} has its 6 surfaces already") : Tr($"{a.Full.Count} tiles have their 6 surfaces already");

    private void Fill(string step, IReadOnlyList<FilledArea> after, int[] fill, int[] empty, HeightLayer? create = null)
    {
        if (Terrain is not { } t) return;
        var world = t.World;
        recordingArea = true;
        try
        {
            Record(step, steps => new AreaWork(world, Index, steps.Do, steps.Done).Change(after, fill.ToHashSet(), empty.ToHashSet(), create));
        }
        finally { recordingArea = false; }
        TakeArea(area?.Id ?? 0);
        AreasChanged?.Invoke();
        if (fill.Length > 1) SayFill(Tr($"Filled {fill.Length} areas"));
        else if (fill.Length == 1 && world.FilledAreas.FirstOrDefault(a => a.Id == fill[0]) is { } a)
            SayFill(a.Full.Count > 0 ? (a.Paint is { Blocks.Count: 0 } ? Tr("Not filled: ") : Tr("Filled in part: ")) + FullText(a) : Tr($"Filled an area: {AreaText(a.Size)}") + (a.Kind == AreaKind.Surface && Mask is { } m ? ", " + Nice(a.Surface, m).ToLowerInvariant() : ""));
    }
}
