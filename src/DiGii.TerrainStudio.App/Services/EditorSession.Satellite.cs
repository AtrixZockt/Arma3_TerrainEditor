using System.Globalization;
using System.Numerics;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The satellite picture: importing one, making one from the ground, and saving it as a file.</summary>
public sealed partial class EditorSession
{
    private string? satelliteFile; // the file chosen last on this terrain

    /// <summary>Asks for a new satellite picture and puts it on the terrain.</summary>
    public async Task AskSatelliteAsync(bool fromGround = false)
    {
        if (Dialogs is not { } d || IsGroundWorking || !await EnsureMaskAsync() || Terrain is not { } t) return;
        FinishPending();
        SatelliteSource? result;
        using (var form = new SatelliteViewModel(this, satelliteFile))
        {
            if (fromGround) form.FromGround = true;
            await d.SatelliteAsync(form);
            result = form.Result;
            satelliteFile = form.FilePath ?? satelliteFile;
        }
        Settings.Save();
        PaintChanged?.Invoke();
        if (result is not null && Terrain == t) await UseSatelliteAsync(result);
    }

    /// <summary>Makes the satellite picture and puts it on the terrain, as one step. The tiles stay until they are written.</summary>
    public async Task<bool> UseSatelliteAsync(SatelliteSource source)
    {
        if (IsLoading || IsGroundWorking || !await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask || History is null) return false;
        FinishPending();
        var (world, copy, colours, known, version) = (t.World.Snapshot(), mask.Copy(), SatelliteColours, t.Satellite, paintVersion);
        var name = source is FileSource f ? Tr("Import satellite picture") : Tr("Make satellite picture");
        IsLoading = true;
        LoadingText = Tr("Making the satellite picture");
        try
        {
            var progress = new Progress<string>(m => { if (IsLoading) LoadingText = m; });
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var before = t.World.NewSatellite ?? new NewSatellite(null, mask.Tiles, mask.Resolution, t.Satellite) { Colours = measuredColours };
            var (after, shown) = await Task.Run<(NewSatellite?, Dictionary<int, byte[]?>)>(() =>
            {
                var sheet = SatelliteMaker.Make(world, copy, t.Drive, source, colours, progress);
                if (sheet.Blocks.Count == 0) return (null, new());
                var fresh = sheet.Blocks.ToHashSet();
                if (world.NewSatellite?.Sheet is { } old) sheet = sheet.Over(old);
                var made = new NewSatellite(sheet, copy.Tiles, copy.Resolution, null);
                // Painting that the new picture covers is gone with what was under it; the rest can still be taken back.
                if (world.NewSatellite is { Under: { } under } was && under.Without(fresh) is { Blocks.Count: > 0 } left)
                    (made.Under, made.Painted) = (left, was.Painted.Where(p => !fresh.Contains(p.Key)).ToDictionary());
                made.Textures = SatelliteMaker.Textures(world, made, copy, t.Drive, known, colours, progress);
                var shows = copy.ShowingPainted(SatelliteMaker.Takes(source, world, copy));
                copy.SetShown(shows);
                made.Colours = SurfaceMaskFiles.Colours(BlockColours.InSatellite(copy, made.Textures, world.Heights), copy, SurfaceTextures);
                return (made, shows);
            });
            if (Terrain != t) return false;
            if (after is null) { Warn(Tr("The picture lies beside the terrain; nothing was changed.")); return false; }
            if (version != paintVersion || Mask != mask) { Warn(Tr("The ground was changed while the satellite picture was made. Make it again.")); return false; }
            History.Do(new ChangeSatellite(name, before, after, mask, shown));
            Info(Tr($"{(source is FileSource of ? Tr($"The satellite picture was taken from {of.File.Name}") : Tr("The satellite picture was made from the ground"))} ({clock.Elapsed.TotalSeconds:0.0} s). It goes into the terrain's tiles when you pack or export."));
            return true;
        }
        catch (Exception e)
        {
            Error(Tr("Could not make the satellite picture: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
            return false;
        }
        finally { IsLoading = false; }
    }

    /// <summary>After such a step, its undo or redo: the views take the other picture.</summary>
    private void SatelliteChangedBy(ObjectChange change)
    {
        if (!change.Satellite || Terrain is not { World.NewSatellite: { } now } t) return;
        paintVersion++;
        ForgetPicture();
        t.Satellite = now.Textures;
        if (now.Colours is { } colours) SatelliteColours = measuredColours = colours;
        SatelliteChanged?.Invoke();
        SurfacesLoaded?.Invoke(); // the colours of the surfaces, and where paint has to be shown over the picture
        PaintChanged?.Invoke();
    }

    /// <summary>The satellite pictures the undo list can go to, besides the one in use.</summary>
    private List<NewSatellite> SatelliteSteps() => History is null || Terrain is not { } t ? [] :
        [.. History.Edits.OfType<ChangeSatellite>().SelectMany(e => new[] { e.Before, e.After }).Distinct().Where(s => s != t.World.NewSatellite)];

    /// <summary>The tiles hold the picture in use now. The others lack, besides what they had, what the tiles held before.</summary>
    private void SatelliteWritten(LoadedTerrain t, SatelliteTextures? tiles, PixelSheet? before, IReadOnlyList<NewSatellite> steps)
    {
        ForgetPicture();
        foreach (var s in SatelliteSteps()) s.Written++;
        t.Satellite = tiles;
        if (before is not null)
            foreach (var s in steps) s.Sheet = s.Sheet is { } own ? own.Over(before) : before;
        if (t.World.NewSatellite is not { } now) return;
        now.Written++;
        now.Sheet = null;
        now.Textures = tiles;
    }

    public async Task AskExportSatelliteAsync()
    {
        if (Terrain is not { } t || Dialogs is null) return;
        if (t.Satellite is null) { Warn(Tr("This terrain has no satellite picture yet. Terrain › Satellite picture › Import or make… makes one.")); return; }
        var folder = Path.GetDirectoryName(ProjectPath ?? DefaultProjectFile(t.World.Name))!;
        var path = await Dialogs.SaveFileAsync(Tr("Export satellite picture"), Path.Combine(folder, $"{t.World.Name.ToLowerInvariant()}_satellite.png"), Tr("PNG picture"), "*.png");
        if (path is not null) await ExportSatelliteAsync(path);
    }

    /// <summary>Saves the satellite picture as it is now in one piece.</summary>
    public async Task<bool> ExportSatelliteAsync(string path)
    {
        if (IsLoading || !await EnsureMaskAsync() || Terrain is not { } t || Mask is not { } mask) return false;
        FinishPending();
        var (world, copy, colours, paint) = (t.World.Snapshot(), mask.Copy(), SatelliteColours, Paint.ColourSatellite);
        IsLoading = true;
        LoadingText = Tr("Writing the satellite picture");
        try
        {
            var progress = new Progress<string>(m => { if (IsLoading) LoadingText = m; });
            await Task.Run(() => SatelliteMaker.Export(path, world, copy, t.Drive, colours, paint, progress));
            Info(Tr($"Exported the satellite picture to {path}: {copy.Size:N0} × {copy.Size:N0} pixels. Import it again with Terrain › Satellite picture › Import or make…"));
            return true;
        }
        catch (Exception e)
        {
            Error(Tr("Could not export the satellite picture: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
            return false;
        }
        finally { IsLoading = false; }
    }
}
