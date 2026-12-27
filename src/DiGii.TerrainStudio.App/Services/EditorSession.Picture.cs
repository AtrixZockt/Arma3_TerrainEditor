using System.Globalization;
using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Painting the satellite picture: the second page of the Ground mode.</summary>
public sealed partial class EditorSession
{
    private const int MostUsed = 24;

    private PicturePainting? picture;
    private PictureSources? pictureSources;
    private PictureCanvas? pictureCanvas;
    private PixelSheet? pictureStore; // the undo steps keep their pixels in its file
    private object? pictureKey; // what the sources were made from
    private Vector2? copyFrom, copyOffset;
    private int pictureSeed;

    /// <summary>The picture brushes' settings; call <see cref="PaintEdited"/> after changing them.</summary>
    public PictureSettings Picture => Settings.Picture;

    /// <summary>The left mouse button paints on the satellite picture.</summary>
    public bool IsPicture => IsGround && Picture.Page;

    /// <summary>Parts of the satellite picture are others now, for the views; with the pixels in which the mask has to be shown anew.</summary>
    public event Action<IReadOnlyList<TilePart>, PixelArea>? PicturePainted;

    /// <summary>A stroke on the picture was finished, undone or done again.</summary>
    public event Action? PictureEdited;

    /// <summary>The next click sets the place that is copied from, or takes the colour there.</summary>
    [ObservableProperty] private bool isPicking;
    partial void OnIsPickingChanged(bool value)
    {
        GroundText = !value ? "" : Picture.Tool == PictureTool.Copy ? Tr("Click the spot to copy from") : Tr("Click the colour to paint with");
        PaintChanged?.Invoke();
    }

    /// <summary>Between the surfaces and the satellite picture.</summary>
    public void ShowPicturePage(bool on)
    {
        if (Picture.Page == on) return;
        EndPaint();
        IsPicking = false;
        LeaveFill();
        Picture.Page = on;
        GroundText = "";
        PaintEdited();
        OnPropertyChanged(nameof(IsPicture));
        FillToolChanged();
    }

    public void SetPictureTool(PictureTool tool)
    {
        EndPaint();
        ShowPicturePage(true);
        Tool = EditTool.Ground;
        IsPicking = false;
        if (Picture.Tool == tool) return;
        Picture.Tool = tool;
        GroundText = "";
        PaintEdited();
    }

    /// <summary>Paints with a colour, #RRGGBB, from now on.</summary>
    public void SetPictureColour(string colour)
    {
        if (SatelliteSettings.Read(colour) is not { } c) return;
        EndPaint();
        Picture.Colour = SatelliteSettings.Text(c);
        if (Picture.Tool != PictureTool.Colour) SetPictureTool(PictureTool.Colour);
        PaintEdited();
    }

    /// <summary>What the picture was read from is another one now.</summary>
    private void ForgetPicture() => (picture, pictureSources, pictureCanvas, pictureKey) = (null, null, null, null);

    private void ForgetPictureTerrain()
    {
        ForgetPicture();
        (copyFrom, copyOffset, pictureStore) = (null, null, null);
        IsPicking = false;
    }

    /// <summary>Why the picture cannot be painted on; null when it can.</summary>
    public string? PictureProblem => Terrain is not { } t || Mask is not { } mask ? null
        : t.Satellite is not { LoadedTiles: > 0 } look ? Tr("This terrain has no satellite picture yet: Import… reads one from a file or makes it from the ground")
        : !PictureCanvas.Fits(look, mask.Tiles) ? Tr("The satellite tiles have another size than those of the mask: Import or make the picture anew") : null;

    /// <summary>How the picture is made from the ground, as last set in its window.</summary>
    private GroundSource PictureGround(SurfaceMask mask)
    {
        var s = Settings.Satellite;
        return new([.. mask.Surfaces.Select((of, i) => s.Surfaces.TryGetValue(of.Name, out var own) && SatelliteSettings.Read(own) is { } c ? c : (SatelliteColours.ElementAtOrDefault(i) ?? new(0.4f)) * 255)],
            s.Variation / 100, s.Light / 100, s.Roads, SatelliteSettings.Read(s.Shallow) ?? default, SatelliteSettings.Read(s.Deep) ?? default, s.DeepFrom);
    }

