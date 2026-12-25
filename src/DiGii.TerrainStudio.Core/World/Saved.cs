using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.World;

/// <summary>Objects kept under a name, by their ids. Those that were deleted since are left out when it is used.</summary>
public sealed record SavedSelection(string Name, IReadOnlyList<int> Ids)
{
    /// <summary>Where the objects stand in the terrain's list now, in its order.</summary>
    public List<int> Find(TerrainWorld world)
    {
        var ids = Ids.ToHashSet();
        var found = new List<int>();
        for (int k = 0; k < world.Objects.Count; k++)
            if (!world.Objects[k].Deleted && ids.Contains(world.Objects[k].Id)) found.Add(k);
        return found;
    }
}

/// <summary>Where the camera of the scene stood, kept under a name. The angles are in radians, as the camera has them.</summary>
public sealed record SavedView(string Name, float X, float Y, float Z, float Yaw, float Pitch);

/// <summary>Another list of saved selections or of saved views; null leaves that one as it is.</summary>
public sealed class ChangeSaved(string name, IReadOnlyList<SavedSelection>? selections = null, IReadOnlyList<SavedView>? views = null) : IEdit
{
    private IReadOnlyList<SavedSelection> selectionsBefore = [];
    private IReadOnlyList<SavedView> viewsBefore = [];

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world)
    {
        (selectionsBefore, viewsBefore) = (world.SavedSelections, world.SavedViews);
        if (selections is not null) world.SavedSelections = selections;
        if (views is not null) world.SavedViews = views;
        return ObjectChange.None;
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        (world.SavedSelections, world.SavedViews) = (selectionsBefore, viewsBefore);
        return ObjectChange.None;
    }
}
