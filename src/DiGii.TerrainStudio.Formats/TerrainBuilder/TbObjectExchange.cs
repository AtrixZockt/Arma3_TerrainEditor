using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>What the height column of an object text file counts from; the file itself does not say.</summary>
public enum TbHeights { AboveGround, AboveSea }

/// <summary>Turns objects into the lines of Terrain Builder's object text files and back.</summary>
public static class TbObjectExchange
{
    /// <summary>
    /// The model path behind each name of a file: a template (libraries in the terrain's order, as Terrain
    /// Builder looks them up), else a model already in use with that file name. Names found nowhere are missing.
    /// </summary>
    public static (Dictionary<string, string> Paths, List<string> Missing) ResolveNames(TerrainWorld world, IEnumerable<string> names)
    {
        var known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lib in world.Libraries)
            foreach (var t in lib.Templates)
                known.TryAdd(t.Name, ModelLibrary.Normalize(t.File));
        foreach (var m in world.Models.Models)
            known.TryAdd(m.Name, m.Path);
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<string>();
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (known.TryGetValue(name, out var path)) paths[name] = path;
            else if (name.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase)) paths[name] = ModelLibrary.Normalize(name);
            else missing.Add(name);
        }
        return (paths, missing);
    }

    /// <summary>The transform of a line. X and Y are the middle of the model's box, the height is its zero point's.</summary>
    public static Matrix4x4 ToTransform(in TbObjectLine l, TbHeights mode, Vector3 center, HeightField heights, double easting, double northing)
    {
        var t = ObjectRotation.Compose(new Vector3((float)(l.X - easting), 0, (float)(l.Y - northing)), l.Yaw, l.Pitch, l.Roll, l.Scale);
        if (mode == TbHeights.AboveGround) return Placement.SetHeightAboveGround(t, center, (float)l.Height, heights);
        t.M42 += (float)l.Height - Placement.ZeroPoint(t, center).Y;
        return t;
    }

    /// <summary>Lines for objects, named by their template (or by model name when no library has one).</summary>
    public static List<TbObjectLine> ToLines(TerrainWorld world, IEnumerable<WorldObject> objects, TbHeights mode)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var lib in world.Libraries)
            foreach (var t in lib.Templates)
                names.TryAdd(ModelLibrary.Normalize(t.File), t.Name);
        var lines = new List<TbObjectLine>();
        foreach (var o in objects)
        {
            if (o.Deleted) continue;
            var model = world.Models[o.ModelIndex];
            var center = model.Center ?? Vector3.Zero;
            var a = ObjectRotation.Angles(o.Transform);
            float height = mode == TbHeights.AboveGround
                ? Placement.HeightAboveGround(o.Transform, center, world.Heights)
                : Placement.ZeroPoint(o.Transform, center).Y;
            lines.Add(new TbObjectLine(names.GetValueOrDefault(model.Path, model.Name),
                o.Transform.M41 + world.Mapframe.Easting, o.Transform.M43 + world.Mapframe.Northing,
                a.Heading, a.Pitch, a.Roll, a.Scale, height));
        }
        return lines;
    }
}
