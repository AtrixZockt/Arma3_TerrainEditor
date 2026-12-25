using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.Objects;

/// <summary>Where an object is meant to stand in regard to the roads.</summary>
public enum RoadRule { Any, Near, Away }

/// <summary>What put an object where it is.</summary>
public enum PlacedBy { Any, Hand, Tool }

/// <summary>What to look for among the objects of a terrain. Everything asked for has to be true; what is left as it is asks for nothing.</summary>
public sealed record ObjectQuery
{
    /// <summary>Words of the model's name or path, all of them; * stands for anything.</summary>
    public string Model { get; init; } = "";
    public ObjectCategory? Kind { get; init; }
    /// <summary>The layer by its name; null for every one.</summary>
    public string? Layer { get; init; }
    public PlacedBy By { get; init; }

    /// <summary>The ground surface it stands on, by its name.</summary>
    public string? Surface { get; init; }
    /// <summary>The zone it stands in, by its name; null for anywhere. Of several with one name any will do.</summary>
    public string? Zone { get; init; }
    public RoadRule Road { get; init; }
    /// <summary>Metres from the edge of a road.</summary>
    public float RoadDistance { get; init; } = 5;
    public float SlopeMin { get; init; }
    public float SlopeMax { get; init; } = 90;

    /// <summary>Metres of its zero point over the ground, as the Inspector shows them.</summary>
    public float? AboveMin { get; init; }
    public float? AboveMax { get; init; }
    /// <summary>Metres of the ground over the sea.</summary>
    public float? GroundMin { get; init; }
    public float? GroundMax { get; init; }
    public float? ScaleMin { get; init; }
    public float? ScaleMax { get; init; }

    [JsonIgnore] public bool AsksNothing => this == new ObjectQuery { RoadDistance = RoadDistance };

    /// <summary>Whether a model's path has all the words.</summary>
    public static bool Matches(string path, string words)
    {
        foreach (var word in words.Replace('/', '\\').Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = 0;
            foreach (var part in word.Split('*', StringSplitOptions.RemoveEmptyEntries))
            {
                at = path.IndexOf(part, at, StringComparison.OrdinalIgnoreCase);
                if (at < 0) return false;
                at += part.Length;
            }
        }
        return true;
    }

    /// <summary>The objects it is true for, in their order. Those of hidden layers count only when <paramref name="hidden"/> says so.</summary>
    public List<int> Find(TerrainWorld world, bool hidden = false, CancellationToken stop = default)
    {
        var models = world.Models.Models.Select(m => (Kind is null || m.Category == Kind) && Matches(m.Path, Model)).ToArray();
        var layers = world.Layers.Select(l => (hidden || l.Visible) && (Layer is null || string.Equals(l.Name, Layer, StringComparison.OrdinalIgnoreCase))).ToArray();
        int surface = -1;
        if (Surface is not null && (world.Mask is not { } known || (surface = known.Surfaces.FindIndex(s => string.Equals(s.Name, Surface, StringComparison.OrdinalIgnoreCase))) < 0)) return [];
        Outline[]? zones = null;
        if (Zone is not null)
        {
            zones = world.Zones.Where(z => z.Points.Length > 2 && string.Equals(z.Name, Zone, StringComparison.OrdinalIgnoreCase)).Select(z => new Outline(z.Points)).ToArray();
            if (zones.Length == 0) return [];
        }

        bool Fits(in WorldObject o)
        {
            if (o.Deleted || !models[o.ModelIndex] || !((uint)o.Layer < (uint)layers.Length ? layers[o.Layer] : Layer is null)) return false;
            if (By != PlacedBy.Any && o.Zone != 0 != (By == PlacedBy.Tool)) return false;
            if (ScaleMin is not null || ScaleMax is not null)
            {
                float scale = new Vector3(o.Transform.M11, o.Transform.M12, o.Transform.M13).Length();
                if (scale < ScaleMin - 0.0005f || scale > ScaleMax + 0.0005f) return false;
            }
            var center = world.Models[o.ModelIndex].Center ?? Vector3.Zero;
            var p = Placement.ZeroPoint(o.Transform, center);
            if (zones is not null && !zones.Any(z => z.Contains(new Vector2(p.X, p.Z)))) return false;
            var h = world.Heights;
            if (GroundMin is not null || GroundMax is not null || AboveMin is not null || AboveMax is not null)
            {
                float ground = (float)h.SurfaceHeight(p.X, p.Z), above = p.Y - ground;
                if (ground < GroundMin || ground > GroundMax || above < AboveMin - 0.005f || above > AboveMax + 0.005f) return false;
            }
            if (SlopeMin > 0 || SlopeMax < 90)
            {
                double slope = Math.Acos(Math.Clamp(h.Normal(p.X, p.Z).Y, -1f, 1f)) * 180 / Math.PI;
                if (slope < SlopeMin || slope > SlopeMax) return false;
            }
            if (surface >= 0)
            {
                var (x, y) = world.Mask!.PixelAt(p.X, p.Z);
                if (world.Mask[x, y] != surface) return false;
            }
            return Road == RoadRule.Any || (world.Roads?.IsNear(p.X, p.Z, RoadDistance) ?? false) == (Road == RoadRule.Near);
        }

        int count = world.Objects.Count;
        var found = new bool[count];
        Parallel.ForEach(Partitioner.Create(0, Math.Max(1, count), 4096), new ParallelOptions { CancellationToken = stop }, part =>
        {
            for (int k = part.Item1; k < part.Item2 && k < count; k++) found[k] = Fits(world.Objects[k]);
        });
        var list = new List<int>();
        for (int k = 0; k < count; k++) if (found[k]) list.Add(k);
        return list;
    }
}
