using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Zones;

/// <summary>
/// One layer of what a zone is filled with: a mix with its density and rules (as a brush has them) and the part
/// of the zone it covers. Layers are filled in their order, later ones find room between what stands already.
/// </summary>
public sealed class ZoneLayer
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>Tells the layers of a zone apart, so each scatters by its own random numbers whatever its place in the list.</summary>
    public int Id { get; set; }

    /// <summary>The mix in shares, the density, random turn, scale and lean, and the "only where" rules. Its radius is not used.</summary>
    public BrushSettings Fill { get; set; } = new();

    /// <summary>Metres from the zone's edge at which the layer begins.</summary>
    public float EdgeFrom { get; set; }

    /// <summary>Metres from the zone's edge at which it ends; 0 = it goes on to the middle.</summary>
    public float EdgeTo { get; set; }

    /// <summary>Size of the objects at the edge, against their size further in: 0.6 lets a forest rise from its edge.</summary>
    public float EdgeSize { get; set; } = 1;

    /// <summary>
    /// Density at the edge against that further in. In the forests of Stratis and Altis 81 to 85 trees a hectare
    /// stand on the first 5 m and 125 to 135 from 15 m on; bushes, stones and the size of the trees hardly change.
    /// </summary>
    public float EdgeDensity { get; set; } = 1;

    /// <summary>Metres from the edge over which size and density grow to their full value.</summary>
    public float EdgeWidth { get; set; } = 15;

    /// <summary>Objects standing together; 1 and 1 = singly.</summary>
    public int GroupMin { get; set; } = 1;
    public int GroupMax { get; set; } = 1;
    public float GroupRadius { get; set; } = 4;
    public bool GroupOneKind { get; set; }

    /// <summary>Least distance to tree trunks in metres, for undergrowth in the gaps.</summary>
    public float FromTrees { get; set; }

    /// <summary>The layer is the zone's edge: a strip along the outline, which the others begin behind. A recipe has one at most.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ZoneEdge? Edge { get; set; }

    private string? into;

    /// <summary>The object layer its objects go into, by name; null = a layer named after this one.</summary>
    public string? Into
    {
        get => Target?.Name ?? into;
        set { into = value; Target = null; }
    }

    /// <summary>The object layer itself once it is known, so renaming it does not lose it.</summary>
    [JsonIgnore] public ObjectLayer? Target { get; set; }

    public ZoneLayer Copy()
    {
        var c = (ZoneLayer)MemberwiseClone();
        c.Fill = Fill.Copy();
        return c;
    }

    /// <summary>The same settings; the object layer it goes into counts, by name.</summary>
    public bool SameAs(ZoneLayer o) =>
        Name == o.Name && Enabled == o.Enabled && Id == o.Id && Fill.SameAs(o.Fill) &&
        EdgeFrom == o.EdgeFrom && EdgeTo == o.EdgeTo && EdgeSize == o.EdgeSize && EdgeDensity == o.EdgeDensity && EdgeWidth == o.EdgeWidth &&
        GroupMin == o.GroupMin && GroupMax == o.GroupMax && GroupRadius == o.GroupRadius && GroupOneKind == o.GroupOneKind &&
        FromTrees == o.FromTrees && Edge == o.Edge && string.Equals(Into ?? Name, o.Into ?? o.Name, StringComparison.OrdinalIgnoreCase);

    public void Clamp()
    {
        Fill.Clamp();
        EdgeFrom = Fix(EdgeFrom, 0, 10_000, 0);
        EdgeTo = Fix(EdgeTo, 0, 10_000, 0);
        if (EdgeTo > 0 && EdgeTo < EdgeFrom) EdgeTo = EdgeFrom;
        EdgeSize = Fix(EdgeSize, 0.05f, 1, 1);
        EdgeDensity = Fix(EdgeDensity, 0, 1, 1);
        EdgeWidth = Fix(EdgeWidth, 0, 1000, 15);
        GroupMin = Math.Clamp(GroupMin, 1, 100);
        GroupMax = Math.Clamp(GroupMax, GroupMin, 100);
        GroupRadius = Fix(GroupRadius, 0.1f, 200, 4);
        FromTrees = Fix(FromTrees, 0, 100, 0);
        Edge = Edge?.Clamped();
    }

    private static float Fix(float v, float lo, float hi, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : otherwise;
}

