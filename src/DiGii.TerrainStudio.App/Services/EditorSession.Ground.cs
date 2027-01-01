using System.Globalization;
using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Painting the ground: which surface lies where, the brushes for it, and the mask in and out.</summary>
public sealed partial class EditorSession
{
    private SurfaceStroke? paint;
    private SurfaceTool paintTool;
    private bool paintUnsaved, texturesReading, texturesStale;
    private Task<bool>? readingMask;
    private bool maskFailed; // it cannot be read: do not try again with every move of the mouse
    private int paintVersion; // counts what changed the mask, for work on a copy of it
    private IReadOnlyList<GroundSurface> shownSurfaces = [];
    private SurfaceMask? shownMask;

    /// <summary>The surface brushes' settings; call <see cref="PaintEdited"/> after changing them.</summary>
    public SurfaceSettings Paint => Settings.Paint;

    /// <summary>The left mouse button paints surfaces: the Ground mode.</summary>
    public bool IsGround => Tool == EditTool.Ground;

    /// <summary>The left mouse button works on objects: none of the modes for the terrain, the ground and the roads.</summary>
    public bool IsObjects => !IsSculpt && !IsGround && !IsRoads;

    /// <summary>A brush, one of its settings, or what the views show while painting changed.</summary>
    public event Action? PaintChanged;

    /// <summary>The mask was read or painted on, or its list of surfaces changed.</summary>
    public event Action? SurfacesChanged;

    /// <summary>Another mask, other surfaces or pictures: the views have to take all of it anew.</summary>
    public event Action? SurfacesLoaded;

    /// <summary>What the brush did or why it cannot; shown in the status bar.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusIsWarning), nameof(StatusIsError))] private string groundText = "";

    /// <summary>The mask is being read, or the rules are being worked out.</summary>
    [ObservableProperty] private bool isGroundBusy;

    public SurfaceMask? Mask => Terrain?.World.Mask;
    public SurfaceTextures? SurfaceTextures { get; private set; }
    public IReadOnlyList<Vector3?> SatelliteColours { get; private set; } = [];
    private IReadOnlyList<Vector3?> measuredColours = [];

    /// <summary>A stroke is being made.</summary>
    public bool IsPainting => paint is not null || picture is not null;

    /// <summary>The surface that is painted: an index into the mask's list.</summary>
    public int ActiveSurface => Mask is { } m ? Math.Max(0, m.Surfaces.FindIndex(s => string.Equals(s.Name, Paint.Surface, StringComparison.OrdinalIgnoreCase))) : -1;

    /// <summary>Between painting the ground and the tool for objects used before (G).</summary>
    public void SwitchGround() => Tool = IsGround ? objectsTool : EditTool.Ground;

    public void SetSurfaceTool(SurfaceTool tool)
    {
        EndPaint();
        ShowPicturePage(false);
        Tool = EditTool.Ground;
        if (Paint.Tool == tool) return;
        LeaveFill();
        Paint.Tool = tool;
        GroundText = "";
        PaintEdited();
        FillToolChanged();
    }

    public void SetActiveSurface(int surface)
    {
        if (Mask is not { } m || (uint)surface >= (uint)m.Surfaces.Count || surface == ActiveSurface && Paint.Surface is not null) return;
        EndPaint();
        Paint.Surface = m.Surfaces[surface].Name;
        PaintEdited();
        if (IsFill && area is not null) EditArea(a => a with { Surface = Paint.Surface });
    }

    public void PaintEdited()
    {
        Paint.Clamp();
        paintUnsaved = true;
        PaintChanged?.Invoke();
        ViewChanged?.Invoke();
    }

    /// <summary>Writes the brushes to the settings file if they changed since.</summary>
    public void SavePaint()
    {
        if (!paintUnsaved) return;
        paintUnsaved = false;
        Settings.Save();
    }

    private void LeaveGround()
    {
        EndPaint();
        IsPicking = false;
        SavePaint();
        GroundText = "";
    }

