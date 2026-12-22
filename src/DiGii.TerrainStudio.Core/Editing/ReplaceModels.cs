using System.Numerics;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>Gives objects another model where they stand. They keep their id, their layer and their place in the list.</summary>
public sealed class ReplaceModels : IEdit
{
    private readonly int[] indices, models;
    private readonly Matrix4x4[] transforms;
    private int[] modelsBefore = [];
    private Matrix4x4[] before = [];
    private int[] zones = [];

    /// <param name="models">The new model of each object, by its number in the terrain's list.</param>
    /// <param name="transforms">Where each stands with it (<see cref="Placement.WithModel"/>).</param>
    public ReplaceModels(string name, int[] indices, int[] models, Matrix4x4[] transforms)
    {
        if (indices.Length != models.Length || indices.Length != transforms.Length) throw new ArgumentException("one model and transform per object");
        Name = name;
        this.indices = indices;
        this.models = models;
        this.transforms = transforms;
    }

    public string Name { get; }

    public ObjectChange Apply(TerrainWorld world)
    {
        modelsBefore = indices.Select(k => world.Objects[k].ModelIndex).ToArray();
        before = indices.Select(k => world.Objects[k].Transform).ToArray();
        zones = ObjectZones.Leave(world, indices);
        return Set(world, models, transforms, null);
    }

    public ObjectChange Revert(TerrainWorld world) => Set(world, modelsBefore, before, zones);

    private ObjectChange Set(TerrainWorld world, int[] models, Matrix4x4[] transforms, int[]? zones)
    {
        for (int i = 0; i < indices.Length; i++)
        {
            var o = world.Objects[indices[i]];
            o.ModelIndex = models[i];
            o.Transform = transforms[i];
            if (zones is not null) o.Zone = zones[i];
            world.Objects[indices[i]] = o;
        }
        return new ObjectChange(indices, Structure: true, Zones: this.zones.Any(z => z != 0));
    }
}