/// <summary>What a zone is filled with, without its place on the map: this is what is saved under a name and used again.</summary>
public sealed class ZoneRecipe
{
    public string Name { get; set; } = "";
    public List<ZoneLayer> Layers { get; set; } = new();

    /// <summary>The edge wanders inwards by up to this many metres, so straight outlines don't show as straight rows.</summary>
    public float UnevenEdge { get; set; }

    /// <summary>The layer that is the zone's edge, when there is one and it is on.</summary>
    [JsonIgnore] public ZoneLayer? EdgeLayer => Layers.FirstOrDefault(l => l.Enabled && l.Edge is not null);

    public ZoneRecipe Copy() => new() { Name = Name, UnevenEdge = UnevenEdge, Layers = Layers.Select(l => l.Copy()).ToList() };

    /// <summary>The same layers and settings, whatever the name.</summary>
    public bool SameAs(ZoneRecipe o) =>
        UnevenEdge == o.UnevenEdge && Layers.Count == o.Layers.Count && Layers.Zip(o.Layers).All(p => p.First.SameAs(p.Second));

    public void Clamp()
    {
        UnevenEdge = float.IsFinite(UnevenEdge) ? Math.Clamp(UnevenEdge, 0, 200) : 0;
        foreach (var l in Layers) l.Clamp();
    }

    /// <summary>
    /// The pine forests of Altis (203 of them, 449 ha), as measured: their usual models in their shares, sizes
    /// and densities. Something to start from that only needs the game's own objects.
    /// </summary>
    public static ZoneRecipe PineForest()
    {
        const string stone = @"a3\rocks_f\";
        return new ZoneRecipe
        {
            Name = Tr("Pine forest, Altis"),
            UnevenEdge = 8,
            Layers =
            [
                new ZoneLayer
                {
                    Id = 1, Name = Tr("Trees"), EdgeDensity = 0.65f, EdgeWidth = 15,
                    Fill = new BrushSettings { Density = 130, ScaleMin = 0.8f, ScaleMax = 1.15f, Items =
                    [
                        Item(tree + "t_PinusS2s_b_F.p3d", 57), Item(tree + "t_PinusS2s_F.p3d", 24), Item(tree + "t_PinusS1s_F.p3d", 13),
                        Item(tree + "t_FicusB1s_F.p3d", 3), Item(tree + "t_FicusB2s_F.p3d", 2), Item(tree + "t_PinusP3s_F.p3d", 1),
                    ] },
                },
                new ZoneLayer
                {
                    Id = 2, Name = Tr("Bushes"),
                    Fill = new BrushSettings { Density = 40, ScaleMin = 0.65f, ScaleMax = 1.12f, Items =
                    [
                        Item(bush + "b_FicusC1s_F.p3d", 59), Item(bush + "b_NeriumO2d_F.p3d", 17), Item(bush + "b_FicusC2d_F.p3d", 16), Item(bush + "b_FicusC2s_F.p3d", 8),
                    ] },
                },
                new ZoneLayer
                {
                    Id = 3, Name = Tr("Stones"),
                    Fill = new BrushSettings { Density = 11, ScaleMin = 0.5f, ScaleMax = 1.1f, Lean = 10, Items =
                    [
                        Item(stone + @"sharp\SharpStone_02_LC.p3d", 30, 0.1f), Item(stone + @"sharp\SharpStone_03_LC.p3d", 20, 0.1f), Item(stone + @"sharp\SharpStone_01_LC.p3d", 20, 0.1f),
                        Item(stone + @"blunt\BluntStone_01_LC.p3d", 15, 0.1f), Item(stone + @"blunt\BluntStone_03_LC.p3d", 15, 0.1f),
                    ] },
                },
            ],
        };
    }