    private void ForgetGround()
    {
        paint = null;
        ForgetPictureTerrain();
        readQuietly = false;
        readingMask = null;
        maskFailed = false;
        paintVersion++;
        (SurfaceTextures, SatelliteColours, measuredColours, shownSurfaces, shownMask) = (null, [], [], [], null);
        IsGroundBusy = false;
        GroundText = "";
        SurfacesChanged?.Invoke();
        if (Terrain is { } t && (IsGround || t.World.SavedMask is not null || Brush.AsksForSurface || t.World.Zones.Any(z => z.Recipe.Layers.Any(l => l.Fill.AsksForSurface)))) _ = EnsureMaskAsync();
    }

    // ---- The mask ----

    /// <summary>The rules or an import are at work. Reading the mask does not count: that is waited for.</summary>
    private bool IsGroundWorking => IsGroundBusy && (readingMask is null || readingMask.IsCompleted);

    /// <summary>Reads the mask the first time it is needed; false when there is none to work on.</summary>
    public async Task<bool> EnsureMaskAsync()
    {
        readQuietly = false;
        if (Terrain is not { } t) return false;
        return Mask is not null || await (readingMask ??= ReadMaskAsync(t));
    }

    private async Task<bool> ReadMaskAsync(LoadedTerrain t)
    {
        IsGroundBusy = true;
        if (IsGround) GroundText = Tr("Reading the surfaces of the ground…");
        try
        {
            var log = new List<string>();
            var opened = await Task.Run(() => SurfaceMaskFiles.Open(t.World, t.Satellite, t.Drive, log));
            if (Terrain != t) return false;
            bool quiet = readQuietly;
            readQuietly = false;
            if (quiet && opened is null) { readingMask = null; return false; } // it tells who asks for it
            foreach (var line in log)
                if (line.StartsWith(' ') || opened is null) Warn(Tr("Surfaces: ") + line.Trim());
                else Info(line);
            if (opened is null) { GroundText = Tr("The ground's tiles were not found"); return false; }
            t.World.Mask = opened.Mask;
            t.World.SavedMask = null; // it is in the mask now
            (SurfaceTextures, SatelliteColours, measuredColours) = (opened.Textures, opened.Colours, opened.Colours);
            (shownMask, shownSurfaces) = (opened.Mask, [.. opened.Mask.Surfaces]);
            foreach (var p in opened.Textures?.Problems ?? []) Warn(Tr("Surface ") + p);
            if (opened.Mask.Size > Rendering.TerrainScene.MaxMask) Warn(Tr($"The mask has {opened.Mask.Size} pixels per side, more than a graphics card draws ({Rendering.TerrainScene.MaxMask}): the surfaces cannot be shown."));
            GroundText = "";
            SurfacesLoaded?.Invoke();
            SurfacesChanged?.Invoke();
            PaintChanged?.Invoke();
            ViewChanged?.Invoke();
            return true;
        }
        catch (Exception e)
        {
            if (Terrain != t) return false;
            if (readQuietly) { readQuietly = false; readingMask = null; return false; }
            Error(Tr("Could not read the surfaces of the ground: ") + e.Message);
            GroundText = Tr("The surfaces could not be read");
            readingMask = null; // the next try may go better
            maskFailed = true;
            return false;
        }
        finally
        {
            if (Terrain == t) IsGroundBusy = false;
        }
    }

    /// <summary>After an edit, undo or redo: other surfaces need other pictures.</summary>
    private void SurfacesChangedBy(ObjectChange change)
    {
        if (change.Surface is null || Mask is not { } mask) return;
        paintVersion++;
        if (change.Surface is { IsEmpty: true })
        {
            bool list = !shownSurfaces.SequenceEqual(mask.Surfaces);
            if (list || shownMask != mask)
            {
                (shownMask, shownSurfaces) = (mask, [.. mask.Surfaces]);
                SatelliteColours = SurfaceMaskFiles.Colours(measuredColours, mask, SurfaceTextures);
                SurfacesLoaded?.Invoke();
                if (list) _ = ReadTexturesAsync();
            }
            if (change.GroundPictures)
            {
                texturesStale = texturesReading;
                _ = ReadTexturesAsync();
            }
        }
        GroundText = "";
        SurfacesChanged?.Invoke();
        PaintChanged?.Invoke();
    }

