using System.Globalization;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Generating the layers: the satellite tiles, mask tiles and materials that carry the painted ground into the game.</summary>
public sealed partial class EditorSession
{
    /// <summary>The satellite tiles are others now: the views have to take them anew.</summary>
    public event Action? SatelliteChanged;

    /// <summary>The folder the terrain's tiles are in or belong in; null without a project drive or addon path.</summary>
    private string? OwnLayersFolder => Terrain is not { } t ? null : t.World.LayersFolder
        ?? (t.World.AddonPath is { Length: > 0 } addon && t.Drive is { } drive ? Path.Combine(drive.Root, addon, "data", "layers") : null);

    /// <summary>A ground nobody touched is as its tiles show it.</summary>
    private bool IsGroundAsItsTiles(LoadedTerrain t) =>
        t.World.Surfaces is not null && t.World.SavedMask is null && t.World.NewSatellite?.Sheet is null && (Mask is not { } m || m.FromTiles && !m.ColouredBlocks.Any() && !m.Surfaces.Any(s => s.Own));

    /// <summary>
    /// Before a WRP is written: when the ground is not what the terrain's tiles show, offers to write those that differ.
    /// False when the export was cancelled or the tiles could not be written.
    /// </summary>
    private async Task<bool> AskLayersAsync()
    {
        if (Terrain is not { } t || Dialogs is not { } d) return true;
        if (IsGroundAsItsTiles(t)) return true;
        if (OwnLayersFolder is not { } folder || t.Drive is null || t.World.AddonPath is null)
        {
            Warn(Tr("The layers of the ground were not generated: the terrain needs the project drive and an addon path for that."));
            return true;
        }
        if (await PlanLayersAsync(folder, everything: false) is not { } plan) return await d.ChooseAsync(Tr("Export WRP"), Tr("The ground could not be compared with the terrain's tiles; the console says why. Export the WRP without them?"), Tr("Export the WRP"), Tr("Don't export")) == true;
        if (plan.Nothing)
        {
            // The tiles are up to date, though the WRP may still name others.
            t.World.Surfaces = plan.Grid;
            return true;
        }
        var text = (t.World.Surfaces is null || plan.MakesSatellite ? Tr("The ground of this terrain has no tiles yet, and without them it has no texture in the game.") : plan.NewPicture is not null ? Tr("The terrain has a new satellite picture, which its tiles do not hold yet.") : Tr("The ground was changed since its tiles were generated."))
            + Tr($"\n\nWrite {Files(plan)} into {folder}?")
            + (plan.MakesSatellite ? Tr("\n\nThe terrain has no satellite picture yet. One is made from the colours of the surfaces.") : "")
            + (Directory.Exists(folder) && !plan.MakesSatellite ? Tr("\n\nFiles that are replaced are copied first.") : "");
        return await d.ChooseAsync(Tr("Export WRP"), text, Tr("Write tiles and WRP"), Tr("Only the WRP")) switch
        {
            true => await WriteLayersAsync(t, plan),
            false => OnlyWrp(),
            _ => false,
        };

        bool OnlyWrp()
        {
            Warn(Tr("The ground in the game will be as its tiles still show it: they were not written."));
            return true;
        }
    }

