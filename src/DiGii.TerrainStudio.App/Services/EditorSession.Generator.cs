using System.Globalization;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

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
        LoadingText = Tr("Generating the terrain");
        try
        {
            var h = t.World.Heights;
            var progress = new Progress<string>(m => { if (IsLoading) LoadingText = m; });
            var made = await Task.Run(() => TerrainGenerator.Make(what.Settings, h.SamplesX, h.CellSize, progress: progress));
            if (Terrain != t) return false;
            SetBaseHeights(Tr("Generate terrain"), made.Heights.Heights.ToArray(), SourceOf(what));
            Info(Tr($"Generated the heights: {what.Text}{(HeightLayers.Count > 0 ? Tr("; the height layers stay on top") : "")}."));
            TellAirfield(what.Settings, made.Airfield);
            return true;
        }
        catch (Exception e)
        {
            Error(Tr("Could not generate the terrain: ") + (e is AggregateException a ? a.InnerExceptions[0].Message : e.Message));
            return false;
        }
        finally { IsLoading = false; }
    }

    internal static string SourceOf(GeneratorResult what) => Tr($"generated ({what.Text})");

    /// <summary>An airfield on the ground the generator made level.</summary>
    internal static Airfield RunwayOn(TerrainWorld world, AirfieldSite site)
    {
        float length = MathF.Round(site.Length / 10) * 10, width = length < 1000 ? 30 : 40;
        var (sin, cos) = Math.SinCos(site.Heading % 180 * Math.PI / 180);
        var half = new System.Numerics.Vector2((float)sin, (float)cos) * (length / 2);
        var middle = new System.Numerics.Vector2(site.X, site.Z);
        var made = new Airfield { Id = 1, Name = Tr("Airfield"), Width = width, EvenSlope = false, Touch = MathF.Min(90, MathF.Round(length / 8)) }.Between(middle - half, middle + half);
        return AirfieldCheck.Suggest(world, new ObjectIndex(world), made);
    }

    private void TellAirfield(GeneratorSettings s, AirfieldSite? site)
    {
        if (!s.Airfield) return;
        if (site is null) Warn(Tr("No place on this terrain was large enough for level ground for an airfield."));
        else Info(Tr($"Level ground for a runway: around {site.X:0}, {site.Z:0}, {GeneratorViewModel.RunwayOf(site)}, {site.Width:0} m wide."));
    }
}