    private async Task ReadTexturesAsync()
    {
        if (texturesReading || Terrain is not { Drive: { } drive } t || Mask is not { } mask) return;
        texturesReading = true;
        try
        {
            var asked = mask.Copy();
            var read = await Task.Run(() => SurfaceMaskReader.ReadTextures(asked, drive));
            texturesReading = false;
            if (Terrain != t || Mask is not { } now) return;
            if (texturesStale || !now.Surfaces.SequenceEqual(asked.Surfaces)) { texturesStale = false; await ReadTexturesAsync(); return; }
            SurfaceTextures = read;
            SatelliteColours = SurfaceMaskFiles.Colours(measuredColours, now, read);
            foreach (var p in read?.Problems ?? []) Warn(Tr("Surface ") + p);
            SurfacesLoaded?.Invoke();
            ViewChanged?.Invoke();
        }
        finally { texturesReading = false; }
    }

    // ---- Strokes ----

    /// <summary>The mouse button went down: a stroke starts, or a patch is filled.</summary>
    /// <param name="restore">Takes painting back instead, whatever the tool (Shift).</param>
    public bool BeginPaint(Vector3 ground, bool restore = false)
    {
        if (Terrain is not { } t || History is null || !IsPicture && Paint.Tool is SurfaceTool.Everywhere or SurfaceTool.Area) return false;
        if (Mask is not { } mask) { _ = EnsureMaskAsync(); return false; }
        if (IsPicture) return BeginPicture(t, mask, ground, restore);
        FinishPending();
        paintTool = restore && Paint.Tool is (SurfaceTool.Paint or SurfaceTool.Roads) ? SurfaceTool.Restore : Paint.Tool;
        if (paintTool == SurfaceTool.Roads && t.World.Roads is null) { GroundText = Tr($"This terrain has no roads yet: draw one first ({Keys.Text(StudioKey.Roads)})"); return false; }
        paint = new SurfaceStroke(t.World, mask, Paint.Brush(paintTool, mask, ActiveSurface));
        GroundText = "";
        Painted(paint.Begin(new(ground.X, ground.Z)));
        if (paintTool == SurfaceTool.Fill) EndPaint();
        return true;
    }

    /// <summary>The brush goes on to a place.</summary>
    public void PaintTo(Vector2 at)
    {
        if (picture is { } p) Pictured(p.Move(at));
        else if (paint is { } s) Painted(s.Move(at));
    }

    private void Painted(PixelArea area)
    {
        if (area.IsEmpty) return;
        paintVersion++;
        ObjectsChanged?.Invoke(new ObjectChange([], Surface: area));
    }

    /// <summary>The mouse button was let go: the stroke is one undo step.</summary>
    public void EndPaint()
    {
        EndPicture();
        if (paint is not { } s) return;
        paint = null; // first: recording it tells listeners, who may ask
        Keep(s, paintTool);
        SavePaint();
    }

    private void Keep(SurfaceStroke s, SurfaceTool tool)
    {
        if (Mask is not { } mask || History is null) return;
        if (s.Finish() is { } edit)
        {
            History.Record(edit, new ObjectChange([], Surface: PixelArea.Empty));
            GroundText = $"{SurfaceToolName(tool)}: {PatchText(edit.Pixels * mask.Resolution * mask.Resolution)}{Aside(s, mask)}";
        }
        else GroundText = s.TooLarge ? Tr($"The patch is larger than {Paint.FillAtMost:0.##} ha; see Largest patch")
            : s.Full.Count > 0 ? NoRoom(s, mask) : tool == SurfaceTool.Fill ? Tr("Nothing to fill here") : "";
    }

