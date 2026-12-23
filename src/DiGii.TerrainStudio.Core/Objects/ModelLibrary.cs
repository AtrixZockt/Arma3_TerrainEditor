using System.Numerics;

namespace DiGii.TerrainStudio.Objects;

public enum ObjectCategory
{
    Other,
    Tree,
    Bush,
    Rock,
    Building,
    Wall,
    Road,
    Infrastructure,
    Military,
}

/// <summary>A model used by the terrain, with what the editor knows about its size.</summary>
public sealed class ModelInfo
{
    public ModelInfo(string path)
    {
        Path = path;
        Category = ModelLibrary.Classify(path);
    }

    /// <summary>Game path, e.g. <c>a3\plants_f\tree\t_pinuss2s_f.p3d</c>.</summary>
    public string Path { get; }

    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);

    public ObjectCategory Category { get; set; }

    /// <summary>Bounding box in model space; null until the model file was read.</summary>
    public Vector3? BoundsMin { get; set; }
    public Vector3? BoundsMax { get; set; }

    /// <summary>
    /// Where the model's own zero point was before binarizing moved the origin to the middle of the box: the
    /// zero point lies at minus this in the model's axes. Zero for unbinarized (MLOD) models, null until read.
    /// Terrain Builder's height above ground is the height of that zero point.
    /// </summary>
    public Vector3? Center { get; set; }

    /// <summary>Why the model's size is unknown (file missing, unreadable), if it is.</summary>
    public string? Problem { get; set; }

    public bool HasBounds => BoundsMin.HasValue && BoundsMax.HasValue;
}

/// <summary>The models a terrain uses, indexed as the WRP indexes them.</summary>
public sealed class ModelLibrary
{
    private readonly List<ModelInfo> models = new();
    private readonly Dictionary<string, int> byPath = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ModelInfo> Models => models;

    public int Count => models.Count;

    public ModelInfo this[int index] => models[index];

    /// <summary>Index of a model, adding it if new. Paths compare case-insensitively, as the game does.</summary>
    public int GetOrAdd(string path)
    {
        path = Normalize(path);
        if (byPath.TryGetValue(path, out int index))
            return index;
        index = models.Count;
        models.Add(new ModelInfo(path));
        byPath.Add(path, index);
        return index;
    }

    /// <summary>Takes over the models of another library with their numbers; for an empty one.</summary>
    internal void AddRange(ModelLibrary other)
    {
        foreach (var m in other.models)
        {
            byPath.Add(m.Path, models.Count);
            models.Add(m);
        }
    }

    /// <summary>The index of a model looked at elsewhere; when it is new here it comes with its size.</summary>
    public int Adopt(ModelInfo model)
    {
        if (TryGetIndex(model.Path, out int k)) return k;
        k = GetOrAdd(model.Path);
        (models[k].BoundsMin, models[k].BoundsMax, models[k].Center) = (model.BoundsMin, model.BoundsMax, model.Center);
        return k;
    }

    public bool TryGetIndex(string path, out int index) => byPath.TryGetValue(Normalize(path), out index);

    public static string Normalize(string path) => path.Replace('/', '\\').TrimStart('\\');

    /// <summary>A first guess at what a model is, from its path. Good enough for colouring and filters.</summary>
    public static ObjectCategory Classify(string path)
    {
        var p = path.ToLowerInvariant();
        if (p.Contains("\\tree\\") || p.Contains("\\trees\\") || Path.GetFileName(p).StartsWith("t_")) return ObjectCategory.Tree;
        if (p.Contains("\\bush\\") || p.Contains("\\shrub") || Path.GetFileName(p).StartsWith("b_")) return ObjectCategory.Bush;
        bool built = p.Contains("\\structures") || p.Contains("\\household"); // stone houses (\stone_big\i_stone_housebig) are no rocks
        if (p.Contains("\\rocks") || !built && (p.Contains("\\stone") || p.Contains("_stone_") || p.Contains("\\rock"))) return ObjectCategory.Rock;
        if (p.Contains("\\walls") || p.Contains("\\wall_") || p.Contains("\\fences") || p.Contains("fence")) return ObjectCategory.Wall;
        if (p.Contains("\\roads") || p.Contains("\\runway") || p.Contains("\\bridge")) return ObjectCategory.Road;
        if (p.Contains("\\mil\\") || p.Contains("\\military") || p.Contains("hbarrier") || p.Contains("bagfence")) return ObjectCategory.Military;
        if (p.Contains("\\ind\\") || p.Contains("\\infrastructure") || p.Contains("powerline") || p.Contains("\\lamps")) return ObjectCategory.Infrastructure;
        if (p.Contains("\\structures") || p.Contains("\\house") || p.Contains("\\civ\\") || p.Contains("\\households")) return ObjectCategory.Building;
        if (p.Contains("\\plants") || p.Contains("\\vegetation")) return ObjectCategory.Bush;
        return ObjectCategory.Other;
    }
}
