using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Prefabs;

/// <summary>One object of a prefab. Places are those of the model's zero point, in metres from the middle of the group.</summary>
public sealed record PrefabItem
{
    public required string Model { get; init; }

    /// <summary>A number of its own in the prefab that stays while the prefab is changed; 0 when it has none yet.</summary>
    public int Part { get; init; }
    public float X { get; init; }

    /// <summary>Metres to the north.</summary>
    public float Y { get; init; }

    /// <summary>Over the ground beneath the object itself, as Terrain Builder counts heights.</summary>
    public float Height { get; init; }

    /// <summary>Over the ground in the middle of the group: for placing the group as one piece.</summary>
    public float Rise { get; init; }

    public float Heading { get; init; }
    public float Pitch { get; init; }
    public float Roll { get; init; }
    public float Scale { get; init; } = 1;
}

/// <summary>A group of objects kept under a name, to be placed again on any terrain.</summary>
public sealed class Prefab
{
    public required string Name { get; set; }

    /// <summary>What it is known by where it was placed. It stays when the prefab gets another name or other objects.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public List<PrefabItem> Items { get; init; } = new();

    /// <summary>A number for a new part, unlike those of parts added on other computers.</summary>
    public static int NewPart() => Random.Shared.Next(1_000_000, int.MaxValue);

    /// <summary>The same with a number for each object that has none, or one that is taken.</summary>
    public static List<PrefabItem> Numbered(IEnumerable<PrefabItem> items)
    {
        var list = items.ToList();
        var taken = new HashSet<int>();
        int next = 1;
        var open = new List<int>();
        for (int i = 0; i < list.Count; i++) if (list[i].Part <= 0 || !taken.Add(list[i].Part)) open.Add(i);
        foreach (int i in open)
        {
            while (!taken.Add(next)) next++;
            list[i] = list[i] with { Part = next };
        }
        return list;
    }

    /// <summary>With other objects under the same id, for it is still the same prefab.</summary>
    public Prefab With(IEnumerable<PrefabItem> items) => new() { Name = Name, Id = Id, Author = Author, WorkshopId = WorkshopId, Composition = Composition, Items = Numbered(items) };

    /// <summary>The same under another name, or as another prefab.</summary>
    public Prefab Named(string name, string? id = null) => new() { Name = name, Id = id ?? Id, Author = Author, WorkshopId = WorkshopId, Composition = Composition, Items = Items };

    /// <summary>Both hold the same objects in the same places.</summary>
    public bool SameItems(Prefab other) => ReferenceEquals(this, other) || Items.SequenceEqual(other.Items);

    private string? print;

    /// <summary>A short print of its objects: another one when they are others.</summary>
    public string Print => print ??= Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', Items.Select(i =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{i.Part}|{i.Model}|{i.X:R}|{i.Y:R}|{i.Height:R}|{i.Rise:R}|{i.Heading:R}|{i.Pitch:R}|{i.Roll:R}|{i.Scale:R}"))))))[..16];

    /// <summary>Who built it, when it came from an Arma 3 composition; otherwise null.</summary>
    public string? Author { get; init; }

    /// <summary>The number of the Workshop item it came from; null when it came from nowhere there.</summary>
    public ulong? WorkshopId { get; init; }

    /// <summary>What the composition it came from is called, whatever name the prefab has now; null for one made here.</summary>
    public string? Composition { get; init; }

    /// <summary>Both came from the same composition, so the newer can take the other's place.</summary>
    public bool SameOrigin(Prefab other) => Composition is not null && other.Composition is not null
        && (WorkshopId is not null || other.WorkshopId is not null ? WorkshopId == other.WorkshopId : Composition == other.Composition && Author == other.Author);

    /// <summary>The objects as they stand now. The group's middle is the middle of the ground they cover.</summary>
    public static Prefab From(TerrainWorld world, IReadOnlyCollection<int> objects, string name)
    {
        var prefab = new Prefab { Name = name };
        if (objects.Count == 0) return prefab;
        Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
        var zeros = objects.Select(k =>
        {
            var o = world.Objects[k];
            var zero = Placement.ZeroPoint(o.Transform, world.Models[o.ModelIndex].Center ?? Vector3.Zero);
            lo = Vector2.Min(lo, new Vector2(zero.X, zero.Z));
            hi = Vector2.Max(hi, new Vector2(zero.X, zero.Z));
            return (Object: o, Zero: zero);
        }).ToList();
        var middle = (lo + hi) / 2;
        float ground = world.Heights.SurfaceHeight(middle.X, middle.Y);
        foreach (var (o, zero) in zeros)
        {
            var a = ObjectRotation.Angles(o.Transform);
            prefab.Items.Add(new PrefabItem
            {
                Part = prefab.Items.Count + 1,
                Model = world.Models[o.ModelIndex].Path,
                X = zero.X - middle.X, Y = zero.Z - middle.Y,
                Height = zero.Y - world.Heights.SurfaceHeight(zero.X, zero.Z), Rise = zero.Y - ground,
                Heading = (float)a.Heading, Pitch = (float)a.Pitch, Roll = (float)a.Roll, Scale = (float)a.Scale,
            });
        }
        return prefab;
    }

    /// <summary>
    /// Where each object stands when the group's middle is put at a place on the map. On the ground each keeps its own
    /// height over the ground, so a camp follows a slope; otherwise the group stays as it was built, as one piece.
    /// </summary>
    /// <param name="centers">The zero point offset (<see cref="ModelInfo.Center"/>) of each item's model.</param>
    public Matrix4x4[] Place(HeightField heights, IReadOnlyList<Vector3> centers, Vector2 at, bool onGround) =>
        Place((x, z) => heights.SurfaceHeight(x, z), heights.SurfaceHeight(at.X, at.Y), centers, at, onGround);

    /// <summary>The same on anything: a roof, a pier.</summary>
    /// <param name="under">The height of what is under a place on the map.</param>
    /// <param name="middle">The height of what the group's middle stands on.</param>
    public Matrix4x4[] Place(Func<float, float, float> under, float middle, IReadOnlyList<Vector3> centers, Vector2 at, bool onGround)
    {
        var placed = new Matrix4x4[Items.Count];
        for (int i = 0; i < placed.Length; i++)
        {
            var item = Items[i];
            var zero = new Vector3(at.X + item.X, 0, at.Y + item.Y);
            zero.Y = onGround ? under(zero.X, zero.Z) + item.Height : middle + item.Rise;
            placed[i] = Stand(item, centers[i], zero);
        }
        return placed;
    }

    /// <summary>The group around the origin on flat ground, for its picture.</summary>
    public Matrix4x4[] PlaceFlat(IReadOnlyList<Vector3> centers) => Items.Select((item, i) => Stand(item, centers[i], new Vector3(item.X, item.Height, item.Y))).ToArray();

    private static Matrix4x4 Stand(PrefabItem item, Vector3 center, Vector3 zero) =>
        Placement.WithZeroPoint(ObjectRotation.Compose(Vector3.Zero, item.Heading, item.Pitch, item.Roll, item.Scale), center, zero);

    /// <summary>The ground the zero points cover, east and north.</summary>
    public Vector2 Extent => Items.Count == 0 ? Vector2.Zero
        : new(Items.Max(i => i.X) - Items.Min(i => i.X), Items.Max(i => i.Y) - Items.Min(i => i.Y));
}