    /// <summary>Nothing was painted because the tiles are full: says so, and what would have to give way.</summary>
    private string NoRoom(SurfaceStroke s, SurfaceMask mask)
    {
        // The rarest surface of each tile; the largest of them decides.
        var (pixels, surface) = s.Full.Select(t => mask.CountsOf(t.Column, t.Row).ToArray().Select((n, k) => (Pixels: n, Surface: k)).Where(p => p.Pixels > 0).Min()).Max();
        var where = s.Full.Count == 1 ? Tr($"tile {s.Full.First().Column}, {s.Full.First().Row} is full") : Tr($"{s.Full.Count} tiles are full");
        float area = pixels * mask.Resolution * mask.Resolution;
        return Tr($"Not painted: {where}. The rarest surface there, {Texts.Lower(Nice(mask.Surfaces[surface].Name, mask))}, covers {PatchText(area)}")
            + (!Paint.MakeRoom ? Tr("; Make room is off") : area > Paint.Room ? Tr("; Make room allows ") + PatchText(Paint.Room) : "");
    }

    /// <summary>What gave way in full tiles, and where there was no room.</summary>
    private static string Aside(SurfaceStroke s, SurfaceMask mask)
    {
        var text = "";
        if (s.Gone.Count > 0)
        {
            var most = s.Gone.GroupBy(g => g.Surface).Select(g => (Surface: g.Key, Pixels: g.Sum(x => x.Pixels))).OrderByDescending(g => g.Pixels).First();
            text = Tr($", {PatchText(s.Gone.Sum(g => (float)g.Pixels) * mask.Resolution * mask.Resolution)} gave way ({Nice(mask.Surfaces[most.Surface].Name, mask)})");
        }
        if (s.Full.Count == 1) text += Tr($", tile {s.Full.First().Column}, {s.Full.First().Row} has no room for a seventh surface");
        else if (s.Full.Count > 1) text += Tr($", {s.Full.Count} tiles have no room for a seventh surface");
        return text;
    }

    /// <summary>Escape during a stroke: as if it had not begun.</summary>
    public void CancelPaint()
    {
        CancelPicture();
        if (paint is not { } s || Terrain is not { } t) return;
        paint = null;
        if (s.Finish() is { } edit) { paintVersion++; ObjectsChanged?.Invoke(edit.Revert(t.World)); }
        GroundText = "";
        SurfacesChanged?.Invoke();
    }

    /// <summary>Takes the surface under the mouse to paint with.</summary>
    public void PickSurface(Vector3 ground)
    {
        if (Mask is not { } mask) return;
        var (x, y) = mask.PixelAt(ground.X, ground.Z);
        SetActiveSurface(mask[x, y]);
        GroundText = Tr("Paints ") + Texts.Lower(Nice(mask.Surfaces[ActiveSurface].Name, mask));
    }

    // ---- The whole terrain at once ----

    /// <summary>Paints everywhere the rules hold, as one step. Worked out on a copy, so the window stays awake.</summary>
    public async Task<bool> ApplyRulesAsync()
    {
        if (IsGroundWorking || !await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask || History is null) return false;
        FinishPending();
        var brush = Paint.Brush(SurfaceTool.Everywhere, mask, ActiveSurface);
        int version = paintVersion;
        IsGroundBusy = true;
        GroundText = Tr("Painting the whole terrain…");
        try
        {
            var stroke = await Task.Run(() =>
            {
                var s = new SurfaceStroke(t.World, mask.Copy(), brush);
                s.Begin(default);
                return (Stroke: s, Edit: s.Finish());
            });
            if (Terrain != t) return false;
            if (version != paintVersion || Mask != mask) { GroundText = Tr("The ground was changed meanwhile; press Enter again"); return false; }
            if (stroke.Edit is not { } edit) { GroundText = Tr("Nothing to paint: nowhere do the conditions hold"); return false; }
            History.Do(edit);
            GroundText = Tr($"Whole terrain: {PatchText(edit.Pixels * mask.Resolution * mask.Resolution)}{Aside(stroke.Stroke, mask)}");
            return true;
        }
        catch (Exception e)
        {
            Error(Tr("Could not paint the terrain: ") + e.Message);
            GroundText = "";
            return false;
        }
        finally { if (Terrain == t) IsGroundBusy = false; }
    }