    /// <summary>The same forest behind a strip of bushes and low trees, as a forest grows along open ground when nobody cuts it back.</summary>
    public static ZoneRecipe PineForestWithEdge()
    {
        var recipe = PineForest();
        recipe.Name = Tr("Pine forest with edge");
        recipe.UnevenEdge = 5;
        recipe.Layers.Insert(0, NewEdge(recipe.NewLayerId()));
        return recipe;
    }

    /// <summary>An edge layer to begin with, of the game's own bushes.</summary>
    public static ZoneLayer NewEdge(int id) => new()
    {
        Id = id, Name = Tr("Edge||forest"), Edge = new ZoneEdge(),
        Fill = new BrushSettings { Density = 460, ScaleMin = 0.85f, ScaleMax = 1.3f, Items =
        [
            Item(bush + "b_FicusC2d_F.p3d", 40), Item(tree + "t_FicusB1s_F.p3d", 32), Item(bush + "b_FicusC1s_F.p3d", 18), Item(bush + "b_NeriumO2d_F.p3d", 10),
        ] },
    };

    private const string tree = @"a3\plants_f\tree\", bush = @"a3\plants_f\bush\";

    private static BrushItem Item(string path, float share, float sink = 0) =>
        new() { Name = System.IO.Path.GetFileNameWithoutExtension(path), Path = path.ToLowerInvariant(), Share = share, HeightMin = -sink };

    /// <summary>An id no layer of the recipe has.</summary>
    public int NewLayerId() => Layers.Count == 0 ? 1 : Layers.Max(l => l.Id) + 1;
}

/// <summary>An outlined area of the map that is filled with objects, or kept free of what other zones would put there.</summary>
public sealed class Zone
{
    /// <summary>What <see cref="WorldObject.Zone"/> of its objects says; above 0.</summary>
    public required int Id { get; init; }

    public string Name { get; set; } = "";

    /// <summary>Corners of the outline on the map (X east, Y north, metres), closed from the last to the first.</summary>
    [JsonIgnore] public Vector2[] Points { get; set; } = [];

    /// <summary>Nothing is filled here: other zones leave it out, a clearing in a forest.</summary>
    public bool KeepClear { get; set; }

    /// <summary>Another seed scatters the same mix in another way; the same one always gives the same objects.</summary>
    public ulong Seed { get; set; } = 1;

    public ZoneRecipe Recipe { get; set; } = new();

    /// <summary>Where something was taken out by hand and nothing grows again. The list itself is never changed, only replaced.</summary>
    [JsonIgnore] public KeptPlace[] Kept { get; set; } = [];

    /// <summary><see cref="Kept"/> as a project file has it.</summary>
    [JsonInclude, JsonPropertyName("Kept"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal byte[]? KeptBytes
    {
        get => Kept.Length == 0 ? null : MemoryMarshal.AsBytes(Kept.AsSpan()).ToArray();
        set => Kept = value is null ? [] : MemoryMarshal.Cast<byte, KeptPlace>(value).ToArray();
    }

    /// <summary>A copy that can be changed (a zone in the terrain's list never is). Its corners are an array of its own.</summary>
    public Zone Copy()
    {
        var c = (Zone)MemberwiseClone();
        c.Points = (Vector2[])Points.Clone();
        c.Recipe = Recipe.Copy();
        return c;
    }

    /// <summary>Square metres inside the outline.</summary>
    public double Area
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Points.Length; i++)
            {
                var (a, b) = (Points[i], Points[(i + 1) % Points.Length]);
                sum += (double)a.X * b.Y - (double)b.X * a.Y;
            }
            return Math.Abs(sum) / 2;
        }
    }
}
