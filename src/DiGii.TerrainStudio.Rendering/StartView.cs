using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>Where the camera looks first: somewhere with things to see, not 10 km above the map.</summary>
public static class StartView
{
    /// <summary>Looking north-north-east, a little down, from about 480 m away: houses and trees are readable.</summary>
    public const float HeadingDegrees = 30f, PitchDegrees = -32f, Distance = 480f;

    /// <summary>Points the camera at the busiest place of the terrain, or shows all of it when nothing is built yet.</summary>
    /// <returns>The place looked at, or null for the whole-terrain view.</returns>
    public static Vector3? Apply(Camera camera, TerrainWorld world)
    {
        var place = BusiestPlace(world);
        if (place is { } p)
            camera.LookAt(p, HeadingDegrees * MathF.PI / 180f, PitchDegrees * MathF.PI / 180f, Distance);
        else
            WholeTerrain(camera, world);
        return place;
    }

    /// <summary>The whole terrain from the south-south-west, 45 degrees down.</summary>
    public static void WholeTerrain(Camera camera, TerrainWorld world)
    {
        float size = world.SizeMeters;
        var centre = new Vector3(size / 2, world.Heights.Sample(size / 2, size / 2), size / 2);
        camera.LookAt(centre, 20f * MathF.PI / 180f, -45f * MathF.PI / 180f, size * 0.95f);
    }

    /// <summary>
    /// The middle of the 256 m square with the most buildings, walls and other built objects;
    /// null when there are none.
    /// </summary>
    public static Vector3? BusiestPlace(TerrainWorld world)
    {
        const float cell = 256f;
        float size = world.SizeMeters;
        int n = Math.Max(1, (int)MathF.Ceiling(size / cell));
        var counts = new int[n * n];
        foreach (var o in world.Objects)
        {
            var c = world.Models[o.ModelIndex].Category;
            if (c is not (ObjectCategory.Building or ObjectCategory.Military or ObjectCategory.Infrastructure or ObjectCategory.Wall))
                continue;
            int i = (int)(o.Transform.M41 / cell), j = (int)(o.Transform.M43 / cell);
            if (i >= 0 && j >= 0 && i < n && j < n) counts[i + j * n]++;
        }
        int best = 0;
        for (int k = 1; k < counts.Length; k++)
            if (counts[k] > counts[best]) best = k;
        if (counts[best] == 0) return null;
        float x = (best % n + 0.5f) * cell, z = (best / n + 0.5f) * cell;
        return new Vector3(x, world.Heights.Sample(x, z), z);
    }
}