    private bool IsOwnFolder(string folder) => OwnLayersFolder is { } own && string.Equals(Path.GetFullPath(own).TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string Files(LayerPlan p) => Tr($"{p.Changed:N0} tile{(p.Changed == 1 ? "" : "s")} and {p.MaterialFiles:N0} material{(p.MaterialFiles == 1 ? "" : "s")}");

    /// <summary>Generates all layers into a folder: another one to look at or to copy, or the terrain's own.</summary>
    public async Task AskGenerateLayersAsync()
    {
        if (Terrain is not { } t || Dialogs is not { } d) return;
        if (await d.OpenFolderAsync(Tr("Generate layers into")) is not { } folder) return;
        if (IsOwnFolder(folder) && !await d.ConfirmAsync(Tr("Generate layers"), Tr($"This is the terrain's own folder. Write all its tiles anew? The files there are copied first.\n\nExport the WRP afterwards: the two belong together."), Tr("Write all tiles"))) return;
        if (await PlanLayersAsync(folder, everything: true) is { } plan && Terrain == t) await WriteLayersAsync(t, plan);
    }

    /// <summary>Compares the ground with the tiles in a folder; null when that failed, with the reason in the console.</summary>
    internal async Task<LayerPlan?> PlanLayersAsync(string folder, bool everything)
    {
        if (IsLoading || IsGroundWorking || !await EnsureMaskAsync() || Terrain is not { Drive: { } drive } t || Mask is not { } mask) return null;
        FinishPending();
        var (copy, world) = (mask.Copy(), t.World.Snapshot());
        var options = new LayerOptions { ColourSatellite = Paint.ColourSatellite, Colours = SatelliteColours, BackupFolder = BackupFolder, KeepBackups = Settings.BackupsKept, Everything = everything };
        IsLoading = true;
        LoadingText = Tr("Comparing the ground with its tiles");
        try
        {
            var progress = new Progress<string>(m => LoadingText = m);
            return await Task.Run(() => LayerWriter.Plan(world, copy, drive, folder, options, progress));
        }
        catch (Exception e)
        {
            Error(Tr("Could not compare the ground with its tiles: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
            return null;
        }
        finally { IsLoading = false; }
    }

    internal async Task<bool> WriteLayersAsync(LoadedTerrain t, LayerPlan plan)
    {
        IsLoading = true;
        LoadingText = Tr("Writing tiles");
        try
        {
            var progress = new Progress<string>(m => LoadingText = m);
            var known = t.Satellite;
            bool own = IsOwnFolder(plan.Folder);
            // Undo goes back to the picture the tiles hold now, which this writes over.
            var steps = own && plan.NewPicture is not null ? SatelliteSteps() : [];
            var (colours, picture, kept) = (SatelliteColours, plan.NewPicture, (PixelSheet?)null);
            var (report, satellite, tiles) = await Task.Run(() =>
            {
                if (steps.Count > 0) kept = SatelliteMaker.OnDisk(plan.WrittenFrom, plan.Shown, t.Drive, colours, picture!.Blocks, progress);
                var r = LayerWriter.Write(plan, progress);
                if (!own) return (r, known, null);
                if (known is not null && t.World.Satellite is not null) return (r, SatelliteTextureLoader.Refresh(known, plan.SatelliteWritten, t.Drive!), null);
                var set = SatelliteTileScanner.Scan(plan.Folder);
                return (r, set is null ? null : SatelliteTextureLoader.Load(set, t.Drive!).Textures, set);
            });
            foreach (var n in report.Notes) Warn(Tr("Layers: ") + n);
            Info(Tr($"Generated {report.MaskTiles:N0} mask tiles, {report.SatelliteTiles:N0} satellite tiles and {report.Materials:N0} materials in {plan.Folder} ({report.Time.TotalSeconds:0.0} s)"));
            if (report.Backup is not null) Info(Tr("The tiles that were there before are kept in ") + report.Backup);
            if (Terrain != t || !own) return Terrain == t;

            // From here on these are the tiles of the open terrain.
            t.World.LayersFolder = plan.Folder;
            t.World.Surfaces = plan.Grid;
            if (tiles is not null) t.World.Satellite = tiles;
            if (Mask is { } mask)
            {
                plan.Written(report);
                mask.ShowAs(plan.Shown);
                mask.FromTiles = false; // the tiles hold what was painted too; what was imported is kept in the project now
            }
            SatelliteWritten(t, satellite, kept, steps);
            SatelliteChanged?.Invoke();
            SurfacesLoaded?.Invoke();
            SurfacesChanged?.Invoke();
            ViewChanged?.Invoke();
            History?.MarkChanged();
            RaiseHistoryState();
            return true;
        }
        catch (Exception e)
        {
            Error(Tr("Could not generate the layers: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
            return false;
        }
        finally { IsLoading = false; }
    }
}