    private PictureSources SourcesOf(LoadedTerrain t, SurfaceMask mask)
    {
        var ground = PictureGround(mask);
        var key = (mask, SatelliteColours, t.World.Roads, Paint.ColourSatellite, string.Join(' ', ground.Colours), ground with { Colours = [] } is var g ? (g.Variation, g.Light, g.Roads, g.Shallow, g.Deep, g.DeepFrom) : default);
        if (pictureSources is not null && key.Equals(pictureKey)) return pictureSources;
        pictureKey = key;
        return pictureSources = SatelliteMaker.Sources(t.World, mask, t.Drive, SatelliteColours, ground, Paint.ColourSatellite);
    }

    private PictureCanvas? CanvasOf(LoadedTerrain t, SurfaceMask mask) =>
        pictureCanvas ??= t.Satellite is { } look && PictureCanvas.Fits(look, mask.Tiles) ? SatelliteMaker.Canvas(t.World, mask, t.Drive, SatelliteColours, look) : null;

    // ---- Copying from another spot ----

    /// <summary>The place that is copied from; the next stroke starts there.</summary>
    public void SetCopySource(Vector2 at)
    {
        EndPaint();
        (copyFrom, copyOffset) = (at, null);
        IsPicking = false;
        GroundText = Tr("Copies from here: paint where it goes");
        PaintChanged?.Invoke();
    }

    /// <summary>Where pixels come from while the brush is at a place; null when no source is set, or nothing is copied.</summary>
    public Vector2? CopySourceAt(Vector2 brush) => !IsPicture || Picture.Tool != PictureTool.Copy || IsPicking || copyFrom is not { } from ? null
        : copyOffset is { } offset && (Picture.Along || picture is not null) ? brush + offset : from;

    /// <summary>"65 m to the south-east", or where the source is until the first stroke.</summary>
    public string CopySourceText
    {
        get
        {
            if (copyFrom is not { } from) return Tr("not set");
            if (!Picture.Along || copyOffset is not { } o) return string.Create(CultureInfo.InvariantCulture, $"{from.X:0}, {from.Y:0}");
            string[] names = [Tr("north"), Tr("north-east"), Tr("east"), Tr("south-east"), Tr("south"), Tr("south-west"), Tr("west"), Tr("north-west")];
            int at = ((int)MathF.Round(MathF.Atan2(o.X, o.Y) / (MathF.PI / 4)) + 8) % 8;
            return Tr($"{o.Length():#,0} m to the {names[at]}");
        }
    }

    // ---- Strokes ----

    private bool BeginPicture(LoadedTerrain t, SurfaceMask mask, Vector3 ground, bool restore)
    {
        if (IsLoading) return false; // the tiles are being written or read
        if (PictureProblem is { } problem) { GroundText = problem; return false; }
        var at = new Vector2(ground.X, ground.Z);
        if (IsPicking)
        {
            if (Picture.Tool == PictureTool.Copy) SetCopySource(at);
            else PickPictureColour(ground);
            return false;
        }
        var tool = restore ? PictureTool.Restore : Picture.Tool;
        if (tool == PictureTool.Copy && copyFrom is null) { GroundText = Tr("Ctrl and a click on the ground set the spot to copy from"); return false; }
        if (tool == PictureTool.Adjust && Picture.AdjustsNothing) { GroundText = Tr("Set brightness, contrast, saturation or warmth first"); return false; }
        FinishPending();
        if (tool == PictureTool.Restore && t.World.NewSatellite?.Under is null) { GroundText = Tr("Nothing was painted by hand yet"); return false; }
        if (CanvasOf(t, mask) is null) return false;
        t.World.NewSatellite ??= new NewSatellite(null, mask.Tiles, mask.Resolution, t.Satellite) { Colours = measuredColours };
        if (tool == PictureTool.Copy && (!Picture.Along || copyOffset is null)) copyOffset = copyFrom - at;
        try
        {
            picture = new PicturePainting(t.World, mask, SourcesOf(t, mask), Picture.Brush(tool, mask, copyOffset ?? default, ++pictureSeed));
            GroundText = "";
            Pictured(picture.Begin(at));
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            picture?.Cancel();
            ForgetPicture();
            Error(Tr("Could not read the satellite picture: ") + e.Message);
            return false;
        }
    }

