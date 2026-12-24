using System.Globalization;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Generated heights for the open terrain.</summary>
public sealed partial class EditorSession
{
    public async Task AskGenerateHeightsAsync()
    {
        if (Dialogs is not { } d || IsLoading || Terrain is not { } t) return;
        FinishPending();
        var h = t.World.Heights;
        GeneratorResult? result;
        using (var form = new GeneratorViewModel(this, t.World.Mapframe with { GridSize = h.SamplesX, CellSize = (double)(decimal)h.CellSize }, fixedSize: true))
        {
            await d.GenerateAsync(form);
            result = form.Result;
        }
        if (result is not null && Terrain == t) await GenerateHeightsAsync(result);
    }

    /// <summary>Generates heights and puts them below the layers, as one step.</summary>
    public async Task<bool> GenerateHeightsAsync(GeneratorResult what)
    {
        if (IsLoading || Terrain is not { } t || History is null) return false;
        FinishPending();
        IsLoading = true;
        LoadingText = "Generating the terrain";
        try
        {
            var h = t.World.Heights;
            var progress = new Progress<string>(m => { if (IsLoading) LoadingText = m; });
            var made = await Task.Run(() => TerrainGenerator.Make(what.Settings, h.SamplesX, h.CellSize, progress: progress));
            if (Terrain != t) return false;
            SetHeightLayers("Generate terrain", t.World.HeightLayers.ToArray(), GridArea.Whole(h), made.Heights.Heights.ToArray(), SourceOf(what));
            Info($"Generated the heights: {what.Text}{(t.World.HeightLayers.Count > 0 ? "; the height layers stay on top" : "")}.");
            TellAirfield(what.Settings, made.Airfield);
            return true;
        }
        catch (Exception e)
        {
            Error("Could not generate the terrain: " + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
            return false;
        }
        finally { IsLoading = false; }
    }

    internal static string SourceOf(GeneratorResult what) => $"generated ({what.Text})";

    private void TellAirfield(GeneratorSettings s, AirfieldSite? site)
    {
        if (!s.Airfield) return;
        if (site is null) Warn("No place on this terrain was large enough for level ground for an airfield.");
        else Info(string.Create(CultureInfo.InvariantCulture, $"Level ground for a runway: around {site.X:0}, {site.Z:0}, {GeneratorViewModel.RunwayOf(site)}, {site.Width:0} m wide."));
    }
}
