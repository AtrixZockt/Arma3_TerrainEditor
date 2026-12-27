using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Project;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A smaller or larger terrain out of the open one.</summary>
public sealed partial class EditorSession
{
    public async Task AskCropAsync()
    {
        if (Dialogs is not { } d || IsLoading || IsBuilding || IsGroundWorking || Terrain is not { } t) return;
        FinishPending();
        CropRequest? request;
        using (var form = new CropViewModel(this))
        {
            await d.CropAsync(form);
            request = form.Result;
        }
        if (request is not null && Terrain == t) await CropAsync(request);
    }

    /// <summary>Makes the terrain, saves it as a project of its own and opens it. The open one is only read.</summary>
    public async Task<bool> CropAsync(CropRequest request)
    {
        if (IsLoading || IsGroundWorking || Terrain is not { } t) return false;
        await EnsureMaskAsync(); // without tiles there is no ground to take along, and it has said so
        if (Terrain != t) return false;
        if (BeforeReplacingTerrain is { } ask && !await ask()) return false;
        FinishPending();
        var (world, mask, colours, colour) = (t.World.Snapshot(), Mask?.Copy(), SatelliteColours, Paint.ColourSatellite);
        bool hasPicture = t.Satellite is not null || t.World.NewSatellite is not null;
        IsLoading = true;
        LoadingText = Tr("Making ") + request.Settings.Name;
        try
        {
            var progress = new Progress<string>(m => { if (IsLoading) LoadingText = m; });
            var notes = new List<string>();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var loaded = await Task.Run(() =>
            {
                var made = TerrainCropper.Make(world, mask, hasPicture, t.Drive, colours, colour, request.Settings, notes, progress);
                ((IProgress<string>)progress).Report(Tr("Saving ") + request.Settings.Name);
                ProjectFile.Save(request.ProjectFile, made, t.Drive?.Root);
                return TerrainLoader.OpenProject(request.ProjectFile, progress);
            });
            Report(loaded.Log);
            Info(Tr($"Made {request.Settings.Name} from {world.Name} in {clock.Elapsed.TotalSeconds:0.0} s, saved as {loaded.ProjectPath}"));
            foreach (var n in notes) Warn(n);
            LoadingText = Tr("Uploading to the graphics card");
            ProjectPath = loaded.ProjectPath;
            Terrain = loaded;
            await RememberAsync(loaded, loaded.ProjectPath!);
            return true;
        }
        catch (Exception e)
        {
            Error(Tr($"Could not make {request.Settings.Name}: {(e is AggregateException a ? a.InnerExceptions[0].Message : e.Message)}"));
            IsLoading = false;
            return false;
        }
    }
}