    private void Pictured(PixelArea area)
    {
        if (area.IsEmpty || picture is not { } p || pictureCanvas is not { } canvas) return;
        paintVersion++;
        PicturePainted?.Invoke(canvas.Put(area, p.Block), area);
    }

    private void EndPicture()
    {
        if (picture is not { } p || Terrain is not { World.NewSatellite: { } now } t || Mask is not { } mask || History is null) return;
        picture = null; // first: recording it tells listeners, who may ask
        pictureStore ??= new PixelSheet(mask.Size, mask.Size);
        if (p.Finish(PictureToolName(p.Tool), pictureStore) is { } edit)
        {
            if (p.Tool == PictureTool.Colour) t.World.PictureColours = [Picture.Colour, .. t.World.PictureColours.Where(c => c != Picture.Colour).Take(MostUsed - 1)];
            TakeCanvas(t, now);
            History.Record(edit, new ObjectChange([], Picture: []));
            GroundText = $"{PictureToolName(p.Tool)}: {PatchText(edit.Changed * (double)mask.Resolution * mask.Resolution)}";
        }
        else
        {
            p.Cancel();
            if (GroundText.Length == 0 && p.Tool == PictureTool.Restore) GroundText = Tr("Nothing was painted by hand here");
        }
        PictureEdited?.Invoke();
        PaintChanged?.Invoke();
        SavePaint();
    }

    private void CancelPicture()
    {
        if (picture is not { } p || Terrain is not { } t || Mask is not { } mask) return;
        picture = null;
        p.Cancel();
        if (pictureCanvas is { } canvas && !p.Area.IsEmpty)
        {
            var from = SourcesOf(t, mask);
            PicturePainted?.Invoke(canvas.Put(p.Area, Once(b => p.Block(b) is null ? null : from.Raw(b))), p.Area);
            if (t.World.NewSatellite is { } now) TakeCanvas(t, now);
        }
        GroundText = "";
        PictureEdited?.Invoke();
        PaintChanged?.Invoke();
    }

    /// <summary>After undo and redo of a stroke: the views show the blocks as they are now.</summary>
    private void PictureChangedBy(ObjectChange change)
    {
        if (change.Picture is not { Count: > 0 } blocks || Terrain is not { World.NewSatellite: { } now } t || Mask is not { } mask) return;
        paintVersion++;
        if (CanvasOf(t, mask) is not { } canvas) return;
        var from = SourcesOf(t, mask);
        int columns = (mask.Size + PixelSheet.Block - 1) / PixelSheet.Block;
        foreach (int block in blocks)
        {
            int x = block % columns * PixelSheet.Block, y = block / columns * PixelSheet.Block;
            var area = new PixelArea(x, y, Math.Min(mask.Size, x + PixelSheet.Block) - 1, Math.Min(mask.Size, y + PixelSheet.Block) - 1);
            PicturePainted?.Invoke(canvas.Put(area, Once(b => b == block ? from.Raw(b) : null)), area);
        }
        TakeCanvas(t, now);
        GroundText = "";
        PictureEdited?.Invoke();
        PaintChanged?.Invoke();
    }

    private static Func<int, byte[]?> Once(Func<int, byte[]?> read)
    {
        var known = new Dictionary<int, byte[]?>();
        return b => known.TryGetValue(b, out var k) ? k : known[b] = read(b);
    }

    /// <summary>The terrain's tiles are those the canvas made.</summary>
    private void TakeCanvas(LoadedTerrain t, NewSatellite now)
    {
        if (pictureCanvas is not { } canvas) return;
        int before = t.Satellite?.LoadedTiles ?? 0;
        t.Satellite = now.Textures = canvas.Textures();
        if (t.Satellite.LoadedTiles != before) SatelliteChanged?.Invoke(); // a tile that was missing: it has no place on the graphics card yet
    }

    // ---- Colours ----

