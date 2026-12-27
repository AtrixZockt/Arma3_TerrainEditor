using System.Numerics;

namespace DiGii.TerrainStudio.Lines;

/// <summary>How the pieces of a line stand.</summary>
public enum LineKind
{
    /// <summary>End to end: walls, fences, barriers.</summary>
    Joined,
    /// <summary>At a distance: lamps, posts, a row of trees.</summary>
    Spaced,
    /// <summary>Poles with the wires between them.</summary>
    Wired,
}

/// <summary>One model of a line.</summary>
/// <param name="Share">How often it comes, against the others.</param>
/// <param name="Turn">Degrees it is turned against the line; 0 = its forward goes along the line, or its long side for a joined piece.</param>
public sealed record LinePiece(string Path, float Share = 100, float Turn = 0);

/// <summary>What a line is made of, without its place on the map: this is what is saved under a name and used again.</summary>
public sealed record LineRecipe
{
    public string Name { get; init; } = "";
    public LineKind Kind { get; init; }
    public IReadOnlyList<LinePiece> Pieces { get; init; } = [];

    /// <summary>A shorter piece that may close a joined line where a whole one is too long.</summary>
    public string? Short { get; init; }

    /// <summary>Stands at the ends, the corners and beside the openings of a joined line.</summary>
    public string? Post { get; init; }

    /// <summary>Stands in the openings of a joined line; null leaves them empty.</summary>
    public string? Gate { get; init; }

    /// <summary>Joined pieces lie along the slope with both ends on the ground; else they stand upright, in steps.</summary>
    public bool Slope { get; init; }

    /// <summary>The other side of the pieces faces left.</summary>
    public bool Flip { get; init; }

    /// <summary>Metres from one to the next; between corners they are set a little closer or wider so it comes out even.</summary>
    public float Spacing { get; init; } = 40;

    /// <summary>Up to so many metres off its place, along the line and across it.</summary>
    public float Scatter { get; init; }

    public bool RandomTurn { get; init; }
    public float ScaleMin { get; init; } = 1;
    public float ScaleMax { get; init; } = 1;

    /// <summary>Metres its zero point stands over the ground, or under it.</summary>
    public float Height { get; init; }

    /// <summary>Nothing is set on roads: a joined line opens there, a pole goes a little aside.</summary>
    public bool OffRoads { get; init; } = true;

    /// <summary>The poles and their wires, by the name of their set (<see cref="WireSet.All"/>).</summary>
    public string? Wires { get; init; }

    /// <summary>Only the poles are set, no wires.</summary>
    public bool Unwired { get; init; }

    /// <summary>Metres from the edge of a road the line follows.</summary>
    public float FromRoad { get; init; } = 2.5f;

    /// <summary>Trees, bushes and rocks are taken out of the way of walls and wires, so many metres to both sides.</summary>
    public bool Clear { get; init; } = true;
    public float ClearBeside { get; init; } = 1;

    /// <summary>The same settings, whatever the name.</summary>
    public bool SameAs(LineRecipe o) => (this with { Name = "", Pieces = [] }) is var a && a == (o with { Name = "", Pieces = a.Pieces }) && SameMix(o);

    /// <summary>The same models in the same shares; it is the part of the whole that counts.</summary>
    public bool SameMix(LineRecipe o)
    {
        if (Pieces.Count != o.Pieces.Count) return false;
        float mine = Pieces.Sum(p => p.Share), other = o.Pieces.Sum(p => p.Share);
        return Pieces.Zip(o.Pieces).All(p => string.Equals(p.First.Path, p.Second.Path, StringComparison.OrdinalIgnoreCase) && p.First.Turn == p.Second.Turn
            && Editing.BrushSettings.SameShare(p.First.Share, mine, p.Second.Share, other));
    }

    /// <summary>The same with every value within its limits.</summary>
    public LineRecipe Clamped()
    {
        static float Fix(float v, float low, float high, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, low, high) : otherwise;
        float least = Fix(ScaleMin, 0.05f, 20, 1);
        return this with
        {
            Pieces = [.. (Pieces ?? []).Select(p => p with { Share = Fix(p.Share, 0, 1e6f, 1) })],
            Spacing = Kind == LineKind.Wired ? Fix(Spacing, 20, 90, 45) : Fix(Spacing, 0.5f, 1000, 10),
            Scatter = Fix(Scatter, 0, 50, 0), ScaleMin = least, ScaleMax = Fix(ScaleMax, least, 20, least), Height = Fix(Height, -50, 50, 0),
            FromRoad = Fix(FromRoad, 0, 100, 2.5f), ClearBeside = Fix(ClearBeside, 0, 50, 1),
        };
    }

    private const string Walls = @"a3\structures_f\walls\", Lamps = @"a3\structures_f\civ\lamps\", Trees = @"a3\plants_f\tree\";