    /// <summary>Takes the rarest surfaces out of tiles that hold more than six: of one tile, or of all.</summary>
    public void FitTiles((int Column, int Row)? tile = null)
    {
        if (Terrain is not { } t || Mask is not { } mask || History is null) return;
        FinishPending();
        int count = mask.Tiles.Count * mask.Tiles.Count, before = Enumerable.Range(0, count).Count(k => mask.SurfacesIn(k % mask.Tiles.Count, k / mask.Tiles.Count) > SurfaceMask.MostPerTile);
        var s = new SurfaceStroke(t.World, mask, new SurfaceBrush { Tool = SurfaceTool.Fit, Tile = tile });
        var area = s.Begin(default);
        if (s.Finish() is not { } edit) return;
        Painted(area);
        History.Record(edit, new ObjectChange([], Surface: PixelArea.Empty));
        int after = Enumerable.Range(0, count).Count(k => mask.SurfacesIn(k % mask.Tiles.Count, k / mask.Tiles.Count) > SurfaceMask.MostPerTile);
        GroundText = tile is { } one ? Tr($"Tile {one.Column}, {one.Row} has {mask.SurfacesIn(one.Column, one.Row)} surfaces now")
            : Tr($"Fitted {before - after} tile{(before - after == 1 ? "" : "s")} to 6 surfaces, {PatchText(edit.Pixels * mask.Resolution * mask.Resolution)} changed");
        Info(GroundText + ".");
    }

    // ---- The mask as a picture, and the list of surfaces ----

    public async Task AskImportMaskAsync()
    {
        if (Terrain is null || Dialogs is null) return;
        var path = await Dialogs.OpenFileAsync(Tr("Import mask"), Tr("Surface mask (PNG, TIFF)"), ["*.png", "*.tif", "*.tiff"]);
        if (path is not null) await ImportMaskAsync(path);
    }

    /// <summary>Puts another mask below what was painted, which stays.</summary>
    public async Task<bool> ImportMaskAsync(string path)
    {
        var name = Path.GetFileName(path);
        if (IsGroundWorking || !await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask || History is null) return false;
        FinishPending();
        int version = paintVersion;
        IsGroundBusy = true;
        try
        {
            var work = mask.Copy();
            var (made, notes) = await Task.Run(() =>
            {
                var picture = SurfaceMaskFiles.ReadPicture(path, work);
                return (work.Over(picture.Pixels, name), picture.Notes);
            });
            if (Terrain != t) return false;
            if (version != paintVersion || Mask != mask) { Warn(Tr($"The ground was changed while {name} was read. Import it again.")); return false; }
            if (t.World.FilledAreas.Any(a => a.Paint is not null) || t.World.Rivers.Any(r => r.Paint is not null))
                History.Do(new CompositeEdit(Tr("Import mask"), new ReplaceMask(mask, made), new ChangeAreas("", t.World.FilledAreas.ToArray(), AreaWork.OnMask(t.World.FilledAreas, mask, made)),
                    new ChangeRivers("", t.World.Rivers.ToArray(), RiverWork.OnMask(t.World.Rivers, mask, made))));
            else History.Do(new ReplaceMask(mask, made));
            foreach (var n in notes) Warn(Tr("Mask: ") + n);
            int over = Enumerable.Range(0, made.Tiles.Count * made.Tiles.Count).Count(k => made.SurfacesIn(k % made.Tiles.Count, k / made.Tiles.Count) > SurfaceMask.MostPerTile);
            Info(Tr($"Imported the mask {name}{(made.Painted() > 0 ? Tr("; what was painted stays on top") : "")}."));
            if (over > 0) Warn(Tr($"{over} tiles of it hold more than {SurfaceMask.MostPerTile} surfaces. The Surfaces panel lists and fixes them."));
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or ArgumentException or OverflowException or OutOfMemoryException)
        {
            Error(Tr($"Could not import the mask {name}: {e.Message}"));
            return false;
        }
        finally { if (Terrain == t) IsGroundBusy = false; }
    }

