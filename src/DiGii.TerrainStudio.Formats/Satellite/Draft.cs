using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Satellite;

/// <summary>A small version of the satellite picture that would be made, quick enough to follow a slider. For one thread at a time.</summary>
public sealed class Draft
{
    private readonly TerrainWorld world;
    private readonly SurfaceMask? mask;
    private readonly ProjectDrive? drive;
    private readonly byte[]? now;
    private readonly float[] heights;
    private readonly SatelliteMaker.Grid grid;
    private (PictureFile File, PictureSpot Spot, Vector3[] Colours, float[] Weights, Vector3 Land)? laid; // the picture before its colours change
    private IReadOnlyDictionary<int, Vector3>? roads;

    /// <param name="now">The picture there is, R, G, B, A with as many pixels a side; null when there is none.</param>
    /// <param name="mask">A copy; without one there is nothing from the ground.</param>
    public Draft(TerrainWorld world, SurfaceMask? mask, ProjectDrive? drive, byte[]? now, int pixels)
    {
        (this.world, this.mask, this.drive, this.now, Pixels) = (world, mask, drive, now, pixels);
        grid = new(0, world.SizeMeters, world.SizeMeters / (double)pixels, pixels, pixels);
        heights = HeightsOn(world, grid);
    }

    public int Pixels { get; }

    /// <summary>The picture there is, for whoever shows it beside the new one.</summary>
    public byte[]? Now => now;

    /// <summary>How bright the land of the last file drawn is, with its colours changed: the mean, 0 to 255.</summary>
    public float LandNow { get; private set; }

    private static float[] HeightsOn(TerrainWorld world, SatelliteMaker.Grid g)
    {
        var made = new float[g.Width * g.Height];
        Parallel.For(0, g.Height, y =>
        {
            for (int x = 0; x < g.Width; x++) made[x + y * g.Width] = world.Heights.Sample((float)((x + 0.5) * g.Step), (float)(g.North - (y + 0.5) * g.Step));
        });
        return made;
    }

    /// <summary>The mean colour of the land in a picture as it comes from the file, the same however finely the picture is made.</summary>
    internal static Vector3 Land(FileSource s, TerrainWorld world)
    {
        const int n = 512;
        var g = new SatelliteMaker.Grid(0, world.SizeMeters, world.SizeMeters / (double)n, n, n);
        var (colours, weights) = SatelliteMaker.Lay(s with { Spot = s.Spot with { Edge = 0 } }, g, world.SizeMeters);
        return colours.Length == 0 ? new(100) : SatelliteMaker.LandMean(colours, weights, HeightsOn(world, g));
    }

    /// <summary>The terrain with the new picture, R, G, B, A.</summary>
    public byte[] Render(SatelliteSource source)
    {
        var made = now is null ? new byte[Pixels * Pixels * 4] : (byte[])now.Clone();
        for (int i = 3; i < made.Length; i += 4) made[i] = 255;
        if (source is FileSource f)
        {
            if (laid is not { } l || l.File != f.File || l.Spot != f.Spot)
            {
                var (c, w) = SatelliteMaker.Lay(f, grid, world.SizeMeters);
                laid = l = (f.File, f.Spot, c, w, Land(f, world));
            }
            if (l.Colours.Length == 0) { LandNow = 0; return made; }
            var toner = new SatelliteMaker.Toner(f, l.Land);
            var changed = new Vector3[l.Colours.Length];
            Parallel.For(0, Pixels, y =>
            {
                for (int i = y * Pixels; i < (y + 1) * Pixels; i++)
                {
                    if (l.Weights[i] <= 0) continue;
                    changed[i] = toner.Of(l.Colours[i], heights[i]);
                    Put(made, i, Vector3.Lerp(new(made[i * 4], made[i * 4 + 1], made[i * 4 + 2]), changed[i], l.Weights[i]));
                }
            });
            LandNow = SatelliteMaker.Luma(SatelliteMaker.LandMean(changed, l.Weights, heights));
            return made;
        }
        if (mask is null) return made;
        roads ??= SatelliteMaker.RoadColours(world, drive);
        const int band = 32;
        Parallel.For(0, (Pixels + band - 1) / band, b =>
        {
            int y0 = b * band, rows = Math.Min(band, Pixels - y0);
            var part = SatelliteMaker.Ground((GroundSource)source, world, mask, roads, grid with { North = grid.North - y0 * grid.Step, Height = rows });
            for (int i = 0; i < part.Length; i++) Put(made, i + y0 * Pixels, part[i]);
        });
        return made;
    }

    private static void Put(byte[] rgba, int i, Vector3 c) => (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2]) = (SatelliteMaker.Byte(c.X), SatelliteMaker.Byte(c.Y), SatelliteMaker.Byte(c.Z));
}
