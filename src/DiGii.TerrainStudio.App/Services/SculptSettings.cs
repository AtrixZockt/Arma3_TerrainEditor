using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>The height brushes as they were last used, and how the scene looks while shaping the ground; kept between starts.</summary>
public sealed class SculptSettings
{
    public const float MinRadius = 2, MaxRadius = 500;

    // By HeightTool: raise, smooth, flatten, ramp, roughen, erode, terrace, restore, and the areas and rivers that need neither.
    private static readonly float[] FirstRadii = [60, 60, 45, 14, 60, 70, 65, 30, 30, 30], FirstEdges = [90, 50, 45, 60, 60, 60, 35, 40, 40, 40];

    public HeightTool Tool { get; set; }

    /// <summary>Each brush has its own size and soft edge (in percent of the size).</summary>
    public float[] Radii { get; set; } = [.. FirstRadii];
    public float[] Edges { get; set; } = [.. FirstEdges];

    /// <summary>Metres per second, for raising and for roughening.</summary>
    public float Speed { get; set; } = 5;
    public float BumpSpeed { get; set; } = 5;

    /// <summary>Percent.</summary>
    public float Strength { get; set; } = 80;
    public float BumpSize { get; set; } = 30;
    public float Step { get; set; } = 4.5f;
    public int Seed { get; set; } = 1;

    public bool Limited { get; set; }
    public float Limit { get; set; } = 2;

    /// <summary>Flatten: to <see cref="Height"/>, not to where the stroke starts.</summary>
    public bool FixedHeight { get; set; }
    public float Height { get; set; }
    public FlattenWay Way { get; set; }

    public HeightProtection Protection { get; set; } = new();

    /// <summary>Objects go up and down with the ground they stand on.</summary>
    public bool ObjectsFollow { get; set; } = true;

    public GroundColour Ground { get; set; } = GroundColour.Satellite;
    public bool Contours { get; set; } = true;
    public bool Roads { get; set; } = true;

    [JsonIgnore] public float Radius { get => Radii[(int)Tool]; set => Radii[(int)Tool] = Math.Clamp(value, MinRadius, MaxRadius); }
    [JsonIgnore] public float Edge { get => Edges[(int)Tool]; set => Edges[(int)Tool] = Math.Clamp(value, 0, 100); }

    /// <summary>The values a brush starts with.</summary>
    internal static readonly SculptSettings First = new();
    internal static float FirstEdge(HeightTool tool) => FirstEdges[(int)tool];

    /// <param name="tool">Another tool of the same size (Shift smooths).</param>
    public HeightBrush Brush(HeightTool tool, bool lower) => new()
    {
        Tool = tool, Radius = Radius, SoftEdge = Edge / 100, Strength = Strength / 100, Speed = tool == HeightTool.Roughen ? BumpSpeed : Speed, Lower = lower,
        Limit = Limited ? Limit : 0, Height = tool == HeightTool.Flatten && FixedHeight ? Height : null, Way = Way, Step = Step, BumpSize = BumpSize, Seed = Seed,
    };

    /// <summary>Brings values from a file written by hand or by another version into their ranges.</summary>
    public void Clamp()
    {
        if (!Enum.IsDefined(Tool)) Tool = HeightTool.Raise;
        if (!Enum.IsDefined(Way)) Way = FlattenWay.Both;
        if (!Enum.IsDefined(Ground)) Ground = GroundColour.Satellite;
        Radii = [.. (Radii ?? []).Take(FirstRadii.Length), .. FirstRadii.Skip(Radii?.Length ?? 0)]; // a tool that came since has its first values
        Edges = [.. (Edges ?? []).Take(FirstEdges.Length), .. FirstEdges.Skip(Edges?.Length ?? 0)];
        for (int i = 0; i < Radii.Length; i++) (Radii[i], Edges[i]) = (Math.Clamp(Radii[i], MinRadius, MaxRadius), Math.Clamp(Edges[i], 0, 100));
        Speed = Math.Clamp(Speed, 0.1f, 100);
        BumpSpeed = Math.Clamp(BumpSpeed, 0.1f, 100);
        Strength = Math.Clamp(Strength, 1, 100);
        BumpSize = Math.Clamp(BumpSize, 2, 2000);
        Step = Math.Clamp(Step, 0.1f, 200);
        Limit = Math.Clamp(Limit, 0.01f, 1000);
        Height = Math.Clamp(Height, -1000, 9000);
        Protection ??= new();
        Protection = Protection with { BuildingMargin = Math.Clamp(Protection.BuildingMargin, 0, 100), RoadMargin = Math.Clamp(Protection.RoadMargin, 0, 100) };
    }
}