    public async Task AskExportMaskAsync()
    {
        if (Terrain is not { } t || Dialogs is null) return;
        var folder = Path.GetDirectoryName(ProjectPath ?? DefaultProjectFile(t.World.Name))!;
        var path = await Dialogs.SaveFileAsync(Tr("Export mask"), Path.Combine(folder, $"{t.World.Name.ToLowerInvariant()}_mask.png"), Tr("PNG picture"), "*.png");
        if (path is not null) await ExportMaskAsync(path);
    }

    /// <summary>Writes the mask as Terrain Builder imports it, with a layers.cfg beside it when surfaces are new.</summary>
    public async Task<bool> ExportMaskAsync(string path)
    {
        if (!await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask) return false;
        FinishPending();
        var copy = mask.Copy();
        try
        {
            var others = await Task.Run(() => SurfaceMaskFiles.Export(path, copy, t.World.AddonPath, t.Drive));
            Info(Tr($"Exported the mask to {path}: {copy.Size} x {copy.Size} pixels, {copy.Surfaces.Count} surfaces."));
            if (others.Count > 0) Info(Tr($"Beside it: {string.Join(", ", others)}. The terrain's own layers.cfg does not know the new surfaces; take this one over for it{(others.Count > 1 ? Tr(@" and put the materials into data\gdt") : "")}."));
            int over = Enumerable.Range(0, copy.Tiles.Count * copy.Tiles.Count).Count(k => copy.SurfacesIn(k % copy.Tiles.Count, k / copy.Tiles.Count) > SurfaceMask.MostPerTile);
            if (over > 0) Warn(Tr($"{over} tiles of the mask hold more than {SurfaceMask.MostPerTile} surfaces: Terrain Builder swaps some of them without saying so. The Surfaces panel fixes them."));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Error(Tr($"Could not export the mask: {e.Message}"));
            return false;
        }
    }

    public async Task AskSurfaceAsync(bool edit)
    {
        if (Dialogs is null || !await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask) return;
        if (edit && t.World.MaterialOf(mask.Surfaces.ElementAtOrDefault(ActiveSurface)?.Texture) is not null) { await AskMaterialAsync(edit: true); return; }
        var form = new ViewModels.SurfaceFormViewModel(mask.Surfaces, edit ? ActiveSurface : -1, t.Drive) { AskPicture = AskGroundPictureAsync };
        await Dialogs.SurfaceAsync(form);
        // Pictures made in the window but not taken leave nothing behind.
        foreach (var made0 in form.Made.Where(p => form.Result?.Texture != p)) File.Delete(t.Drive!.Resolve(made0));
        if (form.WantsMaterial) { await AskMaterialAsync(edit); return; }
        if (form.Result is not { } made || Mask is not { } now) return;
        if (edit) ChangeSurface(now.Surfaces.FindIndex(s => s.Name == made.Name), made);
        else AddSurface(made);
    }

    /// <summary>
    /// Asks for a picture and makes a ground picture of the terrain's own out of it. Returns its game path and the file it is from,
    /// or what went wrong; null when none was chosen.
    /// </summary>
    /// <param name="name">What it is called; empty for the name of the file.</param>
    private async Task<(string? Path, string File, string? Problem)?> AskGroundPictureAsync(string name)
    {
        if (Dialogs is not { } d || Terrain is not { } t) return null;
        if (t.Drive is not { } drive) return (null, "", Tr("There is no project drive"));
        if (t.World.AddonPath is not { Length: > 0 } addon) return (null, "", Tr("The terrain has no folder on the project drive yet"));
        if (await d.OpenFileAsync(Tr("Ground picture"), Tr("Pictures (PNG, TIFF, JPG, BMP)"), Formats.Satellite.PictureFile.Patterns) is not { } file) return null;
        try
        {
            var path = await Task.Run(() =>
            {
                return Formats.Textures.GroundPictures.Add(drive, addon, t.World.Name, name.Length > 0 ? name : Path.GetFileNameWithoutExtension(file), Formats.Satellite.PictureFile.Read(file));
            });
            return ((string?)path, file, (string?)null);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return (null, file, Path.GetFileName(file) + ": " + e.Message);
        }
    }