    /// <summary>Takes the colour under the mouse to paint with.</summary>
    public void PickPictureColour(Vector3 ground)
    {
        if (Terrain is not { } t || Mask is not { } mask || PictureProblem is not null) return;
        IsPicking = false;
        var (x, y) = mask.PixelAt(ground.X, ground.Z);
        const int N = PixelSheet.Block;
        var rgb = SourcesOf(t, mask).Now(x / N + y / N * ((mask.Size + N - 1) / N));
        int i = (x % N + y % N * N) * 3;
        SetPictureColour(SatelliteSettings.Text(new(rgb[i], rgb[i + 1], rgb[i + 2])));
        GroundText = Tr("Paints ") + Picture.Colour;
    }

    /// <summary>The colour of the tiles at a place, 0 to 255, for display: read from what the graphics card has.</summary>
    public Vector3? PictureColourAt(Vector3 ground)
    {
        if (Terrain?.Satellite is not { } look || Mask is not { } mask || !PictureCanvas.Fits(look, mask.Tiles)) return null;
        var (x, y) = mask.PixelAt(ground.X, ground.Z);
        var l = mask.Tiles;
        int c = Math.Min(l.Count - 1, x / l.StepPx), r = Math.Min(l.Count - 1, y / l.StepPx);
        if (look.Data[c, r] is not { } mips) return null;
        int px = x - c * l.StepPx + l.OverlapPx / 2, py = y - r * l.StepPx + l.OverlapPx / 2, size = look.Format == BlockFormat.Bc1 ? 8 : 16;
        Span<byte> rgba = stackalloc byte[64];
        BlockColours.DecodeBlock(mips[0].AsSpan((px / 4 + py / 4 * (look.Width / 4)) * size, size), look.Format, rgba);
        int i = (px % 4 + py % 4 * 4) * 4;
        return new(rgba[i], rgba[i + 1], rgba[i + 2]);
    }

    /// <summary>Keeps the colour in use under a name, for every terrain.</summary>
    public async Task AskKeepColourAsync()
    {
        if (Dialogs is null) return;
        var colour = Picture.Colour;
        if (await Dialogs.AskTextAsync(Tr("Keep this colour"), Tr("Name"), colour) is not { } name || name.Trim().Length == 0) return;
        Picture.Own.RemoveAll(o => string.Equals(o.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        Picture.Own.Add(new(name.Trim(), colour));
        PaintEdited();
        SavePaint();
    }

    public void DropColour(KeptColour colour)
    {
        if (!Picture.Own.Remove(colour)) return;
        PaintEdited();
        SavePaint();
    }

    public static string PictureToolName(PictureTool tool) => tool switch
    {
        PictureTool.Colour => Tr("Paint a colour"), PictureTool.Copy => Tr("Copy from another spot"), PictureTool.Adjust => Tr("Lighten, darken, tint"),
        PictureTool.Soften => Tr("Soften edges"), PictureTool.Ground => Tr("From the ground"), _ => Tr("Restore"),
    };

    // ---- The ground as the game draws it ----

    private bool readQuietly; // nobody asked for the mask: the views only want the ground textures

    /// <summary>
    /// Reads what the scene needs to show the ground as in the game: the surfaces with their textures, and the game's own grain.
    /// What is not there is left out without a word; the views show the plain picture then.
    /// </summary>
    /// <returns>The grain with its mip levels, for the graphics card.</returns>
    internal async Task<(int Size, IReadOnlyList<byte[]> Mips)?> ReadGroundLookAsync()
    {
        if (Terrain is not { Satellite: not null } t) return null;
        // The mask of a terrain without one of its own shows less than its picture does.
        if (Mask is null && readingMask is null)
        {
            readQuietly = true;
            await (readingMask = ReadMaskAsync(t));
        }
        if (Terrain != t) return null;
        // One grey block: no grain.
        var none = (4, (IReadOnlyList<byte[]>)[[0x10, 0x84, 0x10, 0x84, 0, 0, 0, 0]]);
        return await Task.Run(() =>
        {
            const string file = @"a3\map_data\middle_mco.paa";
            try
            {
                if (t.Drive is not { } drive || !drive.Exists(file)) return none;
                var grain = PaaImage.Load(drive.Resolve(file));
                return grain.Format == PaaFormat.Dxt1 && grain.Width == grain.Height && grain.Mips.Count > 0 ? (grain.Width, [.. grain.Mips]) : none;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException) { return none; }
        });
    }
}
