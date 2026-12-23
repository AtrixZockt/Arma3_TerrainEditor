using System.Numerics;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Models;

/// <summary>Reads the wall plans of models from the project drive and keeps them, so only the first check of a session has to read files.</summary>
public sealed class WallPlanReader(ProjectDrive drive)
{
    private readonly ModelAssetReader reader = new(drive);
    private readonly Dictionary<string, WallPlan?> plans = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The plan of a model; null when its file cannot be read.</summary>
    public WallPlan? Read(ModelInfo model)
    {
        lock (plans)
        {
            if (plans.TryGetValue(model.Path, out var plan)) return plan;
            try { plan = WallPlan.Of(reader.LoadMesh(model.Path), model.Center ?? Vector3.Zero); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { plan = null; }
            return plans[model.Path] = plan;
        }
    }
}