    /// <summary>Gives the surface in use a picture of the terrain's own. What grew on it stays, and can be changed from then on.</summary>
    public async Task GiveOwnPictureAsync()
    {
        if (!await EnsureMaskAsync() || Mask is not { } mask || ActiveSurface is not (>= 0 and var s)) return;
        var surface = mask.Surfaces[s];
        var grew = Plants.RuleOf(surface.Texture);
        var mix = Plants.Mix(grew?.Mix)?.Plants;
        if (await AskGroundPictureAsync(surface.Name) is not { } made || Mask != mask) return;
        if (made.Path is not { } path)
        {
            Error(Tr("The picture could not be used: ") + made.Problem);
            PanelWanted?.Invoke("Console");
            return;
        }
        int now = mask.Surfaces.FindIndex(x => x.Name == surface.Name);
        if (now < 0) return;
        ChangeSurface(now, surface with { Texture = path, Material = null });
        if (grew is null || PlantsAreInOwnConfig) return;
        SetPlantsOn(mask.Surfaces[now], new World.SurfacePlants { Plants = mix ?? [], Footsteps = grew.Footsteps, Dust = grew.Dust, Speed = grew.Speed }, Tr("Keep the plants on ") + Nice(surface.Name, mask));
        CommitPlants();
    }

    public bool AddSurface(GroundSurface surface)
    {
        if (Mask is not { } mask || History is null || mask.Surfaces.Count >= SurfaceMask.MostSurfaces) return false;
        FinishPending();
        History.Do(new ChangeSurfaceList(Tr("Add surface ") + surface.Name, [.. mask.Surfaces], [.. mask.Surfaces, surface with { Own = true }]));
        SetActiveSurface(mask.Surfaces.Count - 1);
        return true;
    }

    public void ChangeSurface(int index, GroundSurface surface)
    {
        if (Mask is not { } mask || History is null || (uint)index >= (uint)mask.Surfaces.Count || mask.Surfaces[index] with { Own = true } == surface with { Own = true }) return;
        FinishPending();
        var after = mask.Surfaces.ToArray();
        after[index] = surface with { Own = true };
        History.Do(new ChangeSurfaceList(Tr("Change surface ") + surface.Name, [.. mask.Surfaces], after));
    }

    // ---- Words ----

    public static string SurfaceToolName(SurfaceTool tool) => tool switch
    {
        SurfaceTool.Paint => Tr("Paint"), SurfaceTool.Blend => Tr("Blend borders"), SurfaceTool.Fill => Tr("Fill a patch"), SurfaceTool.Roads => Tr("Along roads"),
        SurfaceTool.Everywhere => Tr("Whole terrain by rules"), SurfaceTool.Area => Tr("Fill an area"), _ => Tr("Restore"),
    };

    /// <summary>942 m² or 1.4 ha.</summary>
    public static string PatchText(double squareMetres) => squareMetres >= 10_000 ? string.Create(CultureInfo.InvariantCulture, $"{squareMetres / 10_000:#,0.0} ha") : string.Create(CultureInfo.InvariantCulture, $"{squareMetres:#,0} m²");

    /// <summary>"meravos_dry_grass" as "Dry grass": without the start all names of the list share.</summary>
    public static string Nice(string name, SurfaceMask mask)
    {
        int cut = name.IndexOf('_') + 1;
        if (cut > 0 && (mask.Surfaces.Count < 2 || mask.Surfaces.Count(s => s.Name.StartsWith(name[..cut], StringComparison.OrdinalIgnoreCase)) * 2 <= mask.Surfaces.Count)) cut = 0;
        var rest = name[cut..].Replace('_', ' ').Trim();
        return rest.Length == 0 ? name : char.ToUpperInvariant(rest[0]) + rest[1..];
    }
}