    /// <summary>Lines to start with that need only the game's own objects.</summary>
    public static IReadOnlyList<LineRecipe> Ready { get; } =
    [
        new() { Name = Tr("Stone wall"), Pieces = [new(Walls + "stone_8m_f.p3d")], Short = Walls + "stone_4m_f.p3d", Gate = Walls + "stone_gate_f.p3d", Slope = true },
        new() { Name = Tr("Town wall"), Pieces = [new(Walls + "city_8m_f.p3d")], Short = Walls + "city_4m_f.p3d", Post = Walls + "city_pillar_f.p3d", Gate = Walls + "city_gate_f.p3d" },
        new() { Name = Tr("Wire fence"), Pieces = [new(Walls + "net_fence_8m_f.p3d")], Short = Walls + "net_fence_4m_f.p3d", Post = Walls + "net_fence_pole_f.p3d", Gate = Walls + "net_fence_gate_f.p3d", Slope = true },
        new() { Name = Tr("Military wall"), Pieces = [new(Walls + "mil_wallbig_4m_f.p3d")], Post = Walls + "mil_wallbig_corner_f.p3d", Gate = Walls + "mil_wallbig_gate_f.p3d" },
        new() { Name = Tr("Barrier baskets"), Pieces = [new(@"a3\structures_f\mil\fortification\hbarrier_big_f.p3d")], Short = @"a3\structures_f\mil\fortification\hbarrier_5_f.p3d" },
        new() { Name = Tr("Crash barrier"), Pieces = [new(Walls + "crash_barrier_f.p3d")], Slope = true },
        new() { Name = Tr("Street lamps"), Kind = LineKind.Spaced, Pieces = [new(Lamps + "lampstreet_small_f.p3d")], Spacing = 45, FromRoad = 0.8f },
        new() { Name = Tr("Row of poplars"), Kind = LineKind.Spaced, Pieces = [new(Trees + "t_populusn3s_f.p3d")], Spacing = 9, FromRoad = 3, Scatter = 0.7f, RandomTurn = true, ScaleMin = 0.85f, ScaleMax = 1.1f },
        new() { Name = Tr("Telephone line"), Kind = LineKind.Wired, Wires = "Telephone", Spacing = 42 },
        new() { Name = Tr("Power line"), Kind = LineKind.Wired, Wires = "Power", Spacing = 48 },
    ];
}

/// <summary>An opening in a joined line.</summary>
/// <param name="At">Metres from the start of the line to its middle.</param>
/// <param name="Width">Metres; the gate's own width where the line has one.</param>
public readonly record struct LineGap(float At, float Width);

/// <summary>Where the wires end on a pole, in the pole's own axes: X across the line, Z along it, heights over its zero point.</summary>
/// <param name="Middle">X of the middle wire.</param>
/// <param name="Sides">X of the wires beside it.</param>
/// <param name="Out">How far from the pole's axis they end on the side they leave to.</param>
/// <param name="Z">The same as a fixed place on the pole.</param>
public sealed record WireEnds(float Height, float Middle, float[] Sides, float Out = 0, float Z = 0);

/// <summary>
/// Poles with their wires, as the game's own maps hang them (all 1,827 spans of Tanoa and 782 of Livonia measured): a piece of wire is
/// 50 m long and scaled to the span, and its ends lie 0.408 m times that scale over the middle line of its box.
/// </summary>
public sealed record WireSet(string Name, string Pole, WireEnds AtPole, string End, WireEnds AtEnd, string Wire, string? SideWire)
{
    public const float Piece = 50, Sag = 0.408f;

    /// <summary>The spans of the game's maps are 0.4 to 1.9 pieces long.</summary>
    public const float LeastSpan = 18, MostSpan = 95;

    private const string Tanoa = @"a3\structures_f_exp\infrastructure\powerlines\", Livonia = @"a3\structures_f_enoch\infrastructure\powerlines\";

    public static IReadOnlyList<WireSet> All { get; } =
    [
        new("Power", Tanoa + "powerline_01_pole_small_f.p3d", new(9.092f, 0.018f, [0.818f, -0.852f], Out: 0.196f),
            Tanoa + "powerline_01_pole_transformer_f.p3d", new(9.091f, 0, [0.783f, -0.901f], Z: -0.165f),
            Tanoa + "powerline_01_wire_50m_main_f.p3d", Tanoa + "powerline_01_wire_50m_f.p3d"),
        new("Telephone", Livonia + "powerline_02_pole_small_hook_f.p3d", new(7.90f, 0.17f, []), Livonia + "powerline_02_pole_small_hook_end_f.p3d", new(7.83f, -0.07f, []),
            Livonia + "telephoneline_01_wire_50m_main_f.p3d", null),
    ];
}
