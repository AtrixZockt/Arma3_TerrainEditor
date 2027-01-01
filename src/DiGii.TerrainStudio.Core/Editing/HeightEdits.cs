using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// The height layers changed: a stroke, a layer added, hidden, moved or deleted. Another list of layers, and the
/// objects that went up or down with the ground. The layers in both lists stay as they are.
/// </summary>
public sealed class ChangeHeights : IEdit
{
    private readonly IReadOnlyList<HeightLayer> before, after;
    private readonly GridArea area;
    private readonly int[] objects;
    private readonly float[] from, to;
    private readonly float[]? groundBefore, groundAfter;
    private string? sourceBefore, sourceAfter;

    /// <param name="area">The samples whose height may differ.</param>
    /// <param name="objects">Objects that move with the ground: up or down from <paramref name="from"/> to <paramref name="to"/>.</param>
    public ChangeHeights(string name, IReadOnlyList<HeightLayer> before, IReadOnlyList<HeightLayer> after, GridArea area, int[]? objects = null, float[]? from = null, float[]? to = null)
    {
        (Name, this.before, this.after, this.area, this.objects, this.from, this.to) = (name, before, after, area, objects ?? [], from ?? [], to ?? []);
    }

    private ChangeHeights(string name, IReadOnlyList<HeightLayer> before, IReadOnlyList<HeightLayer> after, GridArea area, int[] objects, float[] from, float[] to, float[] groundBefore, float[] groundAfter)
        : this(name, before, after, area, objects, from, to)
    {
        (this.groundBefore, this.groundAfter) = (groundBefore, groundAfter);
    }

    /// <summary>
    /// The step from the layers as they are to others, or to other heights below them. Nothing is changed yet.
    /// </summary>
    /// <param name="area">The samples whose height may differ.</param>
    /// <param name="ground">New imported heights; null leaves them.</param>
    /// <param name="source">The name of the file they come from.</param>
    /// <param name="objectsFollow">Objects keep their height over the ground; else they stay where they are.</param>
    /// <param name="stays">Objects that stay where they are all the same.</param>
    public static ChangeHeights To(TerrainWorld world, string name, IReadOnlyList<HeightLayer> after, GridArea area, float[]? ground = null, bool objectsFollow = true, string? source = null, Func<int, bool>? stays = null)
    {
        var before = world.HeightLayers.ToArray();
        var below = world.BaseHeights ??= world.Heights.Heights.ToArray();
        var (what, from, to) = (new List<int>(), new List<float>(), new List<float>());
        if (objectsFollow && !area.IsEmpty)
        {
            var h = world.Heights;
            var made = Composed(world, after, ground ?? below, area);
            int width = area.X1 - area.X0 + 1;
            float At(int i, int j)
            {
                (i, j) = (Math.Clamp(i, 0, h.SamplesX - 1), Math.Clamp(j, 0, h.SamplesZ - 1));
                return i >= area.X0 && i <= area.X1 && j >= area.Z0 && j <= area.Z1 ? made[i - area.X0 + (j - area.Z0) * width] : h[i, j];
            }
            for (int k = 0; k < world.Objects.Count; k++)
            {
                var o = world.Objects[k];
                if (o.Deleted) continue;
                var zero = Placement.ZeroPoint(o.Transform, world.Models[o.ModelIndex].Center ?? System.Numerics.Vector3.Zero);
                double fx = zero.X / h.CellSize, fz = zero.Z / h.CellSize;
                int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
                if (i + 1 < area.X0 || i > area.X1 || j + 1 < area.Z0 || j > area.Z1) continue;
                float by = HeightField.InCell(fx - i, fz - j, At(i, j), At(i + 1, j), At(i, j + 1), At(i + 1, j + 1)) - h.SurfaceHeight(zero.X, zero.Z);
                if (by == 0 || stays?.Invoke(k) == true) continue;
                what.Add(k); from.Add(o.Transform.M42); to.Add(o.Transform.M42 + by);
            }
        }
        return new ChangeHeights(name, before, after, area, what.ToArray(), from.ToArray(), to.ToArray(), below, ground ?? below)
        {
            sourceBefore = world.HeightSource, sourceAfter = ground is null ? world.HeightSource : source,
        };
    }

    private static float[] Composed(TerrainWorld world, IReadOnlyList<HeightLayer> layers, float[] ground, GridArea area)
    {
        var values = new float[(area.X1 - area.X0 + 1) * (area.Z1 - area.Z0 + 1)];
        HeightLayers.Read(world.Heights, ground, layers, layers.Count - 1, area, values);
        return values;
    }

    public string Name { get; }

    /// <summary>How many objects go up or down with the ground.</summary>
    public int ObjectCount => objects.Length;

    public ObjectChange Apply(TerrainWorld world) => Set(world, after, to, groundAfter, sourceAfter);

    public ObjectChange Revert(TerrainWorld world) => Set(world, before, from, groundBefore, sourceBefore);

    /// <summary>What to refresh when the edit is in the world already (a stroke).</summary>
    public ObjectChange Change => new(objects, Ground: area);

    private ObjectChange Set(TerrainWorld world, IReadOnlyList<HeightLayer> layers, float[] heights, float[]? ground, string? source)
    {
        if (ground is not null) world.HeightSource = source;
        world.BaseHeights = ground ?? world.BaseHeights ?? world.Heights.Heights.ToArray();
        world.HeightLayers.Clear();
        world.HeightLayers.AddRange(layers);
        HeightLayers.Compose(world, area);
        if (!area.IsEmpty) world.Heights.RecomputeRange();
        for (int i = 0; i < objects.Length; i++)
        {
            var o = world.Objects[objects[i]];
            var t = o.Transform;
            t.M42 = heights[i];
            o.Transform = t;
            world.Objects[objects[i]] = o;
        }
        return Change;
    }
}
