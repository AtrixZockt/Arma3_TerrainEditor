using System.Numerics;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.World;

/// <summary>A plant standing on the ground.</summary>
/// <param name="Kind">Index into <see cref="PlantGrowth.Kinds"/>.</param>
/// <param name="Surface">The surface it stands on: index into the mask's list.</param>
/// <param name="Slope">How far the ground rises for a metre to the east and to the north; the plant follows it.</param>
/// <param name="Turn">Radians around the upright axis.</param>
public readonly record struct StandingPlant(int Kind, int Surface, Vector3 At, Vector2 Slope, float Turn, float Scale);

/// <summary>
/// Which plant stands on which spot of the ground. The game draws lots for it, and which ones it draws is not known: the spots
/// here are others than in the game, but there are as many and with the same shares. A spot always gets the same lot,
/// so the plants stay where they are while the camera moves or something else is painted.
/// </summary>
public sealed class PlantGrowth
{
    private readonly HeightField heights;
    private readonly SurfaceMask mask;
    private readonly RoadNetwork? roads;
    private readonly (int Kind, float To)[][] lots; // by surface: each plant with the end of its share

    /// <param name="worldClass">The map whose plants and distances hold.</param>
    public PlantGrowth(TerrainWorld world, SurfaceMask mask, PlantCatalogue catalogue, string worldClass)
    {
        (heights, this.mask, roads) = (world.Heights, mask, world.Roads);
        var map = catalogue.Map(worldClass);
        Spacing = Math.Clamp(world.Plants?.Spacing ?? map?.Spacing ?? 2, PlantSettings.LeastSpacing, PlantSettings.MostSpacing);
        Distance = world.Plants?.Distance ?? map?.Distance ?? 50;
        var kinds = new List<GroundPlant>();
        lots = new (int, float)[mask.Surfaces.Count][];
        for (int s = 0; s < lots.Length; s++)
        {
            float to = 0;
            var grown = GrownSurface.Of(mask.Surfaces[s], world.Plants, catalogue, worldClass);
            lots[s] = [.. grown.Plants.Select(p =>
            {
                int kind = kinds.IndexOf(p.Plant);
                if (kind < 0) { kind = kinds.Count; kinds.Add(p.Plant); }
                return (kind, to += p.Share);
            })];
        }
        Kinds = kinds;
    }

    /// <summary>The plants that grow on this terrain, each in the size and with the wind it has there.</summary>
    public IReadOnlyList<GroundPlant> Kinds { get; }

    /// <summary>Metres between two spots.</summary>
    public float Spacing { get; }

    /// <summary>Metres up to which the game draws them.</summary>
    public float Distance { get; }

    /// <summary>Spots along one side of a patch, in which the plants are worked out.</summary>
    public const int Patch = 12;

    /// <summary>Metres along one side of a patch.</summary>
    public float PatchSize => Patch * Spacing;

    /// <summary>The plants of one patch, counted from the terrain's south-west corner.</summary>
    public void Grow(int column, int row, List<StandingPlant> into)
    {
        if (Kinds.Count == 0) return;
        float size = heights.SizeX, west = column * PatchSize, south = row * PatchSize;
        var near = roads?.In(west, south, west + PatchSize, south + PatchSize);
        for (int j = 0; j < Patch; j++)
            for (int i = 0; i < Patch; i++)
            {
                int sx = column * Patch + i, sz = row * Patch + j;
                ulong lot = Lot(sx, sz);
                var p = new Vector2((sx + Part(lot, 0)) * Spacing, (sz + Part(lot, 1)) * Spacing);
                if (p.X < 0 || p.Y < 0 || p.X >= size || p.Y >= size) continue;
                var (mx, my) = mask.PixelAt(p.X, p.Y);
                if (mask[mx, my] is var s && s >= lots.Length || lots[s].Length == 0) continue;
                float drawn = Part(Lot(sx + 0x40000, sz), 0);
                int kind = -1;
                foreach (var (k, to) in lots[s]) if (drawn < to) { kind = k; break; }
                if (kind < 0 || near is { Count: > 0 } && OnRoad(near, p)) continue;
                float y = heights.SurfaceHeight(p.X, p.Y);
                const float step = 0.5f;
                var slope = new Vector2(heights.SurfaceHeight(MathF.Min(p.X + step, size), p.Y) - y, heights.SurfaceHeight(p.X, MathF.Min(p.Y + step, size)) - y) / step;
                var plant = Kinds[kind];
                into.Add(new(kind, s, new(p.X, y, p.Y), slope, Part(lot, 2) * MathF.Tau, plant.ScaleMin + (plant.ScaleMax - plant.ScaleMin) * Part(lot, 3)));
            }
    }

    private static bool OnRoad(List<(Vector2 A, Vector2 B, float Half, int Type)> near, Vector2 p)
    {
        foreach (var (a, b, half, _) in near)
            if (RoadNetwork.DistanceSquared(p, a, b) < half * half) return true;
        return false;
    }

    /// <summary>The same random bits for a spot every time.</summary>
    private static ulong Lot(int x, int z)
    {
        ulong v = (ulong)(uint)x << 32 | (uint)z;
        v = (v ^ v >> 30) * 0xbf58476d1ce4e5b9;
        v = (v ^ v >> 27) * 0x94d049bb133111eb;
        return v ^ v >> 31;
    }

    /// <summary>One of four numbers from 0 to 1 in them.</summary>
    private static float Part(ulong lot, int part) => (ushort)(lot >> part * 16) / 65536f;
}
